using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using ScreenTime;

internal static class PhaseTwoChecks
{
    public static string Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("PhaseTwo check failed: " + message);
            checks++;
        }

        string root = Path.Combine(Path.GetTempPath(), "ScreenTime-PhaseTwo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // 1. AppCategoryCatalog classification & overrides
            Check(AppCategoryCatalog.Resolve("exe:1", "Visual Studio Code", null) == "dev", "VS Code categorized as dev");
            Check(AppCategoryCatalog.Resolve("exe:2", "Microsoft Edge", null) == "browser", "Edge categorized as browser");
            Check(AppCategoryCatalog.Resolve("exe:3", "微信", null) == "comm", "WeChat categorized as comm");
            Check(AppCategoryCatalog.Resolve("exe:4", "WPS Office", null) == "work", "WPS categorized as work");
            Check(AppCategoryCatalog.Resolve("exe:5", "Steam", null) == "media", "Steam categorized as media");
            var customMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["exe:2"] = "work" };
            Check(AppCategoryCatalog.Resolve("exe:2", "Microsoft Edge", customMap) == "work", "User category override wins over built-in rule");
            Check(AppCategoryCatalog.GetDisplayName("dev", false) == "开发" && AppCategoryCatalog.GetDisplayName("dev", true) == "Development",
                "Category display names support bilingual zh/en");

            // 2. WellnessReminderService break reminder, cooldown, reset, and per-app daily soft limits
            var wellness = new WellnessReminderService();
            DateTime day1 = new(2026, 12, 9);
            var limits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["exe:game"] = 30 };
            var lowSummary = new DaySummary { Apps = new List<AppUsage> { new() { AppId = "exe:game", Name = "Game", Seconds = 1200 } } };
            var hitSummary = new DaySummary { Apps = new List<AppUsage> { new() { AppId = "exe:game", Name = "Game", Seconds = 1860 } } };

            var early = wellness.Evaluate(2699, true, day1, true, 45, limits, lowSummary, false).ToList();
            Check(early.Count == 0, "No break or limit reminder before threshold");

            var triggered = wellness.Evaluate(1, true, day1, true, 45, limits, hitSummary, false).ToList();
            Check(triggered.Any(n => n.Kind == "break") && triggered.Any(n => n.Kind == "app_limit"),
                "Both break and daily app limit reminders trigger at thresholds");

            var cooled = wellness.Evaluate(60, true, day1, true, 45, limits, hitSummary, false).ToList();
            Check(cooled.Count == 0, "Break cooldown and once-per-day app limit suppress repeated alerts");

            // Inactive for 2 minutes resets break counter
            _ = wellness.Evaluate(120, false, day1, true, 45, limits, lowSummary, false).ToList();
            Check(wellness.ContinuousActiveSeconds == 0, "2 minutes of inactivity resets continuous active break timer");

            // Next day resets per-app limit notification state
            var nextDay = wellness.Evaluate(1, true, day1.AddDays(1), false, 45, limits, hitSummary, true).ToList();
            Check(nextDay.Count == 1 && nextDay[0].Kind == "app_limit" && nextDay[0].Title.Contains("ScreenTime"),
                "Next day allows per-app soft limit notification again in selected language");

            // 3. UsageStore 30-day GetRange & custom retention policies (including permanent summary = 0)
            string storeDir = Path.Combine(root, "range-store");
            var store = new UsageStore(storeDir, detailRetentionDays: 30, summaryRetentionDays: 0);
            DateTime today = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, store.TimeZoneId).Date;
            DateTimeOffset oldDay = new DateTimeOffset(today.AddDays(-40).AddHours(10), TimeSpan.Zero);
            DateTimeOffset veryOldDay = new DateTimeOffset(today.AddDays(-400).AddHours(10), TimeSpan.Zero);
            store.Add(new UsageSegment { Start = oldDay, End = oldDay.AddSeconds(120), Seconds = 120, Kind = "app", AppId = "exe:a", AppName = "AppA", ActivityTracked = true });
            store.Add(new UsageSegment { Start = veryOldDay, End = veryOldDay.AddSeconds(90), Seconds = 90, Kind = "app", AppId = "exe:a", AppName = "AppA", ActivityTracked = true });
            DateTimeOffset recentDay = new DateTimeOffset(today.AddDays(-5).AddHours(10), TimeSpan.Zero);
            store.Add(new UsageSegment { Start = recentDay, End = recentDay.AddSeconds(300), Seconds = 300, Kind = "app", AppId = "exe:a", AppName = "AppA", ActivityTracked = true });
            store.Save();
            store.Prune();

            var reloaded = new UsageStore(storeDir, detailRetentionDays: 30, summaryRetentionDays: 0);
            var range30 = reloaded.GetRange(today.AddDays(-29), today);
            Check(range30.Count == 30 && range30.Sum(d => d.ForegroundSeconds) >= 299.9,
                "GetRange returns 30-day summaries accurately");
            Check(!reloaded.GetDay(today.AddDays(-40)).HasHourlyDetails && reloaded.GetDay(today.AddDays(-40)).HasData,
                "Custom 30-day detail retention archives older hourly detail into daily summary");
            Check(reloaded.GetDay(today.AddDays(-400)).HasData,
                "SummaryRetentionDays=0 keeps historical daily summaries permanently");

            // 4. DataBackupService backup & verified safe restore + security checks
            string settingsPath = Path.Combine(storeDir, "settings.json");
            var settings = new AppSettings
            {
                WidgetOpacity = 0.8,
                WidgetCompact = true,
                WidgetMetric = "foreground",
                BreakReminderEnabled = true,
                BreakReminderMinutes = 60,
                DetailRetentionDays = 30,
                SummaryRetentionDays = 0,
                Language = "en-US"
            };
            settings.AppCategoryOverrides["exe:a"] = "dev";
            settings.HiddenAppIds.Add("exe:hidden");
            settings.AppDailyLimitMinutes["exe:a"] = 120;
            settings.Save(settingsPath);

            var loadedSettings = AppSettings.Load(settingsPath);
            Check(Math.Abs(loadedSettings.WidgetOpacity - 0.8) < 0.001 && loadedSettings.WidgetCompact &&
                  loadedSettings.WidgetMetric == "foreground" && loadedSettings.BreakReminderEnabled &&
                  loadedSettings.BreakReminderMinutes == 60 && loadedSettings.DetailRetentionDays == 30 &&
                  loadedSettings.SummaryRetentionDays == 0 && loadedSettings.Language == "en-US" &&
                  loadedSettings.AppCategoryOverrides["exe:a"] == "dev" &&
                  loadedSettings.HiddenAppIds.Contains("exe:hidden") &&
                  loadedSettings.AppDailyLimitMinutes["exe:a"] == 120,
                "Phase 2 AppSettings properties round-trip cleanly");

            string backupZip = Path.Combine(root, "backup.zip");
            var backupResult = DataBackupService.CreateBackupZip(storeDir, backupZip);
            Check(backupResult.DailyFiles >= 3 && backupResult.IncludedSettings && File.Exists(backupZip),
                "CreateBackupZip packages daily files and settings");

            // Modify live data, then restore and confirm pre-restore snapshot + full recovery
            reloaded.DeleteAll();
            Check(!new UsageStore(storeDir).GetDay(today.AddDays(-5)).HasData, "Live data cleared before restore test");

            var restoreResult = DataBackupService.RestoreBackupZip(backupZip, storeDir);
            Check(restoreResult.RestoredFiles >= 5 && Directory.Exists(restoreResult.SafetyBackupDirectory),
                "RestoreBackupZip creates pre-restore safety snapshot and restores files");
            Check(new UsageStore(storeDir, detailRetentionDays: 30, summaryRetentionDays: 0).GetDay(today.AddDays(-5)).ForegroundSeconds >= 299.9,
                "Restored store preserves historical usage totals");

            // Reject invalid zip lacking store-meta.json
            string badZip = Path.Combine(root, "bad.zip");
            using (var z = ZipFile.Open(badZip, ZipArchiveMode.Create))
            {
                var entry = z.CreateEntry("../evil.txt");
                using var w = new StreamWriter(entry.Open());
                w.Write("bad");
            }
            bool rejectedBadZip = false;
            try { DataBackupService.RestoreBackupZip(badZip, storeDir); }
            catch (InvalidDataException) { rejectedBadZip = true; }
            Check(rejectedBadZip, "RestoreBackupZip rejects invalid/Zip-Slip archives");

            // 5. LocalizationManager switching
            int langEvents = 0;
            void OnLang() => langEvents++;
            LocalizationManager.LanguageChanged += OnLang;
            try
            {
                LocalizationManager.SetLanguage("en-US");
                Check(LocalizationManager.IsEnglish && LocalizationManager.Get("Nav_Apps") == "Apps" && langEvents == 1,
                    "LocalizationManager switches to English and notifies subscribers");
                LocalizationManager.SetLanguage("zh-CN");
                Check(!LocalizationManager.IsEnglish && LocalizationManager.Get("Nav_Apps") == "应用统计" && langEvents == 2,
                    "LocalizationManager switches back to Simplified Chinese");
            }
            finally { LocalizationManager.LanguageChanged -= OnLang; }

            return $"Phase 2 product checks passed: {checks} assertions (categories, wellness reminders, 30-day range, custom retention, backup/restore, settings, i18n).";
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
