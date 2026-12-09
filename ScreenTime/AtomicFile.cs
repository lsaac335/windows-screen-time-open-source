using System;
using System.IO;
using System.Text;
using System.Threading;

namespace ScreenTime;

/// <summary>
/// Durable atomic file writes with brief bounded retry for transient AV / sync-client locks.
/// </summary>
public static class AtomicFile
{
    private const int DefaultMaxAttempts = 4;

    public static void WriteAllBytes(string path, byte[] bytes, bool writeThrough = true, int maxAttempts = DefaultMaxAttempts)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("路径不能为空。", nameof(path));
        if (bytes == null) throw new ArgumentNullException(nameof(bytes));
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = path + ".tmp";

        RetryTransient(() =>
        {
            var options = writeThrough ? FileOptions.WriteThrough : FileOptions.None;
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, options))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(writeThrough);
            }
            if (File.Exists(path)) File.Replace(temp, path, null, ignoreMetadataErrors: true);
            else File.Move(temp, path);
        }, maxAttempts);
    }

    public static void WriteAllText(string path, string content, Encoding? encoding = null, bool writeThrough = true, int maxAttempts = DefaultMaxAttempts)
    {
        byte[] bytes = (encoding ?? new UTF8Encoding(false)).GetBytes(content ?? "");
        WriteAllBytes(path, bytes, writeThrough, maxAttempts);
    }

    /// <summary>
    /// Moves a corrupted file to a timestamped .corrupt.* sibling without deleting original evidence.
    /// </summary>
    public static string Quarantine(string path)
    {
        string stamp = DateTimeOffset.Now.ToString("yyyyMMddHHmmss");
        string candidate = $"{path}.corrupt.{stamp}";
        for (int index = 1; File.Exists(candidate); index++)
            candidate = $"{path}.corrupt.{stamp}.{index}";
        RetryTransient(() => File.Move(path, candidate), DefaultMaxAttempts);
        return candidate;
    }

    private static void RetryTransient(Action operation, int maxAttempts)
    {
        int attempts = Math.Max(1, maxAttempts);
        int delayMs = 40;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                operation();
                return;
            }
            catch (Exception ex) when (attempt < attempts && IsTransientLock(ex))
            {
                Thread.Sleep(delayMs);
                delayMs = Math.Min(delayMs * 2, 250);
            }
        }
    }

    private static bool IsTransientLock(Exception ex)
    {
        if (ex is UnauthorizedAccessException) return true;
        if (ex is not IOException io) return false;
        // ERROR_SHARING_VIOLATION (0x20), ERROR_LOCK_VIOLATION (0x21), ERROR_ACCESS_DENIED (0x05)
        int code = io.HResult & 0xFFFF;
        return code is 0x20 or 0x21 or 0x05;
    }
}
