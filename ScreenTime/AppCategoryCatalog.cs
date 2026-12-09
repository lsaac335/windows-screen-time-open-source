using System;
using System.Collections.Generic;
using System.Linq;

namespace ScreenTime;

/// <summary>
/// Built-in local application categorization with per-app user overrides.
/// Uses app display name / executable identity only; never reads window titles or URLs.
/// </summary>
public static class AppCategoryCatalog
{
    public sealed record CategoryInfo(string Id, string ZhName, string EnName, string ColorHex);

    public static readonly CategoryInfo[] All =
    {
        new("dev", "开发", "Development", "#6373F2"),
        new("work", "办公效率", "Productivity", "#34B89A"),
        new("comm", "沟通协作", "Communication", "#4A9CE8"),
        new("browser", "浏览信息", "Browsing", "#E5A04B"),
        new("media", "影音娱乐", "Entertainment", "#D46E9E"),
        new("other", "其他", "Other", "#7C8AA6")
    };

    private static readonly Dictionary<string, CategoryInfo> ById =
        All.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

    private static readonly string[] DevKeywords =
    {
        "visual studio", "code", "idea", "pycharm", "rider", "webstorm", "goland", "datagrip",
        "android studio", "cursor", "zed", "powershell", "cmd", "终端", "terminal", "命令提示符",
        "git", "docker", "postman", "dbeaver", "codex", "antigravity", "claude", "sublime",
        "notepad++", "neovim", "vim", "wsl", "putty", "xshell", "finalshell", "mobaxterm"
    };

    private static readonly string[] WorkKeywords =
    {
        "word", "excel", "powerpoint", "wps", "notion", "obsidian", "typora", "figma",
        "photoshop", "illustrator", "premiere", "blender", "autocad", "记事本", "notepad",
        "onenote", "xmind", "mindmaster", "acrobat", "pdf", "calibre", "计算器", "calculator",
        "截图", "snipping", "文件资源管理器", "explorer", "画图", "mspaint", "outlook", "thunderbird"
    };

    private static readonly string[] CommKeywords =
    {
        "微信", "wechat", "weixin", "企业微信", "wxwork", "qq", "钉钉", "dingtalk",
        "飞书", "feishu", "lark", "腾讯会议", "wemeet", "teams", "slack", "zoom",
        "telegram", "discord", "skype", "whatsapp", "line"
    };

    private static readonly string[] BrowserKeywords =
    {
        "edge", "chrome", "firefox", "brave", "arc", "opera", "vivaldi", "safari", "360se", "quark", "browser"
    };

    private static readonly string[] MediaKeywords =
    {
        "steam", "哔哩哔哩", "bilibili", "抖音", "douyin", "网易云音乐", "cloudmusic",
        "qq 音乐", "qqmusic", "spotify", "potplayer", "vlc", "剪映", "jianying",
        "obs", "epicgames", "riot", "minecraft", "genshin", "yuanshen", "照片", "photos",
        "爱奇艺", "iqiyi", "优酷", "youku", "腾讯视频", "qqlive", "music", "player"
    };

    public static bool IsValidCategory(string? categoryId) =>
        !string.IsNullOrWhiteSpace(categoryId) && ById.ContainsKey(categoryId);

    public static CategoryInfo GetInfo(string? categoryId) =>
        categoryId != null && ById.TryGetValue(categoryId, out var info) ? info : ById["other"];

    public static string GetDisplayName(string? categoryId, bool english)
    {
        var info = GetInfo(categoryId);
        return english ? info.EnName : info.ZhName;
    }

    public static string Resolve(string? appId, string? appName, IReadOnlyDictionary<string, string>? overrides)
    {
        if (!string.IsNullOrWhiteSpace(appId) && overrides != null &&
            overrides.TryGetValue(appId, out string? custom) && IsValidCategory(custom))
            return ById[custom].Id;

        string target = (appName ?? "").Trim();
        if (target.Length == 0) return "other";

        if (ContainsAny(target, BrowserKeywords)) return "browser";
        if (ContainsAny(target, CommKeywords)) return "comm";
        if (ContainsAny(target, DevKeywords)) return "dev";
        if (ContainsAny(target, MediaKeywords)) return "media";
        if (ContainsAny(target, WorkKeywords)) return "work";
        return "other";
    }

    private static bool ContainsAny(string text, string[] keywords)
    {
        foreach (string keyword in keywords)
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
