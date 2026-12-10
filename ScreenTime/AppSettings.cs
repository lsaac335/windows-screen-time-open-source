using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ScreenTime;

public sealed class AppSettings
{
    public bool RecordingEnabled { get; set; }
    public bool Paused { get; set; }
    public bool AutoRecord { get; set; } = true;
    public bool AutoStartWidget { get; set; } = true;
    public bool IdleFilterEnabled { get; set; } = true;
    public bool MediaDetectionEnabled { get; set; }
    public bool GamepadDetectionEnabled { get; set; }
    public bool VisibilityDetectionEnabled { get; set; } = true;
    public int IdleTimeoutMinutes { get; set; } = 5;
    public Dictionary<string, int> IdleTimeoutOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool DarkMode { get; set; } = true;
    public bool FollowSystemTheme { get; set; } = true;
    public bool PointerGlowEnabled { get; set; } = true;
    public bool AlwaysOnTop { get; set; }
    public bool WidgetEnabled { get; set; } = true;
    public bool WidgetPinned { get; set; }
    public bool WidgetLocked { get; set; }
    public double WidgetOpacity { get; set; } = 1.0;
    public bool WidgetCompact { get; set; }
    public string WidgetMetric { get; set; } = "active";
    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public Dictionary<string, string> AppCategoryOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> HiddenAppIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool BreakReminderEnabled { get; set; }
    public int BreakReminderMinutes { get; set; } = 45;
    public Dictionary<string, int> AppDailyLimitMinutes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int DetailRetentionDays { get; set; } = 90;
    public int SummaryRetentionDays { get; set; } = 365;
    public string Language { get; set; } = "zh-CN";
    public string CreatedVersion { get; set; } = CurrentVersion;

    public static string CurrentVersion
    {
        get
        {
            var assembly = typeof(AppSettings).Assembly;
            var info = System.Reflection.CustomAttributeExtensions
                .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(assembly)?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                int plus = info.IndexOf('+');
                return plus > 0 ? info.Substring(0, plus) : info;
            }
            var version = assembly.GetName().Version;
            return version == null ? "0.6.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    public static bool IsValidIdleTimeout(int minutes, bool allowNever = false) =>
        minutes is 1 or 3 or 5 or 10 or 15 or 30 || (allowNever && minutes == 0);

    public static bool IsValidBreakReminderMinutes(int minutes) =>
        minutes is 30 or 45 or 60 or 90;

    public static bool IsValidDetailRetentionDays(int days) =>
        days is 30 or 90 or 180 or 365;

    public static bool IsValidSummaryRetentionDays(int days) =>
        days is 0 or 180 or 365 or 730;

    public static bool IsValidWidgetMetric(string? metric) =>
        metric is "active" or "foreground" or "visible";

    public static bool IsValidLanguage(string? language) =>
        language is "zh-CN" or "en-US";

    private void NormalizeOptionalSettings()
    {
        if (!double.IsFinite(WidgetOpacity) || WidgetOpacity < 0.5 || WidgetOpacity > 1.0) WidgetOpacity = 1.0;
        if (!IsValidWidgetMetric(WidgetMetric)) WidgetMetric = "active";
        if (!IsValidBreakReminderMinutes(BreakReminderMinutes)) BreakReminderMinutes = 45;
        if (!IsValidDetailRetentionDays(DetailRetentionDays)) DetailRetentionDays = 90;
        if (!IsValidSummaryRetentionDays(SummaryRetentionDays)) SummaryRetentionDays = 365;
        if (SummaryRetentionDays != 0 && SummaryRetentionDays < DetailRetentionDays) SummaryRetentionDays = DetailRetentionDays;
        if (!IsValidLanguage(Language)) Language = "zh-CN";
        AppCategoryOverrides = AppCategoryOverrides == null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(AppCategoryOverrides, StringComparer.OrdinalIgnoreCase);
        HiddenAppIds = HiddenAppIds == null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(HiddenAppIds, StringComparer.OrdinalIgnoreCase);
        AppDailyLimitMinutes = AppDailyLimitMinutes == null
            ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, int>(AppDailyLimitMinutes, StringComparer.OrdinalIgnoreCase);
    }

    private void ValidateIdleSettings()
    {
        if (!IsValidIdleTimeout(IdleTimeoutMinutes) || IdleTimeoutOverrides == null)
            throw new InvalidDataException("空闲计时设置无效，请检查设置文件。原文件已保留。");
        foreach (var rule in IdleTimeoutOverrides)
            if (string.IsNullOrWhiteSpace(rule.Key) || !IsValidIdleTimeout(rule.Value, true))
                throw new InvalidDataException("应用空闲计时设置无效。原文件已保留。");
    }

    public void PrepareForLaunch(bool autoStart = false, bool forceWidget = false)
    {
        RecordingEnabled = AutoRecord;
        Paused = !AutoRecord;
        if (autoStart) WidgetEnabled = AutoStartWidget;
        if (forceWidget) WidgetEnabled = true;
    }

    public static AppSettings Load(string path)
    {
        if (!File.Exists(path)) return new AppSettings();
        var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path))
            ?? throw new InvalidDataException("设置文件为空，请保留文件后检查数据目录。");
        settings.ValidateIdleSettings();
        settings.IdleTimeoutOverrides = new Dictionary<string, int>(settings.IdleTimeoutOverrides, StringComparer.OrdinalIgnoreCase);
        settings.NormalizeOptionalSettings();
        return settings;
    }

    public static AppSettings LoadOrQuarantine(string path, out string? warning)
    {
        warning = null;
        try
        {
            return Load(path);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            string quarantined = AtomicFile.Quarantine(path);
            warning = $"配置文件损坏，已原样隔离保存为 {Path.GetFileName(quarantined)}，当前已恢复默认设置。";
            AppLogger.Warn("Settings", warning, ex);
            return new AppSettings();
        }
    }

    public void Save(string path)
    {
        ValidateIdleSettings();
        NormalizeOptionalSettings();
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(this, new JsonSerializerOptions { WriteIndented = true });
        AtomicFile.WriteAllBytes(path, bytes, writeThrough: true);
    }
}
