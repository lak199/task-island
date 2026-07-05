using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

#if WINDOWS
using Windows.Media.Control;
#endif

namespace TaskIsland;

/// <summary>
/// 系统媒体播放检测服务（V2 真实音频输出检测版）
/// · 通过监听系统音频输出（Loopback）判断是否有音乐/视频在播放
/// · 只有当检测到持续音频能量时才认为正在播放，避免进程误报
/// · 支持获取 SMTC 媒体信息（标题/艺术家）
/// </summary>
public class MediaService
{
    public static MediaService Instance { get; } = new();

    public bool IsPlaying { get; private set; }
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public Bitmap? AlbumArt { get; private set; }
    public float AudioLevel { get; private set; }
    public event Action<bool, string, string>? Changed;
    public event Action<float>? AudioLevelChanged;
    public event Action<Bitmap?>? AlbumArtChanged;

    private bool _initialized;
    private DispatcherTimer? _timer;

    // V5.6 Debug instrumentation
    private static readonly string DebugLogPath = Path.Combine(AppContext.BaseDirectory, "trae-debug-log-lyrics-sync.ndjson");
    private static void Dbg(string source, string message, object? data = null)
    {
        try
        {
            var entry = new { ts = DateTime.UtcNow.ToString("O"), source, message, data };
            var json = System.Text.Json.JsonSerializer.Serialize(entry);
            File.AppendAllText(DebugLogPath, json + Environment.NewLine);
        }
        catch { }
    }

    // 音频输出检测
    private WasapiLoopbackCapture? _loopbackCapture;
    private readonly object _audioLock = new();
    private float _currentEnergy;
    private float _smoothedEnergy;
    private readonly float[] _energyBuffer = new float[10]; // 1 秒缓冲（100ms * 10）
    private int _energyIndex;

    // 实时频谱分析
    private const int FftSize = 512;
    private readonly float[] _fftBuffer = new float[FftSize];
    private readonly object _fftLock = new();
    private int _fftIndex;
    private float[] _latestFrequencyData = new float[12];
    private int _sampleRate = 44100;
    private System.Threading.Timer? _fftTimer;
    public event Action<float[]>? FrequencyDataChanged;

    // 检测参数（V5.2：抗 SMTC 残留 session 误报）
    // 能量阈值：略调高，提示音峰值通常不超过这个值
    private const float EnergyThreshold = 0.06f;
    private const float SmoothFactor = 0.3f;
    // SMTC 在线时只需 0.3 秒（提示音 < 1 秒仍可过滤，歌曲一开播就秒显示歌词）
    private const double MinSustainedSecondsWithSmtc = 0.3;
    // 无 SMTC（兜底场景）需要 1.0 秒（QQ 提示音/通知音均 < 1 秒，安全过滤）
    private const double MinSustainedSecondsWithoutSmtc = 1.0;
    // 停止播放的能量静默时长（秒），防止歌曲间停顿被误判
    private const double SilenceToStopSeconds = 1.5;
    // 评估间隔（毫秒），需与 _timer.Interval 保持一致
    private const double EvalIntervalMs = 100;
    // SMTC 必须为 Playing 状态才算"正在播放"
    private const bool RequireSmtcPlaying = true;
    // V5.2：强制要求"当前帧"有真实音频能量（防止 SMTC 残留 session 误报）
    // 即使 SMTC 报 Playing，如果当前帧没有音频能量，视为不可信
    private const bool RequireCurrentFrameEnergy = true;

    // 音频持续时长追踪
    private int _consecutiveActiveFrames;
    private int _consecutiveInactiveFrames;
    private bool _audioSustained; // 能量是否已持续到 MinSustainedSeconds

    // SMTC 播放状态缓存（每 500ms 刷新一次）
    private bool _smtcHasActiveSession;
    private bool _smtcIsPlaying;
    private string _smtcSourceAppId = ""; // SMTC session 来源应用 AUMID
    private bool _smtcSourceIsKnownPlayer; // SMTC 源应用是否在已知音乐播放器白名单
    private DateTime _smtcStateLastUpdate = DateTime.MinValue;
    private readonly TimeSpan SmtcStateRefreshInterval = TimeSpan.FromMilliseconds(500);

