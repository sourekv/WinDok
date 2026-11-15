using System.Globalization;
using System.Net;
using System.Xml.Linq;

namespace WinDok.Fsapi;

/// <summary>Result code of an FSAPI request (the &lt;status&gt; element).</summary>
public enum FsapiStatus
{
    Ok,
    Fail,
    PacketBad,
    NodeDoesNotExist,
    NodeBlocked,
    Timeout,
    ListEnd,
    Unknown,
}

/// <summary>Failed FSAPI request: either an FSAPI status other than FS_OK, or an HTTP error.</summary>
public sealed class FsapiException : Exception
{
    public FsapiException(string message, FsapiStatus status = FsapiStatus.Unknown, string? node = null, HttpStatusCode? httpStatus = null)
        : base(message)
    {
        Status = status;
        Node = node;
        HttpStatus = httpStatus;
    }

    public FsapiStatus Status { get; }
    public string? Node { get; }
    public HttpStatusCode? HttpStatus { get; }

    /// <summary>HTTP 403: the radio rejected the PIN.</summary>
    public bool IsWrongPin => HttpStatus == HttpStatusCode.Forbidden;
}

/// <summary>One typed value, e.g. &lt;u8&gt;1&lt;/u8&gt; or &lt;c8_array&gt;Radio&lt;/c8_array&gt;.</summary>
public sealed record FsapiValue(string Type, string Raw)
{
    public static readonly FsapiValue Empty = new("c8_array", "");

    public string Text => Raw;

    public long Number => long.TryParse(Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    public bool Flag => Number != 0;

    internal static FsapiValue Parse(XElement? value)
    {
        var typed = value?.Elements().FirstOrDefault();
        return typed is null ? Empty : new FsapiValue(typed.Name.LocalName, typed.Value);
    }

    public override string ToString() => $"{Type}:{Raw}";
}

/// <summary>One item of an FSAPI list (LIST_GET_NEXT): a key and named fields.</summary>
public sealed record FsapiListItem(long Key, IReadOnlyDictionary<string, FsapiValue> Fields)
{
    public string Text(string field) => Fields.TryGetValue(field, out var v) ? v.Text : "";
    public long Number(string field) => Fields.TryGetValue(field, out var v) ? v.Number : 0;
    public bool Has(string field) => Fields.ContainsKey(field);
}

/// <summary>
/// Low-level FSAPI client: http://&lt;radio&gt;/fsapi/{CREATE_SESSION, GET, SET, LIST_GET_NEXT, GET_MULTIPLE}.
/// Requests to one radio are serialized (the radios handle one request at a time badly).
/// The session is created on the first request and recreated once when the radio forgets it
/// (HTTP 404, typically after another controller such as a phone app opened its own session).
/// </summary>
public sealed class FsapiClient : IDisposable
{
    public const string DefaultPin = "1234";

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _sessionId;
    private bool _sessionTried;
    private bool _multipleUnsupported;

    public FsapiClient(Uri fsapiUrl, string pin = DefaultPin, HttpClient? http = null, TimeSpan? timeout = null)
    {
        BaseUrl = new Uri(fsapiUrl.ToString().TrimEnd('/') + "/");
        Pin = string.IsNullOrWhiteSpace(pin) ? DefaultPin : pin.Trim();
        _ownsHttp = http is null;
        // Radios close idle keep-alive connections early; do not reuse a connection idle for long.
        _http = http ?? new HttpClient(new SocketsHttpHandler { PooledConnectionIdleTimeout = TimeSpan.FromSeconds(4) })
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(8),
        };
    }

    /// <summary>Base of the API, e.g. http://192.168.1.20/fsapi/.</summary>
    public Uri BaseUrl { get; }

    public string Pin { get; }

    public string? SessionId => _sessionId;

    /// <summary>
    /// FSAPI URL for what the user typed: an IP or host name ("192.168.1.20", "radio.local:8080")
    /// or a full URL ("http://192.168.1.20/fsapi").
    /// </summary>
    public static Uri UrlFromHost(string host)
    {
        host = host.Trim();
        if (host.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || host.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            var uri = new Uri(host);
            return uri.AbsolutePath.Trim('/').Length == 0 ? new Uri(uri, "/fsapi") : uri;
        }
        return new Uri($"http://{host}/fsapi");
    }

