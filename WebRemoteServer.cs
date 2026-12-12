using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Denon2807;

internal sealed record RemoteSnapshot(
    bool Connected, string Connection, string ReceiverPower, string MainPower,
    string Input, string Volume, string Mute, string SoundMode,
    string Zone2Power, string Zone2Input, string Zone2Volume, string Zone2Mute,
    IReadOnlyDictionary<string, string> ChannelLevels);

internal sealed record RemoteCommandRequest(string? Command);

internal sealed class WebRemoteServer : IDisposable
{
    private const int Port = 2807;
    private static readonly HashSet<string> AllowedCommands = BuildAllowedCommands();
    private readonly Func<Task<RemoteSnapshot>> snapshot;
    private readonly Func<string, Task> send;
    private readonly Func<Task> refresh;
    private readonly string accessKey = LoadAccessKey();
    private WebApplication? app;

    public string? PhoneUrl { get; private set; }
    internal string AccessKey => accessKey;

    public WebRemoteServer(Func<Task<RemoteSnapshot>> snapshot, Func<string, Task> send, Func<Task> refresh)
    {
        this.snapshot = snapshot;
        this.send = send;
        this.refresh = refresh;
    }

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        // Request-start logs can include the access key from the phone URL.
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.WebHost.UseUrls($"http://0.0.0.0:{Port}");
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
        app = builder.Build();

        var phonePage = BuildPage();
        app.MapGet("/", () => Results.Content(phonePage, "text/html; charset=utf-8"));
        app.MapGet("/api/status", async (HttpContext context) =>
        {
            if (!Authorised(context)) return Results.Unauthorized();
            return Results.Json(await snapshot());
        });
        app.MapPost("/api/refresh", async (HttpContext context) =>
        {
            if (!Authorised(context)) return Results.Unauthorized();
            try { await refresh(); return Results.NoContent(); }
            catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
        });
        app.MapPost("/api/command", async (HttpContext context, RemoteCommandRequest request) =>
        {
            if (!Authorised(context)) return Results.Unauthorized();
            var command = request.Command?.Trim();
            if (command is null || !AllowedCommands.Contains(command))
                return Results.BadRequest(new { error = "That command is not available from phone control." });
            try { await send(command); return Results.NoContent(); }
            catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
        });