    // 已知音乐播放器 AUMID 白名单（用于过滤 SMTC 残留/非音乐类 session）
    // 子串匹配：兼容不同版本/包名
    private static readonly string[] KnownMusicPlayerAppIds =
    {
        // Spotify
        "SpotifyAB.SpotifyMusic", "Spotify",
        // Apple Music / iTunes
        "AppleInc.AppleMusicWin", "AppleInc.iTunes",
        // Microsoft Groove
        "Microsoft.ZuneMusic", "Microsoft.MicrosoftSolitaireCollection",
        // 国内主流
        "Tencent.QQMusic", "QQMusic", "QQMusic.exe",
        "CloudMusic", "NetEase.CloudMusic", "网易云音乐",
        "KuGou", "KUGOU", "酷狗音乐",
        "KuwoMusic", "Kuwo", "酷我音乐",
        "MiguMusic", "咪咕音乐",
        // 经典播放器
        "MusicBee", "AIMP", "foobar2000", "Foobar2000",
        "VLC", "videolan", "VideoLAN.VLC",
        "PotPlayer", "KMPlayer",
        "YouTubeMusic", "YTMDesktop",
        // 网页版（用 Edge/Chrome 包装时）
        "Microsoft.MicrosoftEdge", "Google.Chrome",
    };

    // 后台元数据刷新
    private string _smtcTitle = "";
    private string _smtcArtist = "";
    private DateTime _lastMetadataRefresh = DateTime.MinValue;
    private readonly TimeSpan MetadataRefreshInterval = TimeSpan.FromMilliseconds(500);

    // 窗口标题解析缓存（避免在 UI 线程枚举窗口导致卡死）
    private string _windowTitle = "";
    private string _windowArtist = "";
    private DateTime _windowTitleLastUpdate = DateTime.MinValue;
    private readonly TimeSpan WindowTitleCacheTtl = TimeSpan.FromSeconds(2);
    // 已知音乐播放器进程是否拥有窗口（用于无 SMTC 场景的兜底验证）
    private bool _hasKnownPlayerWindow;

    public void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        Log("MediaService.Initialize 开始");
        StartLoopbackCapture();

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _timer.Tick += (_, _) => Evaluate();
        _timer.Start();

