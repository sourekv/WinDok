using System.ComponentModel;
using System.Globalization;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Data;
using System.Windows.Markup;

namespace WinDok.Localization;

/// <summary>One entry of Languages/languages.json.</summary>
public sealed record LanguageInfo(string Code, string Name);

/// <summary>
/// User-facing texts. The list of languages is in Languages/languages.json, the texts of each
/// language in Languages/&lt;code&gt;.json (flat "key": "text" objects, placeholders as {name}).
/// The JSON files are embedded in the exe.
///
/// XAML uses <c>{loc:T Key}</c>, which binds to <see cref="Loc"/> and updates live when
/// <see cref="Current"/> changes. Code uses the typed members below; each member is one key
/// (the member name unless stated otherwise). View models listen to <see cref="LanguageChanged"/>
/// to re-raise texts they compose themselves.
/// </summary>
public static class L
{
    private const string ResourcePrefix = "WinDok.Languages.";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record LanguageList(string Fallback, List<LanguageInfo> Languages);

    private static readonly LanguageList List = ReadResource<LanguageList>("languages.json");

    private static string _current = List.Fallback;
    private static IReadOnlyDictionary<string, string> _texts = LoadDictionary(List.Fallback);

    /// <summary>Raised on the UI thread after <see cref="Current"/> changed.</summary>
    public static event Action? LanguageChanged;

    /// <summary>Supported languages in display order.</summary>
    public static IReadOnlyList<LanguageInfo> Languages => List.Languages;

    /// <summary>Language used when the Windows UI language is not supported.</summary>
    public static string FallbackCode => List.Fallback;

    /// <summary>Code of the active language, e.g. "cs".</summary>
    public static string Current
    {
        get => _current;
        set
        {
            if (!IsSupported(value))
                throw new ArgumentException($"Unsupported language '{value}'.", nameof(value));
            if (value == _current) return;
            _texts = LoadDictionary(value);
            _current = value;
            Loc.Instance.Refresh();
            LanguageChanged?.Invoke();
        }
    }

    public static bool IsSupported(string? code) => List.Languages.Any(l => l.Code == code);

    /// <summary>The saved code if supported, otherwise the Windows UI language if supported, otherwise the fallback.</summary>
    public static string Resolve(string? savedCode)
    {
        if (IsSupported(savedCode))
            return savedCode!;
        return SystemLanguage;
    }

    /// <summary>The Windows UI language if supported, otherwise the fallback.</summary>
    public static string SystemLanguage
    {
        get
        {
            var windows = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName;
            var user = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return IsSupported(user) ? user : IsSupported(windows) ? windows : List.Fallback;
        }
    }

    /// <summary>Loads the dictionary of one language.</summary>
    public static IReadOnlyDictionary<string, string> LoadDictionary(string code) =>
        ReadResource<Dictionary<string, string>>(code + ".json");