        await app.StartAsync();
        PhoneUrl = $"http://{FindLanAddress()}:{Port}/?key={Uri.EscapeDataString(accessKey)}";
    }

    public Task WaitForShutdownAsync() =>
        (app ?? throw new InvalidOperationException("The web server has not started.")).WaitForShutdownAsync();

    private bool Authorised(HttpContext context) =>
        CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(context.Request.Headers["X-Denon-Key"].ToString()),
            System.Text.Encoding.UTF8.GetBytes(accessKey));

    private static HashSet<string> BuildAllowedCommands()
    {
        var commands = Catalog.Sections.SelectMany(section => section.Controls)
            .SelectMany(control => control.Choices)
            .Select(choice => choice.Wire)
            .ToHashSet(StringComparer.Ordinal);
        commands.UnionWith(["PWON", "PWSTANDBY", "ZMON", "ZMOFF", "MVUP", "MVDOWN", "MUON", "MUOFF"]);
        return commands;
    }

    private static string LoadAccessKey()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify), "Denon2807");
        var path = Path.Combine(folder, "web-access-key.txt");
        try
        {
            if (File.Exists(path) && File.ReadAllText(path).Trim() is { Length: >= 24 } saved) return saved;
            Directory.CreateDirectory(folder);
            var created = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            if (OperatingSystem.IsWindows()) File.WriteAllText(path, created);
            else
            {
                using var writer = new StreamWriter(path, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                });
                writer.Write(created);
            }
            return created;
        }
        catch
        {
            return Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        }
    }

    private static string FindLanAddress()
    {
        var address = NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up &&
                              adapter.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel &&
                              adapter.GetIPProperties().GatewayAddresses.Any(gateway =>
                                  gateway.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
            .Select(item => item.Address)
            .FirstOrDefault(item => item.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(item));
        return address?.ToString() ?? "localhost";
    }

    public void Dispose()
    {
        if (app is null) return;
        try { app.StopAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult(); }
        catch { }
        app.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private static string BuildPage() => Page
        .Replace("{{SOUND_MODES}}", Options(Catalog.SoundMode.Choices), StringComparison.Ordinal)
        .Replace("{{CHANNELS}}", Options(Catalog.Channels.Select(channel => new Choice(channel.Label, channel.Code))),
            StringComparison.Ordinal)
        .Replace("{{CHANNEL_FORMS}}", string.Concat(Catalog.Channels.Zip(Catalog.ChannelLevels, ChannelForm)),
            StringComparison.Ordinal);

    private static string Options(IEnumerable<Choice> choices) => string.Concat(choices.Select(choice =>
        $"<option value=\"{WebUtility.HtmlEncode(choice.Wire)}\">{WebUtility.HtmlEncode(choice.Label)}</option>"));

    private static string ChannelForm((string Code, string Label) channel, ControlSpec control)
    {
        var code = channel.Code;
        var label = WebUtility.HtmlEncode(channel.Label);
        return $"""
          <form data-catalog-command data-channel="{code}" hidden>
            <div class="level-status">Reported level <output data-level="{code}">—</output></div>
            <div class="row">
              <button type="button" data-command="CV{code} DOWN" aria-label="Lower {label} level">−</button>
              <button type="button" data-command="CV{code} UP" aria-label="Raise {label} level">+</button>
            </div>
            <div class="apply-row">
              <select required aria-label="Set {label} level">
                <option value="">Choose level…</option>
                {Options(control.Choices.Where(choice => !choice.Wire.EndsWith("UP") && !choice.Wire.EndsWith("DOWN")))}
              </select>
              <button type="submit">Apply</button>
            </div>
          </form>
        """;
    }

    private const string Page = """
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover">
  <meta name="theme-color" content="#123f49">
  <title>Denon AVR-2807</title>
  <style>
    :root{color-scheme:dark;--bg:#08191e;--card:#102b33;--ink:#f2f8f9;--muted:#a8c0c6;--accent:#41c7be;--danger:#ff8b7e}
    *{box-sizing:border-box}body{margin:0;background:linear-gradient(160deg,#123f49 0,#08191e 46%);color:var(--ink);font:16px system-ui,sans-serif;min-height:100vh}
    main{max-width:680px;margin:auto;padding:calc(18px + env(safe-area-inset-top)) 16px calc(24px + env(safe-area-inset-bottom))}
    header{display:flex;justify-content:space-between;align-items:end;margin-bottom:18px}h1{font-size:1.55rem;margin:0}#connection{color:var(--muted);font-size:.88rem}
    .hero,.card{background:rgba(16,43,51,.94);border:1px solid #28515b;border-radius:20px;padding:18px;margin:12px 0;box-shadow:0 12px 28px #0005}
    .hero{text-align:center}.label{color:var(--muted);font-size:.8rem;text-transform:uppercase;letter-spacing:.1em}.volume{font-size:3.2rem;font-weight:700;margin:3px 0 12px}
    .row{display:grid;grid-template-columns:repeat(2,1fr);gap:10px;margin-top:10px}.row.three{grid-template-columns:repeat(3,1fr)}
    button,select{min-height:52px;border:0;border-radius:14px;background:#1c4650;color:var(--ink);font:600 1rem system-ui;padding:10px}button:active{transform:scale(.97);background:#28707a}button.primary{background:var(--accent);color:#06242a}button.danger{color:#ffd5d0}
    select{width:100%;margin-top:10px}.status{display:grid;grid-template-columns:1fr 1fr;gap:8px 20px;margin-top:14px}.status div:nth-child(even){text-align:right;font-weight:650}
    #message{min-height:22px;text-align:center;color:var(--danger);font-size:.9rem;margin:10px}.offline{opacity:.55;pointer-events:none}
    .apply-row{display:grid;grid-template-columns:minmax(0,1fr) auto;gap:10px;margin-top:10px}
    .apply-row select{margin:0}.level-status{display:flex;justify-content:space-between;gap:10px;margin-top:12px}
    .channel-card summary{cursor:pointer;min-height:36px;display:list-item}
  </style>
</head>
<body><main>
  <header><div><div class="label">Remote control</div><h1>Denon AVR-2807</h1></div><div id="connection">Connecting…</div></header>
  <section class="hero">
    <div class="label">Main volume</div><div class="volume" id="volume">—</div>
    <div class="row three"><button data-command="MVDOWN">−</button><button data-command="MUON">Mute</button><button data-command="MVUP">+</button></div>
    <div class="row"><button class="primary" data-command="PWON">Power on</button><button class="danger" data-command="PWSTANDBY">Standby</button></div>
  </section>
  <section class="card controls">
    <div class="label">Main zone</div>
    <select id="source"><option value="">Choose input…</option><option>PHONO</option><option>CD</option><option>TUNER</option><option>DVD</option><option>VDP</option><option>TV</option><option>DBS</option><option>VCR-1</option><option>VCR-2</option><option>V.AUX</option><option>CDR/TAPE</option></select>
    <div class="row"><button data-command="ZMON">Zone on</button><button data-command="ZMOFF">Zone off</button></div>
    <div class="row"><button data-command="MUOFF">Unmute</button><button data-refresh>Refresh status</button></div>
    <div class="status"><div>Input</div><div id="input">—</div><div>Power</div><div id="power">—</div><div>Sound</div><div id="sound">—</div><div>Mute</div><div id="mute">—</div></div>
    <form class="apply-row" data-catalog-command>
      <select required aria-label="Sound mode"><option value="">Choose sound mode…</option>{{SOUND_MODES}}</select>
      <button type="submit">Apply</button>
    </form>
  </section>
  <details class="card controls channel-card">
    <summary>Channel levels</summary>
    <select id="channel" aria-label="Speaker channel">{{CHANNELS}}</select>
    {{CHANNEL_FORMS}}
  </details>
  <section class="card controls">
    <div class="label">Zone 2</div><div class="row"><button data-command="Z2ON">Power on</button><button data-command="Z2OFF">Power off</button></div>
    <div class="row three"><button data-command="Z2DOWN">−</button><button data-command="Z2MUON">Mute</button><button data-command="Z2UP">+</button></div>
    <div class="status"><div>Input</div><div id="z2input">—</div><div>Volume</div><div id="z2volume">—</div><div>Power</div><div id="z2power">—</div><div>Mute</div><div id="z2mute">—</div></div>
  </section>
  <div id="message" role="status"></div>
</main><script>
const queryKey=new URLSearchParams(location.search).get('key');if(queryKey)localStorage.setItem('denonKey',queryKey);const key=queryKey||localStorage.getItem('denonKey')||'';
const message=document.querySelector('#message');const controls=document.querySelectorAll('.controls,.hero');
async function api(path,options={}){options.headers={...(options.headers||{}),'X-Denon-Key':key};const response=await fetch(path,options);if(!response.ok){let detail='';try{detail=(await response.json()).error}catch{}throw new Error(response.status===401?'Open the complete phone URL shown in the app or Pi terminal.':detail||`Request failed (${response.status})`)}return response}
async function command(value){try{message.textContent='';await api('/api/command',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({command:value})});setTimeout(load,300)}catch(error){message.textContent=error.message}}
async function load(){try{const status=await (await api('/api/status')).json();document.querySelector('#connection').textContent=status.connection;controls.forEach(x=>x.classList.toggle('offline',!status.connected));for(const [id,value] of Object.entries({volume:status.volume,input:status.input,power:status.mainPower,sound:status.soundMode,mute:status.mute,z2input:status.zone2Input,z2volume:status.zone2Volume,z2power:status.zone2Power,z2mute:status.zone2Mute}))document.querySelector('#'+id).textContent=value;updateChannelLevels(status.channelLevels)}catch(error){message.textContent=error.message;document.querySelector('#connection').textContent='Unavailable'}}
const channel = document.querySelector('#channel');
const channelForms = document.querySelectorAll('[data-channel]');
function showChannel() {
    for (const form of channelForms) form.hidden = form.dataset.channel !== channel.value;
}
function updateChannelLevels(levels) {
    for (const output of document.querySelectorAll('[data-level]'))
        output.textContent = levels[output.dataset.level] ?? '—';
}
channel.addEventListener('change', showChannel);
showChannel();
for (const form of document.querySelectorAll('[data-catalog-command]')) {
    form.addEventListener('submit', (event) => {
        event.preventDefault();
        const choice = form.querySelector('select').value;
        if (choice) command(choice);
    });
}
document.querySelectorAll('[data-command]').forEach(button=>button.addEventListener('click',()=>command(button.dataset.command)));
document.querySelector('#source').addEventListener('change',event=>{if(event.target.value)command('SI'+event.target.value)});
document.querySelector('[data-refresh]').addEventListener('click',async()=>{try{await api('/api/refresh',{method:'POST'});setTimeout(load,500)}catch(error){message.textContent=error.message}});
load();setInterval(load,3000);
</script></body></html>
""";
}
