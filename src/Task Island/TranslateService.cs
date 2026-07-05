using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace TaskIsland;

/// <summary>翻译结果状态</summary>
public enum TranslationStatus
{
    /// <summary>翻译成功</summary>
    Success,
    /// <summary>未捕获到可翻译文本</summary>
    NoText,
    /// <summary>网络请求失败</summary>
    NetworkError,
    /// <summary>API 返回异常或空结果</summary>
    ApiError,
    /// <summary>用户取消或超时</summary>
    Cancelled
}

/// <summary>翻译结果包装器：明确区分成功与各类失败状态</summary>
public class TranslationResult
{
    /// <summary>翻译状态</summary>
    public TranslationStatus Status { get; set; } = TranslationStatus.Success;

    /// <summary>翻译条目列表</summary>
    public List<TranslationItem> Items { get; set; } = new();

    /// <summary>失败时向用户展示的中文提示</summary>
    public string ErrorMessage { get; set; } = "";

    /// <summary>实际使用的源语言代码</summary>
    public string SourceLangCode { get; set; } = "en";
}

public class TranslationItem
{
    public string English { get; set; } = "";
    public string Chinese { get; set; } = "";
    public bool IsTranslated { get; set; } = false;
}

/// <summary>
/// 翻译服务
/// · 捕获当前活动窗口文本并翻译
/// · 支持 Google / MyMemory / AI 多引擎兜底与单次重试
/// · 返回明确的 TranslationResult 状态，便于上层给出用户提示
/// </summary>
public class TranslateService
{
    public static TranslateService Instance { get; } = new();

    private TranslateOverlayWindow? _overlayWindow;
    private readonly Dictionary<string, string> _translationCache = new();
    private readonly System.Net.Http.HttpClient _translateHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

    private TranslateService() { }

    /// <summary>翻译完成事件（兼容旧版 UI 绑定）</summary>
    public event Action<List<TranslationItem>>? TranslationCompleted;

    /// <summary>
    /// 捕获当前活动窗口文本并逐条翻译（新版，带明确状态返回）
    /// · 无文本、网络失败、API 空返回时均会返回具体状态与中文提示
    /// </summary>
    public async Task<TranslationResult> CaptureAndTranslateAsync(CancellationToken ct = default)
    {
        // V45 修复：使用 await 而非同步调用
        var items = await CaptureForegroundWindowItemsAsync().ConfigureAwait(false);
        if (items.Count == 0)
        {
            Console.WriteLine("[Translate] 未捕获到任何文本");
            return new TranslationResult
            {
                Status = TranslationStatus.NoText,
                ErrorMessage = "未捕获到可翻译文本，请切换到包含英文内容的窗口后再试。"
            };
        }

        Console.WriteLine($"[Translate] 捕获到 {items.Count} 条待翻译文本");

        var settings = SettingsService.Instance.Settings;
        var targetCode = LangToCode(settings.TranslatorTargetLang);
        var result = new TranslationResult { Items = items, SourceLangCode = "auto" };

        // 显示加载态
        Dispatcher.UIThread.Post(() => ShowLoadingOverlay(items.Count));

        bool anySuccess = false;
        bool anyNetworkError = false;
        bool anyApiError = false;

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();

            var trimmed = item.English.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.Length < 2) continue;

            item.English = trimmed;
            var sourceCode = DetectSourceLang(trimmed, settings.TranslatorSourceLang);
            result.SourceLangCode = sourceCode;

            try
            {
                if (_translationCache.TryGetValue($"{sourceCode}|{targetCode}|{trimmed}", out var cached))
                {
                    item.Chinese = cached;
                    item.IsTranslated = true;
                    anySuccess = true;
                    continue;
                }

                var translated = await TranslateWithRetryAndFallbackAsync(trimmed, sourceCode, targetCode, settings, ct);
                if (!string.IsNullOrWhiteSpace(translated))
                {
                    item.Chinese = translated;
                    if (!translated.StartsWith("["))
                    {
                        item.IsTranslated = true;
                        _translationCache[$"{sourceCode}|{targetCode}|{trimmed}"] = translated;
                        anySuccess = true;
                    }
                    else
                    {
                        // 离线兜底返回了提示性结果，也展示给用户
                        anyApiError = true;
                    }
                }
                else
                {
                    anyApiError = true;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (System.Net.Http.HttpRequestException)
            {
                anyNetworkError = true;
                Console.WriteLine($"[Translate] 网络异常：{trimmed.Substring(0, Math.Min(30, trimmed.Length))}...");
            }
            catch (Exception ex)
            {
                anyApiError = true;
                Console.WriteLine($"[Translate] 翻译条目失败：{ex.Message}");
            }
        }

        // 状态判定（V41：只要存在可展示的中文内容，就视为成功并显示双语对照）
        bool anyTranslated = result.Items.Any(i => !string.IsNullOrWhiteSpace(i.Chinese));
        if (anySuccess || anyTranslated)
        {
            result.Status = TranslationStatus.Success;
        }
        else if (anyNetworkError)
        {
            result.Status = TranslationStatus.NetworkError;
            result.ErrorMessage = "网络连接异常，翻译服务暂不可用。请检查网络或防火墙设置后重试。";
        }
        else if (anyApiError)
        {
            result.Status = TranslationStatus.ApiError;
            result.ErrorMessage = "翻译接口未返回有效结果，可尝试在设置中切换翻译引擎。";
        }

        TranslationCompleted?.Invoke(result.Items);
        return result;
    }

