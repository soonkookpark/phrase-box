using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace QuickPhrase;

internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(242, 242, 247);
    public static readonly Color Ink = Color.FromArgb(20, 20, 22);
    public static readonly Color Muted = Color.FromArgb(110, 110, 115);
    public static readonly Color Blue = Color.FromArgb(0, 122, 255);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);
    public static bool AnimationsEnabled => !SystemInformation.HighContrast && (!SystemParametersInfo(0x1042, 0, out bool enabled, 0) || enabled);
    public static Color Mix(Color a, Color b, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromArgb((int)Math.Round(a.R + (b.R - a.R) * amount), (int)Math.Round(a.G + (b.G - a.G) * amount), (int)Math.Round(a.B + (b.B - a.B) * amount));
    }
    public static GraphicsPath Round(Rectangle r, int radius)
    {
        int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.Left, r.Top, d, d, 180, 90); p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
        return p;
    }
    public static Button Action(string text, int width = 76) => new SoftButton()
    {
        Text = text, Width = width, Height = 36, FlatStyle = FlatStyle.Flat,
        ForeColor = Blue, BackColor = Background, Cursor = Cursors.Hand,
        Font = new Font("맑은 고딕", 11, FontStyle.Bold), Margin = Padding.Empty,
        FlatAppearance = { BorderSize = 0, MouseOverBackColor = Color.FromArgb(228, 235, 245) }
    };
}

internal sealed class RoundPanel : Panel
{
    [System.ComponentModel.DefaultValue(14)] public int Radius { get; set; } = 14;
    public RoundPanel() { DoubleBuffered = true; }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width <= 0 || Height <= 0) return;
        using var p = Theme.Round(ClientRectangle, (int)(Radius * DeviceDpi / 96f));
        var old = Region; Region = new Region(p); old?.Dispose();
    }
}

internal sealed class Toggle : CheckBox
{
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 15 };
    private readonly Stopwatch clock = new();
    private double position, velocity, previousTime;
    public Toggle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        AutoSize = false; Size = new Size(48, 28); Cursor = Cursors.Hand; AccessibleName = "항상 위에";
        UseVisualStyleBackColor = false; BackColor = Theme.Background; FlatStyle = FlatStyle.Flat;
        animation.Tick += (_, _) =>
        {
            double now = clock.Elapsed.TotalSeconds;
            double dt = Math.Clamp(now - previousTime, .001, .032); previousTime = now;
            double target = Checked ? 1 : 0;
            velocity += ((target - position) * 300 - velocity * 23) * dt;
            position += velocity * dt;
            if (Math.Abs(target - position) < .001 && Math.Abs(velocity) < .01)
            { position = target; velocity = 0; animation.Stop(); clock.Stop(); }
            Invalidate();
        };
    }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // ButtonBase's themed background can leave a white rectangular hover surface.
        // Match the footer ourselves while preserving the native checkbox semantics.
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Background);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Background);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(2, 3, Width - 5, Height - 6);
        using var path = Theme.Round(r, r.Height / 2);
        using var fill = new SolidBrush(Theme.Mix(Color.FromArgb(204, 204, 210), Theme.Blue, position));
        e.Graphics.FillPath(fill, path);
        int d = r.Height - 4;
        float x = (float)(r.Left + 2 + (r.Width - d - 4) * Math.Clamp(position, -.06, 1.06));
        e.Graphics.FillEllipse(Brushes.White, x, r.Top + 2, d, d);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(Theme.Blue, 1);
            using var ring = Theme.Round(new Rectangle(0, 1, Width - 1, Height - 2), Height / 2);
            e.Graphics.DrawPath(pen, ring);
        }
    }
    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
        if (animation is null) return;
        if (!Theme.AnimationsEnabled) { animation.Stop(); position = Checked ? 1 : 0; velocity = 0; }
        else { clock.Restart(); previousTime = 0; animation.Start(); }
        Invalidate();
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void Dispose(bool disposing) { if (disposing) animation.Dispose(); base.Dispose(disposing); }
}

