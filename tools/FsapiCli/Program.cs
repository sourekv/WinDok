using WinDok.Fsapi;

// Console test tool: discovery and FSAPI requests without the UI.
// Usage: FsapiCli scan | ssdp | info <host> | status <host> | modes <host> | presets <host> | nav <host> | eq <host> | clock <host>
//        get <host> <node> | set <host> <node> <value> | list <host> <node>
// Options: --pin 1234

var pin = FsapiClient.DefaultPin;
var rest = new List<string>();
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--pin" && i + 1 < args.Length) pin = args[++i];
    else rest.Add(args[i]);
}

if (rest.Count == 0)
{
    Console.WriteLine("Usage: FsapiCli scan | ssdp | info|icon|status|modes|presets|nav|eq|clock <host> | get|list <host> <node> | set <host> <node> <value> [--pin 1234]");
    return 1;
}

try
{
    if (rest[0] == "scan")
    {
        Console.WriteLine("Searching (SSDP) for 6 s…");
        var radios = await RadioDiscovery.DiscoverAsync(TimeSpan.FromSeconds(6), r => Console.WriteLine($"  found {r.Name}  {r.Host}  {r.FsapiUrl}"));
        Console.WriteLine($"{radios.Count} radio(s).");
        return 0;
    }

    if (rest[0] == "ssdp")
    {
        // Every SSDP answer (ssdp:all), to see what the network announces.
        foreach (var (address, st, location) in await RadioDiscovery.ListAllAsync(TimeSpan.FromSeconds(4)))
            Console.WriteLine($"{address,-15} {st,-60} {location}");
        return 0;
    }

    if (rest.Count < 2) throw new ArgumentException("Missing host.");
    var probe = await RadioDiscovery.ProbeHostAsync(rest[1], pin);
    var url = probe?.FsapiUrl ?? FsapiClient.UrlFromHost(rest[1]);
    using var radio = new Radio(new FsapiClient(url, pin));
    switch (rest[0])
    {
        case "info":
            var info = await radio.GetInfoAsync();
            Console.WriteLine($"FSAPI:   {url}\nSession: {radio.Client.SessionId}\nName:    {info.FriendlyName}\nVersion: {info.Version}\nId:      {info.RadioId}\nVolume steps: {info.VolumeSteps}");
            break;
        case "icon":
            Console.WriteLine(await RadioDiscovery.GetIconUrlAsync(rest[1]) is { } icon ? icon : "(no icon)");
            break;
        case "status":
            Console.WriteLine(await radio.GetStatusAsync());
            break;
        case "modes":
            foreach (var m in await radio.GetModesAsync()) Console.WriteLine($"  {m.Key,3}  {m.Id,-12} {m.Label}{(m.Selectable ? "" : "  (not selectable)")}");
            break;
        case "presets":
            foreach (var p in await radio.GetPresetsAsync()) Console.WriteLine($"  {p.Number,3}  {(p.IsEmpty ? "(empty)" : p.Name)}");
            break;
        case "nav":
            foreach (var n in await radio.GetNavListAsync()) Console.WriteLine($"  {n.Key,4}  {(n.IsFolder ? "[" + n.Name + "]" : n.Name)}");
            break;
        case "eq":
            foreach (var e in await radio.GetEqPresetsAsync()) Console.WriteLine($"  {e.Key,3}  {e.Label}");
            break;
        case "clock":
            var clock = await radio.GetClockAsync();
            if (clock is null) { Console.WriteLine("(no clock)"); break; }
            var sources = await radio.GetClockSourcesAsync();
            Console.WriteLine($"Time:       {clock.LocalTime:yyyy-MM-dd HH:mm:ss}");
            Console.WriteLine($"Format:     {(clock.Is24Hour ? "24 h" : "12 h")}");
            Console.WriteLine($"Source:     {sources.FirstOrDefault(s => s.Key == clock.Source)?.Id ?? clock.Source.ToString()}  (choices: {string.Join(", ", sources.Select(s => s.Id))})");
            Console.WriteLine($"UTC offset: {clock.UtcOffsetSeconds} s");
            Console.WriteLine($"DST:        {clock.Dst}");
            Console.WriteLine($"Sleep:      {(await radio.GetStatusAsync()).SleepSeconds} s");
            break;
        case "get":
            Console.WriteLine(await radio.Client.GetAsync(rest[2]));
            break;
        case "list":
            foreach (var item in await radio.Client.ListAsync(rest[2]))
                Console.WriteLine($"  {item.Key,4}  " + string.Join("  ", item.Fields.Select(f => $"{f.Key}={f.Value.Text}")));
            break;
        case "set":
            await radio.Client.SetAsync(rest[2], rest[3]);
            Console.WriteLine("OK");
            break;
        default:
            throw new ArgumentException("Unknown command " + rest[0]);
    }
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"{ex.GetType().Name}: {ex.Message}");
    return 2;
}