        // 启动 60fps 频谱分析定时器（后台线程，低 CPU 占用）
        _fftTimer = new System.Threading.Timer(_ => ComputeFft(), null, TimeSpan.Zero, TimeSpan.FromMilliseconds(16));
        Log("MediaService.Initialize 完成");
    }

    private void StartLoopbackCapture()
    {
        try
        {
            Log("开始启动 WasapiLoopbackCapture");
            _loopbackCapture = new WasapiLoopbackCapture();
            _sampleRate = _loopbackCapture.WaveFormat.SampleRate;
            Array.Clear(_fftBuffer);
            _fftIndex = 0;
            _loopbackCapture.DataAvailable += OnLoopbackDataAvailable;
            _loopbackCapture.RecordingStopped += (_, _) => Log("音频监听已停止");
            _loopbackCapture.StartRecording();
            Log($"系统音频输出监听已启动，采样率={_sampleRate}Hz");
        }
        catch (Exception ex)
        {
            Log($"无法监听音频输出：{ex.GetType().Name}: {ex.Message}");
            _loopbackCapture = null;
        }
    }

    private void OnLoopbackDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;

        // 计算 RMS 能量
        double sum = 0;
        int sampleCount = e.BytesRecorded / 2;

        lock (_fftLock)
        {
            var channels = _loopbackCapture?.WaveFormat.Channels ?? 2;
            for (int i = 0; i < e.BytesRecorded; i += 2)
            {
                short sample = (short)(e.Buffer[i] | (e.Buffer[i + 1] << 8));
                double normalized = sample / 32768.0;
                sum += normalized * normalized;

                // 按通道采样：每帧取一个单声道样本，避免 FFT 输入过载
                if (i % (channels * 2) == 0)
                {
                    _fftBuffer[_fftIndex] = (float)normalized;
                    _fftIndex = (_fftIndex + 1) % FftSize;
                }
            }
        }

        float rms = sampleCount > 0 ? (float)Math.Sqrt(sum / sampleCount) : 0;

        lock (_audioLock)
        {
            _currentEnergy = rms;
        }
    }

    private void Evaluate()
    {
        float energy;
        lock (_audioLock)
        {
            energy = _currentEnergy;
            _currentEnergy = 0; // 归零，等待下一批数据
        }

        // 平滑能量
        _smoothedEnergy = _smoothedEnergy * (1 - SmoothFactor) + energy * SmoothFactor;

        // 更新环形缓冲区
        _energyBuffer[_energyIndex] = _smoothedEnergy;
        _energyIndex = (_energyIndex + 1) % _energyBuffer.Length;

        // 计算平均能量
        var avgEnergy = _energyBuffer.Average();
        var isActive = avgEnergy > EnergyThreshold;

        // ─── 维度 1：音频持续时长门控 ───
        // QQ 提示音/通知音通常 < 1 秒，音乐至少持续几十秒
        // 只有能量连续保持 MinSustainedSeconds 才算"持续有效音频"
        if (isActive)
        {
            _consecutiveActiveFrames++;
            _consecutiveInactiveFrames = 0;
        }
        else
        {
            _consecutiveInactiveFrames++;
            _consecutiveActiveFrames = 0;
        }

        var activeSeconds = _consecutiveActiveFrames * (EvalIntervalMs / 1000.0);
        var inactiveSeconds = _consecutiveInactiveFrames * (EvalIntervalMs / 1000.0);

        // 分级门控：SMTC 在线时秒响应，无 SMTC 时走更严格的窗口白名单兜底
        var minSustained = _smtcHasActiveSession
            ? MinSustainedSecondsWithSmtc
            : MinSustainedSecondsWithoutSmtc;

        // 累计达到最短持续时长后置位
        if (activeSeconds >= minSustained) _audioSustained = true;
        // 长时间静默重置（包含停止播放 + 中间停顿）
        if (inactiveSeconds >= SilenceToStopSeconds)
        {
            _audioSustained = false;
        }

        // ─── 维度 2：SMTC 状态验证（定期刷新） ───
        if (DateTime.UtcNow - _smtcStateLastUpdate >= SmtcStateRefreshInterval)
        {
            RefreshSmtcState();
        }

        // ─── 维度 3：综合判定（V5.2 三道关卡） ───
        // 必须同时满足：
        //   1. 音频能量持续达到门控（_audioSustained）
        //   2. 当前帧必须有真实音频能量（hasCurrentEnergy）— 防止 SMTC 残留误报
        //   3. 信号源必须是已知音乐播放器：
        //      · SMTC 路径：SMTC 有活跃会话 + Playing + 源 AUMID 在白名单
        //      · 兜底路径：无 SMTC 时，靠窗口白名单验证
        var hasCurrentEnergy = !RequireCurrentFrameEnergy || avgEnergy > EnergyThreshold;
        var smtcValid = _smtcHasActiveSession && _smtcIsPlaying && _smtcSourceIsKnownPlayer;
        var windowHasMusic = _hasKnownPlayerWindow;
        var sourceValid = smtcValid || (!_smtcHasActiveSession && windowHasMusic);
        var isRealMusic = _audioSustained && hasCurrentEnergy && sourceValid;

        // 已经判定为在播放时，给一个 grace 期避免歌曲间隙误停
        bool shouldBePlaying;
        if (isRealMusic)
        {
            shouldBePlaying = true;
        }
        else if (IsPlaying && inactiveSeconds < SilenceToStopSeconds)
        {
            // 还在 grace 期内，延续播放状态
            shouldBePlaying = true;
        }
        else
        {
            shouldBePlaying = false;
        }

        AudioLevel = avgEnergy;
        AudioLevelChanged?.Invoke(avgEnergy);

        // 后台刷新 SMTC 元数据（不阻塞 UI 定时器）
        RefreshMetadataAsync();

        if (shouldBePlaying != IsPlaying)
        {
            if (shouldBePlaying)
            {
                // 优先使用已缓存的 SMTC 元数据，立即更新 UI
                var (title, artist) = GetCachedMediaInfo();
                UpdateStatus(true, title, artist);
                _ = Task.Run(LoadAlbumArtAsync);
                LyricsService.Instance.SetPlaying(true);
            }
            else
            {
                _smtcTitle = "";
                _smtcArtist = "";
                UpdateStatus(false, "", "");
                ClearAlbumArt();
                LyricsService.Instance.SetPlaying(false);
            }
        }
        else if (IsPlaying && shouldBePlaying)
        {
            // 播放中：检测歌曲是否切换
            var (title, artist) = GetCachedMediaInfo();
            if (!string.IsNullOrWhiteSpace(title) && (title != Title || artist != Artist))
            {
                UpdateStatus(true, title, artist);
                _ = Task.Run(LoadAlbumArtAsync);
                // V5.6：切歌时立即从 SMTC 拉取真实位置，修复"从歌曲中段开始播放"导致的歌词不同步
                _ = Task.Run(LoadInitialPositionFromSmtcAsync);
            }
        }
    }

    /// <summary>后台异步刷新 SMTC 元数据缓存</summary>
    private void RefreshMetadataAsync()
    {
        if (DateTime.UtcNow - _lastMetadataRefresh < MetadataRefreshInterval) return;
        _lastMetadataRefresh = DateTime.UtcNow;

        _ = Task.Run(async () =>
        {
            try
            {
                var (title, artist) = await TryGetMediaInfoFromSmtcAsync();
                if (!string.IsNullOrWhiteSpace(title))
                {
                    _smtcTitle = title;
                    _smtcArtist = artist;
                }
            }
            catch { }

            // 窗口标题解析放在后台线程，避免卡死 UI
            try
            {
                var (wTitle, wArtist, hasPlayer) = GetMediaInfoFromWindowTitles();
                _windowTitle = wTitle;
                _windowArtist = wArtist;
                _hasKnownPlayerWindow = hasPlayer;
                _windowTitleLastUpdate = DateTime.UtcNow;
            }
            catch { }
        });
    }

    /// <summary>获取最近一次缓存的媒体信息（非阻塞）</summary>
    private (string title, string artist) GetCachedMediaInfo()
    {
        // 1. 优先使用 SMTC 缓存（最准确）
        if (!string.IsNullOrWhiteSpace(_smtcTitle))
            return (_smtcTitle, _smtcArtist);

        // 2. 使用后台线程刷新好的窗口标题缓存
        if (DateTime.UtcNow - _windowTitleLastUpdate < WindowTitleCacheTtl &&
            !string.IsNullOrWhiteSpace(_windowTitle))
        {
            return (_windowTitle, _windowArtist);
        }

        // 3. 兜底
        return ("正在播放音乐", "");
    }

