namespace WinDok.Fsapi;

/// <summary>FSAPI node names used by the app.</summary>
public static class Nodes
{
    public const string FriendlyName = "netRemote.sys.info.friendlyName";
    public const string Version = "netRemote.sys.info.version";
    public const string RadioId = "netRemote.sys.info.radioId";
    public const string Power = "netRemote.sys.power";
    public const string Mode = "netRemote.sys.mode";
    public const string ValidModes = "netRemote.sys.caps.validModes";
    public const string Volume = "netRemote.sys.audio.volume";
    public const string VolumeSteps = "netRemote.sys.caps.volumeSteps";
    public const string Mute = "netRemote.sys.audio.mute";
    public const string EqPreset = "netRemote.sys.audio.eqPreset";
    public const string EqPresets = "netRemote.sys.caps.eqPresets";

    public const string PlayStatus = "netRemote.play.status";
    public const string PlayControl = "netRemote.play.control";
    public const string PlayCaps = "netRemote.play.caps";
    public const string PlayErrorText = "netRemote.play.errorStr";
    public const string PlayPosition = "netRemote.play.position";
    public const string InfoName = "netRemote.play.info.name";
    public const string InfoText = "netRemote.play.info.text";
    public const string InfoArtist = "netRemote.play.info.artist";
    public const string InfoAlbum = "netRemote.play.info.album";
    public const string InfoGraphic = "netRemote.play.info.graphicUri";
    public const string InfoDuration = "netRemote.play.info.duration";

    public const string NavState = "netRemote.nav.state";
    public const string NavStatus = "netRemote.nav.status";
    public const string NavList = "netRemote.nav.list";
    public const string NavDepth = "netRemote.nav.depth";
    public const string NavNavigate = "netRemote.nav.action.navigate";
    public const string NavSelectItem = "netRemote.nav.action.selectItem";
    public const string Presets = "netRemote.nav.presets";
    public const string SelectPreset = "netRemote.nav.action.selectPreset";
    public const string AddPreset = "netRemote.play.addPreset";
    public const string DeletePreset = "netRemote.nav.preset.delete";

    public const string Sleep = "netRemote.sys.sleep";
    public const string ClockTime = "netRemote.sys.clock.localTime";
    public const string ClockDate = "netRemote.sys.clock.localDate";
    public const string ClockMode = "netRemote.sys.clock.mode";
    public const string ClockSource = "netRemote.sys.clock.source";
    public const string ClockSources = "netRemote.sys.caps.clockSourceList";
    public const string ClockUtcOffset = "netRemote.sys.clock.utcOffset";
    public const string ClockDst = "netRemote.sys.clock.dst";
}

/// <summary>netRemote.play.status</summary>
public enum PlayState
{
    Idle = 0,
    Buffering = 1,
    Playing = 2,
    Paused = 3,
    Rebuffering = 4,
    Error = 5,
    Stopped = 6,
}

/// <summary>
/// netRemote.play.caps: what the current source and station allow, one bit per operation. The bit
/// order comes from the vendor's phone app (NodePlayCaps.Operation, bit = 1 &lt;&lt; ordinal). Measured on
/// Hama DIR3600MBT (FS2026 V2.11): a live internet stream reports Stop | AddPreset (2050), DAB SkipNext | SkipPrevious |
/// AddPreset (2060), and the radio refuses the operations that are missing.
/// </summary>
[Flags]
public enum PlayCaps : long
{
    None = 0,
    Pause = 1 << 0,
    Stop = 1 << 1,
    SkipNext = 1 << 2,
    SkipPrevious = 1 << 3,
    FastForward = 1 << 4,
    Rewind = 1 << 5,
    Shuffle = 1 << 6,
    Repeat = 1 << 7,
    Seek = 1 << 8,
    ApplyFeedback = 1 << 9,
    Scrobbling = 1 << 10,
    AddPreset = 1 << 11,
    ThumbsUp = 1 << 12,
    ThumbsDown = 1 << 13,
    SkipForward = 1 << 14,
    SkipBackward = 1 << 15,
    RepeatOne = 1 << 16,

