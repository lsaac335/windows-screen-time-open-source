using System;
using System.Collections.Generic;

namespace ScreenTime;

public interface IAppController
{
    bool IsRecordingEnabled { get; }
    bool IsPaused { get; }
    bool HasError { get; }
    string StatusText { get; }
    string CurrentAppId { get; }
    string CurrentAppName { get; }
    string DisplayStateText { get; }
    string? StartupNotice { get; }
    bool AutoStartNeedsRepair { get; }
    string DataDirectory { get; }
    string TimeZoneId { get; }
    DateTime Today { get; }
    bool AutoStart { get; set; }
    bool AutoRecord { get; set; }
    bool AutoStartWidget { get; set; }
    bool IdleFilterEnabled { get; set; }
    bool MediaDetectionEnabled { get; set; }
    bool GamepadDetectionEnabled { get; set; }
    bool VisibilityDetectionEnabled { get; set; }
    int IdleTimeoutMinutes { get; set; }
    int? GetAppIdleTimeoutMinutes(string appId);
    void SetAppIdleTimeoutMinutes(string appId, int? minutes);
    bool DarkMode { get; set; }
    bool FollowSystemTheme { get; set; }
    bool PointerGlowEnabled { get; set; }
    bool AlwaysOnTop { get; set; }
    bool WidgetEnabled { get; set; }
    bool WidgetPinned { get; set; }
    bool WidgetLocked { get; set; }
    double WidgetOpacity { get; set; }
    bool WidgetCompact { get; set; }
    string WidgetMetric { get; set; }
    double? WidgetLeft { get; }
    double? WidgetTop { get; }
    void SaveWidgetPosition(double left, double top);
    double? WindowWidth { get; }
    double? WindowHeight { get; }
    double? WindowLeft { get; }
    double? WindowTop { get; }
    void SaveWindowBounds(double width, double height, double left, double top);
    string Language { get; set; }
    bool BreakReminderEnabled { get; set; }
    int BreakReminderMinutes { get; set; }
    int? GetAppDailyLimitMinutes(string appId);
    void SetAppDailyLimitMinutes(string appId, int? minutes);
    string GetAppCategory(string appId, string? appName);
    string? GetAppCategoryOverride(string appId);
    void SetAppCategoryOverride(string appId, string? categoryId);
    bool IsAppHidden(string appId);
    void SetAppHidden(string appId, bool hidden);
    int HiddenAppCount { get; }
    void ClearHiddenApps();
    int DetailRetentionDays { get; }
    int SummaryRetentionDays { get; }
    void SetRetentionPolicy(int detailDays, int summaryDays);
    event Action? Updated;
    event Action? IconsUpdated;
    event Action<WellnessReminderService.ReminderNotification>? ReminderTriggered;
    void StartRecording();
    void TogglePause();
    void Refresh();
    DaySummary GetDay(DateTime date);
    List<DaySummary> GetWeek(DateTime end);
    List<DaySummary> GetRange(DateTime start, DateTime end);
    System.Windows.Media.ImageSource? GetAppIcon(string appId);
    void ExportCsv(string path, DateTime from, DateTime to);
    void ExportDiagnostics(string zipPath);
    DataBackupService.BackupResult CreateBackup(string zipPath);
    DataBackupService.RestoreResult RestoreBackup(string zipPath);
    void DeleteRange(DateTime start, DateTime end);
    void DeleteAll();
    void OpenDataDirectory();
    void Exit();
}