#if WINDOWS
    /// <summary>刷新 SMTC 会话状态（是否有活跃会话 + 是否在播放 + 来源应用验证）</summary>
    private void RefreshSmtcState()
    {
        _smtcStateLastUpdate = DateTime.UtcNow;
        _ = Task.Run(async () =>
        {
            try
            {
                var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
                var session = manager.GetCurrentSession();
                if (session == null)
                {
                    _smtcHasActiveSession = false;
                    _smtcIsPlaying = false;
                    _smtcSourceAppId = "";
                    _smtcSourceIsKnownPlayer = false;
                    return;
                }

                _smtcHasActiveSession = true;
                var playbackInfo = session.GetPlaybackInfo();
                // PlaybackStatus: Closed=0, Opened=1, Changing=2, Stopped=3, Playing=4, Paused=5
                _smtcIsPlaying = playbackInfo != null && playbackInfo.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

                // V5.2：验证 SMTC session 的来源应用，过滤掉会议软件/浏览器后台/Teams 等"非音乐"残留 session
                try
                {
                    var appId = session.SourceAppUserModelId;
                    _smtcSourceAppId = appId ?? "";
                    _smtcSourceIsKnownPlayer = IsKnownMusicAppId(_smtcSourceAppId);
                }
                catch
                {
                    _smtcSourceAppId = "";
                    _smtcSourceIsKnownPlayer = false;
                }

                // V5.7：SMTC TimelineProperties 仅用于初始同步/漂移校正，不用于持续推进
                // 因为 GetTimelineProperties() 返回的是快照，播放中不会自动更新
                try
                {
                    var timeline = session.GetTimelineProperties();
                    if (timeline != null)
                    {
                        LyricsService.Instance.CorrectPositionDrift(timeline.Position);
                    }
                }
                catch
                {
                    // 某些播放器不提供 TimelineProperties，忽略
                }
            }
            catch
            {
                // SMTC 不可用时（部分老系统/驱动异常）不强制中断
                _smtcHasActiveSession = false;
                _smtcIsPlaying = false;
                _smtcSourceAppId = "";
                _smtcSourceIsKnownPlayer = false;
            }
        });
    }

    /// <summary>判断 SMTC AUMID 是否属于已知音乐播放器（子串匹配）</summary>
    private static bool IsKnownMusicAppId(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return false;
        foreach (var known in KnownMusicPlayerAppIds)
        {
            if (appId.Contains(known, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
#else
    private void RefreshSmtcState()
    {
        _smtcStateLastUpdate = DateTime.UtcNow;
        _smtcHasActiveSession = false;
        _smtcIsPlaying = false;
        _smtcSourceIsKnownPlayer = false;
    }
#endif

    private string GetProcessName(int processId)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch
        {
            return "";
        }
    }

#if WINDOWS
    /// <summary>通过 SMTC (System Media Transport Controls) 异步获取当前播放歌曲信息</summary>
    private async Task<(string title, string artist)> TryGetMediaInfoFromSmtcAsync()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
            var session = manager.GetCurrentSession();
            if (session == null) return ("", "");

            // 播放状态由音频能量检测决定，SMTC 只负责提供稳定准确的元数据
            var props = await session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            var title = string.IsNullOrWhiteSpace(props.Title) ? "" : props.Title.Trim();
            var artist = string.IsNullOrWhiteSpace(props.Artist) ? "" : props.Artist.Trim();
            return (title, artist);
        }
        catch (Exception ex)
        {
            Log($"SMTC 获取失败：{ex.GetType().Name}: {ex.Message}");
            return ("", "");
        }
    }
#else
    private Task<(string title, string artist)> TryGetMediaInfoFromSmtcAsync() => Task.FromResult(("", ""));
#endif

    public void UpdateStatus(bool isPlaying, string title, string artist)
    {
        if (IsPlaying == isPlaying && Title == title && Artist == artist) return;
        IsPlaying = isPlaying;
        Title = title;
        Artist = artist;
        Log($"状态切换: IsPlaying={isPlaying}, Title={title}, Artist={artist}");
        Changed?.Invoke(isPlaying, title, artist);
    }

#if WINDOWS
    /// <summary>异步从 SMTC 加载专辑封面（V5.5：流完整读取到内存 + UI 线程构造 Bitmap）</summary>
    private async Task LoadAlbumArtAsync()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
            var session = manager.GetCurrentSession();
            if (session == null)
            {
                ClearAlbumArt();
                return;
            }

            var props = await session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            if (props.Thumbnail == null)
            {
                ClearAlbumArt();
                return;
            }

            // V5.5：先把缩略图原始字节完整读取到内存（避免 using 流提前释放导致 Bitmap 加载失败）
            byte[] imageBytes;
            using (var streamRef = await props.Thumbnail.OpenReadAsync().AsTask().ConfigureAwait(false))
            using (var inputStream = streamRef.AsStreamForRead())
            using (var memoryStream = new MemoryStream())
            {
                await inputStream.CopyToAsync(memoryStream).ConfigureAwait(false);
                imageBytes = memoryStream.ToArray();
            }

            if (imageBytes.Length == 0)
            {
                ClearAlbumArt();
                return;
            }

            // V5.5：Avalonia Bitmap 必须在 UI 线程构造（依赖 GPU/DirectX 资源）
            var bitmap = await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
            {
                try
                {
                    using var ms = new MemoryStream(imageBytes);
                    return new Bitmap(ms);
                }
                catch
                {
                    return null;
                }
            });

            if (bitmap == null)
            {
                ClearAlbumArt();
                return;
            }

            AlbumArt = bitmap;
            AlbumArtChanged?.Invoke(bitmap);
            Log($"专辑封面加载成功：{bitmap.PixelSize.Width}x{bitmap.PixelSize.Height}");
        }
        catch (Exception ex)
        {
            Log($"专辑封面加载失败：{ex.GetType().Name}: {ex.Message}");
            ClearAlbumArt();
        }
    }

    /// <summary>V5.6：切歌时从 SMTC 拉取真实初始位置（修复"用户从歌曲中段开始播放"导致的歌词不同步）</summary>
    public async Task LoadInitialPositionFromSmtcAsync()
    {
#if WINDOWS
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
            var session = manager.GetCurrentSession();
            if (session == null)
            {
                Dbg("MediaService.LoadInitialPosition", "no session");
                return;
            }

            var timeline = session.GetTimelineProperties();
            Dbg("MediaService.LoadInitialPosition", "got timeline", new { pos = timeline?.Position.ToString() });
            if (timeline != null && timeline.Position > TimeSpan.Zero)
            {
                LyricsService.Instance.UpdatePositionFromSource(timeline.Position);
                Log($"切歌初始位置同步：{timeline.Position}");
            }
        }
        catch (Exception ex)
        {
            Dbg("MediaService.LoadInitialPosition", "error", new { ex = ex.Message });
            Log($"初始位置同步失败：{ex.Message}");
        }