internal sealed class PhraseRow : Control
{
    public Phrase Phrase { get; }
    [System.ComponentModel.DefaultValue(false)] public bool Last { get; set; }
    [System.ComponentModel.DefaultValue(false)] public bool Copied
    {
        get => copied;
        set
        {
            copied = value;
            if (value)
            {
                CloseActions();
                copyStarted = clock.Elapsed.TotalMilliseconds;
                animateCopy = Theme.AnimationsEnabled;
                animation.Start();
            }
            Invalidate();
        }
    }
    public event EventHandler? CopyRequested;
    public event EventHandler? EditRequested;
    public event EventHandler? DeleteRequested;
    public event EventHandler? ActionsOpening;
    private readonly Button more, edit, delete;
    private readonly Panel actions;
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 15 };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private bool hovering, copied, animateCopy, actionsOpen;
    private double copyStarted, slideStarted, slideFrom, slidePosition;
    private const double SlideDuration = 220;
    private int Scale(int n) => (int)Math.Round(n * DeviceDpi / 96f);

    public PhraseRow(Phrase phrase)
    {
        Phrase = phrase;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        Height = 84; BackColor = Color.White; Margin = Padding.Empty; TabStop = true; Cursor = Cursors.Hand;
        AccessibleName = phrase.Title + " 복사";
        AccessibleDescription = "문구 전체를 누르거나 Enter 또는 Space 키를 눌러 복사합니다. 더보기에서 수정과 삭제를 선택합니다.";
        AccessibleRole = AccessibleRole.PushButton;
        more = Theme.Action("\uE712", 34); more.Font = new Font("Segoe Fluent Icons", 13); more.BackColor = Color.White; more.ForeColor = Theme.Muted;
        more.AccessibleName = phrase.Title + " 더보기";
        edit = Theme.Action("수정", 56); edit.BackColor = Color.FromArgb(235, 241, 250); edit.Font = new Font("맑은 고딕", 10, FontStyle.Bold); edit.AccessibleName = phrase.Title + " 수정";
        delete = Theme.Action("삭제", 56); delete.BackColor = Color.FromArgb(255, 238, 237); delete.ForeColor = Color.FromArgb(215, 45, 38); delete.Font = edit.Font; delete.AccessibleName = phrase.Title + " 삭제";
        actions = new Panel { Visible = false, TabStop = false };
        more.TabIndex = 0; actions.TabIndex = 1; edit.TabIndex = 0; delete.TabIndex = 1;
        actions.Controls.AddRange([edit, delete]);
        Controls.AddRange([actions, more]);
        more.Click += (_, _) => { if (actionsOpen) CloseActions(); else OpenActions(); };
        edit.Click += (_, _) => { CloseActions(); EditRequested?.Invoke(this, EventArgs.Empty); };
        delete.Click += (_, _) => { CloseActions(); DeleteRequested?.Invoke(this, EventArgs.Empty); };
        animation.Tick += (_, _) => Animate();
    }

    private void OpenActions()
    {
        Copied = false;
        ActionsOpening?.Invoke(this, EventArgs.Empty);
        actionsOpen = true;
        edit.TabStop = delete.TabStop = true;
        StartSlide();
    }
    public void CloseActions()
    {
        if (!actionsOpen && slidePosition == 0) return;
        actionsOpen = false;
        edit.TabStop = delete.TabStop = false;
        if (actions.ContainsFocus) more.Focus();
        StartSlide();
    }
    private void StartSlide()
    {
        slideFrom = slidePosition; slideStarted = clock.Elapsed.TotalMilliseconds;
        if (!Theme.AnimationsEnabled) { slidePosition = actionsOpen ? 1 : 0; LayoutActions(); }
        else animation.Start();
        Invalidate();
    }
    private void Animate()
    {
        double now = clock.Elapsed.TotalMilliseconds;
        double progress = Math.Clamp((now - slideStarted) / SlideDuration, 0, 1);
        double eased = 1 - Math.Pow(1 - progress, 3);
        slidePosition = slideFrom + ((actionsOpen ? 1 : 0) - slideFrom) * eased;
        LayoutActions();
        if (copied && now - copyStarted >= 1500) copied = false;
        Invalidate();
        if (progress == 1 && !copied) animation.Stop();
    }
    private void LayoutActions()
    {
        if (more is null) return;
        int width = Scale(112), reveal = (int)Math.Round(width * slidePosition);
        more.SetBounds(Width - Scale(46), (Height - Scale(34)) / 2, Scale(34), Scale(34));
        // The panel grows to the left, clipping the buttons until revealed; no popup can escape the row.
        actions.SetBounds(Width - Scale(48) - reveal, Scale(10), reveal, Height - Scale(20));
        edit.SetBounds(reveal - width, 0, width / 2, actions.Height);
        delete.SetBounds(reveal - width / 2, 0, width - width / 2, actions.Height);
        actions.Visible = reveal > 0;
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutActions(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        double elapsed = clock.Elapsed.TotalMilliseconds - copyStarted;
        double entrance = !copied || !animateCopy ? 1 : 1 - Math.Pow(1 - Math.Clamp(elapsed / 280, 0, 1), 3);
        double tint = !copied ? 0 : !animateCopy || elapsed < 1050 ? 1 : Math.Clamp((1500 - elapsed) / 450, 0, 1);
        Color baseColor = hovering ? Color.FromArgb(249, 250, 253) : Color.White;
        var bg = Theme.Mix(baseColor, Color.FromArgb(229, 240, 255), tint);
        e.Graphics.Clear(bg); BackColor = bg; more.BackColor = bg;
        int offset = (int)Math.Round(Scale(6) * (1 - entrance));
        double opacity = .25 + .75 * entrance;
        using var titleFont = new Font("맑은 고딕", 12, FontStyle.Bold);
        using var bodyFont = new Font("맑은 고딕", 10);
        // Keep the readable beginning stationary; only the action tray slides over the clipped trailing area.
        int shift = (int)Math.Round(Scale(112) * slidePosition);
        var saved = e.Graphics.Save();
        e.Graphics.SetClip(new Rectangle(0, 0, Math.Max(0, Width - Scale(50) - shift), Height));
        TextRenderer.DrawText(e.Graphics, Phrase.Title, titleFont, new Rectangle(Scale(16), Scale(9) + offset, Math.Max(1, Width - Scale(73)), Scale(25)), Theme.Mix(bg, Theme.Ink, opacity), TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(e.Graphics, Phrase.Content, bodyFont, new Rectangle(Scale(16), Scale(35) + offset, Math.Max(1, Width - Scale(73)), Scale(42)), Theme.Mix(bg, Theme.Muted, opacity), TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        e.Graphics.Restore(saved);
        if (!Last) using (var pen = new Pen(Color.FromArgb(230, 230, 234))) e.Graphics.DrawLine(pen, Scale(16), Height - 1, Width - Scale(16), Height - 1);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(Color.FromArgb(110, 175, 245));
            using var ring = Theme.Round(new Rectangle(Scale(3), Scale(3), Width - Scale(7), Height - Scale(7)), Scale(7));
            e.Graphics.DrawPath(pen, ring);
        }
    }
    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e); Focus();
        if (actionsOpen || slidePosition > 0) { CloseActions(); return; }
        CopyRequested?.Invoke(this, EventArgs.Empty);
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && (actionsOpen || slidePosition > 0)) { CloseActions(); Focus(); return true; }
        if (keyData == Keys.Apps || keyData == (Keys.Shift | Keys.F10)) { OpenActions(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            if (actionsOpen) CloseActions(); else CopyRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true; e.SuppressKeyPress = true;
        }
        base.OnKeyDown(e);
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void Dispose(bool disposing) { if (disposing) animation.Dispose(); base.Dispose(disposing); }
}
