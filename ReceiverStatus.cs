using System.Globalization;

namespace Denon2807;

internal sealed class ReceiverStatus
{
    public static readonly string[] Queries = ["PW?", "ZM?", "SI?", "MV?", "MU?", "MS?", "Z2?", "Z2MU?"];
    private readonly Dictionary<string, string> values = [];

    public void Clear() => values.Clear();

    public void Record(string line)
    {
        if (line.Length < 3) return;
        var prefix = line[..2];
        var value = line[2..];
        if (prefix == "Z2")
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
        Get("Z2 power"), Get("Z2 input"), Get("Z2 volume"), Get("Z2 mute"));

    private string Get(string key) => values.GetValueOrDefault(key, "—");

    internal static string? Volume(string code)
    {
        if (code == "99") return "minimum";
        if (code.Length is not (2 or 3) || code.Length == 3 && code[2] != '5' ||
            !int.TryParse(code.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var whole) ||
            whole > 98 || whole == 98 && code.Length == 3) return null;
        return $"{whole - 80 + (code.Length == 3 ? 0.5 : 0):0.0} dB";
    }
}
