using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace TaskIsland;

/// <summary>
/// 翻译器服务
/// · 使用 MyMemory 免费公共 API（无需 API Key）
/// · 失败时回退到本地词典
/// · 支持中→英、中→日、中→韩
/// </summary>
public static class TranslatorService
{
    /// <summary>本地中→英词典（离线回退）</summary>
    private static readonly Dictionary<string, string> _zh2En = new()
    {
        {"你好", "hello"}, {"世界", "world"}, {"文件", "file"}, {"打开", "open"}, {"保存", "save"},
        {"关闭", "close"}, {"新建", "new"}, {"删除", "delete"}, {"复制", "copy"}, {"粘贴", "paste"},
        {"设置", "settings"}, {"时间", "time"}, {"日期", "date"}, {"计算器", "calculator"},
        {"翻译", "translate"}, {"你", "you"}, {"我", "I"}, {"他", "he"}, {"她", "she"},
        {"谢谢", "thank you"}, {"再见", "goodbye"}, {"早上好", "good morning"},
        {"晚上好", "good evening"}, {"任务", "task"}, {"岛", "island"},
    };

    /// <summary>本地英→中词典（V41：增强离线兜底，覆盖常见 UI 词汇）</summary>
    private static readonly Dictionary<string, string> _en2Zh = new(StringComparer.OrdinalIgnoreCase)
    {
        {"hello", "你好"}, {"world", "世界"}, {"file", "文件"}, {"open", "打开"}, {"save", "保存"},
        {"close", "关闭"}, {"new", "新建"}, {"delete", "删除"}, {"copy", "复制"}, {"paste", "粘贴"},
        {"settings", "设置"}, {"time", "时间"}, {"date", "日期"}, {"calculator", "计算器"},
        {"translate", "翻译"}, {"you", "你"}, {"i", "我"}, {"he", "他"}, {"she", "她"},
        {"thank you", "谢谢"}, {"goodbye", "再见"}, {"good morning", "早上好"},
        {"good evening", "晚上好"}, {"task", "任务"}, {"island", "岛"},
        {"home", "首页"}, {"back", "返回"}, {"next", "下一步"}, {"previous", "上一步"}, {"cancel", "取消"},
        {"ok", "确定"}, {"yes", "是"}, {"no", "否"}, {"submit", "提交"}, {"search", "搜索"},
        {"download", "下载"}, {"upload", "上传"}, {"login", "登录"}, {"logout", "退出登录"},
        {"username", "用户名"}, {"password", "密码"}, {"email", "电子邮箱"}, {"phone", "电话"},
        {"profile", "个人资料"}, {"account", "账户"}, {"help", "帮助"}, {"about", "关于"},
        {"privacy", "隐私"}, {"terms", "条款"}, {"service", "服务"}, {"language", "语言"},
        {"notification", "通知"}, {"update", "更新"}, {"install", "安装"}, {"uninstall", "卸载"},
        {"error", "错误"}, {"warning", "警告"}, {"success", "成功"}, {"failed", "失败"},
        {"loading", "加载中"}, {"refresh", "刷新"}, {"retry", "重试"}, {"continue", "继续"},
    };

    /// <summary>本地中→日词典</summary>
    private static readonly Dictionary<string, string> _zh2Ja = new()
    {
        {"你好", "こんにちは"}, {"世界", "世界"}, {"文件", "ファイル"}, {"打开", "開く"},
        {"保存", "保存"}, {"关闭", "閉じる"}, {"新建", "新規"}, {"删除", "削除"},
        {"复制", "コピー"}, {"粘贴", "貼り付け"}, {"设置", "設定"}, {"谢谢", "ありがとう"},
    };

    /// <summary>本地中→韩词典</summary>
    private static readonly Dictionary<string, string> _zh2Ko = new()
    {
        {"你好", "안녕하세요"}, {"世界", "세계"}, {"文件", "파일"}, {"打开", "열기"},
        {"保存", "저장"}, {"关闭", "닫기"}, {"新建", "새로 만들기"}, {"删除", "삭제"},
        {"设置", "설정"}, {"谢谢", "감사합니다"},
    };

    /// <summary>异步翻译：from/to 形如 "zh-CN"、"en"、"ja"、"ko"</summary>
    public static async Task<string> TranslateAsync(string text, string from = "zh-CN", string to = "en")
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            var url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={from}|{to}";
            var response = await http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("responseData", out var rd) &&
                rd.TryGetProperty("translatedText", out var tt))
            {
                var result = tt.GetString();
                if (!string.IsNullOrEmpty(result)) return result;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Translator] 在线翻译失败: {ex.Message}");
        }
        return TranslateOffline(text, from, to);
    }

    /// <summary>离线兜底翻译（V41：新增英→中常用词汇）</summary>
    public static string TranslateOffline(string text, string from, string to)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var key = text.Trim();

        // 英→中
        if ((from == "en" || from == "auto") && to == "zh-CN")
        {
            if (_en2Zh.TryGetValue(key, out var zh)) return zh;
            // 尝试按空格拆分后逐词翻译
            var parts = key.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1)
            {
                var translated = parts.Select(p => _en2Zh.TryGetValue(p, out var w) ? w : p).ToList();
                return string.Join(" ", translated);
            }
            return $"[未收录] {text}";
        }

        if (from == "zh-CN" && to == "en")
            return _zh2En.TryGetValue(key, out var en) ? en : $"[未收录] {text}";
        if (from == "zh-CN" && to == "ja")
            return _zh2Ja.TryGetValue(key, out var ja) ? ja : $"[未收录] {text}";
        if (from == "zh-CN" && to == "ko")
            return _zh2Ko.TryGetValue(key, out var ko) ? ko : $"[未收录] {text}";
        return $"[不支持 {from}→{to}] {text}";
    }
}
