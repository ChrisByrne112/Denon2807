using System.Globalization;
using System.IO.Ports;

namespace Denon2807;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Contains("--check"))
        {
            SelfCheck.Run();
            return;
        }
        if (args.Contains("--web-check"))
        {
            SelfCheck.RunWeb().GetAwaiter().GetResult();
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new ReceiverWindow());
    }
}

internal sealed class ReceiverWindow : Form
{
    private static readonly string[] StatusQueries = ["PW?", "ZM?", "SI?", "MV?", "MU?", "MS?", "Z2?", "Z2MU?"];
    private static readonly Color Accent = Color.FromArgb(18, 100, 113);
    private static readonly Color Ink = Color.FromArgb(23, 47, 59);
    private static readonly Color Sidebar = Color.FromArgb(225, 235, 240);
    private readonly ComboBox ports = new() { Width = 135, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Button connect = new() { Text = "Connect", AutoSize = true };
    private readonly Button demo = new() { Text = "Try demo", AutoSize = true };
    private readonly Button scan = new() { Text = "Find ports", AutoSize = true };
    private readonly Label connection = new() { Text = "Disconnected", AutoSize = true, Margin = new(14, 9, 0, 0) };
    private readonly Label webAddress = new() { Text = "Starting phone control…", AutoSize = true, Margin = new(14, 9, 0, 0) };
    private readonly Button copyWebAddress = new() { Text = "Copy phone URL", AutoSize = true, Enabled = false };
    private readonly CheckBox poll = new() { Text = "Poll every 10 seconds", AutoSize = true, Margin = new(14, 8, 0, 0) };
    private readonly Label mainStatus = new() { AutoSize = true, ForeColor = Color.White };
    private readonly Label zoneStatus = new() { AutoSize = true, ForeColor = Color.White };
    private readonly Label dashboardVolume = new() { AutoSize = true };
    private readonly Label reply = new() { AutoSize = true, ForeColor = Accent, Margin = new(0, 6, 0, 0) };
    private readonly RichTextBox log = new() { ReadOnly = true, Dock = DockStyle.Fill, Font = new("Consolas", 10), BackColor = Color.White };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 10_000 };
    private readonly Dictionary<string, string> state = [];
    private readonly List<Button> sendButtons = [];
    private ReceiverLink? link;
    private WebRemoteServer? webServer;
    private bool simulation;
    private bool refreshing;
    private bool busy;

