using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace ScreenTime;

/// <summary>
/// One-click local backup and verified safe restore for ScreenTime data directories.
/// Protects against Zip Slip and snapshots existing data before replacing anything.
/// </summary>
public static class DataBackupService
{
    public sealed record BackupResult(int DailyFiles, int VisibilityFiles, bool IncludedSettings);
    public sealed record RestoreResult(int RestoredFiles, string SafetyBackupDirectory);

    public static BackupResult CreateBackupZip(string dataDirectory, string destinationZipPath)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory) || !Directory.Exists(dataDirectory))
            throw new DirectoryNotFoundException("数据目录不存在。");
        if (string.IsNullOrWhiteSpace(destinationZipPath))
            throw new ArgumentException("备份文件路径不能为空。", nameof(destinationZipPath));

        string? parent = Path.GetDirectoryName(destinationZipPath);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        string tempZip = destinationZipPath + ".tmp";
        if (File.Exists(tempZip)) File.Delete(tempZip);

        int dailyCount = 0;
        int visibilityCount = 0;
        bool includedSettings = false;

        using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
        {
            string metaPath = Path.Combine(dataDirectory, "store-meta.json");
            if (File.Exists(metaPath))
                archive.CreateEntryFromFile(metaPath, "store-meta.json", CompressionLevel.Optimal);

            string settingsPath = Path.Combine(dataDirectory, "settings.json");
            if (File.Exists(settingsPath))
            {
                archive.CreateEntryFromFile(settingsPath, "settings.json", CompressionLevel.Optimal);
                includedSettings = true;
            }

            foreach (string file in Directory.EnumerateFiles(dataDirectory, "????-??-??.json", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(file);
                if (!IsDateJsonFile(name)) continue;
                archive.CreateEntryFromFile(file, name, CompressionLevel.Optimal);
                dailyCount++;
            }

            string visDir = Path.Combine(dataDirectory, "visibility");
            if (Directory.Exists(visDir))
            {
                foreach (string file in Directory.EnumerateFiles(visDir, "????-??-??.json", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileName(file);
                    if (!IsDateJsonFile(name)) continue;
                    archive.CreateEntryFromFile(file, "visibility/" + name, CompressionLevel.Optimal);
                    visibilityCount++;
                }
            }

            var manifest = archive.CreateEntry("backup-manifest.json", CompressionLevel.Optimal);
            using var stream = manifest.Open();
            JsonSerializer.Serialize(stream, new
            {
                FormatVersion = 1,
                AppVersion = AppSettings.CurrentVersion,
                CreatedAt = DateTimeOffset.Now,
                DailyFiles = dailyCount,
                VisibilityFiles = visibilityCount,
                IncludedSettings = includedSettings
            }, new JsonSerializerOptions { WriteIndented = true });
        }

        if (File.Exists(destinationZipPath)) File.Replace(tempZip, destinationZipPath, null, ignoreMetadataErrors: true);
        else File.Move(tempZip, destinationZipPath);

        return new BackupResult(dailyCount, visibilityCount, includedSettings);
    }

    public static RestoreResult RestoreBackupZip(string sourceZipPath, string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(sourceZipPath) || !File.Exists(sourceZipPath))
            throw new FileNotFoundException("找不到指定的备份文件。", sourceZipPath);

        string fullDataDir = Path.GetFullPath(dataDirectory);
        Directory.CreateDirectory(fullDataDir);

        // First validate archive entries strictly before touching existing data.
        using var archive = ZipFile.OpenRead(sourceZipPath);
        var allowedEntries = archive.Entries.Where(e => IsAllowedRestoreEntry(e.FullName)).ToList();
        bool hasMeta = allowedEntries.Any(e => e.FullName.Equals("store-meta.json", StringComparison.OrdinalIgnoreCase));
        if (!hasMeta)
            throw new InvalidDataException("备份包无效：缺少 store-meta.json。原有数据未被修改。");

        // Snapshot current data files to a safety folder before replacing.
        string safetyDir = Path.Combine(fullDataDir, "pre-restore-" + DateTimeOffset.Now.ToString("yyyyMMddHHmmss"));
        Directory.CreateDirectory(safetyDir);
        CopyIfExists(Path.Combine(fullDataDir, "store-meta.json"), Path.Combine(safetyDir, "store-meta.json"));
        CopyIfExists(Path.Combine(fullDataDir, "settings.json"), Path.Combine(safetyDir, "settings.json"));
        foreach (string existing in Directory.EnumerateFiles(fullDataDir, "????-??-??.json", SearchOption.TopDirectoryOnly))
            CopyIfExists(existing, Path.Combine(safetyDir, Path.GetFileName(existing)));
        string existingVisDir = Path.Combine(fullDataDir, "visibility");
        if (Directory.Exists(existingVisDir))
        {
            string safetyVisDir = Path.Combine(safetyDir, "visibility");
            Directory.CreateDirectory(safetyVisDir);
            foreach (string existing in Directory.EnumerateFiles(existingVisDir, "????-??-??.json", SearchOption.TopDirectoryOnly))
                CopyIfExists(existing, Path.Combine(safetyVisDir, Path.GetFileName(existing)));
        }

        int restored = 0;
        string normalizedRoot = fullDataDir.EndsWith(Path.DirectorySeparatorChar) ? fullDataDir : fullDataDir + Path.DirectorySeparatorChar;
        foreach (var entry in allowedEntries)
        {
            string relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            string target = Path.GetFullPath(Path.Combine(fullDataDir, relative));
            if (!target.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("备份包包含非法路径：" + entry.FullName);

            using var entryStream = entry.Open();
            using var memory = new MemoryStream();
            entryStream.CopyTo(memory);
            AtomicFile.WriteAllBytes(target, memory.ToArray(), writeThrough: true);
            restored++;
        }

        AppLogger.Info("Backup", $"Restored {restored} files from backup; safety snapshot at {safetyDir}");
        return new RestoreResult(restored, safetyDir);
    }

    private static bool IsAllowedRestoreEntry(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Contains("..") || fullName.StartsWith("/") || fullName.StartsWith("\\"))
            return false;
        string normalized = fullName.Replace('\\', '/');
        if (normalized.Equals("store-meta.json", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("settings.json", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!normalized.Contains('/')) return IsDateJsonFile(normalized);
        if (normalized.StartsWith("visibility/", StringComparison.OrdinalIgnoreCase))
        {
            string rest = normalized.Substring("visibility/".Length);
            return !rest.Contains('/') && IsDateJsonFile(rest);
        }
        return false;
    }

    private static bool IsDateJsonFile(string name)
    {
        if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || name.Length != 15) return false;
        return DateTime.TryParseExact(name.Substring(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    private static void CopyIfExists(string source, string destination)
    {
        if (File.Exists(source)) File.Copy(source, destination, overwrite: true);
    }
}
