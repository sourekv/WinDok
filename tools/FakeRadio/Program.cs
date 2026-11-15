using FakeRadio;

// Simulated FSAPI radio for testing WinDok without hardware.
// Usage: FakeRadio [port] [--pin 1234] [--name "Fake Radio"] [--no-multiple] [--no-ssdp] [--no-preset-delete]
var port = 8099;
var pin = "1234";
var name = "Fake Radio";
var multiple = true;
var ssdp = true;
var presetDelete = true;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--pin": pin = args[++i]; break;
        case "--name": name = args[++i]; break;
        case "--no-multiple": multiple = false; break;
        case "--no-ssdp": ssdp = false; break;
        case "--no-preset-delete": presetDelete = false; break;
        default: port = int.Parse(args[i]); break;
    }
}

using var server = new FakeRadioServer(port, pin, name, multiple, presetDelete);
server.Start(ssdp);
Console.WriteLine($"Fake radio \"{name}\" at http://localhost:{port}/fsapi (PIN {pin}). In WinDok add the address localhost:{port}. Ctrl+C to stop.");
var done = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.TrySetResult(); };
await done.Task;
