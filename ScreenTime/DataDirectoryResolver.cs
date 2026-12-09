using System;
using System.IO;

namespace ScreenTime;

/// <summary>
/// Resolves the storage directory cleanly for explicit CLI overrides, portable folders,
/// and standard per-machine installations (e.g. Program Files where BaseDirectory is read-only).
/// </summary>
public static class DataDirectoryResolver
{
    public enum StorageMode { Explicit, Portable, LocalAppData }

    public sealed record Resolution(string DirectoryPath, StorageMode Mode);

    public static Resolution Resolve(string? explicitDirectory, string? baseDirectory = null, string? localAppData = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitDirectory))
            return new Resolution(Path.GetFullPath(explicitDirectory), StorageMode.Explicit);

        string appDir = Path.GetFullPath(string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory);
        string portableData = Path.Combine(appDir, "data");
        bool portableFlag = File.Exists(Path.Combine(appDir, "portable.flag"));
        bool hasExistingPortableData = Directory.Exists(portableData);
        bool inProgramFiles = IsUnderProgramFiles(appDir);

        // Preserve existing portable deployments seamlessly; also allow new portable folders when writable and not in Program Files.
        if (portableFlag || (hasExistingPortableData && CanWriteDirectory(portableData)) || (!inProgramFiles && CanWriteDirectory(appDir)))
            return new Resolution(portableData, StorageMode.Portable);

        string localRoot = string.IsNullOrWhiteSpace(localAppData)
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : localAppData;
        if (string.IsNullOrWhiteSpace(localRoot))
            return new Resolution(portableData, StorageMode.Portable);

        return new Resolution(Path.GetFullPath(Path.Combine(localRoot, "ScreenTime", "data")), StorageMode.LocalAppData);
    }

    private static bool IsUnderProgramFiles(string directory)
    {
        string normalized = EnsureTrailingSeparator(directory);
        foreach (var special in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            string root = Environment.GetFolderPath(special);
            if (!string.IsNullOrEmpty(root) && normalized.StartsWith(EnsureTrailingSeparator(Path.GetFullPath(root)), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

    private static bool CanWriteDirectory(string directory)
    {
        try
        {
            if (!Directory.Exists(directory)) return false;
            string probe = Path.Combine(directory, ".write-probe-" + Guid.NewGuid().ToString("N"));
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
                stream.WriteByte(0);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return false;
        }
    }
}
