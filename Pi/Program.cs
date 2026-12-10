namespace Denon2807;

internal static class PiProgram
{
    private const string Usage = "Usage: Denon2807.Pi --port /dev/ttyUSB0 | --demo | --check | --web-check";

    public static async Task<int> Main(string[] args)
    {
        if (args is ["--help"] or ["-h"])
        {
            Console.WriteLine(Usage);
            return 0;
        }
        if (args is not (["--demo"] or ["--check"] or ["--web-check"] or ["--port", { Length: > 0 }]))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        try
        {
            if (args is ["--check"]) SelfCheck.Run();
            else if (args is ["--web-check"]) await SelfCheck.RunWeb();
            else await RunRemote(args is ["--port", var port] ? port : null);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static async Task RunRemote(string? port)
    {
        // Resolve a persistent /dev/serial/by-id link to its device node.
        var device = port is not null && OperatingSystem.IsLinux()
            ? File.ResolveLinkTarget(port, returnFinalTarget: true)?.FullName ?? port
            : port;
        using var link = new ReceiverLink(device);
        var state = new ReceiverStatus();
        var stateLock = new object();
        var receivedReply = false;
        using var receiverGate = new SemaphoreSlim(1);

        link.Traffic += (direction, line) =>
        {
            if (direction == "RX")
            {
                lock (stateLock)
                {
                    state.Record(line);
                    receivedReply = true;
                }
            }
            else if (direction == "ERR") Console.Error.WriteLine($"Serial: {line}");
        };

        Task<RemoteSnapshot> Snapshot()
        {
            lock (stateLock)
            {
                var connection = port is null ? "Demo mode" :
                    receivedReply ? "Receiver responded" : "Serial open · awaiting receiver";
                return Task.FromResult(state.Snapshot(true, connection));
            }
        }

        async Task WithReceiver(Func<Task> action)
        {
            if (!await receiverGate.WaitAsync(0))
                throw new InvalidOperationException("The receiver is busy. Try again in a moment.");
            try { await action(); }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException)
            {
                Console.Error.WriteLine($"Serial: {ex.Message}");
                throw new InvalidOperationException("Serial communication failed. Check the adapter and receiver.", ex);
            }
            finally { receiverGate.Release(); }
        }

        Task Refresh() => WithReceiver(async () =>
        {
            foreach (var query in ReceiverStatus.Queries)
                await link.Send(query);
        });

        using var server = new WebRemoteServer(Snapshot, command => WithReceiver(() => link.Send(command)), Refresh);
        await server.StartAsync();
        Console.WriteLine($"Phone URL: {server.PhoneUrl}");
        try { await Refresh(); }
        catch (InvalidOperationException ex) { Console.Error.WriteLine(ex.Message); }
        await server.WaitForShutdownAsync();
    }
}
