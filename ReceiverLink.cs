using System.Diagnostics;
using System.Globalization;
using System.IO.Ports;
using System.Text;

namespace Denon2807;

internal sealed class ReceiverLink : IDisposable
{
    private readonly SerialPort? port;
    private readonly SemaphoreSlim sendLock = new(1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly List<byte> frame = [];
    private bool overflow;
    private long lastSend;
    private int delayMs;
    private readonly Dictionary<string, string> demo = new()
    {
        ["PW"] = "STANDBY", ["ZM"] = "OFF", ["MV"] = "40", ["MU"] = "OFF",
        ["SI"] = "DVD", ["MS"] = "STEREO", ["Z2MU"] = "OFF", ["Z2"] = "OFF",
        ["Z2 source"] = "CD", ["Z2 volume"] = "40"
    };
    private readonly Dictionary<string, string> demoLevels =
        Catalog.Channels.ToDictionary(channel => channel.Code, _ => "50");

    public event Action<string, string>? Traffic;

    public ReceiverLink(string? portName)
    {
        if (portName is null) return;
        port = new SerialPort(portName, 9600, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            WriteTimeout = 750,
            ReadTimeout = 250
        };
        try
        {
            port.Open();
            port.DataReceived += Read;
            Read(port, null);
        }
        catch
        {
            port.Dispose();
            throw;
        }
    }

    public static byte[] Encode(string command)
    {
        if (command.Length is < 2 or > 134 || command.Any(ch => ch < ' ' || ch > '~'))
            throw new ArgumentException("Enter one printable ASCII command, without a line ending.");
        return Encoding.ASCII.GetBytes(command + "\r");
    }

    public async Task Send(string command)
    {
        var bytes = Encode(command);
        await sendLock.WaitAsync(lifetime.Token);
        try
        {
            var remaining = TimeSpan.FromMilliseconds(delayMs) - Stopwatch.GetElapsedTime(lastSend);
            if (remaining > TimeSpan.Zero)
                await Task.Delay(remaining, lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            if (port is { } serial)
                await Task.Run(() => serial.Write(bytes, 0, bytes.Length));
            Traffic?.Invoke("TX", command);
            if (port is null) Simulate(command);
            lastSend = Stopwatch.GetTimestamp();
            delayMs = command == "PWON" ? 4000 : command.EndsWith('?') || command == "IPA" ? 220 : 60;
        }
        finally { sendLock.Release(); }
    }

    private void Read(object sender, SerialDataReceivedEventArgs? args)
    {
        if (lifetime.IsCancellationRequested || port is null) return;
        try
        {
            lock (frame)
            {
                var bytes = new byte[256];
                while (port.BytesToRead is var available && available > 0)
                {
                    var count = port.Read(bytes, 0, Math.Min(bytes.Length, available));
                    foreach (var value in bytes.AsSpan(0, count))
                    {
                        if (value == 13)
                        {
                            if (!overflow && frame.Count > 0)
                            {
                                var data = frame.ToArray();
                                var nul = Array.IndexOf(data, (byte)0, data.Length >= 5 && data[0] == 'I' &&
                                    data[1] == 'P' && data[2] == 'A' && data[3] is >= (byte)'1' and <= (byte)'8' ? 5 : 0);
                                var line = Encoding.Latin1.GetString(data, 0, nul < 0 ? data.Length : nul);
                                Traffic?.Invoke("RX", line);
                            }
                            frame.Clear();
                            overflow = false;
                        }
                        else if (value != 10 || frame.Count != 0)
                        {
                            if (frame.Count < 134) frame.Add(value);
                            else overflow = true;
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
        {
            if (!lifetime.IsCancellationRequested) Traffic?.Invoke("ERR", ex.Message);
        }
    }

    private void Simulate(string command)
    {
        if (command.StartsWith("CV", StringComparison.Ordinal) && SimulateChannelLevel(command)) return;
        var key = demo.Keys.OrderByDescending(x => x.Length)
            .FirstOrDefault(prefix => command.StartsWith(prefix, StringComparison.Ordinal));
        if (key is null || command.StartsWith("MSUSER", StringComparison.Ordinal))
        {
            Traffic?.Invoke("DEMO", "Command logged. This control needs a real receiver to return a response.");
            return;
        }
        var value = command[key.Length..];
        if (key == "Z2" && value == "?")
        {
            foreach (var field in new[] { "Z2", "Z2 source", "Z2 volume" })
                Traffic?.Invoke("RX", "Z2" + demo[field]);
            return;
        }
        var fieldName = key == "Z2" && value is not ("ON" or "OFF")
            ? char.IsAsciiDigit(value.FirstOrDefault()) || value is "UP" or "DOWN" ? "Z2 volume" : "Z2 source"
            : key;
        if (value is "UP" or "DOWN" && fieldName is "MV" or "Z2 volume")
        {
            var stored = demo[fieldName];
            var current = int.TryParse(stored.AsSpan(0, Math.Min(2, stored.Length)), out var level) && level != 99 ? level : 40;
            value = Math.Clamp(current + (value == "UP" ? 1 : -1), key == "MV" ? 0 : 10, 98).ToString("00");
        }
        if (value.Length > 0 && !value.EndsWith('?')) demo[fieldName] = value;
        Traffic?.Invoke("RX", key + demo[fieldName]);
        if (command is "PWON" or "PWSTANDBY")
        {
            demo["ZM"] = command == "PWON" ? "ON" : "OFF";
            Traffic?.Invoke("RX", "ZM" + demo["ZM"]);
        }
    }

    private bool SimulateChannelLevel(string command)
    {
        if (command == "CV?")
        {
            foreach (var (name, code) in demoLevels)
                Traffic?.Invoke("RX", $"CV{name} {code}");
            return true;
        }

        var separator = command.IndexOf(' ');
        if (separator < 0) return false;
        var channel = command[2..separator];
        var value = command[(separator + 1)..];
        if (!demoLevels.TryGetValue(channel, out var current)) return false;
        if (value is "UP" or "DOWN")
        {
            var currentLevel = ReceiverStatus.ChannelLevel(current) ?? -12;
            var encoded = 50 + Math.Clamp(currentLevel + (value == "UP" ? 0.5m : -0.5m), -12, 12);
            var whole = Math.Floor(encoded);
            value = whole.ToString("00", CultureInfo.InvariantCulture) + (encoded == whole ? "" : "5");
        }
        if (ReceiverStatus.ChannelLevel(value) is null && !(channel == "SW" && value == "00")) return false;
        demoLevels[channel] = value;
        Traffic?.Invoke("RX", $"CV{channel} {value}");
        return true;
    }

    public void Dispose()
    {
        lifetime.Cancel();
        if (port is null) return;
        port.DataReceived -= Read;
        port.Dispose();
    }
}
