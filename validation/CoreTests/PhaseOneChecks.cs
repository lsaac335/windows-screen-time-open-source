using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ScreenTime;

internal static class PhaseOneChecks
{
    public static string Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("PhaseOne check failed: " + message);
            checks++;
        }

        string root = Path.Combine(Path.GetTempPath(), "ScreenTime-PhaseOne-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // 1. AtomicFile write, transient lock retry, and quarantine preservation
            string atomicPath = Path.Combine(root, "atomic.json");
            AtomicFile.WriteAllText(atomicPath, "{\"v\":1}");
            Check(File.ReadAllText(atomicPath) == "{\"v\":1}" && !File.Exists(atomicPath + ".tmp"),
                "AtomicFile writes cleanly with no leftover temp file");

            using (var locker = new FileStream(atomicPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var releaseTask = Task.Run(() => { Thread.Sleep(70); locker.Dispose(); });
                AtomicFile.WriteAllText(atomicPath, "{\"v\":2}", maxAttempts: 5);
                releaseTask.Wait();
            }
            Check(File.ReadAllText(atomicPath) == "{\"v\":2}", "AtomicFile retries through transient file locks");

            string q1 = AtomicFile.Quarantine(atomicPath);
            Check(!File.Exists(atomicPath) && File.Exists(q1) && File.ReadAllText(q1) == "{\"v\":2}",
                "AtomicFile.Quarantine preserves original content without deletion");

            // 2. AppSettings.LoadOrQuarantine preserves corrupt settings and restores safe defaults
            string badSettingsPath = Path.Combine(root, "settings.json");
            File.WriteAllText(badSettingsPath, "{corrupt-settings");
            var recoveredSettings = AppSettings.LoadOrQuarantine(badSettingsPath, out string? settingsWarning);
            Check(!string.IsNullOrWhiteSpace(settingsWarning) && recoveredSettings.IdleTimeoutMinutes == 5,
                "LoadOrQuarantine recovers defaults and returns a user-facing warning");
            var quarantinedSettings = Directory.GetFiles(root, "settings.json.corrupt.*");
            Check(quarantinedSettings.Length == 1 && File.ReadAllText(quarantinedSettings[0]) == "{corrupt-settings",
                "LoadOrQuarantine preserves the original corrupt settings file");

            // 3. UsageStore quarantine mode for today, history, and visibility files
            string storeDir = Path.Combine(root, "quarantine-store");
            var seedStore = new UsageStore(storeDir);
            DateTime today = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, seedStore.TimeZoneId).Date;
            string todayKey = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string yesterdayKey = today.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            File.WriteAllText(Path.Combine(storeDir, todayKey + ".json"), "{broken-today");
            File.WriteAllText(Path.Combine(storeDir, yesterdayKey + ".json"), "{broken-yesterday");
            string visDir = Path.Combine(storeDir, "visibility");
            Directory.CreateDirectory(visDir);
            File.WriteAllText(Path.Combine(visDir, yesterdayKey + ".json"), "{broken-visibility");

            var tolerantStore = new UsageStore(storeDir, quarantineCorruptFiles: true);
            Check(tolerantStore.Warnings.Count >= 1, "Quarantine mode starts safely when today's file is corrupt");
            Check(Directory.GetFiles(storeDir, todayKey + ".json.corrupt.*").Length == 1,
                "Corrupt today file is quarantined without deletion");

            var yesterdaySummary = tolerantStore.GetDay(today.AddDays(-1));
            Check(!yesterdaySummary.HasData && tolerantStore.Warnings.Count >= 3,
                "Corrupt historical day and visibility files are quarantined on read without throwing");
            Check(Directory.GetFiles(storeDir, yesterdayKey + ".json.corrupt.*").Length == 1 &&
                  Directory.GetFiles(visDir, yesterdayKey + ".json.corrupt.*").Length == 1,
                "Historical day and visibility corrupt backups are preserved");

            DateTimeOffset start = DateTimeOffset.UtcNow.AddSeconds(-30);
            tolerantStore.Add(new UsageSegment
            {
                Start = start, End = start.AddSeconds(10), Seconds = 10,
                Kind = "app", AppId = "exe:test", AppName = "TestApp", ActivityTracked = true
            });
            tolerantStore.Save();
            var reloaded = new UsageStore(storeDir);
            Check(Math.Abs(reloaded.GetDay(today).ForegroundSeconds - 10) < 0.01,
                "New segments persist cleanly after quarantining corrupt today file");

            // 4. DataDirectoryResolver modes (explicit, portable, Program Files fallback)
            var explicitRes = DataDirectoryResolver.Resolve(Path.Combine(root, "custom"));
            Check(explicitRes.Mode == DataDirectoryResolver.StorageMode.Explicit, "Explicit --data-dir takes priority");

            string portableDir = Path.Combine(root, "portable-app");
            Directory.CreateDirectory(portableDir);
            File.WriteAllText(Path.Combine(portableDir, "portable.flag"), "");
            var portableRes = DataDirectoryResolver.Resolve(null, baseDirectory: portableDir, localAppData: Path.Combine(root, "local"));
            Check(portableRes.Mode == DataDirectoryResolver.StorageMode.Portable &&
                  portableRes.DirectoryPath == Path.Combine(portableDir, "data"),
                "Portable flag keeps data inside application directory");

            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrWhiteSpace(programFiles))
            {
                string installedDir = Path.Combine(programFiles, "ScreenTimeNonExistentTest");
                string fakeLocal = Path.Combine(root, "LocalAppData");
                var installedRes = DataDirectoryResolver.Resolve(null, baseDirectory: installedDir, localAppData: fakeLocal);
                Check(installedRes.Mode == DataDirectoryResolver.StorageMode.LocalAppData &&
                      installedRes.DirectoryPath == Path.Combine(fakeLocal, "ScreenTime", "data"),
                    "Program Files installation falls back to LocalAppData");
            }

            // 5. AppLogger + Diagnostics zip privacy contract
            string diagDataDir = Path.Combine(root, "diag-data");
            Directory.CreateDirectory(diagDataDir);
            AppLogger.Initialize(diagDataDir);
            AppLogger.Info("Test", "Line1\r\nLine2");
            AppLogger.Warn("Test", "Sample warning", new InvalidOperationException("inner-check"));
            File.WriteAllText(Path.Combine(diagDataDir, "runtime-status.json"), "{\"Status\":\"OK\"}");
            File.WriteAllText(Path.Combine(diagDataDir, "settings.json"), "{\"DarkMode\":true}");
            File.WriteAllText(Path.Combine(diagDataDir, todayKey + ".json"), "{\"SecretUsage\":123}");

            string zipPath = Path.Combine(root, "diagnostics.zip");
            AppLogger.ExportDiagnosticsZip(diagDataDir, zipPath);
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                var names = archive.Entries.Select(e => e.FullName).ToArray();
                Check(names.Contains("runtime-status.json") && names.Contains("settings.json") && names.Contains("README-diagnostics.txt"),
                    "Diagnostics bundle contains status, settings, and readme");
                Check(names.Any(n => n.StartsWith("logs/screentime-", StringComparison.Ordinal)),
                    "Diagnostics bundle includes rotated log files");
                Check(!names.Any(n => n.EndsWith(todayKey + ".json", StringComparison.Ordinal)),
                    "Diagnostics bundle strictly excludes daily usage history");
            }

            return $"Phase 1 reliability checks passed: {checks} assertions (atomic retry, quarantine recovery, storage resolver, diagnostic logger & privacy bundle).";
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
