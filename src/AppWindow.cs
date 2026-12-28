using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;

namespace QuickPhrase;

// A native resizable window with app-owned chrome. Windows still manages moving,
// snapping, the system menu and modal ownership; there is no click-through layer.
internal class AppWindow : Form
{
    protected readonly Panel ContentHost = new() { Dock = DockStyle.Fill, BackColor = Theme.Background };
    private readonly Panel chrome = new() { Dock = DockStyle.Top, Height = 30, BackColor = Theme.Background, Padding = new Padding(8, 0, 1, 0) };
    private readonly Panel opacityPanel = new() { Dock = DockStyle.Top, Height = 50, Visible = false, BackColor = Theme.Background, Padding = new Padding(16, 5, 16, 7) };
    private readonly ToolTip tips = new();
    private readonly ContextMenuStrip windowMenu = new EasedMenu();
    private readonly Label caption = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted, Font = new Font("맑은 고딕", 8), AutoEllipsis = true };
    private readonly Button opacityButton;
    private readonly Button minimizeButton;
    private readonly OpacitySlider opacitySlider = new() { Dock = DockStyle.Fill, Margin = new Padding(4, 0, 5, 0) };
    private readonly Label opacityValue = new() { Dock = DockStyle.Fill, Text = "100%", TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted, Margin = Padding.Empty, Font = new Font("맑은 고딕", 9), AutoEllipsis = true };
    private bool supportsOpacity, opacityOpen, dialogEntry;
    private readonly System.Windows.Forms.Timer panelAnimation = new() { Interval = 15 };
    private readonly System.Windows.Forms.Timer entryAnimation = new() { Interval = 15 };
    private readonly Stopwatch panelClock = new(), entryClock = new();
    private int panelFrom, panelTarget;

    public AppWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        panelAnimation.Tick += (_, _) => {
            double p = Math.Clamp(panelClock.Elapsed.TotalMilliseconds / 220, 0, 1);
            opacityPanel.Height = (int)Math.Round(panelFrom + (panelTarget - panelFrom) * (1 - Math.Pow(1 - p, 3)));
            if (p == 1) { panelAnimation.Stop(); opacityPanel.Visible = opacityOpen; if (opacityOpen) opacitySlider.Focus(); }
        };
        entryAnimation.Tick += (_, _) => { double p = Math.Clamp(entryClock.Elapsed.TotalMilliseconds / 160, 0, 1); Opacity = .05 + .95 * (1 - Math.Pow(1 - p, 3)); if (p == 1) entryAnimation.Stop(); };
        SoftMenus.Style(windowMenu);
        tips.BackColor = Color.White; tips.ForeColor = Theme.Ink; tips.OwnerDraw = true;
        tips.Popup += (_, e) => { var size = TextRenderer.MeasureText(tips.GetToolTip(e.AssociatedControl), SystemFonts.MessageBoxFont); e.ToolTipSize = new Size(size.Width + 20, size.Height + 14); };
        tips.Draw += (_, e) => { e.Graphics.Clear(Theme.Background); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; using var path = Theme.Round(new Rectangle(0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1), 7); e.Graphics.FillPath(Brushes.White, path); using var pen = new Pen(Color.FromArgb(225,225,232)); e.Graphics.DrawPath(pen,path); TextRenderer.DrawText(e.Graphics,e.ToolTipText,SystemFonts.MessageBoxFont,e.Bounds,Theme.Ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix); };
        Padding = new Padding(6);
        BackColor = Theme.Background;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        var close = WindowButton("\uE8BB", "닫기");
        close.FlatAppearance.MouseOverBackColor = Color.FromArgb(255, 224, 223);
        close.Click += (_, _) => Close();
        minimizeButton = WindowButton("\uE921", "최소화");
        minimizeButton.Click += (_, _) => WindowState = FormWindowState.Minimized;
        opacityButton = WindowButton("\uE9E9", "투명도 조절");
        opacityButton.Visible = false;
        opacityButton.Click += (_, _) => ToggleOpacityPanel();
        chrome.Controls.Add(caption);
        chrome.Controls.Add(opacityButton);
        chrome.Controls.Add(minimizeButton);
        chrome.Controls.Add(close);
        Controls.Add(ContentHost);
        Controls.Add(opacityPanel);
        Controls.Add(chrome);
        chrome.MouseDown += DragWindow; caption.MouseDown += DragWindow;
        chrome.MouseDoubleClick += ToggleMaximize; caption.MouseDoubleClick += ToggleMaximize;
        var opacityLayout = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 3, RowCount = 1 };
        opacityLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74));
        opacityLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        opacityLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62));
        opacityLayout.Controls.Add(new Label { Text = "불투명도", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty, ForeColor = Theme.Muted }, 0, 0);
        opacityLayout.Controls.Add(opacitySlider, 1, 0); opacityLayout.Controls.Add(opacityValue, 2, 0);
        opacityPanel.Controls.Add(opacityLayout);
        opacitySlider.ValueChanged += (_, _) => { Opacity = opacitySlider.Value / 100d; opacityValue.Text = $"{opacitySlider.Value}%"; ApplyWindowEffects(); };
    }

    protected void EnableOpacityControl() { supportsOpacity = true; opacityButton.Visible = true; }
    private Button WindowButton(string glyph, string name)
    {
        var button = Theme.Action(glyph, 34);
        button.Dock = DockStyle.Right; button.Font = new Font("Segoe Fluent Icons", 10);
        button.ForeColor = Theme.Muted; button.AccessibleName = name;
        button.UseVisualStyleBackColor = false;
        tips.SetToolTip(button, name);
        return button;
    }
    protected void EnableDialogEntry() => dialogEntry = true;
    protected override void OnShown(EventArgs e)
    {
        if (dialogEntry && Theme.AnimationsEnabled) { Opacity = .05; entryClock.Restart(); entryAnimation.Start(); }
        base.OnShown(e);
    }
    private void ToggleOpacityPanel()
    {
        if (!supportsOpacity) return;
        opacityOpen = !opacityOpen;
        opacityButton.ForeColor = opacityOpen ? Theme.Blue : Theme.Muted;
        panelAnimation.Stop();
        panelFrom = opacityPanel.Visible ? opacityPanel.Height : 0;
        panelTarget = opacityOpen ? (int)Math.Round(50 * DeviceDpi / 96f) : 0;
        opacityPanel.Height = panelFrom; opacityPanel.Visible = true;
        if (!Theme.AnimationsEnabled) { opacityPanel.Height = panelTarget; opacityPanel.Visible = opacityOpen; if (opacityOpen) opacitySlider.Focus(); return; }
        panelClock.Restart(); panelAnimation.Start();
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && opacityOpen) { ToggleOpacityPanel(); opacityButton.Focus(); return true; }
        if (keyData == (Keys.Alt | Keys.Space))
        {
            windowMenu.Items.Clear();
            windowMenu.Items.Add("이동", null, (_, _) => SendMessage(Handle, 0x112, (IntPtr)0xF010, IntPtr.Zero)).Enabled = WindowState == FormWindowState.Normal;
            windowMenu.Items.Add("크기 조절", null, (_, _) => SendMessage(Handle, 0x112, (IntPtr)0xF000, IntPtr.Zero)).Enabled = WindowState == FormWindowState.Normal;
            if (MinimizeBox) windowMenu.Items.Add("최소화", null, (_, _) => WindowState = FormWindowState.Minimized);
            if (MaximizeBox) windowMenu.Items.Add(WindowState == FormWindowState.Maximized ? "이전 크기로" : "최대화", null, (_, _) => WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized);
            windowMenu.Items.Add(new ToolStripSeparator());
            windowMenu.Items.Add("닫기", null, (_, _) => Close());
            windowMenu.Show(this, new Point(10, chrome.Bottom));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    private void DragWindow(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || e.Clicks != 1) return;
        ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
    }
    private void ToggleMaximize(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && MaximizeBox) WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }
    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // Never reintroduce a native sizing/caption frame: Windows can paint
            // that frame above app chrome when composition changes. HT edge codes
            // below provide resizing for this genuinely borderless window.
            p.Style &= ~(0xC00000 | 0x40000);
            p.ClassStyle |= 0x20000; // CS_DROPSHADOW fallback for borderless windows
            return p;
        }
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); minimizeButton.Visible = MinimizeBox; ApplyWindowEffects(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); if (caption is not null) caption.Text = Text; }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (IsHandleCreated) ApplyWindowEffects();
    }
    private void ApplyWindowEffects()
    {
        if (!IsHandleCreated) return;
        try
        {
            int corner = WindowState == FormWindowState.Maximized ? 1 : 2;
            int result = DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int));
            // Layered opacity windows may not receive DWM rounding. Clip their real
            // native region, without a transparency key or transparent hit-test holes.
            if ((result != 0 || Opacity < 1) && WindowState != FormWindowState.Maximized)
            {
                using var path = Theme.Round(new Rectangle(0, 0, Width, Height), (int)(14 * DeviceDpi / 96f));
                var old = Region; Region = new Region(path); old?.Dispose();
            }
            else if (Region is not null) { var old = Region; Region = null; old.Dispose(); }
        }
        catch (DllNotFoundException) { }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84 && WindowState == FormWindowState.Normal)
        {
            long packed = m.LParam.ToInt64();
            var point = PointToClient(new Point((short)(packed & 0xffff), (short)((packed >> 16) & 0xffff)));
            int edge = Math.Max(5, (int)(6 * DeviceDpi / 96f));
            bool left = point.X < edge, right = point.X >= ClientSize.Width - edge;
            bool top = point.Y < edge, bottom = point.Y >= ClientSize.Height - edge;
            int hit = top && left ? 13 : top && right ? 14 : bottom && left ? 16 : bottom && right ? 17 : left ? 10 : right ? 11 : top ? 12 : bottom ? 15 : 0;
            if (hit != 0) { m.Result = (IntPtr)hit; return; }
        }
        if (m.Msg == 0x24)
        {
            base.WndProc(ref m);
            var monitor = MonitorFromWindow(Handle, 2);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var limits = Marshal.PtrToStructure<MinMaxInfo>(m.LParam);
                limits.MaxPosition = new NativePoint { X = info.Work.Left - info.Monitor.Left, Y = info.Work.Top - info.Monitor.Top };
                limits.MaxSize = new NativePoint { X = info.Work.Right - info.Work.Left, Y = info.Work.Bottom - info.Work.Top };
                Marshal.StructureToPtr(limits, m.LParam, false);
            }
            return;
        }
        base.WndProc(ref m);
    }
    protected override void Dispose(bool disposing) { if (disposing) { tips.Dispose(); windowMenu.Dispose(); panelAnimation.Dispose(); entryAnimation.Dispose(); } base.Dispose(disposing); }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