    /// <summary>The operations of the transport buttons (pause, stop, next, previous).</summary>
    Transport = Pause | Stop | SkipNext | SkipPrevious,
}

/// <summary>Values of netRemote.play.control.</summary>
public enum PlayCommand
{
    Stop = 0,
    Play = 1,
    Pause = 2,
    Next = 3,
    Previous = 4,
}

/// <summary>One entry of netRemote.sys.caps.validModes; <see cref="Key"/> is the value of netRemote.sys.mode.</summary>
public sealed record RadioMode(long Key, string Id, string Label, bool Selectable);

public sealed record RadioPreset(long Key, string Name)
{
    /// <summary>Number shown to the user (presets are numbered from 1 on the radio).</summary>
    public long Number => Key + 1;
    public bool IsEmpty => string.IsNullOrWhiteSpace(Name);
}

/// <summary>Kind of an entry of netRemote.nav.list (field "type").</summary>
public enum NavItemType
{
    Directory = 0,
    PlayableItem = 1,
    SearchDirectory = 2,
    Unknown = 3,
    FormItem = 4,
    MessageItem = 5,
    AmazonLogin = 6,
    FetchErrItem = 7,
}

public sealed record NavItem(long Key, string Name, NavItemType Type)
{
    public bool IsFolder => Type is NavItemType.Directory or NavItemType.SearchDirectory;
}

public sealed record EqPreset(long Key, string Label);

/// <summary>Live state read every few seconds.</summary>
public sealed record RadioStatus
{
    public bool Power { get; init; }
    public long Mode { get; init; } = -1;
    public int Volume { get; init; }
    public bool Muted { get; init; }
    public PlayState State { get; init; }
    public string Name { get; init; } = "";
    public string Text { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public string GraphicUri { get; init; } = "";
    public TimeSpan Duration { get; init; }
    public TimeSpan Position { get; init; }
    public long EqPreset { get; init; } = -1;

    /// <summary>Seconds until the sleep timer puts the radio into standby; 0 = off, -1 = no sleep timer.</summary>
    public int SleepSeconds { get; init; } = -1;

    /// <summary>netRemote.play.caps, or null when the firmware does not report it (then assume everything).</summary>
    public PlayCaps? Caps { get; init; }

    /// <summary>netRemote.play.errorStr: the radio's own description of a playback problem, usually empty.</summary>
    public string ErrorText { get; init; } = "";

    public bool Can(PlayCaps operation) => Caps is not { } caps || (caps & operation) == operation;
}

/// <summary>One entry of netRemote.sys.caps.clockSourceList (DAB, FM, NETWORK, NO_UPDATE…).</summary>
public sealed record ClockSource(long Key, string Id);

/// <summary>Clock of the radio (netRemote.sys.clock.*).</summary>
public sealed record RadioClock
{
    /// <summary>Local date and time of the radio, or null when it did not report a valid one.</summary>
    public DateTime? LocalTime { get; init; }

    /// <summary>netRemote.sys.clock.mode: 1 = 24-hour, 0 = 12-hour display.</summary>
    public bool Is24Hour { get; init; } = true;

    /// <summary>Key of the time source (see <see cref="ClockSource"/>), -1 when unknown.</summary>
    public long Source { get; init; } = -1;

    /// <summary>Offset of the radio's time zone from UTC in seconds, or null when the radio has no such setting.</summary>
    public int? UtcOffsetSeconds { get; init; }

    /// <summary>Daylight saving time (one hour added), or null when the radio has no such setting.</summary>
    public bool? Dst { get; init; }
}

public sealed record RadioInfo(string FriendlyName, string Version, string RadioId, int VolumeSteps);

/// <summary>
/// Typed operations on one radio on top of <see cref="FsapiClient"/>: power, modes, volume,
/// playback, presets and browsing (netRemote.nav.*).
/// </summary>
public sealed class Radio : IDisposable
{
    private static readonly string[] StatusNodes =
    {
        Nodes.Power, Nodes.Mode, Nodes.Volume, Nodes.Mute, Nodes.PlayStatus,
        Nodes.InfoName, Nodes.InfoText, Nodes.InfoArtist, Nodes.InfoAlbum, Nodes.InfoGraphic,
        Nodes.InfoDuration, Nodes.PlayPosition, Nodes.EqPreset, Nodes.Sleep, Nodes.PlayCaps, Nodes.PlayErrorText,
    };

