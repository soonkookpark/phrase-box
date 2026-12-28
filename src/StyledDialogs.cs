using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace QuickPhrase;

internal sealed class SoftButton : Button
{
    private bool hover, pressed;
    public SoftButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; UseVisualStyleBackColor = false; }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Background); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(1, 1, Width - 3, Height - 3);
        using var path = Theme.Round(rect, (int)(10 * DeviceDpi / 96f));
        var color = !Enabled ? Color.FromArgb(229,229,234) : pressed ? Theme.Mix(BackColor, Color.Black, .10) : hover ? Theme.Mix(BackColor, Theme.Blue, .08) : BackColor;
        using var brush = new SolidBrush(color); e.Graphics.FillPath(brush, path);
        TextRenderer.DrawText(e.Graphics, Text, Font, rect, Enabled ? ForeColor : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues) { using var pen = new Pen(Theme.Blue, 1.5f); e.Graphics.DrawPath(pen,path); }
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover=true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover=false; pressed=false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed=e.Button==MouseButtons.Left; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed=false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

internal static class SoftMenus
{
    public static void Style(ContextMenuStrip menu)
    {
        menu.Renderer = new MenuRenderer(); menu.ShowImageMargin = false;
        menu.BackColor = Color.White; menu.ForeColor = Theme.Ink; menu.Font = new Font("맑은 고딕",10);
        menu.Padding = new Padding(6); menu.ItemAdded += (_,e) => e.Item!.Padding = new Padding(10,6,10,6);
    }
    public static void Attach(TextBoxBase input)
    {
        var menu = new EasedMenu(); Style(menu);
        var undo=menu.Items.Add("실행 취소",null,(_,_)=>input.Undo()); menu.Items.Add(new ToolStripSeparator());
        var cut=menu.Items.Add("잘라내기",null,(_,_)=>input.Cut());
        var copy=menu.Items.Add("복사",null,(_,_)=>input.Copy());
        var paste=menu.Items.Add("붙여넣기",null,(_,_)=> { try { input.Paste(); } catch (ExternalException) { } });
        menu.Items.Add(new ToolStripSeparator()); menu.Items.Add("전체 선택",null,(_,_)=>input.SelectAll());
        menu.Opening += (_,_) => { undo.Enabled=input.CanUndo&&!input.ReadOnly; cut.Enabled=!input.ReadOnly&&input.SelectionLength>0; copy.Enabled=input.SelectionLength>0; paste.Enabled=!input.ReadOnly; };
        input.ContextMenuStrip=menu; input.Disposed += (_,_)=>menu.Dispose();
    }
    private sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        public MenuRenderer() { RoundedEdges=true; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Color.White); }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if(!e.Item.Selected||!e.Item.Enabled) return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using var p=Theme.Round(new Rectangle(1,1,e.Item.Width-3,e.Item.Height-2),7);
            using var b=new SolidBrush(Color.FromArgb(232,241,255)); e.Graphics.FillPath(b,p);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { using var p=new Pen(Color.FromArgb(225,225,232)); e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1); }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) { using var p=new Pen(Color.FromArgb(236,236,241)); e.Graphics.DrawLine(p,8,e.Item.Height/2,e.Item.Width-8,e.Item.Height/2); }
    }
}

internal sealed class FieldTextBox : TextBox
{
    public event EventHandler? ViewChanged;
    protected override void WndProc(ref Message m) { base.WndProc(ref m); if(m.Msg is 0x115 or 0x20A or 0x101 or 0x102 or 0x5 or 0xB6) ViewChanged?.Invoke(this,EventArgs.Empty); }
}

internal sealed class TextSurface : Panel
{
    public readonly FieldTextBox Input;
    private readonly SlimScroll scroll;
    [System.ComponentModel.DefaultValue(false)] public bool Invalid { get; set; }
    public TextSurface(bool multiline=false)
    {
        DoubleBuffered=true; BackColor=Theme.Background; Padding=new Padding(15,12,15,12);
        Input=new FieldTextBox { BorderStyle=BorderStyle.None, Multiline=multiline, AcceptsReturn=multiline, WordWrap=true, ScrollBars=ScrollBars.None, BackColor=Color.White, ForeColor=Theme.Ink, Font=new Font("맑은 고딕",11), Dock=DockStyle.Fill, MaxLength=multiline?1000000:100 };
        scroll=new SlimScroll { Dock=DockStyle.Right, Width=12, Visible=false, TabStop=false };
        Controls.Add(Input); Controls.Add(scroll); SoftMenus.Attach(Input);
        Input.GotFocus+=(_,_)=>Invalidate(); Input.LostFocus+=(_,_)=>Invalidate();
        Input.TextChanged+=(_,_)=>UpdateScroll(); Input.ViewChanged+=(_,_)=>UpdateScroll();
        scroll.ValueChanged+=(_,_)=> { int current=(int)SendMessage(Input.Handle,0xCE,IntPtr.Zero,IntPtr.Zero); SendMessage(Input.Handle,0xB6,IntPtr.Zero,(IntPtr)(scroll.Value-current)); };
        SizeChanged+=(_,_)=>UpdateScroll();
    }
    private bool updating;
    private void UpdateScroll()
    {
        if(updating || !Input.Multiline || !Input.IsHandleCreated) return;
        updating=true;
        try {
            int lines=Input.GetLineFromCharIndex(Input.TextLength)+1;
            int page=Math.Max(1,Input.ClientSize.Height/Input.Font.Height);
            int max=Math.Max(0,lines-page); scroll.Visible=max>0;
            scroll.SetRange(max,page,lines,(int)SendMessage(Input.Handle,0xCE,IntPtr.Zero,IntPtr.Zero));
        } finally { updating=false; }
    }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor??Theme.Background); e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using var path=Theme.Round(new Rectangle(1,1,Width-3,Height-3),(int)(12*DeviceDpi/96f));
        e.Graphics.FillPath(Brushes.White,path);
        using var p=new Pen(Invalid?Color.FromArgb(225,65,55):ContainsFocus?Theme.Blue:Color.FromArgb(230,230,236),ContainsFocus?1.5f:1);
        e.Graphics.DrawPath(p,path);
    }
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
}

