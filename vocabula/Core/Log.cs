using System.Text;

namespace Vocabula.Core;

/// <summary>
/// A plain text log, one file a day in %LocalAppData%\Vocabula\Logs, kept for 14 days.  Thread-safe.  Never write
/// secrets or the content of termbases here: names of files and counts are enough to diagnose a problem.
/// </summary>
public static class Log
{
    private const int KeepDays = 14;
    private static readonly object Gate = new();
    private static string? _folder;

    /// <summary>Screenshot mode turns logging off, so check pictures leave nothing behind.</summary>
    public static bool Enabled { get; set; } = true;

    public static string Folder => _folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vocabula", "Logs");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : message + Environment.NewLine + ex);

    /// <summary>Removes log files older than the keeping period; called once at start-up.</summary>
    public static void Prune()
    {
        if (!Enabled) return;
        try
        {
            if (!Directory.Exists(Folder)) return;
            var cutoff = DateTime.Now.AddDays(-KeepDays);
            foreach (var file in Directory.EnumerateFiles(Folder, "vocabula-*.log"))
                if (File.GetLastWriteTime(file) < cutoff) File.Delete(file);
        }
        catch (Exception)
        {
            // Old logs that can't be removed are left for next time.
        }
    }

    private static void Write(string level, string message)
    {
        if (!Enabled) return;
        try
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level,-5} {message}{Environment.NewLine}";
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(Path.Combine(Folder, $"vocabula-{DateTime.Now:yyyyMMdd}.log"), line, Encoding.UTF8);
            }
        }
        catch (Exception)
        {
            // Logging must never stop the program.
        }
    }
}