    private static readonly string[] ClockNodes =
    {
        Nodes.ClockTime, Nodes.ClockDate, Nodes.ClockMode, Nodes.ClockSource, Nodes.ClockUtcOffset, Nodes.ClockDst,
    };

    /// <summary>Mode in which navigation was last switched on (it switches off on every mode change).</summary>
    private long? _navMode;

    public Radio(FsapiClient client) => Client = client;

    public Radio(string host, string pin = FsapiClient.DefaultPin) : this(new FsapiClient(FsapiClient.UrlFromHost(host), pin)) { }

    public FsapiClient Client { get; }

    /// <summary>Delay between polls of netRemote.nav.status while the radio loads a folder.</summary>
    public TimeSpan NavPollInterval { get; set; } = TimeSpan.FromMilliseconds(300);

    public TimeSpan NavTimeout { get; set; } = TimeSpan.FromSeconds(15);

    public async Task<RadioInfo> GetInfoAsync(CancellationToken ct = default)
    {
        var v = await Client.GetMultipleAsync(new[] { Nodes.FriendlyName, Nodes.Version, Nodes.RadioId, Nodes.VolumeSteps }, ct).ConfigureAwait(false);
        if (!v.ContainsKey(Nodes.FriendlyName))
            v = new Dictionary<string, FsapiValue>(v) { [Nodes.FriendlyName] = await Client.GetAsync(Nodes.FriendlyName, ct).ConfigureAwait(false) };
        var steps = (int)Get(v, Nodes.VolumeSteps).Number;
        return new RadioInfo(Get(v, Nodes.FriendlyName).Text, Get(v, Nodes.Version).Text, Get(v, Nodes.RadioId).Text,
            steps > 1 ? steps : 21);
    }

    public async Task<RadioStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var v = await Client.GetMultipleAsync(StatusNodes, ct).ConfigureAwait(false);
        if (!v.ContainsKey(Nodes.Power))
            throw new FsapiException("The radio did not report its power state.", FsapiStatus.Unknown, Nodes.Power);
        return new RadioStatus
        {
            Power = Get(v, Nodes.Power).Flag,
            Mode = v.TryGetValue(Nodes.Mode, out var mode) ? mode.Number : -1,
            Volume = (int)Get(v, Nodes.Volume).Number,
            Muted = Get(v, Nodes.Mute).Flag,
            State = (PlayState)Get(v, Nodes.PlayStatus).Number,
            Name = Get(v, Nodes.InfoName).Text.Trim(),
            Text = Get(v, Nodes.InfoText).Text.Trim(),
            Artist = Get(v, Nodes.InfoArtist).Text.Trim(),
            Album = Get(v, Nodes.InfoAlbum).Text.Trim(),
            GraphicUri = Get(v, Nodes.InfoGraphic).Text.Trim(),
            Duration = TimeSpan.FromMilliseconds(Get(v, Nodes.InfoDuration).Number),
            Position = TimeSpan.FromMilliseconds(Get(v, Nodes.PlayPosition).Number),
            EqPreset = v.TryGetValue(Nodes.EqPreset, out var eq) ? eq.Number : -1,
            SleepSeconds = v.TryGetValue(Nodes.Sleep, out var sleep) ? (int)Math.Max(0, sleep.Number) : -1,
            Caps = v.TryGetValue(Nodes.PlayCaps, out var caps) ? (PlayCaps)caps.Number : null,
            ErrorText = Get(v, Nodes.PlayErrorText).Text.Trim(),
        };
    }