#else
        await Task.CompletedTask;
#endif
    }
#else
    private Task LoadAlbumArtAsync()
    {
        ClearAlbumArt();
        return Task.CompletedTask;
    }
#endif

    /// <summary>清除当前专辑封面</summary>
    private void ClearAlbumArt()
    {
        if (AlbumArt == null) return;
        AlbumArt = null;
        Dispatcher.UIThread.Post(() => AlbumArtChanged?.Invoke(null));
    }

    private static readonly object LogLock = new();

    private void Log(string message)
    {
        lock (LogLock)
        {
            try
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(localAppData))
                    localAppData = System.IO.Path.GetTempPath();
                var logDir = System.IO.Path.Combine(localAppData, "TaskIsland");
                System.IO.Directory.CreateDirectory(logDir);
                var logPath = System.IO.Path.Combine(logDir, "media.log");
                // 沙盒环境下 FileMode.Append 可能无法自动创建文件，先显式创建
                if (!System.IO.File.Exists(logPath))
                    System.IO.File.WriteAllText(logPath, "");
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}";
                System.IO.File.AppendAllText(logPath, line);
            }
            catch (Exception ex)
            {
                try
                {
                    var fallback = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "taskisland_media.log");
                    using var fs = new System.IO.FileStream(fallback, System.IO.FileMode.Append, System.IO.FileAccess.Write, System.IO.FileShare.Read);
                    using var writer = new System.IO.StreamWriter(fs);
                    writer.Write($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] LOG_ERROR: {ex.Message} | {message}{Environment.NewLine}");
                }
                catch { }
            }
        }
    }

    // ═══════════════ 媒体信息增强：通过窗口标题获取歌曲名 ═══════════════

    private static readonly HashSet<string> KnownMusicPlayers = new(StringComparer.OrdinalIgnoreCase)
    {
        "qqmusic", "cloudmusic", "netease", "spotify", "foobar2000",
        "musicbee", "aimp", "vlc", "potplayer", "kmplayer",
        "groove", "zune", "itunes", "applemusic", "youtubemusic",
        "酷狗音乐", "kuwo", "酷我音乐", "千千音乐", "咪咕音乐"
    };

    private (string title, string artist, bool hasKnownPlayer) GetMediaInfoFromWindowTitles()
    {
        // V5 严格化：只从 KnownMusicPlayers 白名单中的进程解析窗口
        // 过滤掉 QQ 主窗口、浏览器窗口、聊天窗口等"带分隔符但不是音乐"的窗口
        try
        {
            (string title, string artist)? bestMatch = null;
            bool foundKnownPlayer = false;

            EnumWindows((hwnd, _) =>
            {
                // 必须可见：QQ 通知、托盘气泡、隐藏窗口统统忽略
                if (!IsWindowVisible(hwnd)) return true;

                var sb = new StringBuilder(512);
                GetWindowText(hwnd, sb, sb.Capacity);
                var title = sb.ToString().Trim();
                if (string.IsNullOrWhiteSpace(title) || title.Length <= 3)
                    return true;

                GetWindowThreadProcessId(hwnd, out var pid);
                string processName = "";
                try
                {
                    using var proc = System.Diagnostics.Process.GetProcessById((int)pid);
                    processName = proc.ProcessName;
                }
                catch { }

                if (string.IsNullOrEmpty(processName)) return true;

                // ── 第一关：进程必须在白名单内 ──
                // 这从根本上杜绝了 QQ、微信、浏览器等"看起来像歌曲"的窗口被误识别
                var isKnownPlayer = IsKnownMusicProcess(processName, title);
                if (!isKnownPlayer) return true;
                foundKnownPlayer = true;

                // ── 第二关：从窗口标题中解析歌曲信息 ──
                // 匹配常见音乐软件窗口标题格式：歌手 - 歌曲 或 歌曲 - 歌手
                var separators = new[] { " - ", " – ", " — ", " | " };
                foreach (var sep in separators)
                {
                    if (title.Contains(sep))
                    {
                        var parts = title.Split(new[] { sep }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2)
                        {
                            var first = parts[0].Trim();
                            var second = parts[1].Trim();
                            // 过滤掉纯应用名（如 "QQ音乐"）
                            var firstIsPlayer = IsMusicAppName(first);
                            var secondIsPlayer = IsMusicAppName(second);

                            if (!firstIsPlayer && !secondIsPlayer)
                            {
                                // 默认：前半是歌曲，后半是歌手
                                bestMatch = (CleanTitle(first), CleanArtist(second));
                                return false;
                            }

                            if (firstIsPlayer && !secondIsPlayer)
                                bestMatch = (CleanTitle(second), "");
                            else if (secondIsPlayer && !firstIsPlayer)
                                bestMatch = (CleanTitle(first), "");
                            else
                                bestMatch = (CleanTitle(first), "");

                            if (bestMatch.HasValue) return false;
                        }
                    }
                }

                // 窗口标题不含分隔符 → 把整个标题当作歌曲名（如网易云播放界面标题）
                if (!title.Contains(processName, StringComparison.OrdinalIgnoreCase))
                {
                    bestMatch = (CleanTitle(title), "");
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (bestMatch.HasValue) return (bestMatch.Value.title, bestMatch.Value.artist, foundKnownPlayer);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MediaService] 获取窗口标题媒体信息失败：{ex.Message}");
        }

        return ("", "", false);
    }

    /// <summary>判断进程名是否属于已知音乐播放器（精确匹配 + 子串匹配）</summary>
    private static bool IsKnownMusicProcess(string processName, string windowTitle)
    {
        if (string.IsNullOrEmpty(processName)) return false;
        if (KnownMusicPlayers.Contains(processName)) return true;

        // 子串匹配：兼容一些带版本后缀的播放器进程名
        foreach (var known in KnownMusicPlayers)
        {
            if (processName.Contains(known, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>判断字符串是否像音乐应用名（用于过滤窗口标题中"歌曲 - QQ音乐"这种格式）</summary>
    private static bool IsMusicAppName(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var appKeywords = new[] { "QQ音乐", "网易云", "网易云音乐", "Spotify", "酷狗", "酷我", "咪咕", "Apple Music", "YouTube Music", "Foobar", "MusicBee", "AIMP", "PotPlayer", "KMPlayer", "VLC", "iTunes", "Groove" };
        return appKeywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private static string CleanTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        // 移除常见后缀，如 " - QQ音乐"
        var knownSuffixes = new[] { " - QQ音乐", " - 网易云音乐", " - Spotify", " - 酷狗音乐", " - 酷我音乐" };
        foreach (var suffix in knownSuffixes)
        {
            var idx = title.IndexOf(suffix, StringComparison.OrdinalIgnoreCase);
            if (idx > 0) title = title[..idx];
        }
        return title.Trim();
    }

    private static string CleanArtist(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return "";
        // 截断过长的艺术家字段，保留主要部分
        var idx = artist.IndexOfAny(new[] { '(', '[', '【', '-' });
        if (idx > 0) artist = artist[..idx];
        return artist.Trim();
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    /// <summary>60fps 频谱计算：对最近 512 个样本做 FFT，并映射到 12 个频段</summary>
    private void ComputeFft()
    {
        try
        {
            float[] samples;
            lock (_fftLock)
            {
                samples = new float[FftSize];
                // 将环形缓冲区按时间顺序复制到样本数组
                for (int i = 0; i < FftSize; i++)
                {
                    samples[i] = _fftBuffer[(_fftIndex + i) % FftSize];
                }
            }

            // 加汉宁窗，减少频谱泄漏
            ApplyHannWindow(samples);

            var magnitudes = FftHelper.ComputeMagnitudes(samples);
            var bands = ComputeFrequencyBands(magnitudes, _latestFrequencyData.Length, _sampleRate);

            // 平滑过渡，避免跳变
            for (int i = 0; i < bands.Length; i++)
            {
                _latestFrequencyData[i] = _latestFrequencyData[i] * 0.65f + bands[i] * 0.35f;
            }

            // 回到 UI 线程触发可视化更新
            Dispatcher.UIThread.Post(() => FrequencyDataChanged?.Invoke(_latestFrequencyData));
        }
        catch (Exception ex)
        {
            Log($"FFT 计算失败：{ex.Message}");
        }
    }

    private static void ApplyHannWindow(float[] samples)
    {
        var n = samples.Length;
        for (int i = 0; i < n; i++)
        {
            var window = 0.5f * (1 - MathF.Cos(2 * MathF.PI * i / (n - 1)));
            samples[i] *= window;
        }
    }

    /// <summary>将 FFT 幅度按对数频率刻度映射到指定数量的可视化频段</summary>
    private static float[] ComputeFrequencyBands(float[] magnitudes, int bandCount, int sampleRate)
    {
        var bands = new float[bandCount];
        var binCount = magnitudes.Length;
        var nyquist = sampleRate / 2.0;

        for (int b = 0; b < bandCount; b++)
        {
            // 对数频率范围：从 80Hz 到 Nyquist
            var lowFreq = 80 * Math.Pow(nyquist / 80.0, (double)b / bandCount);
            var highFreq = 80 * Math.Pow(nyquist / 80.0, (double)(b + 1) / bandCount);

            var lowBin = (int)(lowFreq / nyquist * binCount);
            var highBin = (int)(highFreq / nyquist * binCount);
            lowBin = Math.Clamp(lowBin, 0, binCount - 1);
            highBin = Math.Clamp(highBin, lowBin + 1, binCount);

            double sum = 0;
            int count = 0;
            for (int i = lowBin; i < highBin; i++)
            {
                sum += magnitudes[i];
                count++;
            }

            var avg = count > 0 ? sum / count : 0;
            // 放大并压缩动态范围，让人耳敏感的中高频也能明显跳动
            bands[b] = MathF.Min(1.0f, MathF.Pow((float)avg * 12.0f, 0.6f));
        }

        return bands;
    }

    public void Dispose()
    {
        _timer?.Stop();
        _fftTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        _fftTimer?.Dispose();
        _loopbackCapture?.StopRecording();
        _loopbackCapture?.Dispose();
    }
}
