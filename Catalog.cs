using System.Globalization;

namespace Denon2807;

internal sealed record Choice(string Label, string Wire)
{
    public override string ToString() => Label;
}

internal sealed record ControlSpec(string Title, Choice[] Choices, string? Query = null, string? Note = null)
{
    public override string ToString() => Title;
}

internal sealed record Section(string Title, ControlSpec[] Controls)
{
    public override string ToString() => Title;
}

internal static class Catalog
{
    private const string Inputs = "PHONO|CD|TUNER|DVD|VDP|TV|DBS|VCR-1|VCR-2|V.AUX|CDR/TAPE";
    private const string Video = "DVD|VDP|TV|DBS|VCR-1|VCR-2|V.AUX|SOURCE";
    private const string Steps = "Volume up=UP|Volume down=DOWN";

    public static readonly (string Code, string Label)[] Channels =
    [
        ("FL", "Front left"), ("FR", "Front right"), ("C", "Centre"),
        ("SW", "Subwoofer"), ("SL", "Surround left"), ("SR", "Surround right"),
        ("SBL", "Surround back left"), ("SBR", "Surround back right"), ("SB", "Surround back (single)")
    ];

    public static readonly ControlSpec[] ChannelLevels = Channels.Select(channel => new ControlSpec(channel.Label,
        Choices($"CV{channel.Code} ", Steps + (channel.Code == "SW" ? "|Off (Direct mode)=00" : ""))
            .Concat(Levels($"CV{channel.Code} ", -12, 12, 50, true)).ToArray(), "CV?")).ToArray();

    public static readonly ControlSpec SoundMode = Options("Surround mode", "MS", "DIRECT|PURE DIRECT|STEREO|MULTI CH IN|MULTI CH DIRECT|MULTI CH PURE D|DOLBY PRO LOGIC|DOLBY PL2|DOLBY PL2X|DOLBY DIGITAL|DOLBY D EX|DTS NEO:6|DTS SURROUND|DTS ES DSCRT6.1|DTS ES MTRX6.1|WIDE SCREEN|5CH STEREO|7CH STEREO|SUPER STADIUM|ROCK ARENA|JAZZ CLUB|CLASSIC CONCERT|MONO MOVIE|MATRIX|VIDEO GAME|VIRTUAL", "MS?");

