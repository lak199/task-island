using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace TaskIsland;

/// <summary>
/// 歌词服务（V2：支持播放/暂停计时、当前行索引、手动跳转）
/// · 通过 lrclib.net 免费 API 搜索并获取同步歌词
/// · 解析 LRC 格式，按播放时间返回当前歌词行
/// · 无歌词时返回空字符串
/// </summary>
public class LyricsService
{
    public static LyricsService Instance { get; } = new();

    private readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(3)
    };

    private string _currentTitle = "";
    private string _currentArtist = "";
    private List<(TimeSpan Time, string Text)> _lyrics = new();
    private TimeSpan _accumulatedTime;
    private DateTime _lastResumeTime;
    private bool _isPlaying;

    private LyricsService() { }

    /// <summary>当前歌曲是否有歌词</summary>
    public bool HasLyrics => _lyrics.Count > 0;

    /// <summary>当前歌曲标题</summary>
    public string CurrentTitle => _currentTitle;

    /// <summary>当前歌曲艺术家</summary>
    public string CurrentArtist => _currentArtist;

    /// <summary>是否正在加载歌词（区分"加载中"与"加载完成但无歌词"）</summary>
    public bool IsLoading { get; private set; }

    /// <summary>是否已完成本次搜索（true=已搜过无论是否找到，false=还在加载中）</summary>
    public bool SearchCompleted { get; private set; }

    /// <summary>歌词列表（只读）</summary>
    public IReadOnlyList<(TimeSpan Time, string Text)> Lyrics => _lyrics;

    /// <summary>当前播放状态改变事件</summary>
    public event Action? LyricsChanged;

    /// <summary>切换到新歌时立即重置状态（不阻塞 UI）</summary>
    public void ResetForNewSong(string title, string artist)
    {
        _currentTitle = title;
        _currentArtist = artist;
        _accumulatedTime = TimeSpan.Zero;
        _lastResumeTime = DateTime.Now;
        _lyrics.Clear();
        // 新歌刚切：标记为"加载中"
        IsLoading = true;
        SearchCompleted = false;
        LyricsChanged?.Invoke();
    }

    /// <summary>切换歌曲时调用，加载新歌歌词</summary>
    public async Task LoadLyricsAsync(string title, string artist)
    {
        if (string.IsNullOrWhiteSpace(title)) return;

        // 如果已经在加载这首歌，跳过
        if (Equals(_currentTitle, title) &&
            Equals(_currentArtist, artist) &&
            (HasLyrics || SearchCompleted))
        {
            return;
        }

        var lrcText = "";

        // 1. 优先加载本地缓存歌词（最快）
        lrcText = LoadLocalLyrics(title, artist);

        // 2. 本地没有则尝试从 lrclib.net 下载（多关键词尝试）
        if (string.IsNullOrWhiteSpace(lrcText))
        {
            lrcText = await DownloadLyricsFromLrcLibAsync(title, artist);
        }

        // 3. 解析歌词（只有当这首歌仍是当前播放时才生效）
        if (!string.IsNullOrWhiteSpace(lrcText) &&
            Equals(_currentTitle, title))
        {
            _lyrics = ParseLrc(lrcText);
            // V5.4：过滤空字符串歌词行（避免空文本被当成"当前行"导致显示歌名）
            _lyrics = _lyrics.Where(l => !string.IsNullOrWhiteSpace(l.Text)).ToList();
            SaveLyricsToCache(title, artist, lrcText);
        }

        // 更新加载状态（不阻塞 UI）
        IsLoading = false;
        SearchCompleted = true;
        LyricsChanged?.Invoke();
    }

    /// <summary>从本地文件或缓存加载歌词</summary>
    private string LoadLocalLyrics(string title, string artist)
    {
        try
        {
            var cacheDir = GetLyricsCacheDirectory();
            var safeTitle = MakeSafeFileName(title);
            var safeArtist = MakeSafeFileName(artist);

            // 尝试多个文件名变体
            var possibleNames = new[]
            {
                $"{safeTitle}_{safeArtist}.lrc",
                $"{safeTitle}.lrc",
                $"{safeArtist}_{safeTitle}.lrc"
            };

            foreach (var name in possibleNames)
            {
                var path = System.IO.Path.Combine(cacheDir, name);
                if (System.IO.File.Exists(path))
                    return System.IO.File.ReadAllText(path);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[LyricsService] 加载本地歌词失败：{ex.Message}");
        }
        return "";
    }

    /// <summary>从 lrclib.net 下载歌词（多关键词尝试，提高命中率）</summary>
    private async Task<string> DownloadLyricsFromLrcLibAsync(string title, string artist)
    {
        // 生成多个搜索关键词组合（处理平台前缀/后缀/特殊字符）
        var queries = BuildSearchQueries(title, artist);

        foreach (var q in queries)
        {
            try
            {
                var url = $"https://lrclib.net/api/search?q={Uri.EscapeDataString(q)}";
                var json = await _httpClient.GetStringAsync(url);
                var results = JsonSerializer.Deserialize<List<LrcLibResult>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                // 优先选择与标题最匹配的结果
                var best = results?.FirstOrDefault(r =>
                    (!string.IsNullOrWhiteSpace(r.SyncedLyrics) || !string.IsNullOrWhiteSpace(r.PlainLyrics)) &&
                    IsTitleMatch(r.TrackName, title));

                // 退而求其次：任意有歌词的结果
                best ??= results?.FirstOrDefault(r =>
                    !string.IsNullOrWhiteSpace(r.SyncedLyrics) ||
                    !string.IsNullOrWhiteSpace(r.PlainLyrics));

                if (best != null)
                {
                    return !string.IsNullOrWhiteSpace(best.SyncedLyrics)
                        ? best.SyncedLyrics
                        : best.PlainLyrics ?? "";
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[LyricsService] 关键词 \"{q}\" 搜索失败：{ex.Message}");
            }
        }
        return "";
    }

    /// <summary>生成多组搜索关键词，去除平台前缀/括号内容等干扰信息</summary>
    private static List<string> BuildSearchQueries(string title, string artist)
    {
        var queries = new List<string>();
        var cleanedTitle = CleanSongTitle(title);
        var cleanedArtist = CleanSongArtist(artist);

        // 1. 完整 title + artist（原始）
        queries.Add($"{title} {artist}".Trim());
        // 2. 清理后的 title + artist
        queries.Add($"{cleanedTitle} {cleanedArtist}".Trim());
        // 3. 仅清理后的 title（很多歌曲 artist 字段为空）
        queries.Add(cleanedTitle);
        // 4. 清理后的 title + 原始 artist
        if (!string.IsNullOrWhiteSpace(artist) && artist != cleanedArtist)
            queries.Add($"{cleanedTitle} {artist}".Trim());
        // 5. 仅原始 title
        if (title != cleanedTitle) queries.Add(title);

        // 去重 + 去除空字符串
        return queries.Where(q => !string.IsNullOrWhiteSpace(q)).Distinct().ToList();
    }

    /// <summary>清理歌曲标题：去除 "抖音-" "快手-" 等平台前缀，去除 " (抖音版)" "(DJ版)" 等括号内容</summary>
    private static string CleanSongTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        var cleaned = title;

        // 去除平台前缀
        var platformPrefixes = new[] { "抖音-", "快手-", "B站-", "网易云-", "QQ音乐-", "酷狗-", "Spotify-" };
        foreach (var prefix in platformPrefixes)
        {
            if (cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(prefix.Length);
                break;
            }
        }

        // 去除括号内容： (抖音版), （DJ版）, [纯音乐] 等
        var bracketPatterns = new[] { "（", "(", "[" };
        foreach (var bp in bracketPatterns)
        {
            var idx = cleaned.IndexOf(bp, StringComparison.Ordinal);
            if (idx > 0) cleaned = cleaned.Substring(0, idx);
        }

        return cleaned.Trim();
    }

    /// <summary>清理艺术家名：去除 " - 抖音" 等后缀</summary>
    private static string CleanSongArtist(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return "";
        // 去除常见后缀
        var suffixes = new[] { " - 抖音", " - 快手", " - 网易云" };
        var cleaned = artist;
        foreach (var s in suffixes)
        {
            var idx = cleaned.IndexOf(s, StringComparison.OrdinalIgnoreCase);
            if (idx > 0) cleaned = cleaned.Substring(0, idx);
        }
        return cleaned.Trim();
    }

    /// <summary>判断 API 返回的歌曲名是否与当前歌曲匹配</summary>
    private bool IsTitleMatch(string? apiTitle, string currentTitle)
    {
        if (string.IsNullOrWhiteSpace(apiTitle)) return false;
        var a = apiTitle.Replace(" ", "").ToLowerInvariant();
        var b = currentTitle.Replace(" ", "").ToLowerInvariant();
        return a == b || a.Contains(b) || b.Contains(a);
    }

    /// <summary>保存歌词到本地缓存</summary>
    private void SaveLyricsToCache(string title, string artist, string lrcText)
    {
        try
        {
            var cacheDir = GetLyricsCacheDirectory();
            System.IO.Directory.CreateDirectory(cacheDir);
            var safeTitle = MakeSafeFileName(title);
            var safeArtist = MakeSafeFileName(artist);
            var path = System.IO.Path.Combine(cacheDir, $"{safeTitle}_{safeArtist}.lrc");
            System.IO.File.WriteAllText(path, lrcText);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[LyricsService] 保存歌词缓存失败：{ex.Message}");
        }
    }

    /// <summary>获取歌词缓存目录</summary>
    private string GetLyricsCacheDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(localAppData))
            localAppData = System.IO.Path.GetTempPath();
        return System.IO.Path.Combine(localAppData, "TaskIsland", "Lyrics");
    }

    /// <summary>将字符串转换为合法文件名</summary>
    private string MakeSafeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "unknown";
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        foreach (var c in invalid)
            name = name.Replace(c, '_');
        return name.Trim();
    }

    /// <summary>设置播放状态，用于累计真实播放时间</summary>
    public void SetPlaying(bool isPlaying)
    {
        if (_isPlaying == isPlaying) return;
        _isPlaying = isPlaying;

        if (isPlaying)
        {
            _lastResumeTime = DateTime.Now;
        }
        else
        {
            _accumulatedTime += DateTime.Now - _lastResumeTime;
        }
    }

    // Debug instrumentation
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

    // V5.7：最后一次 SMTC 校正时间，避免 stale 快照反复覆盖正确本地时间
    private DateTime _lastSmtcCorrection = DateTime.MinValue;
    private readonly TimeSpan SmtcCorrectionInterval = TimeSpan.FromSeconds(5);
    private readonly TimeSpan SmtcDriftThreshold = TimeSpan.FromSeconds(2);

    /// <summary>V5.5：使用 SMTC/外部源提供的真实播放位置覆盖累计时间（切歌/初始同步）</summary>
    public void UpdatePositionFromSource(TimeSpan position)
    {
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        _accumulatedTime = position;
        _lastResumeTime = DateTime.Now;
        _lastSmtcCorrection = DateTime.Now;
    }

    /// <summary>
    /// V5.7：漂移校正（每 5 秒一次，偏差 > 2 秒才覆盖）
    /// 因为 SMTC TimelineProperties.Position 是快照，播放中不会自动更新，不能持续覆盖
    /// </summary>
    public void CorrectPositionDrift(TimeSpan smtcPosition)
    {
        if (smtcPosition < TimeSpan.Zero) return;
        if (DateTime.Now - _lastSmtcCorrection < SmtcCorrectionInterval) return;

        var local = GetCurrentPosition();
        var diff = Math.Abs((local - smtcPosition).TotalSeconds);
        if (diff > SmtcDriftThreshold.TotalSeconds)
        {
            Dbg("LyricsService.CorrectPositionDrift", "correcting", new { local = local.ToString(), smtc = smtcPosition.ToString(), diff });
            _accumulatedTime = smtcPosition;
            _lastResumeTime = DateTime.Now;
            _lastSmtcCorrection = DateTime.Now;
        }
    }

    /// <summary>获取当前播放进度</summary>
    public TimeSpan GetCurrentPosition()
    {
        var elapsed = _isPlaying ? _accumulatedTime + (DateTime.Now - _lastResumeTime) : _accumulatedTime;
        return elapsed;
    }

    /// <summary>手动跳转到指定时间（点击歌词行时调用）</summary>
    public void Seek(TimeSpan position)
    {
        _accumulatedTime = position;
        _lastResumeTime = DateTime.Now;
        LyricsChanged?.Invoke();
    }

    /// <summary>获取当前应显示的歌词文本</summary>
    public string GetCurrentLine()
    {
        var idx = GetCurrentLineIndex();
        if (idx < 0) return "";
        return _lyrics[idx].Text;
    }

    /// <summary>获取当前歌词行索引（-1 表示无歌词）</summary>
    public int GetCurrentLineIndex()
    {
        if (_lyrics.Count == 0) return -1;

        var elapsed = GetCurrentPosition();
        var index = 0;

        for (int i = 0; i < _lyrics.Count; i++)
        {
            if (_lyrics[i].Time <= elapsed)
                index = i;
            else
                break;
        }

        return index;
    }

    /// <summary>解析 LRC 格式歌词</summary>
    private List<(TimeSpan Time, string Text)> ParseLrc(string lrc)
    {
        var list = new List<(TimeSpan, string)>();
        if (string.IsNullOrWhiteSpace(lrc)) return list;

        var lines = lrc.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) continue;

            // 支持一行多时间标签：[00:12.34][00:15.67]歌词
            var matches = System.Text.RegularExpressions.Regex.Matches(trimmed, @"\[(\d{1,2}:\d{2}\.\d{2,3})\]");
            if (matches.Count == 0) continue;

            var textStart = matches[matches.Count - 1].Index + matches[matches.Count - 1].Length;
            var text = trimmed.Substring(textStart).Trim();

            foreach (System.Text.RegularExpressions.Match match in matches)
            {
                var timePart = match.Groups[1].Value;
                if (TimeSpan.TryParseExact(timePart, new[] { @"mm\:ss\.ff", @"mm\:ss\.fff", @"mm\:ss" }, null, out var ts))
                {
                    list.Add((ts, text));
                }
            }
        }

        return list.OrderBy(x => x.Item1).ToList();
    }

    private class LrcLibResult
    {
        [JsonPropertyName("name")]
        public string? TrackName { get; set; }

        [JsonPropertyName("artistName")]
        public string? ArtistName { get; set; }

        [JsonPropertyName("syncedLyrics")]
        public string? SyncedLyrics { get; set; }

        [JsonPropertyName("plainLyrics")]
        public string? PlainLyrics { get; set; }
    }
}