    public ReceiverWindow()
    {
        Text = "Denon AVR-2807 Controller";
        Font = new Font("Segoe UI", 10);
        BackColor = Color.FromArgb(239, 244, 246);
        ClientSize = new Size(1050, 720);
        MinimumSize = new Size(820, 570);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Font;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new(14) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 4; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        layout.Controls.Add(new Label
        {
            Text = "Denon AVR-2807", Font = new Font("Segoe UI Semibold", 23),
            ForeColor = Ink, AutoSize = true, Margin = new(1, 0, 0, 10)
        });
        var toolbar = Flow();
        toolbar.Controls.AddRange([ports, scan, connect, demo, connection, poll]);
        layout.Controls.Add(toolbar);
        layout.Controls.Add(Flow(copyWebAddress, webAddress));

        var status = new FlowLayoutPanel
        {
            AutoSize = true, Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Accent, Padding = new(12, 5, 12, 5), Margin = new(0, 8, 0, 12)
        };
        status.Controls.AddRange([mainStatus, zoneStatus]);
        layout.Controls.Add(status);

        var workspace = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1,
            BackColor = Color.White
        };
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 202));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(workspace, 0, 4);

        var navigation = new ListBox
        {
            AccessibleName = "Receiver sections", Dock = DockStyle.Fill, Margin = Padding.Empty,
            BorderStyle = BorderStyle.None, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed,
            BackColor = SystemInformation.HighContrast ? SystemColors.Window : Sidebar,
            ItemHeight = Math.Max(27, Font.Height + 10)
        };
        navigation.DrawItem += DrawNavigationItem;
        var pages = new List<Control>();
        var pageHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        workspace.Controls.Add(navigation, 0, 0);
        workspace.Controls.Add(pageHost, 1, 0);

        Control AddPage(string title)
        {
            navigation.Items.Add(title);
            var page = CreatePage(title, out var content);
            pages.Add(page);
            return content;
        }

        foreach (var section in Catalog.Sections)
        {
            var title = section.Title switch
            {
                "Main zone" => "Now Playing",
                "Channel levels" => "Channel Levels",
                "Input and routing" => "Input & Routing",
                "Surround and speakers" => "Surround",
                "iPod dock" => "iPod Dock",
                "Setup and locks" => "Setup & Locks",
                _ => section.Title
            };
            var page = AddPage(title);
            var rows = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, AutoScroll = true, Margin = Padding.Empty
            };
            page.Controls.Add(rows);
            if (section.Title == "Main zone")
            {
                dashboardVolume.Font = new Font("Segoe UI Semibold", 29);
                dashboardVolume.ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : Accent;
                dashboardVolume.Margin = new Padding(3, 0, 3, 8);
                rows.Controls.Add(new Label { Text = "Main zone volume", AutoSize = true, Margin = new Padding(3, 2, 3, 0) });
                rows.Controls.Add(dashboardVolume);
                rows.Controls.Add(Flow(SendButton("Power on", "PWON"), SendButton("Standby", "PWSTANDBY"),
                    SendButton("Volume −", "MVDOWN"), SendButton("Volume +", "MVUP"),
                    SendButton("Mute", "MUON"), SendButton("Unmute", "MUOFF")));
            }
            foreach (var control in section.Controls) AddControl(rows, control);
            if (section.Title == "Tuner") AddTuning(rows);
        }
        AddDiagnostics(AddPage("Diagnostics"));
        navigation.SelectedIndexChanged += (_, _) =>
        {
            if (navigation.SelectedIndex < 0) return;
            var selected = pages[navigation.SelectedIndex];
            foreach (var page in pages) page.Visible = page == selected;
        };
        foreach (var page in pages)
        {
            page.Visible = false;
            pageHost.Controls.Add(page);
        }
        navigation.SelectedIndex = 0;
        layout.Controls.Add(reply);

        scan.Click += (_, _) => FindPorts();
        connect.Click += async (_, _) =>
        {
            if (link is not null) CloseLink();
            else if (ports.SelectedItem is string name) await OpenLink(name);
        };
        demo.Click += async (_, _) => await OpenLink(null);
        ports.SelectedIndexChanged += (_, _) => UpdateEnabled();
        poll.CheckedChanged += (_, _) => timer.Enabled = poll.Checked && link is not null;
        timer.Tick += async (_, _) => await RefreshStatus();
        copyWebAddress.Click += (_, _) =>
        {
            if (webServer is { PhoneUrl: { } url }) Clipboard.SetText(url);
        };
        FindPorts();
        UpdateStatus();
        Shown += async (_, _) => await StartWebServer();
        FormClosing += (_, _) =>
        {
            CloseLink();
            webServer?.Dispose();
        };
    }

    private async Task StartWebServer()
    {
        try
        {
            webServer = new WebRemoteServer(WebSnapshot, SendFromWeb, RefreshFromWeb);
            await webServer.StartAsync();
            webAddress.Text = webServer.PhoneUrl;
            copyWebAddress.Enabled = true;
        }
        catch (Exception ex)
        {
            webAddress.Text = "Phone control unavailable";
            ShowError($"Could not start phone control: {ex.Message}");
        }
    }

    private Task<RemoteSnapshot> WebSnapshot() => OnUi(() => new RemoteSnapshot(
        link is not null,
        simulation ? "Demo mode" : link is null ? "Disconnected" : $"{ports.SelectedItem}",
        state.GetValueOrDefault("PW", "—"),
        state.GetValueOrDefault("ZM", "—"),
        state.GetValueOrDefault("SI", "—"),
        state.GetValueOrDefault("MV", "—"),
        state.GetValueOrDefault("MU", "—"),
        state.GetValueOrDefault("MS", "—"),
        state.GetValueOrDefault("Z2 power", "—"),
        state.GetValueOrDefault("Z2 input", "—"),
        state.GetValueOrDefault("Z2 volume", "—"),
        state.GetValueOrDefault("Z2 mute", "—")));

    private Task SendFromWeb(string command) => OnUi(async () =>
    {
        if (link is null) throw new InvalidOperationException("Connect the receiver or start demo mode on the PC first.");
        if (busy || refreshing) throw new InvalidOperationException("The receiver is busy. Try again in a moment.");
        await Send(command);
    });

    private Task RefreshFromWeb() => OnUi(async () =>
    {
        if (link is null) throw new InvalidOperationException("Connect the receiver or start demo mode on the PC first.");
        if (busy || refreshing) return;
        await RefreshStatus();
    });

    private Task OnUi(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        BeginInvoke(new Action(async () =>
        {
            try { await action(); completion.SetResult(); }
            catch (Exception ex) { completion.SetException(ex); }
        }));
        return completion.Task;
    }

    private Task<T> OnUi<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        BeginInvoke(new Action(() =>
        {
            try { completion.SetResult(action()); }
            catch (Exception ex) { completion.SetException(ex); }
        }));
        return completion.Task;
    }

    private static Control CreatePage(string title, out Panel content)
    {
        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(20, 14, 16, 12),
            BackColor = SystemColors.Window
        };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(new Label
        {
            Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 19),
            ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : Ink,
            Margin = new Padding(3, 0, 3, 12)
        });
        content = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        page.Controls.Add(content);
        return page;
    }

    private static void DrawNavigationItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ListBox list || e.Index < 0) return;
        var selected = (e.State & DrawItemState.Selected) != 0;
        var highContrast = SystemInformation.HighContrast;
        var background = selected ? (highContrast ? SystemColors.Highlight : Accent) : list.BackColor;
        var foreground = selected ? (highContrast ? SystemColors.HighlightText : Color.White) :
            (highContrast ? SystemColors.WindowText : Ink);
        using var brush = new SolidBrush(background);
        e.Graphics.FillRectangle(brush, e.Bounds);
        var textBounds = Rectangle.Inflate(e.Bounds, -12, 0);
        TextRenderer.DrawText(e.Graphics, list.GetItemText(list.Items[e.Index]), list.Font, textBounds, foreground,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        if ((e.State & DrawItemState.Focus) != 0)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(e.Bounds, -2, -2), foreground, background);
    }

    private static FlowLayoutPanel Flow(params Control[] children)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new(0, 0, 0, 5) };
        row.Controls.AddRange(children);
        return row;
    }

    private Button ActionButton(string label, Func<Task> action)
    {
        var button = new Button { Text = label, AutoSize = true, Enabled = false };
        button.Click += async (_, _) => await action();
        sendButtons.Add(button);
        return button;
    }

    private Button SendButton(string label, string wire) => ActionButton(label, () => Send(wire));

    private void AddControl(FlowLayoutPanel rows, ControlSpec spec)
    {
        var picker = new ComboBox { Width = 245, DropDownStyle = ComboBoxStyle.DropDownList };
        picker.Items.AddRange(spec.Choices);
        var send = ActionButton("Apply", () => picker.SelectedItem is Choice choice ? Send(choice.Wire) : Task.CompletedTask);
        var row = Flow(new Label { Text = spec.Title, Width = 189, Margin = new(3, 8, 3, 0) }, picker, send);
        if (spec.Query is { } query)
            row.Controls.Add(SendButton(query == "IPA" ? "Read display" : "Read status", query));
        rows.Controls.Add(row);
        if (spec.Note is { } note)
            rows.Controls.Add(new Label { Text = note, AutoSize = true, ForeColor = Accent, Margin = new(3, 0, 0, 8) });
    }

    private void AddTuning(FlowLayoutPanel rows)
    {
        var band = new ComboBox { Width = 70, DropDownStyle = ComboBoxStyle.DropDownList };
        band.Items.AddRange(["FM", "AM", "XM"]);
        band.SelectedIndex = 0;
        var frequency = new TextBox { Width = 110, AccessibleName = "Frequency or XM channel" };
        rows.Controls.Add(Flow(new Label { Text = "Direct tune", Width = 189, Margin = new(3, 8, 3, 0) }, band, frequency,
            ActionButton("Tune", async () =>
            {
                try
                {
                    if (!decimal.TryParse(frequency.Text, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var value) ||
                        decimal.Round(value, 2) != value)
                        throw new ArgumentException("Enter a number with at most two decimal places.");
                    await Send(Catalog.Tune(value, (string)band.SelectedItem!));
                }
                catch (ArgumentException ex) { ShowError(ex.Message); }
            })));
        rows.Controls.Add(new Label { Text = "FM in MHz, AM in kHz, XM by channel (North America).", AutoSize = true });
    }

    private void AddDiagnostics(Control page)
    {
        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var raw = new TextBox { Width = 220, PlaceholderText = "Raw command, e.g. PW?", AccessibleName = "Raw command" };
        var send = ActionButton("Send", () => Send(raw.Text.Trim()));
        raw.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && send.Enabled) { e.SuppressKeyPress = true; send.PerformClick(); } };
        var clear = new Button { Text = "Clear log", AutoSize = true };
        clear.Click += (_, _) => log.Clear();
        content.Controls.Add(Flow(ActionButton("Read receiver status", RefreshStatus), clear));
        content.Controls.Add(log);
        content.Controls.Add(Flow(raw, send));
        page.Controls.Add(content);
    }

    private void FindPorts()
    {
        try
        {
            var selected = ports.SelectedItem as string;
            ports.Items.Clear();
            ports.Items.AddRange(SerialPort.GetPortNames().Order(StringComparer.OrdinalIgnoreCase).ToArray());
            if (selected is not null && ports.Items.Contains(selected)) ports.SelectedItem = selected;
            else if (ports.Items.Count > 0) ports.SelectedIndex = 0;
            UpdateEnabled();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private async Task OpenLink(string? name)
    {
        try
        {
            var opened = new ReceiverLink(name);
            simulation = name is null;
            state.Clear();
            link = opened;
            opened.Traffic += (direction, line) =>
            {
                if (!IsDisposed && IsHandleCreated)
                    BeginInvoke(() => { if (link == opened) Record(direction, line); });
            };
            connection.Text = simulation ? "Demo mode" : $"{name} open · awaiting receiver";
            UpdateEnabled();
            UpdateStatus();
            timer.Enabled = poll.Checked;
            await RefreshStatus();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void CloseLink()
    {
        timer.Stop();
        var old = link;
        link = null;
        old?.Dispose();
        state.Clear();
        reply.Text = "";
        connection.Text = "Disconnected";
        UpdateStatus();
        UpdateEnabled();
    }

    private void UpdateEnabled()
    {
        var connected = link is not null;
        connect.Text = connected ? "Disconnect" : "Connect";
        connect.Enabled = connected || ports.SelectedIndex >= 0;
        scan.Enabled = ports.Enabled = demo.Enabled = !connected;
        foreach (var button in sendButtons) button.Enabled = connected && !busy;
    }

    private async Task Send(string wire)
    {
        if (busy || link is not { } current) return;
        busy = true;
        UpdateEnabled();
        try { await current.Send(wire); }
        catch (Exception ex) { if (current == link) ShowError(ex.Message); }
        finally { busy = false; UpdateEnabled(); }
    }

    private async Task RefreshStatus()
    {
        if (refreshing || busy || link is not { } current) return;
        refreshing = true;
        try
        {
            foreach (var query in StatusQueries)
            {
                if (current != link) break;
                await current.Send(query);
            }
        }
        catch (Exception ex) { if (current == link) Record("ERR", ex.Message); }
        finally { refreshing = false; }
    }

    private void Record(string direction, string line)
    {
        if (log.TextLength > 100_000) log.Clear();
        log.AppendText($"{DateTime.Now:HH:mm:ss.fff}  {direction,-4} {line}{Environment.NewLine}");
        if (direction != "RX") return;
        var preview = line.Length > 85 ? line[..85] + "…" : line;
        reply.Text = $"Latest reply   {preview}";
        if (!simulation) connection.Text = $"{ports.SelectedItem} · receiver responded";
        if (line.Length < 3) return;
        var prefix = line[..2];
        var value = line[2..];
        if (prefix == "Z2")
        {
            if (value is "ON" or "OFF") state["Z2 power"] = value;
            else if (value is "MUON" or "MUOFF") state["Z2 mute"] = value[2..];
            else if (Volume(value) is { } volume) state["Z2 volume"] = volume;
            else state["Z2 input"] = value;
        }
        else if (prefix == "MV" && Volume(value) is { } volume) state[prefix] = volume;
        else if (prefix is "PW" or "ZM" or "SI" or "MU" || prefix == "MS" && !value.StartsWith("USER", StringComparison.Ordinal))
            state[prefix] = value.TrimEnd();
        UpdateStatus();
    }

    internal static string? Volume(string code)
    {
        if (code == "99") return "minimum";
        if (code.Length is not (2 or 3) || code.Length == 3 && code[2] != '5' ||
            !int.TryParse(code.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var whole) ||
            whole > 98 || whole == 98 && code.Length == 3) return null;
        return $"{whole - 80 + (code.Length == 3 ? 0.5 : 0):0.0} dB";
    }

    private void UpdateStatus()
    {
        string Get(string key) => state.GetValueOrDefault(key, "—");
        dashboardVolume.Text = Get("MV");
        mainStatus.Text = $"Receiver {Get("PW")}     Main {Get("ZM")}     Input {Get("SI")}     Volume {Get("MV")}     Mute {Get("MU")}     {Get("MS")}";
        zoneStatus.Text = $"Zone 2 {Get("Z2 power")}     Input {Get("Z2 input")}     Volume {Get("Z2 volume")}     Mute {Get("Z2 mute")}";
    }

    private void ShowError(string message)
    {
        Record("ERR", message);
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
