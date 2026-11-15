using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinDok.Fsapi;
using WinDok.Localization;
using WinDok.Services;

namespace WinDok.ViewModels;

/// <summary>Button of the source (mode) choice.</summary>
public sealed class ModeOption : ObservableObject
{
    private bool _isSelected;

    public ModeOption(RadioMode mode, ICommand select)
    {
        Mode = mode;
        SelectCommand = select;
    }

    public RadioMode Mode { get; }
    public string Display => Mode.Label;
    public ICommand SelectCommand { get; }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

public sealed record PresetEntry(RadioPreset Preset, ICommand SelectCommand, ICommand StoreCommand, ICommand DeleteCommand, bool CanDelete)
{
    /// <summary>The delete button: only on firmware with netRemote.nav.preset.delete, and not on empty slots.</summary>
    public bool ShowDelete => CanDelete && !Preset.IsEmpty;
    public string Number => Preset.Number.ToString();
    public string Name => Preset.IsEmpty ? L.EmptyPreset : Preset.Name;
    public bool IsEmpty => Preset.IsEmpty;
}

public sealed record NavEntry(NavItem Item, ICommand OpenCommand)
{
    public string Name => Item.Name;
    /// <summary>Folder or play glyph (Segoe Fluent Icons).</summary>
    public string Glyph => Item.IsFolder ? "" : "";
    public bool IsFolder => Item.IsFolder;
}

/// <summary>Clock settings chosen in the clock dialog (null = the radio has no such setting).</summary>
public sealed record ClockSettings(bool Is24Hour, long Source, int? UtcOffsetSeconds, bool? Dst);

public sealed class EqOption : ObservableObject
{
    private bool _isSelected;

    public EqOption(EqPreset preset) => Preset = preset;

    public EqPreset Preset { get; }
    public string Label => Preset.Label;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

/// <summary>
/// One radio: connection, state polled every 2 s while the radio is shown, and the commands of
/// the radio panel (power, source, playback, volume, EQ, presets, browsing).
/// </summary>
public sealed class RadioViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly HttpClient ArtHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

    private readonly Action _configChanged;
    private readonly DispatcherTimer _timer;
    private Radio? _radio;
    private RadioInfo? _info;
    private bool _connected, _connecting, _polling, _disposed;
    private bool _isOnline;
    private string? _error;
    private RadioStatus _status = new();
    private long _mode = -1;
    private int _volume, _volumeMax = 31;
    private DateTime _volumeHoldUntil;
    private string _artUri = "";
    private ImageSource? _artwork;
    private bool _browseTab;
    private bool _listLoading;
    private string? _listMessage;
    private readonly List<string> _navPath = new();
    private int _commandsRunning;
    private bool _canDeletePresets;
    private bool _hasClock;

    public RadioViewModel(RadioConfig config, Action configChanged)
    {
        Config = config;
        _configChanged = configChanged;
        _timer = new DispatcherTimer { Interval = PollInterval };
        _timer.Tick += async (_, _) => await TickAsync();

        PowerCommand = Command(() => Radio.SetPowerAsync(!_status.Power));
        PlayPauseCommand = new RelayCommand(_ => RunAsync(() => Radio.TogglePlayAsync(_status.State)),
            _ => _radio is not null && PlayEnabled);
        StopCommand = new RelayCommand(_ => RunAsync(() => Radio.ControlAsync(PlayCommand.Stop)),
            _ => _radio is not null && StopEnabled);
        NextCommand = Command(() => Radio.ControlAsync(PlayCommand.Next));
        PreviousCommand = Command(() => Radio.ControlAsync(PlayCommand.Previous));
        MuteCommand = Command(() => Radio.SetMuteAsync(!_status.Muted));
        SelectEqCommand = new RelayCommand(p => p is EqOption eq ? RunAsync(() => Radio.SetEqPresetAsync(eq.Preset.Key)) : Task.CompletedTask);
        ShowPresetsCommand = new RelayCommand(_ => SwitchTab(false));
        ShowBrowseCommand = new RelayCommand(_ => SwitchTab(true));
        ReloadListCommand = new RelayCommand(_ => LoadListAsync());
        SetSleepCommand = new RelayCommand(p => p is int minutes ? RunAsync(() => Radio.SetSleepAsync(minutes * 60)) : Task.CompletedTask,
            _ => _radio is not null);
        ClockCommand = new RelayCommand(_ => OpenClockAsync(), _ => _radio is not null && _hasClock);
        NavUpCommand = new RelayCommand(_ => NavigateAsync(() => Radio.GoUpAsync(), () => { if (_navPath.Count > 0) _navPath.RemoveAt(_navPath.Count - 1); }),
            _ => _navPath.Count > 0);
        NavHomeCommand = new RelayCommand(_ => NavigateAsync(() => Radio.GoToRootAsync(), () => _navPath.Clear()));
        L.LanguageChanged += OnLanguageChanged;
        _icon = RadioIcons.LoadCached(Config.Host);
        _ = RefreshIconAsync();
        _ = RefreshIdentityAsync();
    }

