using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Text;

namespace FakeRadio;

/// <summary>
/// Simulated Frontier Silicon radio for testing without hardware: FSAPI over HTTP (HttpListener on
/// localhost) with sessions, PIN, GET / SET / LIST_GET_NEXT / GET_MULTIPLE, modes, presets,
/// a browsable folder tree, cover art, plus an optional SSDP responder.
/// Behaviour follows the documented FSAPI; real radios differ in details (see README).
/// </summary>
public sealed class FakeRadioServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly object _lock = new();
    private readonly CancellationTokenSource _stop = new();
    private UdpClient? _ssdp;

    // ------------------------------------------------------------ state

    private string? _sessionId;
    private int _nextSession = 1000;
    private bool _power = true;
    private int _mode;
    private int _volume = 12;
    private bool _mute;
    private int _eq = 1;
    private int _playStatus = 2;
    private int _navState;
    private int _navStatus = 1;
    private DateTime _navReadyAt;
    private readonly List<Folder> _navPath = new();
    private int _station; // index into the current mode's stations
    private string _name = "", _text = "", _artist = "", _album = "", _graphic = "";
    private long _duration;
    private long _positionMs;
    private DateTime _positionAt = DateTime.UtcNow;
    private DateTime? _sleepUntil;
    private bool _clock24 = true;
    private int _clockSource = 2; // NETWORK
    private int _utcOffset = 3600;
    private bool _dst;
    private static readonly string[] ClockSourceIds = { "DAB", "FM", "NETWORK", "NO_UPDATE" };

    public FakeRadioServer(int port, string pin = "1234", string name = "Fake Radio", bool getMultiple = true, bool presetDelete = true,
        bool clock = true)
    {
        ClockSupported = clock;
        Port = port;
        Pin = pin;
        FriendlyName = name;
        GetMultipleSupported = getMultiple;
        PresetDeleteSupported = presetDelete;
        _listener.Prefixes.Add($"http://localhost:{port}/");
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
    }

    public int Port { get; }
    public string Pin { get; }
    public string FriendlyName { get; set; }
    public bool GetMultipleSupported { get; set; }

    /// <summary>Newer firmware has netRemote.nav.preset.delete; older firmware does not know the node.</summary>
    public bool PresetDeleteSupported { get; set; }
    /// <summary>Like some real firmware: a power SET answers FS_FAIL although the radio switches.</summary>
    public bool PowerAnswersFail { get; set; }

    /// <summary>Like some real firmware now and then: play / pause / stop answer FS_FAIL although carried out.</summary>
    public bool ControlAnswersFail { get; set; }

    /// <summary>A power SET answers FS_FAIL and the radio does not switch.</summary>
    public bool PowerRefused { get; set; }

    /// <summary>netRemote.sys.clock.* and netRemote.sys.sleep; radios without a clock do not know them.</summary>
    public bool ClockSupported { get; set; }

    /// <summary>
    /// Like the Hama DIR3600MBT, FS2026 V2.11 (and what the UNDOK app relies on): play does nothing on a stopped or
    /// idle live stream (but answers FS_OK), and stop starts it again (stop works as a toggle).
    /// </summary>
    public bool StopTogglesLiveStream { get; set; } = true;

    /// <summary>netRemote.play.errorStr; empty unless a test sets it.</summary>
    public string PlayErrorText { get; set; } = "";

    /// <summary>netRemote.play.caps; old firmware without it accepts every playback command.</summary>
    public bool PlayCapsSupported { get; set; } = true;

    public Uri BaseUrl => new($"http://localhost:{Port}/");

    public bool Clock24Hour { get { lock (_lock) return _clock24; } }
    public int ClockSource { get { lock (_lock) return _clockSource; } }
    public int UtcOffset { get { lock (_lock) return _utcOffset; } }
    public bool Dst { get { lock (_lock) return _dst; } }

    /// <summary>Seconds left on the sleep timer (0 = off).</summary>
    public int SleepSeconds { get { lock (_lock) return SleepLeft(); } }

    private int SleepLeft() => _sleepUntil is { } until ? (int)Math.Max(0, Math.Ceiling((until - DateTime.UtcNow).TotalSeconds)) : 0;

    /// <summary>All requests received (path and query), for tests.</summary>
    public List<string> Log { get; } = new();

    public bool Power { get { lock (_lock) return _power; } }
    public int Mode { get { lock (_lock) return _mode; } }
    public int Volume { get { lock (_lock) return _volume; } }
    public bool Mute { get { lock (_lock) return _mute; } }
    public string PlayName { get { lock (_lock) return _name; } }
    public int NavState { get { lock (_lock) return _navState; } }

    /// <summary>Simulates another controller (e.g. a phone) taking over the session.</summary>
    public void StealSession() { lock (_lock) _sessionId = "other-" + _nextSession++; }

    /// <summary>Simulates someone changing the mode on the radio itself (switches navigation off).</summary>
    public void ChangeModeLocally(int mode) { lock (_lock) SetMode(mode); }

    // ------------------------------------------------------------ catalogue

    private sealed record ModeDef(string Id, string Label, string[] Stations, Folder? Browse, bool Selectable = true, bool Tracks = false);

    private sealed record Folder(string Name, List<object> Items); // Items: Folder or string (playable)

    private static readonly string[] IrStations =
    {
        "Morning Jazz", "Classic Hits 80s", "City News 24", "Lo-fi Beats", "Baroque Hour",
        "Mountain Folk", "Nordic Chill", "Dance Floor FM", "Talk & Coffee", "Rock Garage",
    };

    private readonly ModeDef[] _modes =
    {
        new("IR", "Internet radio", IrStations,
            new Folder("", new List<object>
            {
                new Folder("Stations", new List<object>
                {
                    new Folder("By genre", new List<object>
                    {
                        new Folder("Jazz", new List<object> { "Morning Jazz", "Smooth Evening", "Bebop Corner" }),
                        new Folder("Classical", new List<object> { "Baroque Hour", "Piano Nights" }),
                        new Folder("Rock", new List<object> { "Rock Garage", "Classic Hits 80s" }),
                    }),
                    new Folder("By location", new List<object>
                    {
                        new Folder("Europe", new List<object> { "City News 24", "Nordic Chill", "Mountain Folk" }),
                    }),
                }),
                new Folder("Podcasts", new List<object> { "Weekly Science", "History Stories" }),
                "Lo-fi Beats",
                "Dance Floor FM",
            })),
        new("Spotify", "Spotify", Array.Empty<string>(), null),
        new("MP", "Music player", new[] { "Track 01", "Track 02", "Track 03", "Track 04" },
            new Folder("", new List<object>
            {
                new Folder("Album A", new List<object> { "Track 01", "Track 02" }),
                new Folder("Album B", new List<object> { "Track 03", "Track 04" }),
            }), Tracks: true),
        new("DAB", "DAB", new[] { "DAB One", "DAB Two", "DAB Classic", "DAB Kids", "DAB Talk" },
            new Folder("", new List<object> { "DAB One", "DAB Two", "DAB Classic", "DAB Kids", "DAB Talk" })),
        new("FM", "FM", new[] { "FM 88.2", "FM 91.5", "FM 99.7", "FM 104.0" }, null),
        new("BLUETOOTH", "Bluetooth", Array.Empty<string>(), null),
        new("AUXIN", "Aux in", Array.Empty<string>(), null),
        new("UPDATE", "Software update", Array.Empty<string>(), null, Selectable: false),
    };

    private static readonly string[] EqLabels = { "My EQ", "Normal", "Flat", "Jazz", "Rock", "Movie", "Classic", "Pop", "News" };

    // ------------------------------------------------------------ lifetime

    public void Start(bool ssdp = false)
    {
        lock (_lock) SetMode(0);
        _listener.Start();
        _ = Task.Run(ServeAsync);
        if (ssdp) StartSsdp();
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener.Stop(); } catch (ObjectDisposedException) { }
        _listener.Close();
        _ssdp?.Dispose();
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch (Exception) when (_stop.IsCancellationRequested) { return; }
            catch (HttpListenerException) { return; }
            catch (ObjectDisposedException) { return; }
            _ = Task.Run(() => Handle(ctx));
        }
    }

    private void Handle(HttpListenerContext ctx)
    {
        try
        {
            var (status, contentType, body) = Respond(ctx.Request.Url!);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = contentType;
            ctx.Response.ContentLength64 = body.Length;
            ctx.Response.OutputStream.Write(body);
        }
        catch (Exception ex)
        {
            ctx.Response.StatusCode = 500;
            Console.Error.WriteLine(ex);
        }
        finally
        {
            try { ctx.Response.Close(); } catch (HttpListenerException) { }
        }
    }

    // ------------------------------------------------------------ HTTP

    private (int, string, byte[]) Respond(Uri url)
    {
        var path = url.AbsolutePath;
        var (query, nodes) = ParseQuery(url.Query);
        lock (_lock) Log.Add(path + url.Query);

        if (path == "/devices")
            return Xml($"<?xml version=\"1.0\" encoding=\"UTF-8\"?><netRemote><friendlyName>{Esc(FriendlyName)}</friendlyName><version>fake-1.0</version><webfsapi>http://localhost:{Port}/fsapi</webfsapi></netRemote>");
        if (path == "/dd.xml")
            return Xml($"<?xml version=\"1.0\"?><root xmlns=\"urn:schemas-upnp-org:device-1-0\"><device><friendlyName>{Esc(FriendlyName)}</friendlyName><manufacturer>WinDok test</manufacturer><modelName>FakeRadio</modelName><iconList><icon><mimetype>image/bmp</mimetype><width>48</width><height>48</height><url>/art/1.bmp</url></icon><icon><mimetype>image/bmp</mimetype><width>120</width><height>120</height><url>/art/4.bmp</url></icon></iconList></device></root>");
        if (path.StartsWith("/art/", StringComparison.Ordinal))
            return (200, "image/bmp", Artwork(path));
        if (!path.StartsWith("/fsapi/", StringComparison.Ordinal))
            return (404, "text/plain", Encoding.UTF8.GetBytes("not found"));

        var parts = path["/fsapi/".Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        var op = parts.Length > 0 ? parts[0] : "";

        if (query.GetValueOrDefault("pin") != Pin)
            return (403, "text/plain", Encoding.UTF8.GetBytes("Forbidden"));

        lock (_lock)
        {
            if (op == "CREATE_SESSION")
            {
                _sessionId = (_nextSession++).ToString(CultureInfo.InvariantCulture);
                return Xml($"<fsapiResponse><status>FS_OK</status><sessionId>{_sessionId}</sessionId></fsapiResponse>");
            }
            if (query.TryGetValue("sid", out var sid) && sid != _sessionId)
                return (404, "text/plain", Encoding.UTF8.GetBytes("Invalid session"));

            Tick();
            switch (op)
            {
                case "GET" when parts.Length >= 2:
                    return Xml(Single(parts[1], GetNode(parts[1])));
                case "SET" when parts.Length >= 2:
                    return Xml($"<fsapiResponse><status>{SetNode(parts[1], query.GetValueOrDefault("value") ?? "")}</status></fsapiResponse>");
                case "LIST_GET_NEXT" when parts.Length >= 3:
                    return Xml(ListNext(parts[1], long.Parse(parts[2], CultureInfo.InvariantCulture),
                        int.TryParse(query.GetValueOrDefault("maxItems"), out var max) ? max : 20));
                case "GET_MULTIPLE" when GetMultipleSupported:
                    var sb = new StringBuilder("<fsapiGetMultipleResponse>");
                    foreach (var node in nodes)
                    {
                        var (st, val) = GetNode(node);
                        sb.Append($"<fsapiResponse><node>{Esc(node)}</node><status>{st}</status>{(val is null ? "" : $"<value>{val}</value>")}</fsapiResponse>");
                    }
                    return Xml(sb.Append("</fsapiGetMultipleResponse>").ToString());
                default:
                    return (404, "text/plain", Encoding.UTF8.GetBytes("unknown operation"));
            }
        }
    }

    /// <summary>Query values by name; the repeated node= values of GET_MULTIPLE separately.</summary>
    private static (Dictionary<string, string>, List<string>) ParseQuery(string query)
    {
        var result = new Dictionary<string, string>();
        var nodes = new List<string>();
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]);
            var value = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            if (key == "node") nodes.Add(value);
            else result[key] = value;
        }
        return (result, nodes);
    }

    private static (int, string, byte[]) Xml(string xml) =>
        (200, "text/xml; charset=utf-8", Encoding.UTF8.GetBytes(xml));

    private static string Single(string node, (string Status, string? Value) r) =>
        $"<fsapiResponse><status>{r.Status}</status>{(r.Value is null ? "" : $"<value>{r.Value}</value>")}</fsapiResponse>";

    private static string Esc(string s) => SecurityElement.Escape(s) ?? "";

    private static string U8(long v) => $"<u8>{v}</u8>";
    private static string U32(long v) => $"<u32>{v}</u32>";
    private static string Str(string s) => $"<c8_array>{Esc(s)}</c8_array>";

    // ------------------------------------------------------------ nodes

    private ModeDef CurrentMode => _modes[_mode];

    private (string, string?) GetNode(string node)
    {
        var ok = "FS_OK";
        switch (node.ToLowerInvariant())
        {
            case "netremote.sys.info.friendlyname": return (ok, Str(FriendlyName));
            case "netremote.sys.info.version": return (ok, Str("fake-radio V1.0 (WinDok test)"));
            case "netremote.sys.info.radioid": return (ok, Str("00226100F00D"));
            case "netremote.sys.power": return (ok, U8(_power ? 1 : 0));
            case "netremote.sys.mode": return (ok, U32(_mode));
            case "netremote.sys.caps.volumesteps": return (ok, U8(32));
            case "netremote.sys.audio.volume": return (ok, U8(_volume));
            case "netremote.sys.audio.mute": return (ok, U8(_mute ? 1 : 0));
            case "netremote.sys.audio.eqpreset": return (ok, U8(_eq));
            case "netremote.sys.sleep" when ClockSupported: return (ok, U32(SleepLeft()));
            case "netremote.sys.clock.localtime" when ClockSupported: return (ok, Str(RadioNow().ToString("HHmmss", CultureInfo.InvariantCulture)));
            case "netremote.sys.clock.localdate" when ClockSupported: return (ok, Str(RadioNow().ToString("yyyyMMdd", CultureInfo.InvariantCulture)));
            case "netremote.sys.clock.mode" when ClockSupported: return (ok, U8(_clock24 ? 1 : 0));
            case "netremote.sys.clock.source" when ClockSupported: return (ok, U8(_clockSource));
            case "netremote.sys.clock.utcoffset" when ClockSupported: return (ok, $"<s32>{_utcOffset}</s32>");
            case "netremote.sys.clock.dst" when ClockSupported: return (ok, U8(_dst ? 1 : 0));
            case "netremote.play.status": return (ok, U8(_power ? _playStatus : 0));
            case "netremote.play.caps" when PlayCapsSupported: return (ok, U32(_power ? PlayCaps(CurrentMode) : 0));
            case "netremote.play.info.name": return (ok, Str(_power ? _name : ""));
            case "netremote.play.info.text": return (ok, Str(_power ? _text : ""));
            case "netremote.play.errorstr": return (ok, Str(_power ? PlayErrorText : ""));
            case "netremote.play.info.artist": return (ok, Str(_power ? _artist : ""));
            case "netremote.play.info.album": return (ok, Str(_power ? _album : ""));
            case "netremote.play.info.graphicuri": return (ok, Str(_power ? _graphic : ""));
            case "netremote.play.info.duration": return (ok, U32(_duration));
            case "netremote.play.position": return (ok, U32(_positionMs));
            case "netremote.play.addpreset": return (ok, U32(0));
            case "netremote.play.addpresetstatus": return (ok, U8(0));
            case "netremote.nav.preset.delete" when PresetDeleteSupported: return (ok, U32(0));
            case "netremote.nav.state": return (ok, U8(_navState));
            case "netremote.nav.status":
                if (_navState != 1) return ("FS_NODE_BLOCKED", null);
                if (_navStatus == 0 && DateTime.UtcNow >= _navReadyAt) _navStatus = 1;
                return (ok, U8(_navStatus));
            case "netremote.nav.depth": return _navState != 1 ? ("FS_NODE_BLOCKED", null) : (ok, U8(_navPath.Count));
            default: return ("FS_NODE_DOES_NOT_EXIST", null);
        }
    }

    private string SetNode(string node, string value)
    {
        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) n = -1;
        switch (node.ToLowerInvariant())
        {
            case "netremote.sys.power":
                if (PowerRefused) return "FS_FAIL";
                _power = n != 0;
                return PowerAnswersFail ? "FS_FAIL" : "FS_OK";
            case "netremote.sys.mode":
                if (n < 0 || n >= _modes.Length || !_modes[n].Selectable) return "FS_FAIL";
                SetMode((int)n);
                return "FS_OK";
            case "netremote.sys.audio.volume":
                _volume = (int)Math.Clamp(n, 0, 31);
                if (_volume > 0) _mute = false;
                return "FS_OK";
            case "netremote.sys.audio.mute":
                _mute = n != 0;
                return "FS_OK";
            case "netremote.sys.audio.eqpreset":
                if (n < 0 || n >= EqLabels.Length) return "FS_FAIL";
                _eq = (int)n;
                return "FS_OK";
            case "netremote.play.control":
            {
                var result = Control((int)n);
                return ControlAnswersFail && result == "FS_OK" && n is 0 or 1 or 2 ? "FS_FAIL" : result;
            }
            case "netremote.sys.sleep" when ClockSupported:
                if (n < 0) return "FS_FAIL";
                _sleepUntil = n == 0 ? null : DateTime.UtcNow.AddSeconds(n);
                return "FS_OK";
            case "netremote.sys.clock.mode" when ClockSupported:
                _clock24 = n != 0;
                return "FS_OK";
            case "netremote.sys.clock.source" when ClockSupported:
                if (n < 0 || n >= ClockSourceIds.Length) return "FS_FAIL";
                _clockSource = (int)n;
                return "FS_OK";
            case "netremote.sys.clock.utcoffset" when ClockSupported:
                if (n < -12 * 3600 || n > 14 * 3600) return "FS_FAIL";
                _utcOffset = (int)n;
                return "FS_OK";
            case "netremote.sys.clock.dst" when ClockSupported:
                _dst = n != 0;
                return "FS_OK";
            case "netremote.play.addpreset":
                return AddPreset(n);
            case "netremote.nav.preset.delete" when PresetDeleteSupported:
            {
                if (_navState != 1) return "FS_NODE_BLOCKED";
                var presets = Presets();
                if (n < 0 || n >= presets.Length) return "FS_FAIL";
                presets[n] = "";
                return "FS_OK";
            }
            case "netremote.nav.state":
                _navState = n == 1 ? 1 : 0;
                _navPath.Clear();
                StartNavLoading();
                return "FS_OK";
            case "netremote.nav.action.navigate":
                if (_navState != 1) return "FS_NODE_BLOCKED";
                if (n == 0xFFFFFFFF || n == -1)
                {
                    if (_navPath.Count == 0) return "FS_FAIL";
                    _navPath.RemoveAt(_navPath.Count - 1);
                }
                else
                {
                    var items = CurrentFolder()?.Items;
                    if (items is null || n < 0 || n >= items.Count || items[(int)n] is not Folder f) return "FS_FAIL";
                    _navPath.Add(f);
                }
                StartNavLoading();
                return "FS_OK";
            case "netremote.nav.action.selectitem":
            {
                if (_navState != 1) return "FS_NODE_BLOCKED";
                var items = CurrentFolder()?.Items;
                if (items is null || n < 0 || n >= items.Count || items[(int)n] is not string item) return "FS_FAIL";
                PlayItem(item);
                return "FS_OK";
            }
            case "netremote.nav.action.selectpreset":
            {
                if (_navState != 1) return "FS_NODE_BLOCKED";
                var presets = Presets();
                if (n < 0 || n >= presets.Length || presets[n].Length == 0) return "FS_FAIL";
                PlayItem(presets[n]);
                return "FS_OK";
            }
            default:
                return "FS_NODE_DOES_NOT_EXIST";
        }
    }

    private void StartNavLoading()
    {
        // The radio needs a moment to load a folder; nav.status says "waiting" meanwhile.
        _navStatus = 0;
        _navReadyAt = DateTime.UtcNow.AddMilliseconds(250);
    }

    private Folder? CurrentFolder() => _navPath.Count > 0 ? _navPath[^1] : CurrentMode.Browse;

    private readonly Dictionary<int, string[]> _presetStore = new();

    /// <summary>10 preset slots per mode; at first slots past the mode's stations stay empty, as on real radios.</summary>
    private string[] Presets()
    {
        if (_presetStore.TryGetValue(_mode, out var stored)) return stored;
        var stations = CurrentMode.Stations;
        var presets = stations.Length == 0 || CurrentMode.Tracks
            ? Array.Empty<string>()
            : Enumerable.Range(0, 10).Select(i => i < stations.Length && i < 7 ? stations[i] : "").ToArray();
        _presetStore[_mode] = presets;
        return presets;
    }

    /// <summary>netRemote.play.addPreset: the playing station goes to slot n (0-based), overwriting it.</summary>
    private string AddPreset(long n)
    {
        var presets = Presets();
        if (n < 0 || n >= presets.Length || !_power || _playStatus is not (1 or 2) || _name.Length == 0) return "FS_FAIL";
        presets[n] = _name;
        return "FS_OK";
    }

    /// <summary>Preset names of the current mode (tests).</summary>
    public IReadOnlyList<string> PresetNames { get { lock (_lock) return Presets().ToArray(); } }

    private string ListNext(string node, long start, int max)
    {
        IEnumerable<(long Key, string Fields)> items;
        switch (node.ToLowerInvariant())
        {
            case "netremote.sys.caps.validmodes":
                items = _modes.Select((m, i) => ((long)i,
                    $"<field name=\"id\">{Str(m.Id)}</field><field name=\"selectable\">{U8(m.Selectable ? 1 : 0)}</field><field name=\"label\">{Str(m.Label)}</field><field name=\"streamable\">{U8(0)}</field><field name=\"modetype\">{U8(0)}</field>"));
                break;
            case "netremote.sys.caps.clocksourcelist" when ClockSupported:
                items = ClockSourceIds.Select((id, i) => ((long)i, $"<field name=\"source\">{Str(id)}</field>"));
                break;
            case "netremote.sys.caps.eqpresets":
                items = EqLabels.Select((l, i) => ((long)i, $"<field name=\"label\">{Str(l)}</field>"));
                break;
            case "netremote.nav.presets":
                if (_navState != 1) return "<fsapiResponse><status>FS_NODE_BLOCKED</status></fsapiResponse>";
                items = Presets().Select((p, i) => ((long)i, $"<field name=\"name\">{Str(p)}</field>"));
                break;
            case "netremote.nav.list":
                if (_navState != 1) return "<fsapiResponse><status>FS_NODE_BLOCKED</status></fsapiResponse>";
                var folder = CurrentFolder();
                items = folder is null
                    ? Enumerable.Empty<(long, string)>()
                    : folder.Items.Select((o, i) => ((long)i,
                        o is Folder f
                            ? $"<field name=\"name\">{Str(f.Name)}</field><field name=\"type\">{U8(0)}</field><field name=\"subtype\">{U8(0)}</field>"
                            : $"<field name=\"name\">{Str((string)o)}</field><field name=\"type\">{U8(1)}</field><field name=\"subtype\">{U8(1)}</field>"));
                break;
            default:
                return "<fsapiResponse><status>FS_NODE_DOES_NOT_EXIST</status></fsapiResponse>";
        }

        var all = items.Where(i => i.Key > start).ToList();
        if (all.Count == 0) return "<fsapiResponse><status>FS_LIST_END</status></fsapiResponse>";
        var page = all.Take(max).ToList();
        var sb = new StringBuilder("<fsapiResponse><status>FS_OK</status>");
        foreach (var (key, fields) in page) sb.Append($"<item key=\"{key}\">{fields}</item>");
        if (page.Count == all.Count) sb.Append("<listend/>");
        return sb.Append("</fsapiResponse>").ToString();
    }

    // ------------------------------------------------------------ playback simulation

    private void SetMode(int mode)
    {
        _mode = mode;
        _navState = 0;
        _navPath.Clear();
        _station = 0;
        var m = CurrentMode;
        if (m.Stations.Length > 0)
        {
            PlayItem(m.Stations[0]);
        }
        else
        {
            _name = m.Label;
            _text = m.Id switch
            {
                "BLUETOOTH" => "Waiting for a Bluetooth device",
                "Spotify" => "Open Spotify on your phone and choose this speaker",
                _ => "",
            };
            _artist = _album = _graphic = "";
            _duration = 0;
            _playStatus = m.Id == "AUXIN" ? 2 : 0;
        }
    }

    private void PlayItem(string item)
    {
        var m = CurrentMode;
        var index = Array.IndexOf(m.Stations, item);
        _station = index < 0 ? 0 : index;
        _name = item;
        _playStatus = 2;
        _positionMs = 0;
        _positionAt = DateTime.UtcNow;
        _graphic = $"http://localhost:{Port}/art/{Math.Abs(item.GetHashCode()) % 6}.bmp";
        if (m.Tracks)
        {
            _text = "Fake artist – " + item;
            _artist = "Fake artist";
            _album = item is "Track 01" or "Track 02" ? "Album A" : "Album B";
            _duration = 180_000;
        }
        else
        {
            _text = m.Id switch
            {
                "IR" => $"Now on {item}: live stream, 128 kbps",
                "DAB" => $"{item} – the best of digital radio",
                _ => "",
            };
            _artist = _album = "";
            _duration = 0;
            if (m.Id == "FM") _graphic = "";
        }
    }

    /// <summary>
    /// Bits of netRemote.play.caps like a Hama DIR3600MBT (FS2026 V2.11): a live internet stream can stop (2050),
    /// DAB and FM can only skip stations (2060), the music player can do all; bit 11 = add preset.
    /// </summary>
    private static int PlayCaps(ModeDef m) => m.Id switch
    {
        "IR" => 0x802,
        "DAB" or "FM" => 0x80C,
        _ when m.Tracks => 0x80F,
        _ => 0x2,
    };

    private string Control(int command)
    {
        var m = CurrentMode;
        // bits: pause 0, stop 1, next 2, previous 3 (play has no bit)
        var bit = command switch { 2 => 0x1, 0 => 0x2, 3 => 0x4, 4 => 0x8, _ => 0 };
        if (PlayCapsSupported && bit != 0 && (PlayCaps(m) & bit) == 0) return "FS_FAIL";
        if (StopTogglesLiveStream && !m.Tracks && _playStatus is 0 or 6)
        {
            if (command == 1) return "FS_OK";                    // play ignored
            if (command == 0) command = 1;                        // stop starts the stream
        }
        switch (command)
        {
            case 0: _playStatus = 6; return "FS_OK";            // stop
            case 1: _playStatus = 2; _positionAt = DateTime.UtcNow; return "FS_OK"; // play
            case 2:                                               // pause: live radio cannot pause
                if (!m.Tracks) return "FS_FAIL";
                _playStatus = 3;
                return "FS_OK";
            case 3:
            case 4:
                if (m.Stations.Length == 0) return "FS_FAIL";
                var next = (_station + (command == 3 ? 1 : -1) + m.Stations.Length) % m.Stations.Length;
                PlayItem(m.Stations[next]);
                return "FS_OK";
            default:
                return "FS_FAIL";
        }
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        if (_playStatus == 2 && _duration > 0)
            _positionMs = Math.Min(_duration, _positionMs + (long)(now - _positionAt).TotalMilliseconds);
        _positionAt = now;
        if (_sleepUntil is { } until && now >= until)
        {
            _sleepUntil = null;
            _power = false;
        }
    }

    /// <summary>The radio's local time: UTC plus the zone offset and DST.</summary>
    private DateTime RadioNow() => DateTime.UtcNow.AddSeconds(_utcOffset + (_dst ? 3600 : 0));

    /// <summary>Plain 120×120 BMP in one of six colours, with a simple diagonal pattern.</summary>
    private static byte[] Artwork(string path)
    {
        var colours = new (byte R, byte G, byte B)[] { (242, 169, 59), (70, 130, 180), (95, 158, 110), (180, 80, 120), (120, 100, 200), (200, 90, 60) };
        var idx = int.TryParse(Path.GetFileNameWithoutExtension(path), out var i) ? Math.Abs(i) % colours.Length : 0;
        var c = colours[idx];
        const int w = 120, h = 120;
        var row = w * 3;
        var data = new byte[54 + row * h];
        void W32(int o, int v) => BitConverter.GetBytes(v).CopyTo(data, o);
        data[0] = (byte)'B'; data[1] = (byte)'M';
        W32(2, data.Length); W32(10, 54); W32(14, 40); W32(18, w); W32(22, h);
        data[26] = 1; data[28] = 24; W32(34, row * h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var stripe = ((x + y) / 15) % 2 == 0 ? 1.0 : 0.82;
                var o = 54 + y * row + x * 3;
                data[o] = (byte)(c.B * stripe); data[o + 1] = (byte)(c.G * stripe); data[o + 2] = (byte)(c.R * stripe);
            }
        return data;
    }

    // ------------------------------------------------------------ SSDP

    private void StartSsdp()
    {
        try
        {
            var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 1900));
            udp.JoinMulticastGroup(IPAddress.Parse("239.255.255.250"));
            _ssdp = udp;
        }
        catch (SocketException ex)
        {
            Console.Error.WriteLine("SSDP responder not available: " + ex.Message);
            return;
        }
        _ = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                UdpReceiveResult r;
                try { r = await _ssdp.ReceiveAsync(_stop.Token); }
                catch (Exception) { return; }
                var text = Encoding.ASCII.GetString(r.Buffer);
                if (!text.StartsWith("M-SEARCH", StringComparison.Ordinal)) continue;
                var st = text.Split("\r\n").FirstOrDefault(l => l.StartsWith("ST:", StringComparison.OrdinalIgnoreCase))?[3..].Trim() ?? "";
                if (st is not ("ssdp:all" or "urn:schemas-frontier-silicon-com:undok:fsapi:1")) continue;
                var reply = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=1800\r\nEXT:\r\n" +
                    $"LOCATION: http://localhost:{Port}/dd.xml\r\nSERVER: FakeRadio/1.0 UPnP/1.0\r\n" +
                    "ST: urn:schemas-frontier-silicon-com:undok:fsapi:1\r\n" +
                    "USN: uuid:3dcc7100-f76c-11dd-87af-00226100f00d::urn:schemas-frontier-silicon-com:undok:fsapi:1\r\n\r\n");
                try { await _ssdp.SendAsync(reply, reply.Length, r.RemoteEndPoint); } catch (SocketException) { }
            }
        });
    }
}
