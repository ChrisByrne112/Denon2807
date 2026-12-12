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
        Require(ReceiverStatus.Volume("795") == $"{-0.5:0.0} dB", "Half-step volume decoding");
        Require(ReceiverStatus.Volume("99") == "minimum", "Minimum volume decoding");

        using var demo = new ReceiverLink(null);
        var events = new List<string>();
        demo.Traffic += (direction, frame) => { if (direction == "RX") events.Add(frame); };
        demo.Send("SICD").GetAwaiter().GetResult();
        demo.Send("SI?").GetAwaiter().GetResult();
        Require(events.SequenceEqual(new[] { "SICD", "SICD" }), "Demo source set and query");

        var status = new ReceiverStatus();
        demo.Traffic += (direction, frame) => { if (direction == "RX") status.Record(frame); };
        demo.Send("MSSTEREO").GetAwaiter().GetResult();
        demo.Send("CVFL 495").GetAwaiter().GetResult();
        demo.Send("CVFL UP").GetAwaiter().GetResult();
        demo.Send("CVSBL 515").GetAwaiter().GetResult();
        demo.Send("CVSW 00").GetAwaiter().GetResult();
        demo.Send("CV?").GetAwaiter().GetResult();
        status.Record("CVFR 625"); // +12.5 dB is outside the supported range.
        var snapshot = status.Snapshot(true, "Demo");
        Require(snapshot.SoundMode == "STEREO", "Sound mode reply");
        Require(snapshot.ChannelLevels["FL"] == $"{0m:0.0} dB", "Channel level step");
        Require(snapshot.ChannelLevels["SBL"] == $"{1.5m:0.0} dB", "Half-step surround back level");
        Require(snapshot.ChannelLevels["FR"] == $"{0m:0.0} dB", "Out-of-range level ignored");
        Require(snapshot.ChannelLevels["SW"] == "Off", "Subwoofer off reply");
        status.Clear();
        Require(status.Snapshot(false, "Disconnected").ChannelLevels.Count == 0 &&
                snapshot.ChannelLevels.Count == Catalog.Channels.Length, "Channel status clears without changing earlier snapshots");
    }

    public static async Task RunWeb()
    {
        var state = new ReceiverStatus();
        state.Record("CVFL 495");
        var status = state.Snapshot(true, "Test");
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
        Require(page.Contains("MSSTEREO") && page.Contains("CVFL 495") && page.Contains("CVSW 00"),
            "Phone controls use the catalog's sound and channel commands");
        var unauthorised = await client.GetAsync("http://127.0.0.1:2807/api/status");
        Require(unauthorised.StatusCode == System.Net.HttpStatusCode.Unauthorized, "Phone API requires its access key");
        client.DefaultRequestHeaders.Add("X-Denon-Key", server.AccessKey);
        var authorised = await client.GetAsync("http://127.0.0.1:2807/api/status");
        Require(authorised.IsSuccessStatusCode, "Phone API accepts its access key");
        var reported = await authorised.Content.ReadFromJsonAsync<RemoteSnapshot>();
        Require(reported?.ChannelLevels["FL"] == $"{-0.5m:0.0} dB", "Channel level is returned as JSON");
        foreach (var command in new[] { "MVUP", "MSSTEREO", "CVFL 495", "CVSW 00" })
        {
            var result = await client.PostAsJsonAsync("http://127.0.0.1:2807/api/command", new { command });
            Require(result.IsSuccessStatusCode && receivedCommand == command, $"Phone API sends {command}");
        }
        Console.WriteLine("Web server check passed.");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException($"Check failed: {description}");
    }
}
