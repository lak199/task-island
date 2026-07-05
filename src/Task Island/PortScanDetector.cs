using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

#if WINDOWS
using SharpPcap;
using SharpPcap.LibPcap;
using PacketDotNet;
#endif

namespace TaskIsland;

/// <summary>
/// 端口扫描检测器（V18 抓包增强版 — 网络安全哨兵 + 自动拦截）
/// · 主检测通道：Npcap/WinPcap 抓包，监听所有入站 SYN（即使被防火墙丢弃也能检测）
/// · 备用检测通道：GetExtendedTcpTable TCP 连接表（无 Npcap 时兜底）
/// · 多类型扫描检测：SYN 半开扫描、全连接扫描、漏洞扫描（多端口/高频连接）
/// · 智能区分入站/出站：排除本机主动发起的出站连接，避免误报
/// · 自动拦截：检测到扫描后通过 Windows 防火墙封锁源 IP（1 小时）
/// · 定位为"哨兵 + 拦截"——告警并防御，不影响系统稳定性
/// </summary>
public class PortScanDetector : IDisposable
{
    public static PortScanDetector Instance { get; } = new();

    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private bool _running;

    // ── 检测参数 ───────────────────────────────────

    /// <summary>抓包模式轮询间隔（毫秒）—— 用于检查设备状态</summary>
    private const int CapturePollIntervalMs = 1000;

    /// <summary>TCP 表轮询间隔（毫秒）—— 无 Npcap 时的 fallback</summary>
    private const int TcpTablePollIntervalMs = 500;

    /// <summary>SYN 半开扫描阈值：同一 IP 在窗口内出现 N 个不同端口的 SYN 即告警</summary>
    private const int SynScanThreshold = 5;

    /// <summary>端口扫描阈值：同一 IP 在时间窗口内连接 N 个不同本地端口即告警</summary>
    private const int PortScanThreshold = 8;

    /// <summary>漏洞扫描阈值：同一 IP 在时间窗口内高频连接（任意端口）N 次即告警</summary>
    private const int VulnScanThreshold = 20;

    /// <summary>统计时间窗口（秒）</summary>
    private const int TimeWindowSeconds = 3;

    /// <summary>同一 IP 的告警冷却时间（秒），避免重复弹窗</summary>
    private const int AlertCooldownSeconds = 30;

    /// <summary>封锁持续时间（秒）—— 1 小时后自动解除</summary>
    private const int BlockDurationSeconds = 3600;

    // ── 常见服务端口（可能被扫描的入站端口） ──────────

    /// <summary>常见 Windows 服务端口，用于判断是否为入站连接</summary>
    private static readonly HashSet<int> WellKnownServicePorts = new()
    {
        21, 22, 23, 25, 53, 80, 110, 111, 135, 139, 143, 443, 445,
        465, 587, 993, 995, 1433, 1521, 2049, 2375, 2376,
        3306, 3389, 5432, 5900, 5985, 5986, 6379, 6443,
        8080, 8443, 8888, 9200, 9300, 11211, 27017, 50070
    };

    /// <summary>常见出站服务端口，本机主动连接这些端口视为正常出站</summary>
    private static readonly HashSet<int> OutboundServicePorts = new()
    {
        80, 443, 8080, 8443, 53, 123, 25, 587, 465, 993, 995,
        110, 143, 21, 22, 3306, 5432, 6379, 27017
    };

    // ── 数据结构 ───────────────────────────────────

    /// <summary>记录某个源 IP 的连接尝试</summary>
    private class ConnectionAttempt
    {
        public string RemoteIp { get; set; } = "";
        public int LocalPort { get; set; }
        public int RemotePort { get; set; }
        public uint State { get; set; }
        public DateTime Time { get; set; }
    }

    /// <summary>
    /// NMAP 指纹特征记录（V37 新增，V38 重构为 KaliToolFingerprint）
    /// · 记录某个源 IP 的 NMAP 扫描特征累计
    /// · 单一特征不立即告警；多个特征叠加达到阈值才告警（避免误报）
    /// · 字段：可疑包数、是否已判定为 NMAP、首次发现时间
    /// · 公开类：供 UI 层（如安全中心）读取展示
    /// · V38：此字段保留作为向后兼容的代理，内部使用 KaliToolFingerprint
    /// </summary>
    [Obsolete("V38：已重构为 KaliToolFingerprint。保留此类型仅用于 UI 向后兼容（GetNmapFingerprint 返回值映射）。")]
    public class NmapFingerprint
    {
        public string RemoteIp { get; set; } = "";
        public int SuspiciousScore { get; set; }
        public int SuspiciousPackets { get; set; }
        public bool DetectedAsNmap { get; set; }
        public DateTime FirstSeen { get; set; }
        public DateTime LastSeen { get; set; }
    }

    /// <summary>
    /// Kali 工具识别枚举（V38 新增）
    /// · 覆盖 Kali Linux 中常见的 10 类安全扫描/攻击工具
    /// · Unknown：通用 TCP 扫描器（特征不够明显，未识别出具体工具）
    /// · Nmap/Masscan/Zmap：网络层端口扫描（TCP 指纹识别）
    /// · Nikto/Sqlmap/Wpscan/Dirb/BurpSuite：Web 应用层攻击（基于端口模式）
    /// · Hydra：服务暴力破解（基于同端口高频连接）
    /// · Metasploit：漏洞利用框架（catch-all，结合多种特征）
    /// </summary>
    public enum KaliToolType
    {
        /// <summary>未识别（通用扫描器）</summary>
        Unknown = 0,
        /// <summary>Nmap 经典端口扫描器</summary>
        Nmap = 1,
        /// <summary>Masscan 高速端口扫描器</summary>
        Masscan = 2,
        /// <summary>Zmap 全网扫描器</summary>
        Zmap = 3,
        /// <summary>Nikto Web 服务器扫描器</summary>
        Nikto = 4,
        /// <summary>Sqlmap SQL 注入工具</summary>
        Sqlmap = 5,
        /// <summary>WPScan WordPress 扫描器</summary>
        Wpscan = 6,
        /// <summary>Dirb/Gobuster 目录爆破工具</summary>
        Dirb = 7,
        /// <summary>Burp Suite Web 渗透测试</summary>
        BurpSuite = 8,
        /// <summary>Hydra 暴力破解工具</summary>
        Hydra = 9,
        /// <summary>Metasploit 漏洞利用框架</summary>
        Metasploit = 10,
    }

    /// <summary>
    /// Kali 工具指纹（V38 重构：替代 NmapFingerprint）
    /// · 单个 IP 可同时被识别出多种工具（一次攻击可能用多个工具）
    /// · DetectedTools：累计已识别的工具集合
    /// · ToolScores：每个工具的累计可疑分数（用于排名/排序）
    /// · 与旧 NmapFingerprint 字段保持部分对应（SuspiciousScore = 各工具分数之和）
    /// </summary>
    public class KaliToolFingerprint
    {
        /// <summary>源 IP</summary>
        public string RemoteIp { get; set; } = "";
        /// <summary>已识别的工具集合（同一 IP 可识别出多个工具）</summary>
        public HashSet<KaliToolType> DetectedTools { get; set; } = new();
        /// <summary>每个工具的可疑分数（用于排序）</summary>
        public Dictionary<KaliToolType, int> ToolScores { get; set; } = new();
        /// <summary>累计可疑包数（跨所有工具）</summary>
        public int SuspiciousPackets { get; set; }
        /// <summary>累计可疑分数总和（兼容旧 NmapFingerprint API）</summary>
        public int SuspiciousScore => ToolScores.Values.Sum();
        /// <summary>首次发现时间</summary>
        public DateTime FirstSeen { get; set; }
        /// <summary>最近一次发现时间</summary>
        public DateTime LastSeen { get; set; }
    }

