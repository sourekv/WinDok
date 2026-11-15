using System.IO;
using System.Text.Json;

namespace WinDok.Services;

/// <summary>One saved radio.</summary>
public sealed class RadioConfig
{
    /// <summary>What the user typed or discovery found: IP or host name, optionally with :port.</summary>
    public string Host { get; set; } = "";

    /// <summary>FSAPI URL reported by the radio (/devices), or null to derive it from <see cref="Host"/>.</summary>
    public string? FsapiUrl { get; set; }

    /// <summary>Name chosen by the user; empty means the radio's own name.</summary>
    public string? Name { get; set; }

    /// <summary>Last name reported by the radio, shown while it is offline.</summary>
    public string? RadioName { get; set; }

    /// <summary>Last firmware version and radio ID reported by the radio, for the details while it is not connected.</summary>
    public string? Firmware { get; set; }
    public string? RadioId { get; set; }

    public string Pin { get; set; } = Fsapi.FsapiClient.DefaultPin;

    public Uri ResolveFsapiUrl() =>
        FsapiUrl is { Length: > 0 } && Uri.TryCreate(FsapiUrl, UriKind.Absolute, out var url) ? url : Fsapi.FsapiClient.UrlFromHost(Host);
}

/// <summary>Preferences and the radio list in %APPDATA%\WinDok\settings.json.</summary>
public class AppSettings
{
    /// <summary>Language code chosen by the user, or null to follow the Windows language.</summary>
    public string? Language { get; set; }

    /// <summary>"light" or "dark" chosen by the user, or null to follow the Windows app mode.</summary>
    public string? Theme { get; set; }

    /// <summary>Whether the diagnostic log (winDok.log) is written; off by default.</summary>
    public bool Logging { get; set; }

    public List<RadioConfig> Radios { get; set; } = new();

    /// <summary>Host of the radio selected when the app was closed.</summary>
    public string? SelectedHost { get; set; }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>WINDOK_SETTINGS overrides the file (tests, demos); otherwise %APPDATA%\WinDok\settings.json.</summary>
    public static string FilePath { get; } = Environment.GetEnvironmentVariable("WINDOK_SETTINGS") is { Length: > 0 } custom
        ? Path.GetFullPath(custom)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinDok", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new()
                : new();
        }
        catch
        {
            return new(); // a broken file just means defaults
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
