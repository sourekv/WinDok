using System.IO;
using System.Reflection;
using System.Text;

namespace WinDok.Services;

/// <summary>
/// Small diagnostic log next to settings.json (winDok.log): start, exit with its reason, and every
/// unhandled exception with its stack trace, so an unexpected close can be explained afterwards.
/// The file is cut back to its last part when it grows over 256 kB. Nothing is written unless the
/// user switches the log on (Settings menu); it is off by default.
/// </summary>
public static class AppLog
{
    private const long MaxBytes = 256 * 1024;
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "winDok.log");

    /// <summary>Set from the settings at start and by the Settings menu.</summary>
    public static bool Enabled { get; set; }

    public static void Write(string text)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                Trim();
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {text}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // logging must never break the app
        }
    }

    public static void Error(string where, Exception ex) => Write($"ERROR in {where}: {ex}");

    public static string Version =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    private static void Trim()
    {
        var info = new FileInfo(FilePath);
        if (!info.Exists || info.Length <= MaxBytes) return;
        var text = File.ReadAllText(FilePath, Encoding.UTF8);
        File.WriteAllText(FilePath, text[^(int)(MaxBytes / 2)..], Encoding.UTF8);
    }
}