    private static FsapiValue Get(IReadOnlyDictionary<string, FsapiValue> values, string node) =>
        values.TryGetValue(node, out var v) ? v : FsapiValue.Empty;

    // ------------------------------------------------------------------ system

    /// <summary>Delay before checking whether a refused power or playback command was carried out anyway.</summary>
    public TimeSpan PowerCheckDelay { get; set; } = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// Switches the radio on or into standby. Some firmware answers FS_FAIL while it switches anyway;
    /// then the power state is read back after a moment, and only a radio that really did not switch
    /// counts as a refusal.
    /// </summary>
    public async Task SetPowerAsync(bool on, CancellationToken ct = default)
    {
        try
        {
            await Client.SetAsync(Nodes.Power, on ? 1 : 0, ct).ConfigureAwait(false);
        }
        catch (FsapiException ex) when (ex.HttpStatus is null)
        {
            await Task.Delay(PowerCheckDelay, ct).ConfigureAwait(false);
            bool now;
            try
            {
                now = await Client.GetNumberAsync(Nodes.Power, ct).ConfigureAwait(false) != 0;
            }
            catch (FsapiException)
            {
                throw ex;
            }
            if (now != on) throw;
        }
    }

    public async Task<IReadOnlyList<RadioMode>> GetModesAsync(CancellationToken ct = default)
    {
        var items = await Client.ListAsync(Nodes.ValidModes, ct: ct).ConfigureAwait(false);
        return items.Select(i => new RadioMode(i.Key, i.Text("id"), i.Text("label") is { Length: > 0 } l ? l : i.Text("id"),
                !i.Has("selectable") || i.Number("selectable") != 0))
            .ToList();
    }

    public async Task SetModeAsync(long key, CancellationToken ct = default)
    {
        await Client.SetAsync(Nodes.Mode, key, ct).ConfigureAwait(false);
        _navMode = null;
    }

    public Task SetVolumeAsync(int volume, CancellationToken ct = default) => Client.SetAsync(Nodes.Volume, Math.Max(0, volume), ct);

    public Task SetMuteAsync(bool muted, CancellationToken ct = default) => Client.SetAsync(Nodes.Mute, muted ? 1 : 0, ct);

    public async Task<IReadOnlyList<EqPreset>> GetEqPresetsAsync(CancellationToken ct = default)
    {
        var items = await Client.ListAsync(Nodes.EqPresets, ct: ct).ConfigureAwait(false);
        return items.Select(i => new EqPreset(i.Key, i.Text("label"))).Where(p => p.Label.Length > 0).ToList();
    }

    public Task SetEqPresetAsync(long key, CancellationToken ct = default) => Client.SetAsync(Nodes.EqPreset, key, ct);

    // ------------------------------------------------------------------ sleep timer and clock

    /// <summary>Starts the sleep timer: standby after <paramref name="seconds"/>; 0 switches it off.</summary>
    public Task SetSleepAsync(int seconds, CancellationToken ct = default) => Client.SetAsync(Nodes.Sleep, Math.Max(0, seconds), ct);

    /// <summary>The radio's clock, or null when the radio has none (no netRemote.sys.clock.localTime).</summary>
    public async Task<RadioClock?> GetClockAsync(CancellationToken ct = default)
    {
        var v = await Client.GetMultipleAsync(ClockNodes, ct).ConfigureAwait(false);
        if (!v.ContainsKey(Nodes.ClockTime)) return null;
        return new RadioClock
        {
            LocalTime = ParseClock(Get(v, Nodes.ClockDate).Text, Get(v, Nodes.ClockTime).Text),
            Is24Hour = !v.TryGetValue(Nodes.ClockMode, out var mode) || mode.Number != 0,
            Source = v.TryGetValue(Nodes.ClockSource, out var source) ? source.Number : -1,
            UtcOffsetSeconds = v.TryGetValue(Nodes.ClockUtcOffset, out var offset) ? (int)offset.Number : null,
            Dst = v.TryGetValue(Nodes.ClockDst, out var dst) ? dst.Flag : null,
        };
    }