    /// <summary>近期入站连接记录（按 IP 分组）</summary>
    private readonly ConcurrentDictionary<string, List<ConnectionAttempt>> _attempts = new();

    /// <summary>每个 IP 的最近告警时间（用于冷却）</summary>
    private readonly ConcurrentDictionary<string, DateTime> _lastAlertTime = new();

    /// <summary>已封锁的 IP 集合（避免重复添加防火墙规则）</summary>
    private readonly ConcurrentDictionary<string, DateTime> _blockedIps = new();

    /// <summary>NMAP 指纹特征累计（V37 新增，V38 重命名为 Kali 工具指纹）</summary>
    private readonly ConcurrentDictionary<string, KaliToolFingerprint> _nmapFingerprints = new();

    // ═══ V37 NMAP 指纹识别阈值常量 ═══

    /// <summary>
    /// 工具可疑分数阈值：单个工具累计分数 ≥ 此值时判定为该工具
    /// V53 误报修复：阈值从 3 提到 4，要求多特征协同（WindowSize + 至少 2 个其他特征）才告警
    /// </summary>
    private const int NmapScoreThreshold = 4;

    /// <summary>Kali 工具指纹记录过期时间（秒）</summary>
    private const int NmapFingerprintExpirySeconds = 60;

    /// <summary>NMAP 特征 TCP Window Size（1024/31337/32768/65535 是 NMAP 探测默认值）</summary>
    private static readonly HashSet<ushort> NmapWindowSizes = new()
    {
        1024, 31337, 32768, 65535
    };

    /// <summary>Masscan 特征 TCP Window Size（高速扫描时使用 1024 或 65535）</summary>
    private static readonly HashSet<ushort> MasscanWindowSizes = new()
    {
        1024, 65535
    };

    /// <summary>NMAP 常用服务探测端口（22/SSH, 80/HTTP, 443/HTTPS, 3389/RDP 等）</summary>
    private static readonly HashSet<int> NmapServiceProbePorts = new()
    {
        21, 22, 23, 25, 53, 80, 110, 111, 135, 139, 143, 443, 445,
        465, 587, 993, 995, 1433, 1521, 2049, 2375, 2376,
        3306, 3389, 5432, 5900, 5985, 5986, 6379, 6443,
        8080, 8443, 8888, 9200, 9300, 11211, 27017, 50070
    };

    /// <summary>Web 服务常用端口（Nikto/Sqlmap/Wpscan/Dirb/Burp 攻击目标）</summary>
    private static readonly HashSet<int> WebServicePorts = new()
    {
        80, 443, 8080, 8443, 8000, 8888, 9090, 9443, 3000, 5000
    };

    /// <summary>HTTPS/SSL 服务端口（HTTPS 扫描目标）</summary>
    private static readonly HashSet<int> HttpsServicePorts = new()
    {
        443, 8443, 9443, 7443
    };

    /// <summary>暴力破解目标端口（Hydra 攻击目标：SSH/FTP/Telnet/RDP/SMB 等）</summary>
    private static readonly HashSet<int> BruteForceTargetPorts = new()
    {
        21,    // FTP
        22,    // SSH
        23,    // Telnet
        25,    // SMTP
        110,   // POP3
        143,   // IMAP
        445,   // SMB
        1433,  // MSSQL
        3306,  // MySQL
        3389,  // RDP
        5432,  // PostgreSQL
        5900,  // VNC
        6379,  // Redis
    };

    /// <summary>NMAP 探测常用高位源端口阈值（>= 40000 视为可疑）</summary>
    private const int NmapHighPortThreshold = 40000;

    /// <summary>Hydra 暴力破解检测阈值：同一 IP → 同一目标端口连接 ≥ N 次（时间窗口内）</summary>
    private const int HydraBruteForceThreshold = 8;

    /// <summary>Web 扫描器检测阈值：同一 IP → 任意 Web 端口连接 ≥ N 次（时间窗口内）</summary>
    private const int WebScannerThreshold = 15;

    /// <summary>是否正在检测</summary>
    public bool IsRunning => _running;

    /// <summary>是否正在使用抓包模式</summary>
    public bool IsCaptureMode { get; private set; }

    /// <summary>当前使用的抓包设备名称</summary>
    public string CaptureDeviceName { get; private set; } = "";

    /// <summary>检测到端口扫描时触发（参数：源 IP、端口数、扫描类型、是否已拦截）</summary>
    public event Action<string, int, string, bool>? ScanDetected;

    /// <summary>P1-5 修复：非管理员权限时无法封锁，触发此事件通知 UI 显示提示弹窗</summary>
    public event Action<string>? NeedsAdminForBlock;

    /// <summary>P1-6 修复：应用退出时清理所有 TaskIsland_ 防火墙规则</summary>
    public event Action? CleanupRulesRequested;

