using System.Diagnostics;
using System.Drawing.Drawing2D;
namespace QuickPhrase;

// No native scrollbar or hidden reserved gutter: exactly one clipped content surface.
internal sealed class PhraseViewport : Panel
{
    private int offset;
    private double wheelRemainder;
    private bool arranging, dragging;
    private int Scale(int value)=>(int)Math.Round(value*DeviceDpi/96f);
    private Control? Group=>Controls.Count==0?null:Controls[0];
    private int Maximum=>Math.Max(0,(Group?.Height??0)-ClientSize.Height);
    public PhraseViewport() {DoubleBuffered=true;AutoScroll=false;TabStop=false;}
    public void ArrangeContent()
    {
        if(arranging||Group is null)return;arranging=true;
        try {offset=Math.Clamp(offset,0,Maximum);int width=Math.Max(1,ClientSize.Width-(Maximum>0?Scale(12):0));Group.SetBounds(0,-offset,width,Group.Height);foreach(Control row in Group.Controls)row.Width=width;Invalidate();}
        finally {arranging=false;}
    }
    public void EnsureRowVisible(Control row)
    {
        if(row.Top<offset)offset=row.Top;
        else if(row.Bottom>offset+ClientSize.Height)offset=row.Bottom-ClientSize.Height;
        ArrangeContent();
    }
    protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);ArrangeContent();}
    protected override void OnControlAdded(ControlEventArgs e){base.OnControlAdded(e);offset=0;if(e.Control is not null)HookWheel(e.Control);ArrangeContent();}
    private void HookWheel(Control control)
    {
        control.MouseWheel += (_,e) => OnMouseWheel(e);
        foreach(Control child in control.Controls)HookWheel(child);
        control.ControlAdded += (_,e) => { if(e.Control is not null)HookWheel(e.Control); };
    }
    protected override void OnMouseWheel(MouseEventArgs e){wheelRemainder+=e.Delta/120d*Scale(48);int pixels=(int)wheelRemainder;wheelRemainder-=pixels;offset-=pixels;ArrangeContent();if(e is HandledMouseEventArgs handled)handled.Handled=true;}
    private Rectangle Thumb
    {
        get{int height=Math.Min(ClientSize.Height,Math.Max(Scale(28),ClientSize.Height*ClientSize.Height/Math.Max(1,Group?.Height??1)));return new Rectangle(ClientSize.Width-Scale(8),Maximum==0?0:(ClientSize.Height-height)*offset/Maximum,Scale(5),height);}
    }
    protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);if(Maximum==0)return;e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using var path=Theme.Round(Thumb,Scale(3));using var fill=new SolidBrush(Color.FromArgb(189,191,200));e.Graphics.FillPath(fill,path);}
    private void SetAt(int y){var thumb=Thumb;offset=(int)Math.Round(Maximum*(y-thumb.Height/2d)/Math.Max(1,ClientSize.Height-thumb.Height));ArrangeContent();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left&&Maximum>0&&e.X>=ClientSize.Width-Scale(12)){dragging=true;Capture=true;SetAt(e.Y);}}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(dragging)SetAt(e.Y);}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);dragging=false;Capture=false;}
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)dragging=false;}
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {if(keyData is Keys.PageDown or Keys.PageUp){offset+=(keyData==Keys.PageDown?1:-1)*Math.Max(Scale(48),ClientSize.Height-Scale(28));ArrangeContent();return true;}return base.ProcessCmdKey(ref msg,keyData);}
}

internal sealed class EasedMenu : ContextMenuStrip
{
    private readonly System.Windows.Forms.Timer fade=new(){Interval=15};
    private readonly Stopwatch clock=new();
    public EasedMenu(){fade.Tick+=(_,_)=>{double p=Math.Clamp(clock.Elapsed.TotalMilliseconds/160,0,1);Opacity=.04+.96*(1-Math.Pow(1-p,3));if(p==1)fade.Stop();};}
    protected override void OnOpening(System.ComponentModel.CancelEventArgs e){base.OnOpening(e);fade.Stop();Opacity=Theme.AnimationsEnabled?.04:1;}
    protected override void OnOpened(EventArgs e){base.OnOpened(e);if(Theme.AnimationsEnabled){clock.Restart();fade.Start();}}
    protected override void OnClosed(ToolStripDropDownClosedEventArgs e){fade.Stop();Opacity=1;base.OnClosed(e);}
    protected override void Dispose(bool disposing){if(disposing)fade.Dispose();base.Dispose(disposing);}
}