    public static readonly Section[] Sections =
    [
        new("Main zone", [
            Options("Receiver power", "PW", "Power on=ON|Standby=STANDBY", "PW?"),
            Options("Main zone power", "ZM", "On=ON|Off=OFF", "ZM?"),
            Options("Input source", "SI", Inputs, "SI?"),
            new("Master volume", Choices("MV", Steps + "|Minimum=99").Concat(
                Levels("MV", -80, 18, 80, true)).ToArray(), "MV?"),
            Options("Output mute", "MU", "Mute=ON|Unmute=OFF", "MU?")
        ]),
        new("Channel levels", ChannelLevels),
        new("Zone 2", [
            Options("Zone 2 power", "Z2", "On=ON|Off=OFF", "Z2?"),
            Options("Zone 2 input", "Z2", Inputs + "|Follow main input=SOURCE", "Z2?"),
            new("Zone 2 volume", Choices("Z2", Steps + "|Minimum=99").Concat(
                Levels("Z2", -70, 18, 80, false)).ToArray(), "Z2?",
                "Volume adjustment requires Power Amp Assign set to Zone 2."),
            Options("Zone 2 mute", "Z2MU", "Mute=ON|Unmute=OFF", "Z2MU?")
        ]),
        new("Input and routing", [
            Options("Recording source", "SR", Inputs + "|Follow main input=SOURCE", "SR?"),
            Options("Audio input mode", "SD", "AUTO|PCM|DTS|ANALOG|External input=EXT.IN-1", "SD?"),
            Options("Video source", "SV", Video, "SV?")
        ]),
        new("Surround and speakers", [
            SoundMode,
            Options("User presets", "MS", "Recall 1=USER1|Recall 2=USER2|Recall 3=USER3|Save to 1=USER1 MEMORY|Save to 2=USER2 MEMORY|Save to 3=USER3 MEMORY", "MSUSER ?"),
            Options("Tone defeat", "PSTONE DEFEAT ", "ON|OFF", "PSTONE DEFEAT ?"),
            Options("Surround back mode", "PSSB:", "MTRX ON|NON MTRX|PL2X CINEMA|PL2X MUSIC|OFF", "PSSB: ?"),
            Options("Cinema EQ", "PSCINEMA EQ.", "ON|OFF", "PSCINEMA EQ. ?"),
            Options("Decoder mode", "PSMODE:", "MUSIC|CINEMA|GAME|PRO LOGIC", "PSMODE: ?"),
            Options("Room EQ", "PSROOM EQ:", "AUDYSSEY|FRONT|FLAT|MANUAL|OFF", "PSROOM EQ: ?"),
            new("Audio delay", Choices("PSDELAY ", "Increase=UP|Decrease=DOWN")
                .Concat(Enumerable.Range(0, 201).Select(n => new Choice($"{n} ms", $"PSDELAY {n:000}"))).ToArray()),
            Options("Night mode", "PSNIGHT ", "ON|OFF", note: "Requires a compatible Dolby Digital signal."),
            Options("Front speakers", "PSFRONT ", "Speaker A=SPA|Speaker B=SPB|Both=A+B", "PSFRONT ?")
        ]),
        new("Tuner", [
            Options("Band", "TM", "AM|FM|XM (North America)=XM", "TM?", "Select TUNER as the input first."),
            Options("Tuning mode", "TM", "AUTO|MANUAL", "TM?"),
            Options("Frequency step", "TF", "Up=UP|Down=DOWN", "TF?"),
            new("Station preset", Choices("TP", "Next=UP|Previous=DOWN|Store preset=MEMORY")
                .Concat(from bank in "ABCDEFG" from slot in Enumerable.Range(1, 8)
                        select new Choice($"{bank}{slot}", $"TP{bank}{slot}")).ToArray(), "TP?")
        ]),
        new("iPod dock", [
            Options("Navigation and playback", "IP",
                "Up=90|Down=91|Left=92|Right=93|Enter (Play/Pause)=94|Play/Pause=9A|Stop=9C|Next track=9D|Previous track=9E|Search forward=9F|Search backwards=9G|Menu=9N|Browse mode=9P|Remote mode=9Q",
                "IPA", "Requires a compatible Denon iPod dock. Display lines appear in the traffic log."),
            Options("Repeat and shuffle", "IP", "Repeat one=9H|Repeat all=9I|Repeat off=9J|Shuffle songs=9K|Shuffle albums=9L|Shuffle off=9M")
        ]),
        new("Setup and locks", [
            Options("Setup menu", "SS", "Open setup=MEN ON|Close setup=MEN OFF|Up=CUP|Down=CDN|Left=CLT|Right=CRT|Enter=ENT",
                note: "Use the receiver’s on-screen menu to see the current selection."),
            Options("Surround parameter menu", "PSMEN ", "Open=ON|Close=OFF"),
            Options("Remote control lock", "SYREMOTE LOCK ", "Lock=ON|Unlock=OFF"),
            new("Front panel lock", [new("Lock buttons", "SYPANEL LOCK ON"),
                new("Lock buttons and volume", "SYPANEL+V LOCK ON"), new("Unlock", "SYPANEL LOCK OFF")])
        ])
    ];

    private static ControlSpec Options(string title, string prefix, string values, string? query = null, string? note = null) =>
        new(title, Choices(prefix, values), query, note);

    private static Choice[] Choices(string prefix, string values) => values.Split('|').Select(value =>
    {
        var parts = value.Split('=', 2);
        return new Choice(parts[0], prefix + parts[^1]);
    }).ToArray();

    private static IEnumerable<Choice> Levels(string prefix, int minimum, int maximum, int offset, bool halfSteps)
    {
        for (var level = minimum * 2; level <= maximum * 2; level += halfSteps ? 1 : 2)
        {
            var db = (decimal)level / 2;
            var encoded = ((int)Math.Floor(db) + offset).ToString("D2", CultureInfo.InvariantCulture);
            yield return new Choice($"{db:0.0} dB", prefix + encoded + (level % 2 == 0 ? "" : "5"));
        }
    }

    public static string Tune(decimal frequency, string band)
    {
        if (band == "XM" && frequency is >= 0 and <= 999 && decimal.Truncate(frequency) == frequency)
            return "TFXM" + frequency.ToString("000", CultureInfo.InvariantCulture);
        if (band == "FM" && frequency is >= 76 and <= 108 ||
            band == "AM" && frequency is >= 500 and <= 1800)
            return "TF" + (frequency * 100).ToString("000000", CultureInfo.InvariantCulture);
        throw new ArgumentException("FM accepts 76–108 MHz, AM accepts 500–1800 kHz, and XM accepts channel 0–999.");
    }
}