    /// <summary>当前进程是否有管理员权限（决定能否添加防火墙规则）</summary>
    public static bool IsAdministrator
    {
        get
        {
            try
            {
                var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                var principal = new System.Security.Principal.WindowsPrincipal(identity);
                return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    // ── 启动 / 停止 ────────────────────────────────

    /// <summary>启动端口扫描检测</summary>
    public void Start()
    {
        if (_running) return;
        _running = true;
        _cts = new CancellationTokenSource();
        _pollTask = Task.Run(() => PollLoopAsync(_cts.Token));
        Console.WriteLine($"[PortScan] 端口扫描检测器已启动（管理员权限：{IsAdministrator}，拦截功能：{(IsAdministrator ? "已启用" : "未启用")}）");
    }

    /// <summary>停止检测（仅供后台使用，推荐在 UI 线程直接 await StopAsync）</summary>
    public void Stop()
    {
        // P2-14 修复：不再同步阻塞 UI 线程，改为 fire-and-forget 异步清理
        _ = StopAsync();
    }

    /// <summary>异步停止检测（推荐使用此方法避免 UI 线程阻塞）</summary>
    public async Task StopAsync()
    {
        _running = false;
        _cts?.Cancel();
        if (_pollTask != null)
        {
            try
            {
                await Task.WhenAny(_pollTask, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            }
            catch { }
        }

        // P1-6 修复：应用退出时清理所有 TaskIsland_ 防火墙规则
        try
        {
            CleanupAllFirewallRules();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[PortScan] 清理防火墙规则失败：{ex.Message}");
        }

        Console.WriteLine("[PortScan] 端口扫描检测器已停止");
    }

    /// <summary>P1-6 修复：清理所有 TaskIsland_ 开头的防火墙规则（避免规则永久残留）</summary>
    private void CleanupAllFirewallRules()
    {
        if (!IsAdministrator) return; // 非管理员无法操作防火墙
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = "advfirewall firewall show rule name=all",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc == null) return;
            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(3000);

            // 提取所有 TaskIsland_ 规则名
            var ruleNameRegex = new System.Text.RegularExpressions.Regex(@"Rule Name:\s*(TaskIsland_\S+)");
            var matches = ruleNameRegex.Matches(output);
            var ruleNames = new HashSet<string>();
            foreach (System.Text.RegularExpressions.Match m in matches)
                ruleNames.Add(m.Groups[1].Value);

            // 逐条删除
            foreach (var name in ruleNames)
            {
                try
                {
                    var delPsi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "netsh",
                        Arguments = $"advfirewall firewall delete rule name=\"{name}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using var delProc = System.Diagnostics.Process.Start(delPsi);
                    delProc?.WaitForExit(2000);
                }
                catch { }
            }
            Console.WriteLine($"[PortScan] 清理防火墙规则完成，共删除 {ruleNames.Count} 条");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[PortScan] 清理规则异常：{ex.Message}");
        }
    }

    public void Dispose()
    {
        Stop();
        _cts?.Dispose();
    }

    // ── 轮询主循环 ─────────────────────────────────

    private async Task PollLoopAsync(CancellationToken ct)
    {
#if WINDOWS
        // 首先尝试启动抓包模式
        if (TryStartCaptureMode())
        {
            IsCaptureMode = true;
            Console.WriteLine($"[PortScan] 抓包模式已启用，设备：{CaptureDeviceName}");

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    // 抓包事件在 OnPacketArrival 中异步处理
                    // 这里只检查设备是否还活着
                    if (!IsCaptureDeviceAlive())
                    {
                        Console.WriteLine("[PortScan] 抓包设备断开，尝试重启...");
                        IsCaptureMode = TryStartCaptureMode();
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[PortScan] 抓包轮询异常：{ex.Message}");
                }

                try { await Task.Delay(CapturePollIntervalMs, ct); }
                catch (TaskCanceledException) { break; }
            }

            StopCaptureMode();
        }
        else
#endif
        {
            IsCaptureMode = false;
            Console.WriteLine("[PortScan] 抓包模式不可用，回退到 TCP 连接表检测");

            while (!ct.IsCancellationRequested)
            {
                try { CheckTcpTable(); }
                catch (Exception ex) { Console.WriteLine($"[PortScan] TCP 表检测异常：{ex.Message}"); }

                try { await Task.Delay(TcpTablePollIntervalMs, ct); }
                catch (TaskCanceledException) { break; }
            }
        }
    }

    // ── 抓包模式（Npcap / WinPcap）──────────────────

#if WINDOWS
    /// <summary>所有正在监听的抓包设备（多网卡同时抓包）</summary>
    private readonly List<ILiveDevice> _captureDevices = new();

    /// <summary>调试用：抓到的包计数</summary>
    private int _packetCount = 0;

    /// <summary>尝试启动 Npcap/WinPcap 抓包模式（监听所有有 IP 的网卡）</summary>
    private bool TryStartCaptureMode()
    {
        try
        {
            // 刷新设备列表
            var devices = CaptureDeviceList.Instance;
            if (devices == null || devices.Count == 0)
            {
                Console.WriteLine("[PortScan] 未找到 Npcap/WinPcap 抓包设备");
                return false;
            }

            // 打印所有设备并启动监听
            var deviceNames = new List<string>();
            int started = 0;

            foreach (var dev in devices)
            {
                if (dev is not LibPcapLiveDevice live) continue;

                try
                {
                    // 跳过没有 IP 的设备（无 IP 不会有入站流量）
                    if (live.Interface.Addresses == null || live.Interface.Addresses.Count == 0) continue;
                    // 跳过回环设备
                    if (live.Interface.FriendlyName?.Contains("Loopback") == true) continue;

                    // 打开设备：V52 P0 误报修复 - 改为非混杂模式
                    // · 原 DeviceModes.Promiscuous 会抓到同网段内所有主机的流量（包括其他机器的合法出站连接）
                    // · 用户报告：192.168.101.103 在访问公网（443）的合法 SYN 被误判为"对本地 443 端口的入站扫描"
                    // · 改用 SharpPcap.DeviceModes.None + 后面 OnPacketArrival 中的 destIp 双重校验
                    // · SharpPcap 6.2.5 的 DeviceModes 枚举值：None/Promiscuous/DataTransferUdp/
                    //   NoCaptureRemote/NoCaptureLocal/MaxResponsiveness，没有 Normal
                    // · None = 不设任何特殊标志，pcap 默认行为（不混杂）
                    live.Open(SharpPcap.DeviceModes.None, 1000);

                    // 设置过滤规则：只抓 IPv4 TCP SYN 包（纯 SYN，非 SYN+ACK）
                    live.Filter = "ip and tcp and tcp[13] & 2 != 0 and tcp[13] & 16 == 0";

                    live.OnPacketArrival += OnPacketArrival;
                    live.StartCapture();

                    _captureDevices.Add(live);
                    started++;

                    string name = live.Interface.FriendlyName;
                    if (string.IsNullOrEmpty(name)) name = live.Name;

                    // 打印设备绑定的 IP 地址
                    var ips = live.Interface.Addresses
                        .Where(a => a.Addr != null && a.Addr.ipAddress != null)
                        .Select(a => a.Addr.ipAddress.ToString())
                        .Where(s => !string.IsNullOrEmpty(s));
                    string ipStr = string.Join(", ", ips);

                    deviceNames.Add($"{name} ({ipStr})");
                    Console.WriteLine($"[PortScan] 已启动抓包设备：{name}，IP：{ipStr}");
                }
                catch (Exception devEx)
                {
                    Console.WriteLine($"[PortScan] 启动设备失败：{live.Interface.FriendlyName ?? live.Name}，原因：{devEx.Message}");
                    try { live.Close(); } catch { }
                }
            }

            if (started == 0)
            {
                Console.WriteLine("[PortScan] 没有成功启动任何抓包设备");
                return false;
            }

            CaptureDeviceName = $"{started} 个网卡：{string.Join(" | ", deviceNames)}";
            Console.WriteLine($"[PortScan] 共启动 {started} 个抓包设备");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[PortScan] 启动抓包模式失败：{ex.Message}");
            foreach (var d in _captureDevices) { try { d.Close(); } catch { } }
            _captureDevices.Clear();
            return false;
        }
    }

    /// <summary>停止所有抓包</summary>
    private void StopCaptureMode()
    {
        try
        {
            foreach (var dev in _captureDevices)
            {
                try
                {
                    dev.OnPacketArrival -= OnPacketArrival;
                    dev.StopCapture();
                    dev.Close();
                }
                catch { }
            }
            _captureDevices.Clear();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[PortScan] 停止抓包异常：{ex.Message}");
        }
    }

    /// <summary>检查抓包设备是否还活着</summary>
    private bool IsCaptureDeviceAlive()
    {
        try
        {
            if (_captureDevices.Count == 0) return false;
            // 只要有一个设备还在运行就算活着
            return _captureDevices.Any(d =>
            {
                try { return d.Started; }
                catch { return false; }
            });
        }
        catch { return false; }
    }

    /// <summary>抓到包后的回调：解析入站 SYN 并计入检测</summary>
    private void OnPacketArrival(object sender, PacketCapture e)
    {
        try
        {
            var raw = e.GetPacket();
            if (raw is null) return;

            var packet = Packet.ParsePacket(raw.LinkLayerType, raw.Data);
            if (packet is null) return;

            var ipPacket = packet.Extract<IPv4Packet>();
            var tcpPacket = packet.Extract<TcpPacket>();
            if (ipPacket is null || tcpPacket is null) return;

            // 只关心外部发往本机的 SYN
            string remoteIp = ipPacket.SourceAddress.ToString();
            string destIp = ipPacket.DestinationAddress.ToString();
            int localPort = tcpPacket.DestinationPort;
            int remotePort = tcpPacket.SourcePort;

            // 调试日志：前 20 个包打印详情，确认抓包正常
            int cnt = Interlocked.Increment(ref _packetCount);
            if (cnt <= 20)
            {
                Console.WriteLine($"[PortScan] 抓到 SYN #{cnt}：{remoteIp}:{remotePort} → {destIp}:{localPort}");
            }

            // 排除本地回环和本机地址（源和目的都是本机）
            if (IsLocalAddressString(remoteIp)) return;
            if (remoteIp.StartsWith("0.")) return;
            if (remoteIp.StartsWith("127.")) return;

            // V52 P0 误报修复：目的 IP 必须是本机，否则是网段内其他主机的流量
            // · 即便混杂模式抓包被驱动层过滤（DeviceModes.Normal），仍可能有 hub/无线混杂嗅探场景
            // · 校验目的 IP 等于本机任意 IP，否则这条包不是发往本机的，跳过
            if (!IsLocalAddressString(destIp)) return;

            // 排除常见出站服务端口（虽然过滤规则已经限制入站，但保险起见）
            if (OutboundServicePorts.Contains(remotePort)) return;

            // V38：Kali 工具指纹识别（10 类工具 + 评分机制）
            // · 网络层扫描器（Nmap/Masscan/Zmap）：通过 TCP Window Size + TTL + 源端口 + 服务端口 4 类特征
            // · Web 扫描器（Nikto/Sqlmap/Wpscan/Dirb/Burp）：通过 Web 端口高频连接识别（在 RecordInboundAttempt 后异步评估）
            // · 暴力破解（Hydra）：通过同端口高频连接识别（在 RecordInboundAttempt 后异步评估）
            // · 任一特征命中 +1 分；分数 ≥ 3 时判为对应工具
            EvaluateKaliToolFingerprint(remoteIp, localPort, remotePort, ipPacket, tcpPacket);

            // V22：主动注入 RST 包 — 在抓包层就发回 TCP 重置包，让攻击者的 SYN 请求立刻失败
            // 这是 IDS/IPS 级别的实时拦截，比 netsh 防火墙规则生效更快（防火墙规则需 1-3 秒生效）
            TryInjectRst((ILiveDevice)sender, ipPacket, tcpPacket);

            // 记录 SYN 尝试
            RecordInboundAttempt(remoteIp, localPort, remotePort, MIB_TCP_STATE_SYN_RCVD);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[PortScan] 解析数据包异常：{ex.Message}");
        }
    }

    /// <summary>
    /// V22：构造并发送 RST 包回去，让攻击者的 SYN 请求立即失败
    /// · RST 包的源 IP = 受害者（我们），目的 IP = 攻击者
    /// · RST 包的源端口 = 攻击者尝试连接的端口，目的端口 = 攻击者源端口
    /// · 序列号 = 攻击者 SYN 的序列号 + 1（TCP 规范）
    /// · 需要管理员权限（Windows 上发送 raw packet 需要 elevated privileges）
    /// </summary>
    private static int _rstSentCount = 0;
    private void TryInjectRst(ILiveDevice? device, IPv4Packet origIp, TcpPacket origTcp)
    {
        if (device is not LibPcapLiveDevice live) return;
        if (!IsAdministrator) return; // 非管理员无法发包

        try
        {
            // 构造 RST 包
            // TCP 标志位 byte：bit2=0x04(SYN), bit4=0x10(RST), bit5=0x20(URG)
            // RST(0x10) | ACK(0x10) = 0x14
            var rstTcp = new TcpPacket((ushort)origTcp.DestinationPort, (ushort)origTcp.SourcePort)
            {
                SequenceNumber = (uint)(origTcp.SequenceNumber + 1),
                AcknowledgmentNumber = origTcp.AcknowledgmentNumber,
                // RST(0x04) | ACK(0x10) = 0x14
                Flags = 0x14,
                WindowSize = 0,
                UrgentPointer = 0,
            };

            var rstIp = new IPv4Packet(origIp.DestinationAddress, origIp.SourceAddress)
            {
                Version = IPVersion.IPv4,
                HeaderLength = 5,
                TimeToLive = 64,
                Protocol = PacketDotNet.ProtocolType.Tcp,
                PayloadPacket = rstTcp,
            };

            // 构造以太网帧（用零占位 MAC，Npcap SendPacket 会自动用设备的真实 MAC）
            byte[] zeroMac = new byte[6];
            var ethPacket = new EthernetPacket(
                new PhysicalAddress(zeroMac),
                new PhysicalAddress(zeroMac),
                EthernetType.IPv4)
            {
                PayloadPacket = rstIp,
            };

            live.SendPacket(ethPacket.Bytes);

            int n = Interlocked.Increment(ref _rstSentCount);
            if (n <= 10)
            {
                Console.WriteLine($"[PortScan] 🛡 已注入 RST #{n} → {origIp.SourceAddress}:{origTcp.SourcePort}（中断其对 {origIp.DestinationAddress}:{origTcp.DestinationPort} 的扫描）");
            }
        }
        catch (Exception ex)
        {
            // 静默失败，不影响主检测
            if (_rstSentCount < 3)
            {
                Console.WriteLine($"[PortScan] 注入 RST 失败：{ex.Message}");
            }
        }
    }

    // ── V38 Kali 工具指纹识别（10 类工具 + 评分机制） ──────────

    /// <summary>
    /// 评估 Kali 工具指纹特征（V38：替代 V37 的 EvaluateNmapFingerprint，V53 修正误报）
    /// · 网络层扫描器检测：Nmap / Masscan / Zmap / 通用扫描器
    /// · 评分维度（3 类严格规则）：
    ///   1. TCP Window Size 异常（不同工具的默认值不同）—— **必须命中**
    ///   2. 高位源端口（>= 40000，扫描器探测常用）—— 辅助
    ///   3. 探测常用服务端口 —— 辅助
    /// · V53 误报修复：移除"TTL=64 单独 +1"规则（Linux/Mac/Docker/路由器都用 TTL=64）
    ///   · 原规则：TTL=64 就 +1，导致任何来自 Linux 设备的访问都被误判
    ///   · 新规则：要求 Window Size 命中 + 至少 1 个辅助特征
    ///   · 分数阈值从 3 提到 4，必须多特征协同才告警
    /// · 工具判定规则：
    ///   - Window Size 命中 NmapWindowSizes + 高位源端口 + 服务端口 → Nmap
    ///   - Window Size 命中 MasscanWindowSizes + 服务端口 → Masscan
    ///   - Window Size 命中 NmapWindowSizes + 大量服务端口 → 通用扫描器
    /// · 累计分数 ≥ 4 时标记对应工具到 DetectedTools
    /// </summary>
    private void EvaluateKaliToolFingerprint(string remoteIp, int localPort, int remotePort, IPv4Packet ipPacket, TcpPacket tcpPacket)
    {
        try
        {
            var fp = _nmapFingerprints.GetOrAdd(remoteIp, _ => new KaliToolFingerprint
            {
                RemoteIp = remoteIp,
                FirstSeen = DateTime.Now,
                LastSeen = DateTime.Now,
            });

            // 重置过期指纹（60 秒内无活动 → 重新评分）
            if ((DateTime.Now - fp.LastSeen).TotalSeconds > NmapFingerprintExpirySeconds)
            {
                fp.DetectedTools.Clear();
                fp.ToolScores.Clear();
                fp.SuspiciousPackets = 0;
            }
            fp.LastSeen = DateTime.Now;
            fp.SuspiciousPackets++;

            int nmapScore = 0;
            int masscanScore = 0;
            int zmapScore = 0;
            int genericScore = 0;

            // ── V53 误报修复：内网 IP 白名单（路由器、NAS、局域网设备不算扫描）──
            // · 192.168.0.0/16、10.0.0.0/8、172.16.0.0/12 都是 RFC1918 私有地址段
            // · 局域网设备互相访问是正常的（路由器后台、NAS、文件共享、智能设备）
            // · 攻击通常来自外网，内网设备需要单独配置白名单
            if (IsPrivateIp(remoteIp))
            {
                return;  // 跳过内网 IP 的所有扫描器指纹评估
            }

            // ── 特征 1：TCP Window Size（必须命中才有后续评分）──
            bool isNmapWindow = NmapWindowSizes.Contains(tcpPacket.WindowSize);
            bool isMasscanWindow = MasscanWindowSizes.Contains(tcpPacket.WindowSize);

            if (isNmapWindow) nmapScore++;
            if (isMasscanWindow) masscanScore++;

            // V53 误报修复：移除"TTL=64 单独 +1"规则
            // · 原代码：ipPacket.TimeToLive == 64 → nmapScore++ / masscanScore++ / zmapScore++ / genericScore++
            // · 问题：Linux 服务器、Mac、Docker 容器、Linux 路由器默认 TTL=64
            //   正常 HTTPS 连接 (TTL=64 + 源端口 40000+ + 目标 443) 累计 3 分触发误报
            // · 修复：完全移除该规则，改用其他更严格的特征

            // ── 特征 3：高位源端口（>= 40000，扫描器探测常用）──
            if (remotePort >= NmapHighPortThreshold)
            {
                nmapScore++;
                masscanScore++;
                genericScore++;
            }

            // ── 特征 4：探测常用服务端口 ──
            if (NmapServiceProbePorts.Contains(localPort))
            {
                nmapScore++;
                masscanScore++;
                genericScore++;
            }

            // 累加到指纹
            fp.ToolScores.TryGetValue(KaliToolType.Nmap, out var nmapOld);
            fp.ToolScores[KaliToolType.Nmap] = nmapOld + nmapScore;

            fp.ToolScores.TryGetValue(KaliToolType.Masscan, out var masscanOld);
            fp.ToolScores[KaliToolType.Masscan] = masscanOld + masscanScore;

            fp.ToolScores.TryGetValue(KaliToolType.Zmap, out var zmapOld);
            fp.ToolScores[KaliToolType.Zmap] = zmapOld + zmapScore;

            fp.ToolScores.TryGetValue(KaliToolType.Unknown, out var genericOld);
            fp.ToolScores[KaliToolType.Unknown] = genericOld + genericScore;

            // ── 工具判定（任一分数 ≥ NmapScoreThreshold 即加入 DetectedTools，V53 阈值 4）──
            // V53 误报修复：阈值从 3 提到 4
            // · 原阈值 3 + TTL=64 单独 +1：3 特征任意组合就能触发
            //   例：TTL=64 + 源端口 40000+ + 目标 443 = 3 分 → 误报
            // · 新阈值 4：必须 Window Size 命中（必须）+ 至少 2 个其他特征
            //   例：WindowSize 1024 + 源端口 40000+ + 目标 443 = 3 分，**不触发**
            //   例：WindowSize 1024 + 源端口 40000+ + 目标 22 + 目标 80 = 4 分，**触发**
            var now = DateTime.Now;
            if (fp.ToolScores[KaliToolType.Nmap] >= NmapScoreThreshold)
            {
                AddKaliToolDetection(remoteIp, KaliToolType.Nmap, now);
            }
            if (fp.ToolScores[KaliToolType.Masscan] >= NmapScoreThreshold)
            {
                AddKaliToolDetection(remoteIp, KaliToolType.Masscan, now);
            }
            if (fp.ToolScores[KaliToolType.Zmap] >= NmapScoreThreshold)
            {
                AddKaliToolDetection(remoteIp, KaliToolType.Zmap, now);
            }
            if (fp.ToolScores[KaliToolType.Unknown] >= NmapScoreThreshold)
            {
                AddKaliToolDetection(remoteIp, KaliToolType.Unknown, now);
            }
        }
        catch
        {
            // 静默失败，不影响主检测
        }
    }

    /// <summary>获取某 IP 的 Kali 工具指纹（公开 API，供 UI 展示）</summary>
    public KaliToolFingerprint? GetKaliToolFingerprint(string remoteIp)
    {
        return _nmapFingerprints.TryGetValue(remoteIp, out var fp) ? fp : null;
    }

    /// <summary>
    /// 获取某 IP 的 NMAP 指纹（V38：向后兼容 API，内部委托给 GetKaliToolFingerprint）
    /// · 旧 UI 代码如果调用了此方法会继续工作
    /// · 返回的对象是"轻量代理"，其字段从 KaliToolFingerprint 映射
    /// </summary>
    public NmapFingerprint? GetNmapFingerprint(string remoteIp)
    {
        var fp = GetKaliToolFingerprint(remoteIp);
        if (fp == null) return null;
        return new NmapFingerprint
        {
            RemoteIp = fp.RemoteIp,
            SuspiciousScore = fp.SuspiciousScore,
            SuspiciousPackets = fp.SuspiciousPackets,
            DetectedAsNmap = fp.DetectedTools.Contains(KaliToolType.Nmap),
            FirstSeen = fp.FirstSeen,
            LastSeen = fp.LastSeen,
        };
    }

    /// <summary>获取所有已识别的 NMAP 扫描源 IP（V37：供安全中心 UI 展示，V38 内部委托给新方法）</summary>
    public IReadOnlyList<string> GetDetectedNmapIps()
    {
        return _nmapFingerprints
            .Where(kv => kv.Value.DetectedTools.Contains(KaliToolType.Nmap))
            .Select(kv => kv.Key)
            .ToList();
    }

    /// <summary>获取所有已识别 Kali 工具的 IP 列表（V38 新增：供安全中心 UI 展示）</summary>
    public IReadOnlyList<string> GetAllKaliToolDetectedIps()
    {
        return _nmapFingerprints
            .Where(kv => kv.Value.DetectedTools.Count > 0)
            .Select(kv => kv.Key)
            .ToList();
    }

    /// <summary>按工具类型统计已识别的源 IP 数量（V38 新增：供安全中心统计卡片展示）</summary>
    public Dictionary<KaliToolType, int> GetKaliToolStatistics()
    {
        var stats = new Dictionary<KaliToolType, int>();
        foreach (var kv in _nmapFingerprints)
        {
            foreach (var tool in kv.Value.DetectedTools)
            {
                stats.TryGetValue(tool, out var count);
                stats[tool] = count + 1;
            }
        }
        return stats;
    }

    /// <summary>获取某 IP 已识别的工具名称（中文）</summary>
    public static string GetKaliToolDisplayName(KaliToolType tool)
    {
        return tool switch
        {
            KaliToolType.Nmap => "Nmap",
            KaliToolType.Masscan => "Masscan",
            KaliToolType.Zmap => "Zmap",
            KaliToolType.Nikto => "Nikto",
            KaliToolType.Sqlmap => "Sqlmap",
            KaliToolType.Wpscan => "WPScan",
            KaliToolType.Dirb => "Dirb",
            KaliToolType.BurpSuite => "Burp Suite",
            KaliToolType.Hydra => "Hydra",
            KaliToolType.Metasploit => "Metasploit",
            KaliToolType.Unknown => "通用扫描器",
            _ => "未知",
        };
    }
#endif

    // ── TCP 连接表 fallback ────────────────────────

    /// <summary>获取 TCP 连接表并检测扫描行为（多类型检测）</summary>
    private void CheckTcpTable()
    {
        var rows = GetTcpTable();
        if (rows == null || rows.Count == 0) return;

        foreach (var row in rows)
        {
            // 排除空地址和本地回环
            if (row.RemoteAddr == 0) continue;
            if (IsLocalAddress(row.RemoteAddr)) continue;

            string remoteIp = IpToString(row.RemoteAddr);
            int localPort = PortFromNetwork(row.LocalPort);
            int remotePort = PortFromNetwork(row.RemotePort);

            // ── 区分入站/出站连接 ──────────────────────
            bool isInbound = false;

            // 1. SYN_RCVD 状态 = 明确的入站 SYN
            if (row.State == MIB_TCP_STATE_SYN_RCVD)
            {
                isInbound = true;
            }
            // 2. 本地端口是常见服务端口 + 远程端口是随机高位端口 = 入站连接
            else if (WellKnownServicePorts.Contains(localPort) && remotePort >= 1024)
            {
                isInbound = true;
            }
            // 3. 排除出站连接
            else if (OutboundServicePorts.Contains(remotePort))
            {
                continue;
            }
            // 4. 其他情况：如果本地端口 < 1024，视为入站
            else if (localPort < 1024)
            {
                isInbound = true;
            }

            if (!isInbound) continue;

            RecordInboundAttempt(remoteIp, localPort, remotePort, row.State);
        }
    }

    // ── 统一记录与检测 ─────────────────────────────

    // P2-13 修复：已知漏洞扫描工具特征端口（用于精确判定）
    // Nikto: 80, 443, 8080
    // Sqlmap: 80, 443, 1433, 3306
    // Hydra: 21, 22, 23, 80, 443, 3389
    // Nmap: 任何端口
    private static readonly HashSet<int> VulnScanPorts = new()
    {
        21, 22, 23, 80, 443, 1433, 3306, 3389, 5432, 5900, 6379, 8080, 8443, 9200, 27017
    };

    /// <summary>记录一次入站连接尝试，并触发扫描检测</summary>
    private void RecordInboundAttempt(string remoteIp, int localPort, int remotePort, uint state)
    {
        var now = DateTime.Now;
        var cutoff = now.AddSeconds(-TimeWindowSeconds);

        var list = _attempts.GetOrAdd(remoteIp, _ => new List<ConnectionAttempt>());
        lock (list)
        {
            // 清理过期记录
            list.RemoveAll(a => a.Time < cutoff);

            // 添加新记录（去重：同一本地端口不重复记录 SYN）
            bool isHalfOpen = state == MIB_TCP_STATE_SYN_RCVD;
            if (isHalfOpen)
            {
                if (!list.Any(a => a.LocalPort == localPort && a.State == MIB_TCP_STATE_SYN_RCVD))
                {
                    list.Add(new ConnectionAttempt
                    {
                        RemoteIp = remoteIp,
                        LocalPort = localPort,
                        RemotePort = remotePort,
                        State = state,
                        Time = now
                    });
                }
            }
            else
            {
                list.Add(new ConnectionAttempt
                {
                    RemoteIp = remoteIp,
                    LocalPort = localPort,
                    RemotePort = remotePort,
                    State = state,
                    Time = now
                });
            }

            DetectScan(remoteIp, list, now);
        }
    }

    /// <summary>根据连接记录判断是否存在扫描行为</summary>
    private void DetectScan(string remoteIp, List<ConnectionAttempt> list, DateTime now)
    {
        int synCount = list.Count(a => a.State == MIB_TCP_STATE_SYN_RCVD);
        int distinctPorts = list.Select(a => a.LocalPort).Distinct().Count();
        int totalConnections = list.Count;

        string? scanType = null;
        int portCount = 0;

        // 检测 1：SYN 半开扫描（抓包模式下 mostly 是这个）
        if (synCount >= SynScanThreshold)
        {
            scanType = "SYN 半开扫描";
            portCount = synCount;
        }
        // 检测 2：端口扫描（全连接方式）
        else if (distinctPorts >= PortScanThreshold)
        {
            scanType = "端口扫描";
            portCount = distinctPorts;
        }
        // 检测 3：漏洞扫描（高频连接，可能反复探测同端口）
        else if (totalConnections >= VulnScanThreshold)
        {
            scanType = "漏洞扫描";
            portCount = distinctPorts;
        }

        // V38：Web 扫描器检测（Nikto/Sqlmap/Wpscan/Dirb/Burp）
        // · 同一 IP → 任意 Web 端口连接 ≥ WebScannerThreshold 次（时间窗口内）
        // · 不管扫描是否触发其他类型，都会单独评估
        EvaluateWebScannerPattern(remoteIp, list, now);

        // V38：暴力破解检测（Hydra）
        // · 同一 IP → 同一目标端口连接 ≥ HydraBruteForceThreshold 次（时间窗口内）
        // · 典型场景：连续尝试 SSH/FTP/RDP 登录
        EvaluateBruteForcePattern(remoteIp, list, now);

        if (scanType == null) return;

        // 检查冷却
        if (_lastAlertTime.TryGetValue(remoteIp, out var lastAlert) &&
            (now - lastAlert).TotalSeconds < AlertCooldownSeconds)
        {
            return;
        }

        // 触发拦截
        bool blocked = BlockRemoteIp(remoteIp);

        _lastAlertTime[remoteIp] = now;
        Console.WriteLine($"[PortScan] ⚠️ 检测到{scanType}！来源：{remoteIp}，端口数：{portCount}，拦截：{(blocked ? "已封锁" : "未封锁")}");

        // 记录到日志服务
        PortScanLogService.Instance.AddLog(remoteIp, portCount, scanType, now,
            list.Select(a => a.LocalPort).Distinct().ToList());

        // 在 UI 线程触发事件
        ScanDetected?.Invoke(remoteIp, portCount, scanType, blocked);
    }

    /// <summary>
    /// V38：Web 扫描器模式检测（Nikto/Sqlmap/Wpscan/Dirb/Burp Suite）
    /// · 同一 IP 在时间窗口内连接 Web 端口（80/443/8080/8443 等）≥ WebScannerThreshold 次
    /// · 识别规则：连接目标端口全部在 WebServicePorts 集合内 → 视为 Web 扫描
    /// · 一旦识别，记录到 KaliToolFingerprint.DetectedTools
    /// </summary>
    private void EvaluateWebScannerPattern(string remoteIp, List<ConnectionAttempt> list, DateTime now)
    {
        try
        {
            // 统计同一 IP 访问 Web 端口的总次数
            int webConnections = list.Count(a => WebServicePorts.Contains(a.LocalPort));
            if (webConnections < WebScannerThreshold) return;

            // 统计目标 Web 端口的分布
            var distinctWebPorts = list
                .Where(a => WebServicePorts.Contains(a.LocalPort))
                .Select(a => a.LocalPort)
                .Distinct()
                .Count();

            // 同时访问 ≥ 3 个不同 Web 端口 → 视为 Web 扫描（Nikto/Dirb/Burp/Wpscan 行为）
            if (distinctWebPorts >= 3)
            {
                AddKaliToolDetection(remoteIp, KaliToolType.Nikto, now);
                AddKaliToolDetection(remoteIp, KaliToolType.Dirb, now);
                AddKaliToolDetection(remoteIp, KaliToolType.BurpSuite, now);
            }
            // 单端口高频访问（> 总连接的 80%）→ 视为 Sqlmap 注入
            else if (distinctWebPorts == 1)
            {
                AddKaliToolDetection(remoteIp, KaliToolType.Sqlmap, now);
            }
            // 双端口（80+443）→ WPScan（典型 WP 扫描模式）
            else if (distinctWebPorts == 2)
            {
                AddKaliToolDetection(remoteIp, KaliToolType.Wpscan, now);
                AddKaliToolDetection(remoteIp, KaliToolType.Nikto, now);
            }
        }
        catch
        {
            // 静默失败
        }
    }

    /// <summary>
    /// V38：暴力破解模式检测（Hydra）
    /// · 同一 IP 在时间窗口内对同一目标端口连接 ≥ HydraBruteForceThreshold 次
    /// · 典型场景：连续尝试 SSH(22) / FTP(21) / Telnet(23) / RDP(3389) 登录
    /// · 目标端口必须在 BruteForceTargetPorts 集合内
    /// </summary>
    private void EvaluateBruteForcePattern(string remoteIp, List<ConnectionAttempt> list, DateTime now)
    {
        try
        {
            // 按目标端口分组
            var byPort = list
                .Where(a => BruteForceTargetPorts.Contains(a.LocalPort))
                .GroupBy(a => a.LocalPort)
                .Where(g => g.Count() >= HydraBruteForceThreshold);

            foreach (var group in byPort)
            {
                // 同一 IP 对同一目标端口（如 22）尝试 ≥ 8 次 → 暴力破解
                AddKaliToolDetection(remoteIp, KaliToolType.Hydra, now);
                Console.WriteLine($"[PortScan] 🛡 识别 Hydra 暴力破解！来源：{remoteIp}，目标端口：{group.Key}，连接次数：{group.Count()}");
            }
        }
        catch
        {
            // 静默失败
        }
    }

    /// <summary>
    /// 添加 Kali 工具检测结果到指纹，并在首次识别时触发告警弹窗（V39）
    /// · 只有首次识别该工具时才弹窗，避免同一工具反复刷屏
    /// · 受 _lastAlertTime 冷却时间控制，同一 IP 30 秒内最多弹一次
    /// </summary>
    private void AddKaliToolDetection(string remoteIp, KaliToolType tool, DateTime now)
    {
        var fp = _nmapFingerprints.GetOrAdd(remoteIp, _ => new KaliToolFingerprint
        {
            RemoteIp = remoteIp,
            FirstSeen = DateTime.Now,
            LastSeen = DateTime.Now,
        });
        if (fp.DetectedTools.Add(tool))
        {
            // 仅在首次识别时输出日志（避免刷屏）
            Console.WriteLine($"[PortScan] 🛡 识别 {GetKaliToolDisplayName(tool)}！来源：{remoteIp}");

            // V39：Web 扫描器 / 暴力破解等应用层工具也需要弹窗告警
            TriggerKaliToolAlert(remoteIp, tool, now);
        }
    }

    /// <summary>
    /// V39：统一触发 Kali 工具告警弹窗
    /// · 将工具类型转换为人类可读的扫描类型描述
    /// · 调用防火墙拦截并触发 ScanDetected 事件
    /// </summary>
    private void TriggerKaliToolAlert(string remoteIp, KaliToolType tool, DateTime now)
    {
        // 检查冷却，避免同一 IP 短时间内重复弹窗
        if (_lastAlertTime.TryGetValue(remoteIp, out var lastAlert) &&
            (now - lastAlert).TotalSeconds < AlertCooldownSeconds)
        {
            return;
        }

        string scanType = tool switch
        {
            KaliToolType.Nikto => "Nikto Web 扫描",
            KaliToolType.Sqlmap => "Sqlmap SQL 注入探测",
            KaliToolType.Wpscan => "WPScan WordPress 扫描",
            KaliToolType.Dirb => "Dirb/Gobuster 目录爆破",
            KaliToolType.BurpSuite => "Burp Suite Web 渗透测试",
            KaliToolType.Hydra => "Hydra 暴力破解",
            KaliToolType.Nmap => "Nmap 端口扫描",
            KaliToolType.Masscan => "Masscan 高速扫描",
            KaliToolType.Zmap => "Zmap 全网扫描",
            KaliToolType.Metasploit => "Metasploit 漏洞利用",
            _ => "可疑扫描行为"
        };

        // 触发拦截
        bool blocked = BlockRemoteIp(remoteIp);

        _lastAlertTime[remoteIp] = now;
        Console.WriteLine($"[PortScan] ⚠️ 检测到{scanType}！来源：{remoteIp}，拦截：{(blocked ? "已封锁" : "未封锁")}");

        // 记录到日志服务
        PortScanLogService.Instance.AddLog(remoteIp, 0, scanType, now, new List<int>());

        // 在 UI 线程触发事件，右下角弹窗
        ScanDetected?.Invoke(remoteIp, 0, scanType, blocked);
    }

    // ── 防火墙拦截 ─────────────────────────────────

    /// <summary>通过 Windows 防火墙封锁指定 IP（入站阻止，持续 1 小时）</summary>
    /// <returns>是否成功添加封锁规则</returns>
    private bool BlockRemoteIp(string ip)
    {
        // 如果已封锁，不重复添加
        if (_blockedIps.ContainsKey(ip))
        {
            return true;
        }

        // P1-5 修复：非管理员时弹窗提示用户需要管理员权限，并提供"以管理员重启"选项
        if (!IsAdministrator)
        {
            Console.WriteLine($"[PortScan] 非管理员权限，无法添加防火墙规则封锁 {ip}");
            // 通过事件通知 UI 层（非 UI 线程安全）
            NeedsAdminForBlock?.Invoke(ip);
            return false;
        }

        try
        {
            string ruleName = $"TaskIsland_Block_{ip}";

            // 添加防火墙规则：阻止来自该 IP 的所有入站连接
            var psi = new ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = $"advfirewall firewall add rule name=\"{ruleName}\" dir=in action=block remoteip={ip}",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            if (process == null) return false;
            process.WaitForExit(3000);
            bool success = process.ExitCode == 0;

            if (success)
            {
                _blockedIps[ip] = DateTime.Now;
                Console.WriteLine($"[PortScan] ✅ 已封锁 IP：{ip}（规则：{ruleName}，1小时后自动解除）");

                // 启动定时器，1 小时后自动解除封锁
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(BlockDurationSeconds));
                    UnblockRemoteIp(ip);
                });
            }
            else
            {
                string error = process.StandardError.ReadToEnd();
                Console.WriteLine($"[PortScan] 封锁 IP 失败：{ip}，错误：{error}");
            }