    // ------------------------------------------------------------------ session

    /// <summary>Opens a new session (replaces the one held by any other controller of the radio).</summary>
    public async Task<string?> CreateSessionAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await CreateSessionCoreAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string?> CreateSessionCoreAsync(CancellationToken ct)
    {
        _sessionTried = true;
        _sessionId = null;
        var doc = await SendAsync($"CREATE_SESSION?pin={Uri.EscapeDataString(Pin)}", null, ct).ConfigureAwait(false);
        var root = doc.Root!;
        CheckStatus(root, "CREATE_SESSION");
        _sessionId = root.Element("sessionId")?.Value;
        return _sessionId;
    }

    // ------------------------------------------------------------------ requests

    public async Task<FsapiValue> GetAsync(string node, CancellationToken ct = default)
    {
        var root = await RequestAsync($"GET/{node}", null, node, ct).ConfigureAwait(false);
        CheckStatus(root, node);
        return FsapiValue.Parse(root.Element("value"));
    }

    public async Task<string> GetTextAsync(string node, CancellationToken ct = default) => (await GetAsync(node, ct).ConfigureAwait(false)).Text;

    public async Task<long> GetNumberAsync(string node, CancellationToken ct = default) => (await GetAsync(node, ct).ConfigureAwait(false)).Number;

    public Task SetAsync(string node, long value, CancellationToken ct = default) =>
        SetAsync(node, value.ToString(CultureInfo.InvariantCulture), ct);

    public async Task SetAsync(string node, string value, CancellationToken ct = default)
    {
        var root = await RequestAsync($"SET/{node}", "value=" + Uri.EscapeDataString(value), node, ct).ConfigureAwait(false);
        CheckStatus(root, node);
    }

    /// <summary>
    /// Several nodes in one request (GET_MULTIPLE). Older firmware without GET_MULTIPLE gets one GET
    /// per node. Nodes the radio does not know or refuses are missing from the result.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, FsapiValue>> GetMultipleAsync(IEnumerable<string> nodes, CancellationToken ct = default)
    {
        var list = nodes.Distinct().ToList();
        var result = new Dictionary<string, FsapiValue>(StringComparer.OrdinalIgnoreCase);
        if (list.Count == 0) return result;

        if (!_multipleUnsupported)
        {
            try
            {
                var query = string.Join("&", list.Select(n => "node=" + Uri.EscapeDataString(n)));
                var root = await RequestAsync("GET_MULTIPLE", query, null, ct).ConfigureAwait(false);
                if (root.Name.LocalName == "fsapiGetMultipleResponse")
                {
                    foreach (var r in root.Elements("fsapiResponse"))
                    {
                        var node = r.Element("node")?.Value;
                        if (node is not null && ParseStatus(r.Element("status")?.Value) == FsapiStatus.Ok)
                            result[node] = FsapiValue.Parse(r.Element("value"));
                    }
                    return result;
                }
                _multipleUnsupported = true;
            }
            catch (FsapiException ex) when (ex.HttpStatus is HttpStatusCode.NotFound or HttpStatusCode.BadRequest || ex.Status == FsapiStatus.PacketBad)
            {
                _multipleUnsupported = true;
            }
        }

        foreach (var node in list)
        {
            try
            {
                result[node] = await GetAsync(node, ct).ConfigureAwait(false);
            }
            catch (FsapiException ex) when (ex.HttpStatus is null)
            {
                // FS_NODE_DOES_NOT_EXIST etc.: the node is simply missing from the result.
            }
        }
        return result;
    }

    /// <summary>All items of a list node (LIST_GET_NEXT, paged), at most <paramref name="limit"/>.</summary>
    public async Task<IReadOnlyList<FsapiListItem>> ListAsync(string node, int limit = 500, CancellationToken ct = default)
    {
        var items = new List<FsapiListItem>();
        long start = -1;
        while (items.Count < limit)
        {
            var page = Math.Min(100, limit - items.Count);
            var root = await RequestAsync($"LIST_GET_NEXT/{node}/{start.ToString(CultureInfo.InvariantCulture)}",
                "maxItems=" + page.ToString(CultureInfo.InvariantCulture), node, ct).ConfigureAwait(false);
            var status = ParseStatus(root.Element("status")?.Value);
            if (status == FsapiStatus.ListEnd) break;
            CheckStatus(root, node);

            var pageItems = root.Elements("item").Select(ParseItem).ToList();
            items.AddRange(pageItems);
            if (pageItems.Count == 0 || root.Element("listend") is not null) break;
            start = pageItems[^1].Key;
        }
        return items;
    }

