using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace Tenazori;

internal static class Palette
{
    public static readonly Color Text = Color.FromArgb(0x1D, 0x2A, 0x33), SubText = Color.FromArgb(0x4D, 0x5D, 0x67),
        Border = Color.FromArgb(0xB9, 0xC4, 0xCA), Line = Color.FromArgb(0xDD, 0xE4, 0xE7),
        Record = Color.FromArgb(0xC4, 0x2F, 0x36), Play = Color.FromArgb(0x0C, 0x7F, 0x86), Wait = Color.FromArgb(0x3D, 0x4F, 0x5A),
        BadgeText = Color.FromArgb(0x8A, 0x50, 0x00), BadgeBack = Color.FromArgb(0xFF, 0xF1, 0xD6),
        DisabledBack = Color.FromArgb(0xE3, 0xE8, 0xEA), DisabledText = Color.FromArgb(0x75, 0x82, 0x8A);
}

internal enum ButtonLook { Filled, Outline, Text }

/// <summary>文字の大きさが違っても左端がそろうよう、標準の余白を付けずに描くラベル。</summary>
internal sealed class TightLabel : Label
{
    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    public override Size GetPreferredSize(Size proposedSize)
    {
        Size text = TextRenderer.MeasureText(Text, Font, Size.Empty, Flags);
        int border = BorderStyle == BorderStyle.None ? 0 : 2;
        var size = new Size(text.Width + Padding.Horizontal + border, text.Height + Padding.Vertical + border);
        return MaximumSize.Width > 0 ? new Size(Math.Min(size.Width, MaximumSize.Width), size.Height) : size;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Rectangle r = ClientRectangle;
        var box = new Rectangle(r.X + Padding.Left, r.Y + Padding.Top, r.Width - Padding.Horizontal, r.Height - Padding.Vertical);
        TextRenderer.DrawText(e.Graphics, Text, Font, box, ForeColor, Flags | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>見出しとショートカットを大きさを変えて表示する、角の丸いボタン。</summary>
internal sealed class ActionButton : Button
{
    private bool _hover, _pressed;

    public ActionButton(string text, ButtonLook look, Color color, string shortcut = "")
    {
        (Text, Look, Accent, Shortcut) = (text, look, color, shortcut);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public ButtonLook Look { get; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public Color Accent { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public string Shortcut { get; set; }
    /// <summary>ショートカットを見出しの下ではなく右に並べる。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool Inline { get; init; }

    /// <summary>枠のないボタンの文字を寄せる側。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public HorizontalAlignment Side { get; init; } = HorizontalAlignment.Center;

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color back = Parent?.BackColor ?? Color.White;
        g.Clear(back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float line = LogicalToDeviceUnits(1);
        var box = new RectangleF(line, line, Width - 2 * line - 1, Height - 2 * line - 1);

        Color fill = Look == ButtonLook.Filled ? (Enabled ? Accent : Palette.DisabledBack) : back;
        if (Enabled && (_hover || _pressed))
            fill = Look == ButtonLook.Text ? back : Look == ButtonLook.Filled ? ControlPaint.Dark(fill, _pressed ? 0.12f : 0.04f) : Mix(back, Accent, _pressed ? 0.16 : 0.08);
        Color text = !Enabled ? Palette.DisabledText : Look == ButtonLook.Filled ? Color.White : Accent;

        using GraphicsPath path = Rounded(box, LogicalToDeviceUnits(6));
        using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
        if (Look == ButtonLook.Outline)
        {
            // 記録の終了のように強調したいものは、見出しと同じ色の枠にする
            Color border = Enabled && Accent != Palette.Text ? Accent : Palette.Border;
            using var pen = new Pen(border, Accent != Palette.Text ? 2 * line : line);
            g.DrawPath(pen, path);
        }
        if (Focused && ShowFocusCues)
        {
            using GraphicsPath inner = Rounded(RectangleF.Inflate(box, -3 * line, -3 * line), LogicalToDeviceUnits(4));
            using var pen = new Pen(text, line) { DashStyle = DashStyle.Dot };
            g.DrawPath(pen, inner);
        }
        DrawText(g, text);
    }

    private void DrawText(Graphics g, Color color)
    {
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        Size title = TextRenderer.MeasureText(g, Text, Font, Size.Empty, flags);
        if (Shortcut.Length == 0)
        {
            int left = Side switch
            {
                HorizontalAlignment.Left => 0,
                HorizontalAlignment.Right => Width - title.Width,
                _ => (Width - title.Width) / 2,
            };
            TextRenderer.DrawText(g, Text, Font, new Point(left, (Height - title.Height) / 2), color, flags);
            return;
        }
        using var small = new Font(Font.FontFamily, 9f);
        Size sub = TextRenderer.MeasureText(g, Shortcut, small, Size.Empty, flags);
        if (Inline)
        {
            int gap = LogicalToDeviceUnits(10), x = (Width - title.Width - gap - sub.Width) / 2;
            TextRenderer.DrawText(g, Text, Font, new Point(x, (Height - title.Height) / 2), color, flags);
            TextRenderer.DrawText(g, Shortcut, small, new Point(x + title.Width + gap, (Height - sub.Height) / 2), color, flags);
        }
        else
        {
            int y = (Height - title.Height - sub.Height) / 2;
            TextRenderer.DrawText(g, Text, Font, new Point((Width - title.Width) / 2, y), color, flags);
            TextRenderer.DrawText(g, Shortcut, small, new Point((Width - sub.Width) / 2, y + title.Height), color, flags);
        }
    }

    private static Color Mix(Color a, Color b, double ratio)
    {
        int Channel(int x, int y) => (int)(x + (y - x) * ratio);
        return Color.FromArgb(Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B));
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>左右キーの移動量を修飾キーで変える、再生位置用のスライダー。</summary>
internal sealed class StepBar : TrackBar
{
    public event Action? KeyboardMoved;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        if (key is not (Keys.Left or Keys.Right)) return base.ProcessCmdKey(ref msg, keyData);
        int amount = (keyData.HasFlag(Keys.Control) ? 10 : 1) * (keyData.HasFlag(Keys.Shift) ? 100 : 1);
        Value = Math.Clamp(Value + (key == Keys.Left ? -amount : amount), Minimum, Maximum);
        KeyboardMoved?.Invoke();
        return true;
    }
}

/// <summary>色の付いた帯の上に置く、再生の進み具合。</summary>
internal sealed class ThinProgress : Control
{
    private double _ratio;

    public ThinProgress() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Ratio
    {
        get => _ratio;
        set { _ratio = Math.Clamp(value, 0, 1); Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Palette.Play);
        using var track = new SolidBrush(Color.FromArgb(90, Color.White));
        e.Graphics.FillRectangle(track, ClientRectangle);
        e.Graphics.FillRectangle(Brushes.White, 0, 0, (int)(Width * _ratio), Height);
    }
}
