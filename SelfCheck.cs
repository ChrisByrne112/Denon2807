using System.Text;
using System.Net.Http.Json;

namespace Denon2807;

internal static class SelfCheck
{
    public static void Run()
    {
        var controls = Catalog.Sections.SelectMany(page => page.Controls).ToArray();
        var commands = controls.SelectMany(control => control.Choices.Select(choice => choice.Wire)
            .Concat(control.Query is { } query ? [query] : [])).ToHashSet();
        foreach (var command in commands)
            Require(Encoding.ASCII.GetString(ReceiverLink.Encode(command)) == command + "\r", command);
        foreach (var required in new[] { "MV795", "CVSW 00", "Z2MU?", "SICDR/TAPE", "MSUSER1 MEMORY",
                     "PSROOM EQ:FRONT", "PSDELAY 200", "TPMEMORY", "IPA", "SSMEN ON", "SYPANEL+V LOCK ON" })
            Require(commands.Contains(required), required);
        Require(!commands.Any(command => command.StartsWith("Z3")), "AVR-2807 has no Zone 3");
        Require(Catalog.Tune(101.5m, "FM") == "TF010150", "FM wire format");
        Require(Catalog.Tune(1050, "AM") == "TF105000", "AM wire format");
        Require(Catalog.Tune(1, "XM") == "TFXM001", "XM wire format");
        Require(ReceiverWindow.Volume("795") == $"{-0.5:0.0} dB", "Half-step volume decoding");
        Require(ReceiverWindow.Volume("99") == "minimum", "Minimum volume decoding");

        using var demo = new ReceiverLink(null);
        var events = new List<string>();
        demo.Traffic += (direction, frame) => { if (direction == "RX") events.Add(frame); };
        demo.Send("SICD").GetAwaiter().GetResult();
        demo.Send("SI?").GetAwaiter().GetResult();
        Require(events.SequenceEqual(new[] { "SICD", "SICD" }), "Demo source set and query");
    }

    public static async Task RunWeb()
    {
        var status = new RemoteSnapshot(false, "Test", "—", "—", "—", "—", "—", "—", "—", "—", "—", "—");
        string? receivedCommand = null;
        using var server = new WebRemoteServer(() => Task.FromResult(status), command =>
        {
            receivedCommand = command;
            return Task.CompletedTask;
        }, () => Task.CompletedTask);
        await server.StartAsync();
        using var client = new HttpClient();
        var page = await client.GetStringAsync("http://127.0.0.1:2807/");
        Require(page.Contains("Denon AVR-2807", StringComparison.Ordinal), "Phone page is served");
        var unauthorised = await client.GetAsync("http://127.0.0.1:2807/api/status");
        Require(unauthorised.StatusCode == System.Net.HttpStatusCode.Unauthorized, "Phone API requires its access key");
        client.DefaultRequestHeaders.Add("X-Denon-Key", server.AccessKey);
        var authorised = await client.GetAsync("http://127.0.0.1:2807/api/status");
        Require(authorised.IsSuccessStatusCode, "Phone API accepts its access key");
        var commandResult = await client.PostAsJsonAsync("http://127.0.0.1:2807/api/command", new { command = "MVUP" });
        Require(commandResult.IsSuccessStatusCode && receivedCommand == "MVUP", "Phone API sends allowed commands");
        Console.WriteLine("Web server check passed.");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException($"Check failed: {description}");
    }
}