    /// <summary>
    /// 兼容旧版的阻塞式翻译接口
    /// · 内部仍调用 CaptureAndTranslateAsync，失败时返回空列表
    /// </summary>
    public async Task<List<TranslationItem>> CaptureAndTranslate()
    {
        var result = await CaptureAndTranslateAsync();
        return result.Items;
    }

    /// <summary>
    /// 仅捕获当前活动窗口文本，不进行翻译（异步版本）
    /// · 供整篇翻译与英文界面检测使用
    /// </summary>
    public async Task<List<TranslationItem>> CaptureForegroundWindowItemsAsync()
    {
        var texts = await CaptureForegroundWindowTextAsync().ConfigureAwait(false);
        return texts
            .Select(t => new TranslationItem { English = t.Trim() })
            .Where(i => !string.IsNullOrEmpty(i.English) && i.English.Length >= 2)
            .ToList();
    }

    /// <summary>
    /// 仅捕获当前活动窗口文本，不进行翻译（同步版本）
    /// · 供整篇翻译与英文界面检测使用
    /// · 内部使用 Task.Run 避免 UI 线程死锁
    /// </summary>
    public List<TranslationItem> CaptureForegroundWindowItems()
    {
        return Task.Run(async () => await CaptureForegroundWindowItemsAsync()).GetAwaiter().GetResult();
    }

    /// <summary>
    /// 公开重载：按指定引擎翻译（V41 沉浸式翻译使用）
    /// </summary>
    public async Task<string> TranslateWithRetryAndFallbackAsync(string text, string sourceCode, string targetCode, string engine, CancellationToken ct)
    {
        var settings = SettingsService.Instance.Settings;
        var originalEngine = settings.TranslatorEngine;
        settings.TranslatorEngine = engine;
        try
        {
            return await TranslateWithRetryAndFallbackAsync(text, sourceCode, targetCode, settings, ct);
        }
        finally
        {
            settings.TranslatorEngine = originalEngine;
        }
    }

    /// <summary>
    /// 捕获当前前台窗口文本块（含屏幕坐标，V41 新增）
    /// · 优先 OCR，回退 UI Automation（UI Automation 暂无坐标，返回空 bounds）
    /// · V45 修复：使用 Task.Run 避免 UI 线程死锁
    /// </summary>
    public List<ScreenTextBlock> CaptureForegroundWindowBlocks()
    {
        return Task.Run(async () => await CaptureForegroundWindowBlocksAsync()).GetAwaiter().GetResult();
    }

    /// <summary>
    /// 异步捕获前台窗口文本块（V41 新增）
    /// · 解决原同步版本在 UI 线程上 .GetAwaiter().GetResult() 死锁的问题
    /// · 调用方应当 await 此方法
    /// </summary>
    public async Task<List<ScreenTextBlock>> CaptureForegroundWindowBlocksAsync()
    {
        var result = new List<ScreenTextBlock>();

        try
        {
            var blocks = await OcrHelper.CaptureForegroundWindowBlocksAsync().ConfigureAwait(false);
            if (blocks != null && blocks.Count > 0)
            {
                Console.WriteLine($"[Translate] OCR 捕获到 {blocks.Count} 个文本块");
                return blocks.Where(b => IsTranslatableText(b.Text)).ToList();
            }

            Console.WriteLine("[Translate] OCR 未识别到文本块，回退到 UI Automation");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Translate] OCR 捕获失败，回退到 UI Automation: {ex.Message}");
        }

