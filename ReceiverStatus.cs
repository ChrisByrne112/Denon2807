using System.Globalization;

namespace Denon2807;

internal sealed class ReceiverStatus
{
    public static readonly string[] Queries = ["PW?", "ZM?", "SI?", "MV?", "MU?", "MS?", "Z2?", "Z2MU?", "CV?"];
    private readonly Dictionary<string, string> values = [];
    private readonly Dictionary<string, string> channelLevels = [];

    public void Clear()
    {
        values.Clear();
        channelLevels.Clear();
    }

    public void Record(string line)
    {
        if (line.Length < 3) return;
        var prefix = line[..2];
        var value = line[2..];
        if (prefix == "CV")
        {
            var separator = value.IndexOf(' ');
            if (separator < 0) return;
            var channel = value[..separator];
            var code = value[(separator + 1)..].Trim();
            if (!Catalog.Channels.Any(item => item.Code == channel)) return;
            if (channel == "SW" && code == "00") channelLevels[channel] = "Off";
            else if (ChannelLevel(code) is { } level) channelLevels[channel] = $"{level:0.0} dB";
        }
        else if (prefix == "Z2")
        {
            if (value is "ON" or "OFF") values["Z2 power"] = value;
            else if (value is "MUON" or "MUOFF") values["Z2 mute"] = value[2..];
            else if (Volume(value) is { } volume) values["Z2 volume"] = volume;
            else values["Z2 input"] = value;
        }
        else if (prefix == "MV" && Volume(value) is { } volume) values[prefix] = volume;
        else if (prefix is "PW" or "ZM" or "SI" or "MU" ||
                 prefix == "MS" && !value.StartsWith("USER", StringComparison.Ordinal))
            values[prefix] = value.TrimEnd();
    }

    public RemoteSnapshot Snapshot(bool connected, string connection) => new(
        connected, connection, Get("PW"), Get("ZM"), Get("SI"), Get("MV"), Get("MU"), Get("MS"),
        Get("Z2 power"), Get("Z2 input"), Get("Z2 volume"), Get("Z2 mute"), new Dictionary<string, string>(channelLevels));

    private string Get(string key) => values.GetValueOrDefault(key, "—");

    internal static decimal? ChannelLevel(string code)
    {
        if (code.Length is not (2 or 3) || code.Length == 3 && code[2] != '5' ||
            !int.TryParse(code.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var whole))
            return null;
        var level = whole - 50 + (code.Length == 3 ? 0.5m : 0);
        return level is >= -12 and <= 12 ? level : null;
    }

    internal static string? Volume(string code)
    {
        if (code == "99") return "minimum";
        if (code.Length is not (2 or 3) || code.Length == 3 && code[2] != '5' ||
            !int.TryParse(code.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var whole) ||
            whole > 98 || whole == 98 && code.Length == 3) return null;
        return $"{whole - 80 + (code.Length == 3 ? 0.5 : 0):0.0} dB";
    }
}