internal sealed class OpacitySlider : Control
{
    private int value = 100;
    private bool dragging;
    [System.ComponentModel.DefaultValue(100)] public int Value
    {
        get => value;
        set { int next = Math.Clamp(value, 60, 100); if (this.value == next) return; this.value = next; Invalidate(); ValueChanged?.Invoke(this, EventArgs.Empty); AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1); }
    }
    public event EventHandler? ValueChanged;
    public OpacitySlider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        TabStop = true; Cursor = Cursors.Hand; Height = 30; BackColor = Theme.Background;
        AccessibleName = "창 투명도"; AccessibleDescription = "불투명도: 좌우 방향키로 60%에서 100%까지 조절합니다. Home은 60%, End는 100%입니다.";
        AccessibleRole = AccessibleRole.Slider;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = DeviceDpi / 96f;
        int padding = Math.Max(8, (int)(9 * DeviceDpi / 96f));
        float y = Height / 2f, end = Math.Max(padding, Width - padding);
        float x = padding + (end - padding) * (Value - 60) / 40f;
        using var track = new Pen(Color.FromArgb(207, 210, 218), 4 * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var active = new Pen(Theme.Blue, 4 * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        e.Graphics.DrawLine(track, padding, y, end, y); e.Graphics.DrawLine(active, padding, y, x, y);
        using var thumb = new SolidBrush(Theme.Blue); e.Graphics.FillEllipse(thumb, x - 7 * scale, y - 7 * scale, 14 * scale, 14 * scale);
        if (Focused && ShowFocusCues) { using var ring = new Pen(Theme.Blue); e.Graphics.DrawEllipse(ring, x - 10 * scale, y - 10 * scale, 20 * scale, 20 * scale); }
    }
    private void SetAt(int x) { int pad = Math.Max(8, (int)(9 * DeviceDpi / 96f)); Value = 60 + (int)Math.Round(40d * (x - pad) / Math.Max(1, Width - pad * 2)); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { Focus(); dragging = true; Capture = true; SetAt(e.X); } }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (dragging) SetAt(e.X); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragging = false; Capture = false; }
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) dragging = false; }
    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Home or Keys.End || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Left or Keys.Down) Value -= 5;
        else if (e.KeyCode is Keys.Right or Keys.Up) Value += 5;
        else if (e.KeyCode == Keys.Home) Value = 60;
        else if (e.KeyCode == Keys.End) Value = 100;
        else { base.OnKeyDown(e); return; }
        e.Handled = true; e.SuppressKeyPress = true;
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}