        // UI Automation 回退：只能拿到文字，拿不到坐标
        try
        {
            // V45 修复：使用异步版本避免死锁
            var texts = await CaptureForegroundWindowTextAsync().ConfigureAwait(false);
            foreach (var text in texts)
            {
                result.Add(new ScreenTextBlock { Text = text });
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Translate] UI Automation 回退失败：{ex.Message}");
        }

        return result;
    }

    /// <summary>
    /// 整篇翻译：把捕获到的所有文本合并为一段，调用指定引擎一次性翻译
    /// · engine: Google / MyMemory / AI
    /// · targetLang: 中文 / 英语 / 日语 / 韩语
    /// </summary>
    public async Task<TranslationResult> TranslateWholePageAsync(string engine, string targetLang, CancellationToken ct = default)
    {
        // V45 修复：使用 await 而非同步调用
        var items = await CaptureForegroundWindowItemsAsync().ConfigureAwait(false);
        if (items.Count == 0)
        {
            Console.WriteLine("[TranslateWhole] 未捕获到可翻译文本");
            return new TranslationResult
            {
                Status = TranslationStatus.NoText,
                ErrorMessage = "未捕获到可翻译文本。"
            };
        }

        var fullText = string.Join("\n", items.Select(i => i.English));
        var targetCode = LangToCode(targetLang);
        var sourceCode = DetectSourceLang(fullText, SettingsService.Instance.Settings.TranslatorSourceLang);

        Dispatcher.UIThread.Post(() => ShowLoadingOverlay(1));

        string translated;
        try
        {
            // 临时覆盖引擎为整篇翻译指定的引擎
            var tempSettings = SettingsService.Instance.Settings;
            var originalEngine = tempSettings.TranslatorEngine;
            tempSettings.TranslatorEngine = engine;
            translated = await TranslateWithRetryAndFallbackAsync(fullText, sourceCode, targetCode, tempSettings, ct);
            tempSettings.TranslatorEngine = originalEngine;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[TranslateWhole] 整篇翻译失败：{ex.Message}");
            return new TranslationResult
            {
                Status = ex is OperationCanceledException ? TranslationStatus.Cancelled : TranslationStatus.NetworkError,
                ErrorMessage = "翻译失败，请检查网络或切换翻译引擎。",
                Items = items
            };
        }

        return new TranslationResult
        {
            Status = !string.IsNullOrWhiteSpace(translated)
                ? TranslationStatus.Success
                : TranslationStatus.ApiError,
            ErrorMessage = string.IsNullOrWhiteSpace(translated) ? "翻译接口返回为空。" : "",
            Items = new List<TranslationItem>
            {
                new TranslationItem
                {
                    English = fullText,
                    Chinese = translated,
                    IsTranslated = !string.IsNullOrWhiteSpace(translated) && !translated.StartsWith("[")
                }
            }
        };
    }

    /// <summary>
    /// 带重试与多引擎兜底的翻译
    /// · 引擎链：按设置优先 → 其他在线引擎 → 离线词典
    /// · 每个引擎最多尝试 2 次，间隔指数退避
    /// </summary>
    private async Task<string> TranslateWithRetryAndFallbackAsync(string text, string sourceCode, string targetCode, AppSettings settings, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length < 2) return "";

        // 构建引擎链：用户选择优先，其余作为兜底
        var preferred = settings.TranslatorEngine;
        var engines = new List<string> { preferred };
        foreach (var e in new[] { "Google", "MyMemory", "AI" })
        {
            if (!engines.Contains(e)) engines.Add(e);
        }

        foreach (var engine in engines)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                ct.ThrowIfCancellationRequested();

                try
                {
                    string? translated = engine switch
                    {
                        "Google" => await GoogleTranslateAsync(text, sourceCode, targetCode, ct),
                        "MyMemory" => await TranslatorService.TranslateAsync(text, sourceCode, targetCode),
                        // AI 翻译引擎已移除（AiAssistantService 已下线），直接降级到下一个引擎
                        "AI" => null,
                        _ => null
                    };

                    if (!string.IsNullOrWhiteSpace(translated) && !translated.StartsWith("["))
                    {
                        return translated.Trim();
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Translate] {engine} 第 {attempt + 1} 次尝试失败：{ex.Message}");
                    if (attempt == 0)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(300 * (attempt + 1)), ct);
                    }
                }
            }
        }

        // 最后兜底：离线极小词典（V41：只要不为空就返回，让用户至少看到提示）
        try
        {
            var offline = TranslatorService.TranslateOffline(text, sourceCode, targetCode);
            if (!string.IsNullOrWhiteSpace(offline))
                return offline.Trim();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Translate] 离线词典兜底失败：{ex.Message}");
        }

        return "";
    }

    /// <summary>语言名称转 ISO 代码</summary>
    private static string LangToCode(string lang)
    {
        return lang switch
        {
            "中文" => "zh-CN",
            "英语" or "英文" => "en",
            "日语" or "日文" => "ja",
            "韩语" or "韩文" => "ko",
            _ => "zh-CN"
        };
    }

    /// <summary>
    /// 推断源语言代码
    /// · 用户设置为"自动检测"时，通过简单字符统计推断
    /// · 否则返回用户设置的固定语言
    /// </summary>
    private static string DetectSourceLang(string text, string setting)
    {
        if (setting != "自动检测")
        {
            return LangToCode(setting);
        }

        int en = text.Count(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'));
        int zh = text.Count(c => c >= '\u4e00' && c <= '\u9fff');
        int ja = text.Count(c => (c >= '\u3040' && c <= '\u309f') || (c >= '\u30a0' && c <= '\u30ff'));
        int ko = text.Count(c => c >= '\uac00' && c <= '\ud7af');

        if (zh >= en && zh > 0) return "zh-CN";
        if (ja >= en && ja > 0) return "ja";
        if (ko >= en && ko > 0) return "ko";
        return "en";
    }

    /// <summary>
    /// 捕获当前前台窗口的可翻译文本（V40）
    /// · 优先使用 Windows 自带 OCR 识别屏幕截图中的文字（可识别浏览器网页内容）
    /// · OCR 失败或不可用则回退到 UI Automation 控件文本遍历
    /// </summary>
    private async Task<List<string>> CaptureForegroundWindowTextAsync()
    {
        var result = new List<string>();

        try
        {
            // V45 修复：使用 await + ConfigureAwait(false) 避免 UI 线程死锁
            var ocrResult = await OcrHelper.CaptureForegroundWindowTextAsync().ConfigureAwait(false);
            if (ocrResult.Count > 0)
            {
                Console.WriteLine($"[Translate] OCR 捕获到 {ocrResult.Count} 行文本");
                return ocrResult.Distinct().Where(t => IsTranslatableText(t)).ToList();
            }

            Console.WriteLine("[Translate] OCR 未识别到文本，回退到 UI Automation");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Translate] OCR 捕获失败，回退到 UI Automation: {ex.Message}");
        }

        // 回退：UI Automation 控件文本
        try
        {
            var foregroundHandle = GetForegroundWindow();
            if (foregroundHandle == IntPtr.Zero) return result;

            Type uiaType = Type.GetTypeFromCLSID(new Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"));
            if (uiaType == null) return result;

            object automation = Activator.CreateInstance(uiaType);
            var elementFromHandle = uiaType.GetMethod("ElementFromHandle");
            if (elementFromHandle == null) return result;

            object rootElement = elementFromHandle.Invoke(automation, new object[] { foregroundHandle });
            if (rootElement == null) return result;

            TraverseElement(rootElement, result);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Translate] UI Automation 捕获失败: {ex.Message}");
            result = FallbackCaptureText();
        }

        return result.Distinct().Where(t => IsTranslatableText(t)).ToList();
    }

    /// <summary>
    /// 同步版本（仅供无法 await 的旧代码使用，内部已使用 Task.Run 避免死锁）
    /// </summary>
    private List<string> CaptureForegroundWindowText()
    {
        return Task.Run(async () => await CaptureForegroundWindowTextAsync()).GetAwaiter().GetResult();
    }

    private void TraverseElement(object element, List<string> texts)
    {
        try
        {
            var type = element.GetType();

            var nameProp = type.GetProperty("CurrentName");
            if (nameProp != null)
            {
                string name = nameProp.GetValue(element) as string ?? "";
                if (!string.IsNullOrEmpty(name) && name.Length > 1)
                {
                    texts.Add(name);
                }
            }

            var valueProp = type.GetProperty("CurrentValue");
            if (valueProp != null)
            {
                string value = valueProp.GetValue(element) as string ?? "";
                if (!string.IsNullOrEmpty(value) && value.Length > 1)
                {
                    texts.Add(value);
                }
            }

            var findAll = type.GetMethod("FindAll", new[] { typeof(int), typeof(object) });
            if (findAll != null)
            {
                Type conditionType = Type.GetTypeFromCLSID(new Guid("944DE083-8FB8-45CF-BCB7-C477ACB2F897"));
                if (conditionType != null)
                {
                    object condition = Activator.CreateInstance(conditionType);
                    object rawChildren = findAll.Invoke(element, new object[] { 2, condition });

                    if (rawChildren != null)
                    {
                        var countProp = rawChildren.GetType().GetProperty("Length");
                        if (countProp != null)
                        {
                            int count = (int)countProp.GetValue(rawChildren);
                            for (int i = 0; i < count; i++)
                            {
                                var getElement = rawChildren.GetType().GetMethod("GetElement");
                                if (getElement != null)
                                {
                                    object child = getElement.Invoke(rawChildren, new object[] { i });
                                    if (child != null)
                                    {
                                        TraverseElement(child, texts);
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
        catch { }
    }

    private List<string> FallbackCaptureText()
    {
        var result = new List<string>();

        try
        {
            var foregroundHandle = GetForegroundWindow();
            if (foregroundHandle == IntPtr.Zero) return result;

            GetWindowThreadProcessId(foregroundHandle, out int processId);
            var process = Process.GetProcessById(processId);

            result.Add(process.MainWindowTitle);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Translate] 降级捕获失败: {ex.Message}");
        }

        return result;
    }

    /// <summary>
    /// 判断文本是否可翻译
    /// · 包含至少一个字母/日文/韩文，或长度适中
    /// · 不再硬编码为仅英文，兼容多语言源
    /// </summary>
    private bool IsTranslatableText(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length < 2) return false;

        int letterCount = text.Count(c => char.IsLetter(c));
        return letterCount > 0;
    }

    /// <summary>Google 翻译 API（免费客户端接口）</summary>
    public async Task<string> GoogleTranslateAsync(string text, string sourceCode = "en", string targetCode = "zh-CN", CancellationToken ct = default)
    {
        try
        {
            var url = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl={Uri.EscapeDataString(sourceCode)}&tl={Uri.EscapeDataString(targetCode)}&dt=t&q={Uri.EscapeDataString(text)}";
            var response = await _translateHttp.GetStringAsync(url, ct);

            if (!string.IsNullOrEmpty(response))
            {
                // Google Translate 返回嵌套 JSON 数组 [[["译文","原文",...]],...]
                using var doc = JsonDocument.Parse(response);
                if (doc.RootElement.ValueKind == JsonValueKind.Array &&
                    doc.RootElement.GetArrayLength() > 0)
                {
                    var firstArray = doc.RootElement[0];
                    if (firstArray.ValueKind == JsonValueKind.Array &&
                        firstArray.GetArrayLength() > 0)
                    {
                        var sb = new System.Text.StringBuilder();
                        foreach (var segment in firstArray.EnumerateArray())
                        {
                            if (segment.ValueKind == JsonValueKind.Array && segment.GetArrayLength() > 0)
                            {
                                var part = segment[0].GetString();
                                if (!string.IsNullOrEmpty(part))
                                {
                                    sb.Append(part);
                                }
                            }
                        }
                        return sb.ToString();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Translate] Google 翻译失败: {ex.Message}");
        }

        return "";
    }

    /// <summary>
    /// 显示翻译加载态覆盖窗口
    /// · 在结果返回前给用户明确反馈
    /// </summary>
    public void ShowLoadingOverlay(int estimatedCount)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_overlayWindow != null)
            {
                _overlayWindow.Close();
            }

            _overlayWindow = new TranslateOverlayWindow();
            _overlayWindow.ShowLoading(estimatedCount);
            _overlayWindow.Show();
        });
    }

    /// <summary>
    /// 显示翻译结果或错误状态
    /// · 复用已有窗口（加载态转结果）或新建窗口
    /// · 空/错误状态也显示紧凑提示面板，保留重试入口
    /// </summary>
    public void ShowResult(TranslationResult result)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_overlayWindow == null || !_overlayWindow.IsVisible)
            {
                _overlayWindow = new TranslateOverlayWindow();
                _overlayWindow.Show();
            }

            _overlayWindow.ShowResult(result);
        });
    }

    /// <summary>兼容旧版的覆盖窗口显示</summary>
    public void ShowOverlay(List<TranslationItem> items)
    {
        ShowResult(new TranslationResult { Status = TranslationStatus.Success, Items = items });
    }

    public void HideOverlay()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _overlayWindow?.Close();
            _overlayWindow = null;
        });
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);
}