    /// <summary>Reads firmware and radio ID of every radio in the list (no session needed) for the details.</summary>
    private async Task RefreshIdentityAsync()
    {
        try
        {
            var (firmware, id) = await RadioDiscovery.ReadIdentityAsync(Config.ResolveFsapiUrl(), Config.Pin);
            if (_disposed) return;
            RememberIdentity(firmware, id);
        }
        catch (Exception)
        {
            // the radio is off or unreachable: keep what is remembered
        }
    }

    private void RememberIdentity(string? firmware, string? id)
    {
        var changed = false;
        if (firmware is { Length: > 0 } && firmware != Config.Firmware) { Config.Firmware = firmware; changed = true; }
        if (id is { Length: > 0 } && id != Config.RadioId) { Config.RadioId = id; changed = true; }
        if (!changed) return;
        _configChanged();
        OnPropertyChanged(nameof(Details));
    }

    private ImageSource? _icon;

    /// <summary>The radio's own picture (cached, refreshed from the radio at start), or null.</summary>
    public ImageSource? Icon { get => _icon; private set { if (Set(ref _icon, value)) OnPropertyChanged(nameof(HasIcon)); } }

    public bool HasIcon => _icon is not null;

    private async Task RefreshIconAsync()
    {
        try
        {
            if (await RadioIcons.RefreshAsync(Config.Host) is { } icon && !_disposed) Icon = icon;
        }
        catch (Exception)
        {
            // keep the cached picture (or the placeholder) when the radio cannot be reached
        }
    }

    public RadioConfig Config { get; }

    /// <summary>Shows the clock dialog (set by the main window); returns the chosen settings or null.</summary>
    public static Func<RadioClock, IReadOnlyList<ClockSource>, ClockSettings?>? ShowClockDialog { get; set; }

    /// <summary>Asks a yes/no question (set by the main window); without it nothing is overwritten.</summary>
    public static Func<string, bool>? Confirm { get; set; }

    /// <summary>Empties a preset slot after confirmation (firmware with netRemote.nav.preset.delete only).</summary>
    private async Task DeletePresetAsync(RadioPreset slot)
    {
        if (slot.IsEmpty || Confirm?.Invoke(L.ConfirmDeletePreset(slot.Number.ToString(), slot.Name)) != true) return;
        await RunAsync(() => Radio.DeletePresetAsync(slot.Key), poll: false);
        await LoadListAsync();
    }

    /// <summary>
    /// Stores the playing station into a preset slot; an occupied slot is overwritten only after
    /// confirmation. The radio needs a moment before the list shows the new name.
    /// </summary>
    private async Task StorePresetAsync(RadioPreset slot)
    {
        var station = _status.Name;
        if (station.Length == 0) return;
        if (!slot.IsEmpty && Confirm?.Invoke(L.ConfirmOverwritePreset(slot.Number.ToString(), slot.Name, station)) != true) return;
        await RunAsync(() => Radio.StorePresetAsync(slot.Key), poll: false);
        await Task.Delay(800);
        await LoadListAsync();
    }

