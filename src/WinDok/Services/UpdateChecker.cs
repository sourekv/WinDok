using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace WinDok.Services;

/// <summary>
/// Compares the running version with the latest release on GitHub. Runs only when the user asks for it;
/// nothing is downloaded or installed and no data about the user or the radios is sent.
/// </summary>
public static class UpdateChecker
{
    /// <summary>Page of the latest release, opened in the browser. Fixed, never taken from the response.</summary>
    public const string ReleasePage = "https://github.com/sourekv/WinDok/releases/latest";

    private const string LatestApi = "https://api.github.com/repos/sourekv/WinDok/releases/latest";

    /// <summary>Version of the running app (major.minor.patch).</summary>
    public static Version Current { get; } = Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));

    /// <summary>Version of the latest published release. Throws when GitHub cannot be reached or the answer makes no sense.</summary>
    public static async Task<Version> GetLatestAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("WinDok"); // GitHub refuses requests without one
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return ParseRelease(await http.GetStringAsync(LatestApi));
    }

    /// <summary>Reads the version from the GitHub "latest release" JSON (<c>tag_name</c>, e.g. "v0.9.0").</summary>
    public static Version ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind == JsonValueKind.Object &&
            doc.RootElement.TryGetProperty("tag_name", out var tag) && tag.ValueKind == JsonValueKind.String &&
            Version.TryParse(tag.GetString()!.TrimStart('v', 'V'), out var version))
            return Normalize(version);
        throw new FormatException("No version in the release data.");
    }

    /// <summary>Always three parts, so that 0.9, 0.9.0 and 0.9.0.0 are equal.</summary>
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
}