    /// <summary>"20261115" + "120545" → local date and time; null when either is missing or invalid.</summary>
    public static DateTime? ParseClock(string date, string time) =>
        DateTime.TryParseExact(date.Trim() + time.Trim(), "yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var t) ? t : null;

    /// <summary>Where the radio takes its time from; empty when the radio does not list the choices.</summary>
    public async Task<IReadOnlyList<ClockSource>> GetClockSourcesAsync(CancellationToken ct = default)
    {
        try
        {
            var items = await Client.ListAsync(Nodes.ClockSources, ct: ct).ConfigureAwait(false);
            return items.Select(i => new ClockSource(i.Key, i.Text("source"))).Where(s => s.Id.Length > 0).ToList();
        }
        catch (FsapiException ex) when (ex.HttpStatus is null)
        {
            return Array.Empty<ClockSource>();
        }
    }

    public Task SetClock24HourAsync(bool on, CancellationToken ct = default) => Client.SetAsync(Nodes.ClockMode, on ? 1 : 0, ct);

    public Task SetClockSourceAsync(long key, CancellationToken ct = default) => Client.SetAsync(Nodes.ClockSource, key, ct);

    public Task SetUtcOffsetAsync(int seconds, CancellationToken ct = default) => Client.SetAsync(Nodes.ClockUtcOffset, seconds, ct);

    public Task SetDstAsync(bool on, CancellationToken ct = default) => Client.SetAsync(Nodes.ClockDst, on ? 1 : 0, ct);

    // ------------------------------------------------------------------ playback

    /// <summary>
    /// Sends a playback command. Some firmware now and then answers FS_FAIL to play, pause or stop and
    /// carries the command out anyway; then the playback state is read back after a moment, and only
    /// a radio that is not in the expected state counts as a refusal. Next / previous cannot be checked.
    /// </summary>
    public async Task ControlAsync(PlayCommand command, CancellationToken ct = default)
    {
        try
        {
            await Client.SetAsync(Nodes.PlayControl, (long)command, ct).ConfigureAwait(false);
        }
        catch (FsapiException ex) when (ex.HttpStatus is null && command is PlayCommand.Play or PlayCommand.Pause or PlayCommand.Stop)
        {
            await Task.Delay(PowerCheckDelay, ct).ConfigureAwait(false);
            PlayState state;
            try
            {
                state = (PlayState)await Client.GetNumberAsync(Nodes.PlayStatus, ct).ConfigureAwait(false);
            }
            catch (FsapiException)
            {
                throw ex;
            }
            var done = command switch
            {
                PlayCommand.Play => state is PlayState.Playing or PlayState.Buffering or PlayState.Rebuffering,
                PlayCommand.Pause => state is PlayState.Paused,
                _ => state is PlayState.Stopped or PlayState.Idle,
            };
            if (!done) throw;
        }
    }

    /// <summary>The playback state now (netRemote.play.status), read fresh.</summary>
    public async Task<PlayState> GetPlayStateAsync(CancellationToken ct = default) =>
        (PlayState)await Client.GetNumberAsync(Nodes.PlayStatus, ct).ConfigureAwait(false);

    /// <summary>
    /// Play/pause toggle. Live streams often cannot pause; when the radio refuses Pause it gets Stop.
    /// </summary>
    public async Task TogglePlayAsync(PlayState current, CancellationToken ct = default)
    {
        // Decide by the state the radio has now, not by the last poll (up to 2 s old): a pause sent to
        // a radio that has meanwhile stopped is refused.
        try
        {
            current = await GetPlayStateAsync(ct).ConfigureAwait(false);
        }
        catch (FsapiException ex) when (ex.HttpStatus is null)
        {
            // keep the polled state
        }
        if (current is PlayState.Playing or PlayState.Buffering or PlayState.Rebuffering)
        {
            try
            {
                await ControlAsync(PlayCommand.Pause, ct).ConfigureAwait(false);
            }
            catch (FsapiException ex) when (ex.HttpStatus is null)
            {
                await ControlAsync(PlayCommand.Stop, ct).ConfigureAwait(false);
            }
        }
        else
        {
            await StartPlaybackAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Starts playback from the stopped or idle state.
    /// <para>A live stream (play.caps with Stop but without Pause) is started with stop, which the
    /// firmware treats as a play / stop toggle. The UNDOK app does the same: its play button sends
    /// stop whenever the station reports Stop. Play on such a stream answers FS_OK and does nothing
    /// (Hama DIR3600MBT, FS2026 V2.11, measured 15 Nov 2026).</para>
    /// <para>Otherwise play is sent; when the radio still stands after <see cref="PowerCheckDelay"/>,
    /// stop is sent as well.</para>
    /// </summary>
    public async Task StartPlaybackAsync(CancellationToken ct = default)
    {
        PlayCaps? caps;
        try
        {
            caps = (PlayCaps)await Client.GetNumberAsync(Nodes.PlayCaps, ct).ConfigureAwait(false);
        }
        catch (FsapiException ex) when (ex.HttpStatus is null)
        {
            caps = null; // firmware without play.caps
        }
        if (caps is { } c && c.HasFlag(PlayCaps.Stop) && !c.HasFlag(PlayCaps.Pause))
        {
            await Client.SetAsync(Nodes.PlayControl, (long)PlayCommand.Stop, ct).ConfigureAwait(false);
            return;
        }
        await ControlAsync(PlayCommand.Play, ct).ConfigureAwait(false);
        await Task.Delay(PowerCheckDelay, ct).ConfigureAwait(false);
        if (await GetPlayStateAsync(ct).ConfigureAwait(false) is PlayState.Stopped or PlayState.Idle)
            await Client.SetAsync(Nodes.PlayControl, (long)PlayCommand.Stop, ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ presets and navigation

    /// <summary>
    /// Switches navigation on (netRemote.nav.state = 1) once per mode. The radio turns it off on
    /// every mode change and then answers nav requests with FS_NODE_BLOCKED or FS_FAIL.
    /// </summary>
    public async Task EnsureNavAsync(bool force = false, CancellationToken ct = default)
    {
        long mode;
        try
        {
            mode = await Client.GetNumberAsync(Nodes.Mode, ct).ConfigureAwait(false);
        }
        catch (FsapiException ex) when (ex.HttpStatus is null)
        {
            mode = -1;
        }
        if (!force && _navMode == mode) return;
        await Client.SetAsync(Nodes.NavState, 1, ct).ConfigureAwait(false);
        _navMode = mode;
        await WaitNavReadyAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Presets of the current mode, including empty slots (shown as empty on the radio too).</summary>
    public async Task<IReadOnlyList<RadioPreset>> GetPresetsAsync(CancellationToken ct = default)
    {
        var items = await WithNavAsync(() => Client.ListAsync(Nodes.Presets, 100, ct), ct).ConfigureAwait(false);
        return items.Select(i => new RadioPreset(i.Key, i.Text("name").Trim())).ToList();
    }

    public Task SelectPresetAsync(long key, CancellationToken ct = default) =>
        WithNavAsync(async () => { await Client.SetAsync(Nodes.SelectPreset, key, ct).ConfigureAwait(false); return 0; }, ct);

    /// <summary>
    /// Stores the station playing now into preset slot <paramref name="key"/> (0-based, the key from
    /// <see cref="GetPresetsAsync"/>), overwriting it (netRemote.play.addPreset). There is no FSAPI
    /// node for deleting a preset on the firmware this was tested with.
    /// </summary>
    public Task StorePresetAsync(long key, CancellationToken ct = default) => Client.SetAsync(Nodes.AddPreset, key, ct);

    /// <summary>
    /// Whether the firmware can delete presets (netRemote.nav.preset.delete, newer firmware only).
    /// Action nodes answer a GET with a value, so FS_NODE_DOES_NOT_EXIST really means "not supported".
    /// </summary>
    public async Task<bool> SupportsPresetDeleteAsync(CancellationToken ct = default)
    {
        try
        {
            await Client.GetAsync(Nodes.DeletePreset, ct).ConfigureAwait(false);
            return true;
        }
        catch (FsapiException ex) when (ex.HttpStatus is null)
        {
            return ex.Status != FsapiStatus.NodeDoesNotExist;
        }
    }

    /// <summary>Empties preset slot <paramref name="key"/> (only where <see cref="SupportsPresetDeleteAsync"/>).</summary>
    public Task DeletePresetAsync(long key, CancellationToken ct = default) =>
        WithNavAsync(async () => { await Client.SetAsync(Nodes.DeletePreset, key, ct).ConfigureAwait(false); return 0; }, ct);

    /// <summary>Items of the current folder of the browser (netRemote.nav.list).</summary>
    public async Task<IReadOnlyList<NavItem>> GetNavListAsync(int limit = 500, CancellationToken ct = default)
    {
        var items = await WithNavAsync(() => Client.ListAsync(Nodes.NavList, limit, ct), ct).ConfigureAwait(false);
        return items.Select(i => new NavItem(i.Key, i.Text("name").Trim(),
            i.Has("type") ? (NavItemType)i.Number("type") : NavItemType.Unknown)).ToList();
    }

    public async Task<int> GetNavDepthAsync(CancellationToken ct = default)
    {
        try
        {
            return (int)await Client.GetNumberAsync(Nodes.NavDepth, ct).ConfigureAwait(false);
        }
        catch (FsapiException ex) when (ex.HttpStatus is null)
        {
            return -1;
        }
    }

    /// <summary>Opens a folder of the current list and waits until the radio has loaded it.</summary>
    public Task OpenFolderAsync(long key, CancellationToken ct = default) =>
        WithNavAsync(async () =>
        {
            await Client.SetAsync(Nodes.NavNavigate, key, ct).ConfigureAwait(false);
            await WaitNavReadyAsync(ct).ConfigureAwait(false);
            return 0;
        }, ct);

    /// <summary>Goes one folder up (navigate to 0xFFFFFFFF).</summary>
    public Task GoUpAsync(CancellationToken ct = default) => OpenFolderAsync(0xFFFFFFFF, ct);

    /// <summary>Back to the top of the browser.</summary>
    public Task GoToRootAsync(CancellationToken ct = default) => EnsureNavAsync(force: true, ct);

    /// <summary>Plays a playable item of the current list.</summary>
    public Task PlayItemAsync(long key, CancellationToken ct = default) =>
        WithNavAsync(async () => { await Client.SetAsync(Nodes.NavSelectItem, key, ct).ConfigureAwait(false); return 0; }, ct);

    private async Task<T> WithNavAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await EnsureNavAsync(false, ct).ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (FsapiException ex) when (ex.Status == FsapiStatus.NodeBlocked)
        {
            // Navigation got switched off behind our back (mode changed on the radio itself): once more.
            await EnsureNavAsync(true, ct).ConfigureAwait(false);
            return await action().ConfigureAwait(false);
        }
    }

    /// <summary>netRemote.nav.status: 0 = waiting, 1 = ready, 2 = fail, 3 = fatal, 4 = ready at root.</summary>
    private async Task WaitNavReadyAsync(CancellationToken ct)
    {
        var until = DateTime.UtcNow + NavTimeout;
        while (true)
        {
            long status;
            try
            {
                status = await Client.GetNumberAsync(Nodes.NavStatus, ct).ConfigureAwait(false);
            }
            catch (FsapiException ex) when (ex.Status == FsapiStatus.NodeDoesNotExist)
            {
                return; // older firmware without nav.status: nothing to wait for
            }
            if (status is 1 or 4) return;
            if (status is 2 or 3) throw new FsapiException("The radio could not open the folder.", FsapiStatus.Fail, Nodes.NavStatus);
            if (DateTime.UtcNow > until) throw new FsapiException("The radio did not load the folder in time.", FsapiStatus.Timeout, Nodes.NavStatus);
            await Task.Delay(NavPollInterval, ct).ConfigureAwait(false);
        }
    }

    public void Dispose() => Client.Dispose();
}
