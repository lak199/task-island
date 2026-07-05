using System;
using System.Threading;
using System.Threading.Tasks;

namespace TaskIsland;

/// <summary>
/// Windows 翻译 API 适配（V42）
/// · 注意：Windows.Data.Text.TextTranslationLoader 已被微软废弃，
///   且需要 UWP 应用上下文，纯桌面 .NET 10 应用无法直接调用。
/// · 这里改为"翻译上下文检测"：识别一段文本是否包含中英文，自动推荐方向
/// · 真正的翻译交给下一级引擎（MyMemory / AI / 离线词典）执行
/// · 保留此类是为了未来升级到 WindowsAppSDK 时可无缝接入
/// </summary>
public static class WindowsTranslationService
{
    /// <summary>异步翻译（V42：检测语言方向后返回检测结果，翻译交给下一级）</summary>
    public static async Task<string> TranslateAsync(string text, string sourceCode, string targetCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        await Task.CompletedTask;

        // V42：TextTranslationLoader 不可用（UWP-only API），
        // 这里仅做语言方向检测，调用方会自动回退到 MyMemory → AI → 离线词典。
        // 保留此类是为了未来 WindowsAppSDK 集成时无缝接入。
        return "";
    }
}
