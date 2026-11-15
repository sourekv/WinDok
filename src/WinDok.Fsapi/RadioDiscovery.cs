using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;

namespace WinDok.Fsapi;

/// <summary>A radio found on the network or checked by address.</summary>
public sealed record DiscoveredRadio(string Host, Uri FsapiUrl, string Name);

/// <summary>
/// Finds FSAPI radios: SSDP M-SEARCH (UDP multicast 239.255.255.250:1900) on every local IPv4
/// network, then each answering device is checked over HTTP (GET /devices, which returns the
/// friendly name and the FSAPI URL).
/// </summary>
public static class RadioDiscovery
{
    /// <summary>Search targets: the two Frontier Silicon ones, and DLNA renderers (many radios only answer to that).</summary>
    public static readonly string[] SearchTargets =
    {
        "urn:schemas-frontier-silicon-com:undok:fsapi:1",
        "urn:schemas-frontier-silicon-com:fs_reference:fsapi:1",
        "urn:schemas-upnp-org:device:MediaRenderer:1",
    };

    private static readonly IPEndPoint Multicast = new(IPAddress.Parse("239.255.255.250"), 1900);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };

    /// <summary>Searches for <paramref name="duration"/> and reports each radio once, as soon as it is confirmed.</summary>
    public static async Task<IReadOnlyList<DiscoveredRadio>> DiscoverAsync(TimeSpan duration, Action<DiscoveredRadio>? found = null,
        CancellationToken ct = default)
    {
        var locations = new ConcurrentDictionary<string, (Uri Location, bool Frontier)>(StringComparer.OrdinalIgnoreCase);
        var results = new ConcurrentDictionary<string, DiscoveredRadio>(StringComparer.OrdinalIgnoreCase);
        var probes = new List<Task>();
        var probesLock = new object();

        void OnResponse(string text, IPAddress from)
        {
            var headers = ParseHeaders(text);
            if (!headers.TryGetValue("LOCATION", out var loc) || !Uri.TryCreate(loc, UriKind.Absolute, out var location)) return;
            var st = headers.GetValueOrDefault("ST") ?? headers.GetValueOrDefault("NT") ?? "";
            var frontier = st.Contains("frontier-silicon", StringComparison.OrdinalIgnoreCase);
            var host = location.Host;
            var isNew = locations.TryAdd(host, (location, frontier));
            if (!isNew)
            {
                if (frontier && !locations[host].Frontier) locations[host] = (location, true);
                return;
            }
            var probe = Task.Run(async () =>
            {
                var radio = await ProbeLocationAsync(location, frontier, ct).ConfigureAwait(false);
                if (radio is not null && results.TryAdd(radio.FsapiUrl.Host + ":" + radio.FsapiUrl.Port, radio))
                    found?.Invoke(radio);
            }, CancellationToken.None);
            lock (probesLock) probes.Add(probe);
        }

        var sockets = LocalAddresses().Select(a => TryOpen(a)).Where(s => s is not null).Cast<UdpClient>().ToList();
        if (sockets.Count == 0)
        {
            var any = TryOpen(IPAddress.Any);
            if (any is not null) sockets.Add(any);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(duration);
        try
        {
            var receivers = sockets.Select(s => ReceiveLoopAsync(s, OnResponse, stop.Token)).ToList();
            // Send each search a few times: UDP gets lost and radios in standby answer slowly.
            for (var round = 0; round < 3 && !stop.IsCancellationRequested; round++)
            {
                foreach (var socket in sockets)
                    foreach (var st in SearchTargets)
                    {
                        var msg = Encoding.ASCII.GetBytes(
                            "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: " + st + "\r\n\r\n");
                        try { await socket.SendAsync(msg, msg.Length, Multicast).ConfigureAwait(false); } catch (SocketException) { }
                    }
                try { await Task.Delay(TimeSpan.FromMilliseconds(800), stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { }
            }
            await Task.WhenAll(receivers).ConfigureAwait(false);
        }
        finally
        {
            foreach (var s in sockets) s.Dispose();
        }

        Task[] pending;
        lock (probesLock) pending = probes.ToArray();
        await Task.WhenAll(pending).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return results.Values.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Diagnostics: every SSDP answer to ssdp:all (sender, ST, LOCATION), without checking anything.</summary>
    public static async Task<IReadOnlyList<(string Address, string St, string Location)>> ListAllAsync(TimeSpan duration, CancellationToken ct = default)
    {
        var seen = new ConcurrentDictionary<(string, string, string), byte>();
        var sockets = LocalAddresses().Select(a => TryOpen(a)).Where(s => s is not null).Cast<UdpClient>().ToList();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(duration);
        try
        {
            var receivers = sockets.Select(s => ReceiveLoopAsync(s, (text, from) =>
            {
                var h = ParseHeaders(text);
                seen.TryAdd((from.ToString(), h.GetValueOrDefault("ST") ?? "", h.GetValueOrDefault("LOCATION") ?? ""), 0);
            }, stop.Token)).ToList();
            var msg = Encoding.ASCII.GetBytes(SearchMessage("ssdp:all"));
            foreach (var s in sockets)
                try { await s.SendAsync(msg, msg.Length, Multicast).ConfigureAwait(false); } catch (SocketException) { }
            await Task.WhenAll(receivers).ConfigureAwait(false);
        }
        finally
        {
            foreach (var s in sockets) s.Dispose();
        }
        return seen.Keys.OrderBy(k => k.Item1).ThenBy(k => k.Item2).ToList();
    }

    private static string SearchMessage(string st) =>
        "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: " + st + "\r\n\r\n";

    private static async Task ReceiveLoopAsync(UdpClient socket, Action<string, IPAddress> onResponse, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var r = await socket.ReceiveAsync(ct).ConfigureAwait(false);
                onResponse(Encoding.UTF8.GetString(r.Buffer), r.RemoteEndPoint.Address);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException)
            {
                // ICMP port unreachable etc. on some adapters: keep listening.
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }

    private static UdpClient? TryOpen(IPAddress local)
    {
        try
        {
            var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(local, 0));
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
            if (!local.Equals(IPAddress.Any))
                udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            return udp;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    /// <summary>IPv4 addresses of network adapters that are up (no loopback).</summary>
    private static IEnumerable<IPAddress> LocalAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.SupportsMulticast)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
            .Distinct();

    internal static Dictionary<string, string> ParseHeaders(string response)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in response.Split("\r\n").Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        return headers;
    }

    // ------------------------------------------------------------------ probing

    /// <summary>
    /// Confirms an SSDP answer. Radios publish the FSAPI URL at http://&lt;ip&gt;/devices (port 80);
    /// the description in LOCATION (usually port 8080) gives at least the name.
    /// </summary>
    private static async Task<DiscoveredRadio?> ProbeLocationAsync(Uri location, bool frontier, CancellationToken ct)
    {
        var host = location.Host;
        var radio = await ReadDevicesAsync(new Uri($"http://{host}/devices"), host, ct).ConfigureAwait(false);
        if (radio is not null) return radio;
        if (!location.IsDefaultPort)
        {
            var hostPort = $"{host}:{location.Port}";
            radio = await ReadDevicesAsync(new Uri($"http://{hostPort}/devices"), hostPort, ct).ConfigureAwait(false);
            if (radio is not null) return radio;
        }
        if (!frontier) return null;
        var name = await ReadDescriptionNameAsync(location, ct).ConfigureAwait(false);
        return new DiscoveredRadio(host, FsapiClient.UrlFromHost(host), name ?? host);
    }

    /// <summary>
    /// Checks an address typed by the user ("192.168.1.20", "radio:8080", "http://…/fsapi"):
    /// /devices first, then a GET of the friendly name, where even "wrong PIN" (HTTP 403) proves FSAPI.
    /// Returns null when nothing FSAPI-like answers.
    /// </summary>
    public static async Task<DiscoveredRadio?> ProbeHostAsync(string host, string pin = FsapiClient.DefaultPin, CancellationToken ct = default)
    {
        var fsapi = FsapiClient.UrlFromHost(host);
        var authority = fsapi.IsDefaultPort ? fsapi.Host : $"{fsapi.Host}:{fsapi.Port}";
        var radio = await ReadDevicesAsync(new Uri($"{fsapi.Scheme}://{authority}/devices"), host.Trim(), ct).ConfigureAwait(false);
        if (radio is not null) return radio;

        try
        {
            var url = new Uri(fsapi.ToString().TrimEnd('/') + "/GET/" + Nodes.FriendlyName + "?pin=" + Uri.EscapeDataString(pin));
            using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Forbidden)
                return new DiscoveredRadio(host.Trim(), fsapi, host.Trim());
            if (!response.IsSuccessStatusCode) return null;
            var doc = XDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (doc.Root?.Name.LocalName != "fsapiResponse") return null;
            var name = doc.Root.Element("value")?.Elements().FirstOrDefault()?.Value;
            return new DiscoveredRadio(host.Trim(), fsapi, string.IsNullOrWhiteSpace(name) ? host.Trim() : name);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>GET /devices → &lt;netRemote&gt;&lt;friendlyName/&gt;&lt;webfsapi/&gt;&lt;/netRemote&gt;.</summary>
    private static async Task<DiscoveredRadio?> ReadDevicesAsync(Uri url, string host, CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var doc = XDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var root = doc.Root;
            var webfsapi = root?.Descendants().FirstOrDefault(e => e.Name.LocalName == "webfsapi")?.Value.Trim();
            if (root is null || string.IsNullOrEmpty(webfsapi) || !Uri.TryCreate(webfsapi, UriKind.Absolute, out var fsapi)) return null;
            var name = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "friendlyName")?.Value.Trim();
            return new DiscoveredRadio(host, fsapi, string.IsNullOrEmpty(name) ? host : name);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>
    /// URL of the radio's own picture from its UPnP description (iconList in dd.xml, on real radios at
    /// port 8080): the largest icon, PNG preferred. Null when the radio publishes none.
    /// </summary>
    public static async Task<Uri?> GetIconUrlAsync(string host, CancellationToken ct = default)
    {
        var fsapi = FsapiClient.UrlFromHost(host);
        var candidates = new List<Uri> { new($"http://{fsapi.Host}:8080/dd.xml") };
        if (!fsapi.IsDefaultPort && fsapi.Port != 8080) candidates.Add(new Uri($"http://{fsapi.Host}:{fsapi.Port}/dd.xml"));
        foreach (var description in candidates)
        {
            try
            {
                var doc = XDocument.Parse(await Http.GetStringAsync(description, ct).ConfigureAwait(false));
                string? Child(XElement e, string name) => e.Elements().FirstOrDefault(x => x.Name.LocalName == name)?.Value.Trim();
                var best = doc.Descendants().Where(e => e.Name.LocalName == "icon")
                    .Select(e => (Url: Child(e, "url"), Width: int.TryParse(Child(e, "width"), out var w) ? w : 0, Mime: Child(e, "mimetype") ?? ""))
                    .Where(i => !string.IsNullOrEmpty(i.Url))
                    .OrderByDescending(i => i.Width)
                    .ThenBy(i => i.Mime == "image/png" ? 0 : 1)
                    .FirstOrDefault();
                if (best.Url is not null) return new Uri(description, best.Url);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException or UriFormatException)
            {
                ct.ThrowIfCancellationRequested();
            }
        }
        return null;
    }

    /// <summary>Downloads the radio's picture (see <see cref="GetIconUrlAsync"/>); null when there is none.</summary>
    /// <summary>
    /// Firmware version and radio ID read with the PIN alone, without creating a session, so a radio
    /// that is controlled from elsewhere (UNDOK, another WinDok) is not disturbed. Nulls when unavailable.
    /// </summary>
    public static async Task<(string? Firmware, string? RadioId)> ReadIdentityAsync(Uri fsapiUrl, string pin, CancellationToken ct = default)
    {
        async Task<string?> Read(string node)
        {
            try
            {
                var url = new Uri(fsapiUrl.ToString().TrimEnd('/') + "/GET/" + node + "?pin=" + Uri.EscapeDataString(pin));
                var root = XDocument.Parse(await Http.GetStringAsync(url, ct)).Root;
                if (root is null || FsapiClient.ParseStatus(root.Element("status")?.Value) != FsapiStatus.Ok) return null;
                return root.Element("value")?.Value is { Length: > 0 } text ? text.Trim() : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException)
            {
                return null;
            }
        }
        return (await Read(Nodes.Version), await Read(Nodes.RadioId));
    }

    public static async Task<byte[]?> DownloadIconAsync(string host, CancellationToken ct = default)
    {
        var url = await GetIconUrlAsync(host, ct).ConfigureAwait(false);
        if (url is null) return null;
        try
        {
            return await Http.GetByteArrayAsync(url, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static async Task<string?> ReadDescriptionNameAsync(Uri location, CancellationToken ct)
    {
        try
        {
            var doc = XDocument.Parse(await Http.GetStringAsync(location, ct).ConfigureAwait(false));
            return doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "friendlyName")?.Value.Trim();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }
}