    private Radio Radio => _radio ?? throw new InvalidOperationException("Not connected.");

    // ------------------------------------------------------------------ header

    public string Name => Config.Name is { Length: > 0 } n ? n : Config.RadioName is { Length: > 0 } r ? r : Config.Host;

    /// <summary>Connection state under the name (connecting / offline); null when connected.</summary>
    public string? Subtitle =>
        _connecting && !_connected ? L.Connecting
        : !_isOnline && _error is not null ? L.Offline
        : null;

    /// <summary>Technical details (address, firmware, radio ID, FSAPI URL) for the tooltips and the edit dialog.</summary>
    public string Details
    {
        get
        {
            var lines = new List<string> { $"{L.Get("DetailAddress")}: {Config.Host}" };
            if (Config.Firmware is { Length: > 0 } firmware) lines.Add($"{L.Get("DetailFirmware")}: {firmware}");
            if (Config.RadioId is { Length: > 0 } id) lines.Add($"{L.Get("DetailRadioId")}: {id}");
            lines.Add($"FSAPI: {Config.ResolveFsapiUrl()}");
            return string.Join(Environment.NewLine, lines);
        }
    }

    public bool IsOnline { get => _isOnline; private set { if (Set(ref _isOnline, value)) RaiseView(); } }

    /// <summary>Last error, shown under the header; cleared by the next successful request.</summary>
    public string? Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(Subtitle)); } }

    public bool Power => _status.Power;
    public bool ShowPlayer => _isOnline && _status.Power;
    public bool ShowStandby => _isOnline && !_status.Power;

    // ------------------------------------------------------------------ sources

    public ObservableCollection<ModeOption> Modes { get; } = new();

    public bool HasModes => Modes.Count > 0;

    // ------------------------------------------------------------------ now playing

    public string NowName => _status.Name.Length > 0 ? _status.Name : CurrentModeLabel;
    public string NowText => _status.Text;
    public string NowDetail => string.Join(" – ", new[] { _status.Artist, _status.Album }.Where(s => s.Length > 0));
    /// <summary>The playback state in words; the radio's own error text (play.errorStr) wins when it sends one.</summary>
    public string StateText => _status.ErrorText.Length > 0
        ? _status.ErrorText
        : L.PlayState(Enum.IsDefined(_status.State) ? _status.State : PlayState.Idle);
    public bool IsPlaying => _status.State is PlayState.Playing or PlayState.Buffering or PlayState.Rebuffering;
    /// <summary>Pause while something plays that can pause, otherwise play.</summary>
    public string PlayGlyph => IsPlaying && Can(PlayCaps.Pause) ? "" : "";

    // Transport buttons by netRemote.play.caps: the radio refuses what the source cannot do (a live
    // stream cannot pause, DAB can neither pause nor stop). Firmware without play.caps shows all.
    private PlayCaps? _caps;
    private bool Can(PlayCaps operation) => _caps is not { } caps || (caps & operation) == operation;

    // Play / pause and stop are always shown. A button the source cannot use now is disabled, and the
    // accent marks the one that makes sense: play when nothing plays, pause while a track plays,
    // stop while a live stream plays (it cannot pause).

    /// <summary>Play when nothing plays; pause while playing, where the source can pause.</summary>
    public bool PlayEnabled => !IsPlaying || Can(PlayCaps.Pause);
    public bool PlayAccent => PlayEnabled;

    /// <summary>Stop while something plays (or is paused) and the source can stop.</summary>
    public bool StopEnabled => Can(PlayCaps.Stop) && _status.State is not (PlayState.Stopped or PlayState.Idle);
    public bool StopAccent => StopEnabled && !PlayEnabled;
    public bool ShowNext => Can(PlayCaps.SkipNext);
    public bool ShowPrevious => Can(PlayCaps.SkipPrevious);
    public ImageSource? Artwork { get => _artwork; private set { if (Set(ref _artwork, value)) OnPropertyChanged(nameof(HasArtwork)); } }
    public bool HasArtwork => _artwork is not null;
    public bool HasProgress => _status.Duration > TimeSpan.Zero;
    public double ProgressMax => Math.Max(1, _status.Duration.TotalSeconds);
    public double Progress => Math.Min(_status.Position.TotalSeconds, ProgressMax);
    public string ProgressText => HasProgress ? $"{Time(_status.Position)} / {Time(_status.Duration)}" : "";

    private string CurrentModeLabel => Modes.FirstOrDefault(m => m.Mode.Key == _mode)?.Display ?? "";

    private static string Time(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    // ------------------------------------------------------------------ volume and EQ

    public int VolumeMax { get => _volumeMax; private set => Set(ref _volumeMax, value); }

    /// <summary>Bound to the slider (with a binding delay); setting it sends the volume to the radio.</summary>
    public int Volume
    {
        get => _volume;
        set
        {
            value = Math.Clamp(value, 0, VolumeMax);
            if (!Set(ref _volume, value)) return;
            _volumeHoldUntil = DateTime.UtcNow.AddSeconds(3);
            if (_radio is not null) _ = RunAsync(() => Radio.SetVolumeAsync(value), poll: false);
        }
    }

    public bool Muted => _status.Muted;
    public string MuteGlyph => _status.Muted ? "" : "";

    public ObservableCollection<EqOption> EqOptions { get; } = new();
    public bool HasEq => EqOptions.Count > 0;
    public string EqLabel => EqOptions.FirstOrDefault(e => e.Preset.Key == _status.EqPreset)?.Label ?? L.EqNone;

    // ------------------------------------------------------------------ sleep timer and clock

    /// <summary>The radio reports netRemote.sys.sleep.</summary>
    public bool HasSleep => _status.SleepSeconds >= 0;

    public bool SleepOn => _status.SleepSeconds > 0;

    /// <summary>"Off" or the minutes left, rounded up.</summary>
    public string SleepText => _status.SleepSeconds > 0 ? L.SleepMinutes((_status.SleepSeconds + 59) / 60) : L.SleepOff;

    /// <summary>Parameter: minutes (int), 0 switches the timer off.</summary>
    public ICommand SetSleepCommand { get; }

    /// <summary>The radio has netRemote.sys.clock.*.</summary>
    public bool HasClock => _hasClock;

    public ICommand ClockCommand { get; }

    /// <summary>Reads the clock, shows the dialog and sends only the settings that changed.</summary>
    private async Task OpenClockAsync()
    {
        if (_radio is null) return;
        RadioClock? clock;
        IReadOnlyList<ClockSource> sources;
        try
        {
            clock = await _radio.GetClockAsync();
            sources = await _radio.GetClockSourcesAsync();
        }
        catch (Exception ex)
        {
            Fail(ex);
            return;
        }
        if (clock is null || ShowClockDialog?.Invoke(clock, sources) is not { } chosen) return;
        await RunAsync(async () =>
        {
            if (chosen.Is24Hour != clock.Is24Hour) await Radio.SetClock24HourAsync(chosen.Is24Hour);
            if (chosen.Source >= 0 && chosen.Source != clock.Source) await Radio.SetClockSourceAsync(chosen.Source);
            if (chosen.UtcOffsetSeconds is { } offset && offset != clock.UtcOffsetSeconds) await Radio.SetUtcOffsetAsync(offset);
            if (chosen.Dst is { } dst && dst != clock.Dst) await Radio.SetDstAsync(dst);
        }, poll: false);
    }

    // ------------------------------------------------------------------ presets and browsing

    public ObservableCollection<PresetEntry> Presets { get; } = new();
    public ObservableCollection<NavEntry> NavItems { get; } = new();

    public bool ShowPresets => !_browseTab;
    public bool ShowBrowse => _browseTab;
    public bool ListLoading { get => _listLoading; private set => Set(ref _listLoading, value); }
    public string? ListMessage { get => _listMessage; private set => Set(ref _listMessage, value); }
    public string NavPathText => _navPath.Count == 0 ? L.NavTop : string.Join(" › ", _navPath);

    // ------------------------------------------------------------------ commands

    public ICommand PowerCommand { get; }
    public ICommand PlayPauseCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand PreviousCommand { get; }
    public ICommand MuteCommand { get; }
    public ICommand SelectEqCommand { get; }
    public ICommand ShowPresetsCommand { get; }
    public ICommand ShowBrowseCommand { get; }
    public ICommand ReloadListCommand { get; }
    public ICommand NavUpCommand { get; }
    public ICommand NavHomeCommand { get; }

    private RelayCommand Command(Func<Task> action) => new(_ => RunAsync(action), _ => _radio is not null);

    // ------------------------------------------------------------------ lifetime

    /// <summary>The radio is shown: connect and poll.</summary>
    public void Activate()
    {
        _timer.Start();
        _ = TickAsync();
    }

    /// <summary>Another radio is shown: stop polling.</summary>
    public void Deactivate() => _timer.Stop();

    private async Task TickAsync()
    {
        if (_disposed) return;
        if (!_connected) await ConnectAsync();
        else await PollAsync();
    }

    private async Task ConnectAsync()
    {
        if (_connecting) return;
        _connecting = true;
        OnPropertyChanged(nameof(Subtitle));
        try
        {
            _radio ??= new Radio(new FsapiClient(Config.ResolveFsapiUrl(), Config.Pin));
            _info = await _radio.GetInfoAsync();
            VolumeMax = Math.Max(1, _info.VolumeSteps - 1);
            if (_info.FriendlyName.Length > 0 && _info.FriendlyName != Config.RadioName)
            {
                Config.RadioName = _info.FriendlyName;
                _configChanged();
                OnPropertyChanged(nameof(Name));
            }
            RememberIdentity(_info.Version, _info.RadioId);

            var modes = await _radio.GetModesAsync();
            Modes.Clear();
            foreach (var m in modes.Where(m => m.Selectable))
                Modes.Add(new ModeOption(m, new RelayCommand(_ => SelectModeAsync(m.Key))));
            OnPropertyChanged(nameof(HasModes));

            EqOptions.Clear();
            try
            {
                foreach (var eq in await _radio.GetEqPresetsAsync()) EqOptions.Add(new EqOption(eq));
            }
            catch (FsapiException)
            {
                // No EQ presets on this radio: the EQ button stays hidden.
            }
            OnPropertyChanged(nameof(HasEq));

            _canDeletePresets = await _radio.SupportsPresetDeleteAsync();
            try
            {
                _hasClock = await _radio.GetClockAsync() is not null;
            }
            catch (FsapiException)
            {
                _hasClock = false; // no clock nodes: the clock button stays hidden
            }
            OnPropertyChanged(nameof(HasClock));

            _connected = true;
            _mode = -1;
            await PollAsync();
        }
        catch (Exception ex)
        {
            Fail(ex, offlineNow: true);
        }
        finally
        {
            _connecting = false;
            OnPropertyChanged(nameof(Subtitle));
            OnPropertyChanged(nameof(Details));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task PollAsync()
    {
        if (_polling || _radio is null) return;
        _polling = true;
        try
        {
            Apply(await _radio.GetStatusAsync());
            Succeeded();
            IsOnline = true;
            if (_commandsRunning == 0) Error = null;
        }
        catch (FsapiException ex) when (ex.HttpStatus is null)
        {
            // The radio answered but could not report its state (typically while it switches on or off):
            // keep the last state and try again at the next poll; this is not a refused command.
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            _polling = false;
        }
    }

    /// <summary>Connection failures in a row (no answer at all); reset by any successful request.</summary>
    private int _transportFailures;

    /// <summary>A radio counts as gone only after this many connection failures in a row.</summary>
    private const int TransportFailuresToGoOffline = 2;

    private void Succeeded() => _transportFailures = 0;

    private void Fail(Exception ex, bool offlineNow = false)
    {
        if (_disposed) return;
        // A refused command (FS_FAIL…) does not mean the radio is gone.
        if (ex is FsapiException { HttpStatus: null })
        {
            var refused = L.DescribeError(ex);
            if (refused != _error) AppLog.Write($"{Config.Host}: {ex.GetType().Name}: {ex.Message}");
            Error = refused;
            return;
        }
        // Some radios drop a single HTTP connection now and then (e.g. around pause / stop of a live
        // stream). One dropped connection must not hide the player; only repeated failures do.
        _transportFailures++;
        AppLog.Write($"{Config.Host}: {ex.GetType().Name} ({_transportFailures}x): {ex.GetBaseException().Message}");
        if (!offlineNow && _transportFailures < TransportFailuresToGoOffline && ex is not FsapiException) return;
        Error = L.DescribeError(ex);
        IsOnline = false;
    }

    private void Apply(RadioStatus s)
    {
        var modeChanged = s.Mode != _mode;
        var powerChanged = s.Power != _status.Power;
        var sourceSwitched = _mode >= 0 && (modeChanged || powerChanged); // not the first poll after connecting
        // While a station (re)buffers the radio reports no transport operations at all; keep the
        // buttons of the same source instead of letting them blink away.
        _caps = s.Caps is { } caps && (caps & PlayCaps.Transport) == 0 && !modeChanged && _caps is not null
                && s.State is PlayState.Buffering or PlayState.Rebuffering
            ? _caps
            : s.Caps;
        _status = s;
        _mode = s.Mode;

        foreach (var m in Modes) m.IsSelected = m.Mode.Key == s.Mode;
        foreach (var e in EqOptions) e.IsSelected = e.Preset.Key == s.EqPreset;
        if (DateTime.UtcNow > _volumeHoldUntil && _volume != s.Volume)
        {
            _volume = s.Volume;
            OnPropertyChanged(nameof(Volume));
        }
        RaiseView();
        _ = LoadArtworkAsync(s.GraphicUri);

        if ((modeChanged || powerChanged) && s.Power)
        {
            _navPath.Clear();
            _ = sourceSwitched ? LoadListAfterSourceChangeAsync() : LoadListAsync();
        }
    }

    /// <summary>
    /// How long the radio keeps answering with the old source's lists after a source change or power
    /// on. Hama DIR3600MBT V2.11 reports the new mode at once, but nav.presets returns the previous
    /// source's presets for 0.5–1.5 s (measured 15 Nov 2026).
    /// </summary>
    public static TimeSpan ListSettleDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Empties the list, shows it as loading, and loads it once the radio has settled.</summary>
    private async Task LoadListAfterSourceChangeAsync()
    {
        var version = ++_listVersion;
        Presets.Clear();
        NavItems.Clear();
        ListMessage = null;
        ListLoading = true;
        await Task.Delay(ListSettleDelay);
        if (_disposed || version != _listVersion) return; // a newer load (tab switch, reload) took over
        await LoadListAsync();
    }

    private void RaiseView()
    {
        foreach (var name in new[]
                 {
                     nameof(Power), nameof(ShowPlayer), nameof(ShowStandby), nameof(Subtitle), nameof(NowName), nameof(NowText),
                     nameof(NowDetail), nameof(StateText), nameof(IsPlaying), nameof(PlayGlyph), nameof(HasProgress),
                     nameof(ProgressMax), nameof(Progress), nameof(ProgressText), nameof(Muted), nameof(MuteGlyph), nameof(EqLabel),
                     nameof(HasSleep), nameof(SleepOn), nameof(SleepText),
                     nameof(PlayEnabled), nameof(PlayAccent), nameof(StopEnabled), nameof(StopAccent),
                     nameof(ShowNext), nameof(ShowPrevious),
                 })
            OnPropertyChanged(name);
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnLanguageChanged()
    {
        RaiseView();
        OnPropertyChanged(nameof(Details));
        OnPropertyChanged(nameof(NavPathText));
        _ = LoadListAsync();
    }

    // ------------------------------------------------------------------ actions

    /// <summary>Runs a command against the radio, shows a failure, then refreshes the state.</summary>
    private async Task RunAsync(Func<Task> action, bool poll = true)
    {
        if (_radio is null) return;
        _commandsRunning++;
        try
        {
            await action();
            Succeeded();
            Error = null;
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            _commandsRunning--;
        }
        if (poll) await PollAsync();
    }

    private Task SelectModeAsync(long key) => RunAsync(() => Radio.SetModeAsync(key));

    private Task SwitchTab(bool browse)
    {
        if (_browseTab == browse) return Task.CompletedTask;
        _browseTab = browse;
        OnPropertyChanged(nameof(ShowPresets));
        OnPropertyChanged(nameof(ShowBrowse));
        return LoadListAsync();
    }

    private int _listVersion;

    /// <summary>Loads the list of the open tab (presets or the current folder of the browser).</summary>
    public async Task LoadListAsync()
    {
        if (_radio is null || !_connected) return;
        var version = ++_listVersion;
        var browse = _browseTab;
        ListLoading = true;
        ListMessage = null;
        try
        {
            if (browse)
            {
                var items = await _radio.GetNavListAsync();
                if (version != _listVersion) return;
                NavItems.Clear();
                foreach (var item in items)
                    NavItems.Add(new NavEntry(item, new RelayCommand(_ => OpenNavAsync(item))));
                ListMessage = items.Count == 0 ? L.Get("NoNavItems") : null;
            }
            else
            {
                var presets = await _radio.GetPresetsAsync();
                if (version != _listVersion) return;
                Presets.Clear();
                foreach (var p in presets)
                    Presets.Add(new PresetEntry(p,
                        new RelayCommand(_ => RunAsync(() => Radio.SelectPresetAsync(p.Key)), _ => !p.IsEmpty),
                        new RelayCommand(_ => StorePresetAsync(p), _ => _status.Name.Length > 0),
                        new RelayCommand(_ => DeletePresetAsync(p)),
                        _canDeletePresets));
                ListMessage = presets.Count == 0 ? L.Get("NoPresets") : null;
            }
        }
        catch (Exception ex)
        {
            if (version != _listVersion) return;
            if (browse) NavItems.Clear(); else Presets.Clear();
            // A source without presets or browsing answers with an FSAPI error; that is not a failure.
            ListMessage = ex is FsapiException { HttpStatus: null }
                ? L.Get(browse ? "NoNavItems" : "NoPresets")
                : L.DescribeError(ex);
        }
        finally
        {
            if (version == _listVersion) ListLoading = false;
            OnPropertyChanged(nameof(NavPathText));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private Task OpenNavAsync(NavItem item) =>
        item.IsFolder
            ? NavigateAsync(() => Radio.OpenFolderAsync(item.Key), () => _navPath.Add(item.Name))
            : RunAsync(() => Radio.PlayItemAsync(item.Key));

    private async Task NavigateAsync(Func<Task> action, Action onSuccess)
    {
        if (_radio is null) return;
        ListLoading = true;
        try
        {
            await action();
            Succeeded();
            onSuccess();
            Error = null;
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        await LoadListAsync();
    }

    // ------------------------------------------------------------------ artwork

    private async Task LoadArtworkAsync(string uri)
    {
        if (uri == _artUri) return;
        _artUri = uri;
        if (uri.Length == 0 || !Uri.TryCreate(uri, UriKind.Absolute, out var url))
        {
            Artwork = null;
            return;
        }
        try
        {
            var bytes = await ArtHttp.GetByteArrayAsync(url);
            if (uri != _artUri) return;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 320;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            Artwork = image;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException or IOException or InvalidOperationException or ArgumentException)
        {
            if (uri == _artUri) Artwork = null;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _listVersion++;
        _timer.Stop();
        L.LanguageChanged -= OnLanguageChanged;
        _radio?.Dispose();
        _radio = null;
    }
}