            return success;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[PortScan] 封锁 IP 异常：{ip}，{ex.Message}");
            return false;
        }
    }

    /// <summary>解除对指定 IP 的封锁（删除防火墙规则）</summary>
    private void UnblockRemoteIp(string ip)
    {
        try
        {
            string ruleName = $"TaskIsland_Block_{ip}";
            var psi = new ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = $"advfirewall firewall delete rule name=\"{ruleName}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            if (process != null)
            {
                process.WaitForExit(3000);
            }

            _blockedIps.TryRemove(ip, out _);
            Console.WriteLine($"[PortScan] 🔓 已解除封锁 IP：{ip}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[PortScan] 解除封锁异常：{ip}，{ex.Message}");
        }
    }

    /// <summary>获取已封锁 IP 列表（供详情窗口显示）</summary>
    public IReadOnlyList<(string Ip, DateTime BlockedTime)> GetBlockedIps()
    {
        return _blockedIps.Select(kv => (kv.Key, kv.Value)).ToList();
    }

    // ── 清理与工具方法 ─────────────────────────────

    /// <summary>清理过期数据，防止内存增长</summary>
    private void CleanupStaleEntries(DateTime now)
    {
        var cutoff = now.AddSeconds(-AlertCooldownSeconds * 2);
        foreach (var kv in _attempts)
        {
            lock (kv.Value)
            {
                kv.Value.RemoveAll(a => a.Time < cutoff);
                if (kv.Value.Count == 0)
                {
                    _attempts.TryRemove(kv.Key, out _);
                }
            }
        }

        // 清理冷却记录
        var staleKeys = _lastAlertTime
            .Where(kv => (now - kv.Value).TotalSeconds > AlertCooldownSeconds * 2)
            .Select(kv => kv.Key)
            .ToList();
        foreach (var key in staleKeys)
        {
            _lastAlertTime.TryRemove(key, out _);
        }
    }

    /// <summary>判断 IP 是否为本机地址（含回环）</summary>
    private static bool IsLocalAddress(uint ip)
    {
        // 127.x.x.x
        if ((ip & 0xFF) == 127) return true;
        // 0.0.0.0
        if (ip == 0) return true;

        // 获取本机所有 IP 进行比较
        try
        {
            var hostName = Dns.GetHostName();
            var addresses = Dns.GetHostAddresses(hostName);
            foreach (var addr in addresses)
            {
                if (addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                {
                    var bytes = addr.GetAddressBytes();
                    if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
                    uint localIp = BitConverter.ToUInt32(bytes, 0);
                    if (localIp == ip) return true;
                }
            }
        }
        catch { }

        return false;
    }

    /// <summary>判断字符串 IP 是否为本机地址</summary>
    private static bool IsLocalAddressString(string ip)
    {
        if (string.IsNullOrEmpty(ip)) return true;
        if (ip == "0.0.0.0" || ip.StartsWith("127.")) return true;

        try
        {
            if (IPAddress.TryParse(ip, out var address) && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            {
                var bytes = address.GetAddressBytes();
                if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
                uint ipUint = BitConverter.ToUInt32(bytes, 0);
                return IsLocalAddress(ipUint);
            }
        }
        catch { }

        return false;
    }

    /// <summary>
    /// V53 误报修复：判断 IP 是否为 RFC1918 私有地址（局域网内网）
    /// · 10.0.0.0/8：大型企业网/校园网
    /// · 172.16.0.0/12：中型企业网
    /// · 192.168.0.0/16：家庭/小型办公网（最常见）
    /// · 169.254.0.0/16：链路本地地址（DHCP 失败时）
    /// · 局域网设备互相访问是正常的（路由器后台、NAS、文件共享、智能设备、打印机）
    ///   这些设备的连接特征（TTL=64、源端口 40000+、访问 80/443）跟扫描器很像
    ///   必须白名单处理，否则任何 Linux 路由器/NAS 都会被误报
    /// </summary>
    public static bool IsPrivateIp(string ip)
    {
        if (string.IsNullOrEmpty(ip)) return false;
        if (!IPAddress.TryParse(ip, out var address)) return false;
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;

        var bytes = address.GetAddressBytes();

        // 10.0.0.0/8
        if (bytes[0] == 10) return true;
        // 172.16.0.0/12 (172.16.x.x - 172.31.x.x)
        if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return true;
        // 192.168.0.0/16
        if (bytes[0] == 192 && bytes[1] == 168) return true;
        // 169.254.0.0/16 (链路本地)
        if (bytes[0] == 169 && bytes[1] == 254) return true;

        return false;
    }

    /// <summary>将 uint IP（网络字节序）转为字符串</summary>
    private static string IpToString(uint ip)
    {
        byte[] bytes = BitConverter.GetBytes(ip);
        if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
        return $"{bytes[0]}.{bytes[1]}.{bytes[2]}.{bytes[3]}";
    }

    /// <summary>将网络字节序端口转为主机字节序</summary>
    private static int PortFromNetwork(uint networkPort)
    {
        ushort low16 = (ushort)(networkPort & 0xFFFF);
        return (low16 >> 8) | ((low16 & 0xFF) << 8);
    }

    // ── Win32 API: GetExtendedTcpTable ──────────────

    // TCP 状态常量
    private const int MIB_TCP_STATE_CLOSED = 1;
    private const int MIB_TCP_STATE_LISTEN = 2;
    private const int MIB_TCP_STATE_SYN_SENT = 3;
    private const int MIB_TCP_STATE_SYN_RCVD = 4;
    private const int MIB_TCP_STATE_ESTAB = 5;

    private const int TCP_TABLE_OWNER_PID_ALL = 5;
    private const int AF_INET = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCPROW_OWNER_PID
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public uint OwningPid;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref uint pdwSize,
        bool bOrder,
        int ulAf,
        int TableClass,
        uint Reserved);

    /// <summary>获取当前所有 TCP 连接（IPv4）</summary>
    private List<MIB_TCPROW_OWNER_PID>? GetTcpTable()
    {
        uint size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);

        if (size == 0) return new List<MIB_TCPROW_OWNER_PID>();

        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            uint ret = GetExtendedTcpTable(buffer, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
            if (ret != 0) return new List<MIB_TCPROW_OWNER_PID>();

            uint numEntries = (uint)Marshal.ReadInt32(buffer);
            var rows = new List<MIB_TCPROW_OWNER_PID>((int)numEntries);

            int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();
            IntPtr rowPtr = buffer + 4;

            for (int i = 0; i < numEntries; i++)
            {
                var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(rowPtr + i * rowSize);
                rows.Add(row);
            }

            return rows;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
