using FakeRadio;

// Simulated FSAPI radio for testing WinDok without hardware.
// Usage: FakeRadio [port] [--pin 1234] [--name "Fake Radio"] [--no-multiple] [--no-ssdp] [--no-preset-delete] [--no-clock] [--no-play-caps]
var port = 8099;
var pin = "1234";
var name = "Fake Radio";
var multiple = true;
var ssdp = true;
var presetDelete = true;
var clock = true;
var playCaps = true;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--pin": pin = args[++i]; break;
        case "--name": name = args[++i]; break;
        case "--no-multiple": multiple = false; break;
        case "--no-ssdp": ssdp = false; break;
        case "--no-preset-delete": presetDelete = false; break;
        case "--no-clock": clock = false; break;
        case "--no-play-caps": playCaps = false; break;
        default: port = int.Parse(args[i]); break;
    }
}

using var server = new FakeRadioServer(port, pin, name, multiple, presetDelete, clock) { PlayCapsSupported = playCaps };
server.Start(ssdp);
Console.WriteLine($"Fake radio \"{name}\" at http://localhost:{port}/fsapi (PIN {pin}). In WinDok add the address localhost:{port}. Ctrl+C to stop.");
var done = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.TrySetResult(); };
await done.Task;