    private static T ReadResource<T>(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourcePrefix + name)
            ?? throw new InvalidOperationException($"Missing embedded resource {ResourcePrefix}{name}.");
        return JsonSerializer.Deserialize<T>(stream, JsonOptions)
            ?? throw new InvalidOperationException($"Empty resource {name}.");
    }

    /// <summary>Text for a key; a missing key shows as [key] so it is easy to spot.</summary>
    public static string Get(string key) => _texts.TryGetValue(key, out var text) ? text : $"[{key}]";

    private static string Text([CallerMemberName] string key = "") => Get(key);

    /// <summary>Text with {placeholder} values filled in.</summary>
    private static string Format(string key, params (string Name, object? Value)[] values)
    {
        var text = Get(key);
        foreach (var (name, value) in values)
            text = text.Replace("{" + name + "}", Convert.ToString(value, CultureInfo.CurrentCulture));
        return text;
    }


    // ------------------------------------------------------------ main window

    /// <summary>"Follow Windows" menu item showing what Windows currently resolves to.</summary>
    public static string FollowWindowsAs(string current) => Format(nameof(FollowWindowsAs), ("current", current));
    public static string ThemeLight => Text();
    public static string ThemeDark => Text();
    public static string ErrorCaption => Text();
    public static string SaveFailed(string message) => Format(nameof(SaveFailed), ("message", message));
    public static string ConfirmRemove(string name) => Format(nameof(ConfirmRemove), ("name", name));
    public static string StatusScanning => Text();
    public static string ScanFound(int found, int fresh) => Format(nameof(ScanFound), ("found", found), ("new", fresh));
    public static string ScanNothing => Text();
    public static string ScanFailed(string message) => Format(nameof(ScanFailed), ("message", message));
    public static string UpdateChecking => Text();
    public static string UpdateNone(string current) => Format(nameof(UpdateNone), ("current", current));
    public static string UpdateAvailable(string latest, string current) => Format(nameof(UpdateAvailable), ("latest", latest), ("current", current));
    public static string UpdateFailed => Text();

    // ------------------------------------------------------------ radio panel

    public static string Connecting => Text();
    public static string Offline => Text();
    public static string NavTop => Text();
    public static string EqNone => Text();
    public static string EmptyPreset => Text();
    public static string ConfirmDeletePreset(string number, string name) =>
        Format(nameof(ConfirmDeletePreset), ("number", number), ("name", name));
    public static string ConfirmOverwritePreset(string number, string name, string station) =>
        Format(nameof(ConfirmOverwritePreset), ("number", number), ("name", name), ("station", station));

    public static string SleepOff => Text();
    public static string SleepTurnOff => Text();
    public static string SleepMinutes(int minutes) => Format(nameof(SleepMinutes), ("minutes", minutes));

    /// <summary>Key ClockSource.&lt;id&gt; (DAB, FM, NETWORK, NO_UPDATE); an unknown source shows its id.</summary>
    public static string ClockSourceName(string id) => _texts.TryGetValue("ClockSource." + id, out var text) ? text : id;

    /// <summary>Key Play.&lt;state&gt;.</summary>
    public static string PlayState(Fsapi.PlayState state) => Get("Play." + state);

    // ------------------------------------------------------------ errors

    public static string ErrNotResponding => Text();
    public static string ErrCannotConnect => Text();
    public static string ErrWrongPin => Text();
    public static string ErrHttpStatus(int code) => Format(nameof(ErrHttpStatus), ("code", code));
    public static string ErrInvalidResponse => Text();
    public static string ErrRefused => Text();
    public static string ErrBusy => Text();
    public static string ErrOther(string message) => Format(nameof(ErrOther), ("message", message));

    /// <summary>Short, localized description of a failed radio request.</summary>
    public static string DescribeError(Exception ex) => ex switch
    {
        Fsapi.FsapiException { IsWrongPin: true } => ErrWrongPin,
        Fsapi.FsapiException { HttpStatus: { } code } => ErrHttpStatus((int)code),
        Fsapi.FsapiException { Status: Fsapi.FsapiStatus.PacketBad } => ErrInvalidResponse,
        Fsapi.FsapiException { Status: Fsapi.FsapiStatus.NodeBlocked or Fsapi.FsapiStatus.Timeout } => ErrBusy,
        Fsapi.FsapiException => ErrRefused,
        TaskCanceledException or TimeoutException => ErrNotResponding,
        HttpRequestException => ErrCannotConnect,
        System.Xml.XmlException => ErrInvalidResponse,
        _ => ErrOther(ex.Message),
    };

    // ------------------------------------------------------------ radio dialog

    public static string DialogAddTitle => Text();
    public static string DialogEditTitle => Text();
    public static string Checking => Text();
    public static string ErrHostRequired => Text();
    public static string ErrNotFsapi(string host) => Format(nameof(ErrNotFsapi), ("host", host));
}

/// <summary>Indexer source for XAML bindings: <c>{Binding [Key], Source={x:Static loc:Loc.Instance}}</c>.</summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    public string this[string key] => L.Get(key);

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Binding.IndexerName));
}

/// <summary>XAML shortcut for a live localized text: <c>Text="{loc:T Key}"</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class T : MarkupExtension
{
    public T() { }
    public T(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