internal sealed class SlimScroll : Control
{
    private int max, page=1, total=1, value;
    private bool dragging;
    public int Value=>value;
    public event EventHandler? ValueChanged;
    public SlimScroll() { SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true); BackColor=Color.White; Cursor=Cursors.Hand; AccessibleName="내용 스크롤"; AccessibleRole=AccessibleRole.ScrollBar; }
    public void SetRange(int maximum,int visible,int count,int current) { max=maximum;page=visible;total=count;value=Math.Clamp(current,0,max);Invalidate(); }
    private int ThumbHeight=>Math.Min(Height,Math.Max(24,Height*page/Math.Max(1,total)));
    protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Color.White); e.Graphics.SmoothingMode=SmoothingMode.AntiAlias; int h=ThumbHeight;int y=max==0?0:(Height-h)*value/max; using var p=Theme.Round(new Rectangle(3,y,Math.Max(3,Width-6),h),4);using var b=new SolidBrush(Color.FromArgb(190,192,200));e.Graphics.FillPath(b,p); }
    private void SetAt(int y) { int next=(int)Math.Round(max*(y-ThumbHeight/2d)/Math.Max(1,Height-ThumbHeight));next=Math.Clamp(next,0,max);if(next==value)return;value=next;Invalidate();ValueChanged?.Invoke(this,EventArgs.Empty); }
    protected override void OnMouseDown(MouseEventArgs e) {base.OnMouseDown(e);if(e.Button==MouseButtons.Left){dragging=true;Capture=true;SetAt(e.Y);}}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(dragging)SetAt(e.Y);}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);dragging=false;Capture=false;}
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)dragging=false;}
}

internal sealed class AppAlert : AppWindow
{
    public AppAlert(string title,string message,string? details=null,bool destructive=false)
    {
        Text=title; EnableDialogEntry(); MinimizeBox=false;MaximizeBox=false;ShowInTaskbar=false;StartPosition=FormStartPosition.CenterParent;
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;Font=new Font("맑은 고딕",10);
        ClientSize=new Size(430,details is null?300:430); MinimumSize=ClientSize;
        var layout=new TableLayoutPanel { Dock=DockStyle.Fill,Padding=new Padding(22,8,22,20),ColumnCount=1,RowCount=4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,details is null?0:135));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,58));
        layout.Controls.Add(new Label {Text=title,Font=new Font(Font.FontFamily,19,FontStyle.Bold),Dock=DockStyle.Fill,Margin=Padding.Empty,AutoEllipsis=true,UseMnemonic=false},0,0);
        layout.Controls.Add(new Label {Text=message,Dock=DockStyle.Fill,Margin=Padding.Empty,ForeColor=Theme.Muted,UseMnemonic=false},0,1);
        if(details is not null) {var field=new TextSurface(true){Dock=DockStyle.Fill,Margin=new Padding(0,0,0,8)};field.Input.ReadOnly=true;field.Input.Text=details;field.Input.AccessibleName="오류 세부 정보";layout.Controls.Add(field,0,2);}
        var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Margin=Padding.Empty,Padding=new Padding(0,12,0,0)};
        var primary=Theme.Action(destructive?"삭제":"확인",100);primary.Height=42;primary.BackColor=destructive?Color.FromArgb(235,65,55):Theme.Blue;primary.ForeColor=Color.White;primary.DialogResult=destructive?DialogResult.Yes:DialogResult.OK;primary.Margin=new Padding(8,0,0,0);
        buttons.Controls.Add(primary);
        if(destructive) {var cancel=Theme.Action("취소",100);cancel.Height=42;cancel.BackColor=Color.FromArgb(229,229,235);cancel.DialogResult=DialogResult.Cancel;buttons.Controls.Add(cancel);AcceptButton=cancel;CancelButton=cancel;Shown+=(_,_)=>cancel.Focus();}
        else {AcceptButton=primary;CancelButton=primary;}
        layout.Controls.Add(buttons,0,3);ContentHost.Controls.Add(layout);
    }
    public static DialogResult ShowAlert(IWin32Window? owner,string title,string message,string? details=null,bool destructive=false)
    {using var dialog=new AppAlert(title,message,details,destructive);return owner is null?dialog.ShowDialog():dialog.ShowDialog(owner);}
}