    private static FsapiListItem ParseItem(XElement item)
    {
        var fields = new Dictionary<string, FsapiValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in item.Elements("field"))
        {
            var name = (string?)f.Attribute("name");
            if (name is null) continue;
            var typed = f.Elements().FirstOrDefault();
            fields[name] = typed is null ? FsapiValue.Empty : new FsapiValue(typed.Name.LocalName, typed.Value);
        }
        var key = long.TryParse((string?)item.Attribute("key"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) ? k : -1;
        return new FsapiListItem(key, fields);
    }

    // ------------------------------------------------------------------ transport

    private async Task<XElement> RequestAsync(string path, string? query, string? node, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_sessionTried)
                await TryCreateSessionAsync(ct).ConfigureAwait(false);
            try
            {
                return (await SendAsync(path, Query(query), ct).ConfigureAwait(false)).Root!;
            }
            catch (HttpRequestException ex) when (ex.InnerException is IOException && !path.StartsWith("SET/", StringComparison.Ordinal))
            {
                // Connection dropped by the radio (stale keep-alive): a read is safe to repeat once.
                return (await SendAsync(path, Query(query), ct).ConfigureAwait(false)).Root!;
            }
            catch (FsapiException ex) when (ex.HttpStatus == HttpStatusCode.NotFound && _sessionId is not null)
            {
                // Session expired or taken over by another controller: open a new one and retry once.
                await TryCreateSessionAsync(ct).ConfigureAwait(false);
                return (await SendAsync(path, Query(query), ct).ConfigureAwait(false)).Root!;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Opens a session; radios without sessions keep working with the PIN alone.</summary>
    private async Task TryCreateSessionAsync(CancellationToken ct)
    {
        try
        {
            await CreateSessionCoreAsync(ct).ConfigureAwait(false);
        }
        catch (FsapiException ex) when (!ex.IsWrongPin)
        {
            _sessionId = null;
        }
    }

    private string Query(string? extra)
    {
        var q = "pin=" + Uri.EscapeDataString(Pin);
        if (_sessionId is not null) q += "&sid=" + Uri.EscapeDataString(_sessionId);
        return extra is null ? q : q + "&" + extra;
    }

    private async Task<XDocument> SendAsync(string path, string? query, CancellationToken ct)
    {
        var url = new Uri(BaseUrl, query is null ? path : path + (path.Contains('?') ? "&" : "?") + query);
        using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var message = response.StatusCode == HttpStatusCode.Forbidden
                ? "The radio rejected the PIN."
                : $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}";
            throw new FsapiException(message, FsapiStatus.Unknown, null, response.StatusCode);
        }
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        try
        {
            return XDocument.Parse(body);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new FsapiException("Invalid FSAPI response: " + ex.Message, FsapiStatus.PacketBad);
        }
    }

    private static void CheckStatus(XElement root, string node)
    {
        var text = root.Element("status")?.Value;
        var status = ParseStatus(text);
        if (status != FsapiStatus.Ok)
            throw new FsapiException($"{node}: {text ?? "no status"}", status, node);
    }

    public static FsapiStatus ParseStatus(string? status) => status switch
    {
        "FS_OK" => FsapiStatus.Ok,
        "FS_FAIL" => FsapiStatus.Fail,
        "FS_PACKET_BAD" => FsapiStatus.PacketBad,
        "FS_NODE_DOES_NOT_EXIST" => FsapiStatus.NodeDoesNotExist,
        "FS_NODE_BLOCKED" => FsapiStatus.NodeBlocked,
        "FS_TIMEOUT" => FsapiStatus.Timeout,
        "FS_LIST_END" => FsapiStatus.ListEnd,
        _ => FsapiStatus.Unknown,
    };

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
        _gate.Dispose();
    }
}
