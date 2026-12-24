using System.Runtime.InteropServices;

namespace XplorerCheatEditorWinForms.UI;

/// <summary>
/// Dark and light colour themes for the WinForms controls. Controls opt into a role through Tag:
/// "primary" / "danger" (buttons), "header" / "muted" / "title" (labels), "surface" / "window" (containers).
/// The choice is stored in %AppData%\PS1CheatRomEditor\theme.txt.
/// </summary>
internal static class Theme
{
    internal sealed record Palette(
        Color Window, Color Surface, Color Raised, Color Input, Color Border,
        Color Text, Color Muted, Color Accent, Color AccentHover, Color AccentText,
        Color Hover, Color Pressed, Color Selection, Color SelectionText, Color Danger);

    internal static readonly Palette Dark = new(
        Window: Hex("#1B1C1F"), Surface: Hex("#232428"), Raised: Hex("#2E3035"), Input: Hex("#18191C"),
        Border: Hex("#3A3C42"), Text: Hex("#E6E6E8"), Muted: Hex("#9A9CA3"),
        Accent: Hex("#4F8CFF"), AccentHover: Hex("#6A9EFF"), AccentText: Color.White,
        Hover: Hex("#383A40"), Pressed: Hex("#43464D"),
        Selection: Hex("#2F4F86"), SelectionText: Color.White, Danger: Hex("#FF6B6B"));

    internal static readonly Palette Light = new(
        Window: Hex("#F3F4F6"), Surface: Hex("#FFFFFF"), Raised: Hex("#F6F7F9"), Input: Hex("#FFFFFF"),
        Border: Hex("#D5D7DC"), Text: Hex("#1F2328"), Muted: Hex("#6B7078"),
        Accent: Hex("#2F6FEB"), AccentHover: Hex("#4A82F0"), AccentText: Color.White,
        Hover: Hex("#E8EAEE"), Pressed: Hex("#DCDFE4"),
        Selection: Hex("#D6E4FF"), SelectionText: Hex("#1F2328"), Danger: Hex("#C62828"));

    internal static bool IsDark { get; private set; } = true;
    internal static Palette P => IsDark ? Dark : Light;

    internal static readonly Font UiFont = new("Segoe UI", 9.75f);
    internal static readonly Font HeaderFont = new("Segoe UI Semibold", 8.25f);
    internal static readonly Font TitleFont = new("Segoe UI Semibold", 12f);
    internal static readonly Font CodeFont = new("Consolas", 10.5f);

    private static string SettingsFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PS1CheatRomEditor", "theme.txt");

    internal static void Load()
    {
        try
        {
            if (File.Exists(SettingsFile))
                IsDark = !File.ReadAllText(SettingsFile).Trim().Equals("light", StringComparison.OrdinalIgnoreCase);
        }
        catch { }
    }

    internal static void Toggle()
    {
        IsDark = !IsDark;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, IsDark ? "dark" : "light");
        }
        catch { }
    }

    /// <summary>Applies the current theme to a form or control and everything inside it.</summary>
    internal static void Apply(Control root)
    {
        if (root is Form f)
        {
            f.BackColor = P.Window;
            f.ForeColor = P.Text;
            SetDarkTitleBar(f);
        }

        ApplyOne(root);
        foreach (Control c in root.Controls)
            Apply(c);
    }

    private static void ApplyOne(Control c)
    {
        string role = c.Tag as string ?? "";
        switch (c)
        {
            case Button b:
                StyleButton(b, role);
                break;

            case ThemedCheckBox tcb:
                tcb.BackColor = Color.Transparent;
                tcb.ForeColor = P.Text;
                tcb.Invalidate();
                break;

            case CheckBox cb:
                cb.FlatStyle = FlatStyle.Flat;
                cb.FlatAppearance.BorderColor = P.Border;
                cb.FlatAppearance.CheckedBackColor = P.Input;
                cb.FlatAppearance.MouseOverBackColor = P.Hover;
                cb.ForeColor = P.Text;
                cb.BackColor = Color.Transparent;
                break;

            case Label l:
                l.BackColor = Color.Transparent;
                l.ForeColor = role is "header" or "muted" ? P.Muted : P.Text;
                if (role == "header") l.Font = HeaderFont;
                if (role == "title") l.Font = TitleFont;
                break;

            case TextBox t:
                t.BackColor = P.Input;
                t.ForeColor = P.Text;
                t.BorderStyle = t.Parent is FieldPanel ? BorderStyle.None : BorderStyle.FixedSingle;
                break;

            case ComboBox cmb:
                cmb.FlatStyle = FlatStyle.Flat;
                cmb.BackColor = P.Input;
                cmb.ForeColor = P.Text;
                cmb.Invalidate();
                break;

            case TreeView tv:
                tv.BackColor = P.Surface;
                tv.ForeColor = P.Text;
                tv.LineColor = P.Muted;
                tv.BorderStyle = BorderStyle.None;
                SetExplorerTheme(tv);
                break;

            case DataGridView g:
                StyleGrid(g);
                break;

            case StatusStrip ss:
                ss.Renderer = new FlatStripRenderer();
                ss.BackColor = P.Surface;
                ss.ForeColor = P.Muted;
                foreach (ToolStripItem item in ss.Items)
                    item.ForeColor = P.Muted;
                break;

            case SplitContainer sc:
                sc.BackColor = P.Border;
                break;

            case FieldPanel fp:
                fp.BackColor = P.Input;
                fp.Invalidate();
                break;

            case Form:
                break;

            default:
                if (role == "surface") c.BackColor = P.Surface;
                else if (role == "window") c.BackColor = P.Window;
                else if (c is Panel or TableLayoutPanel or FlowLayoutPanel) c.BackColor = Color.Transparent;
                if (c is DividerPanel) c.Invalidate();
                break;
        }
    }

    private static void StyleButton(Button b, string role)
    {
        b.UseVisualStyleBackColor = false;
        b.FlatStyle = FlatStyle.Flat;
        b.Cursor = Cursors.Hand;
        if (role == "primary")
        {
            b.BackColor = P.Accent;
            b.ForeColor = P.AccentText;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = P.AccentHover;
            b.FlatAppearance.MouseDownBackColor = P.Accent;
        }
        else
        {
            b.BackColor = P.Raised;
            b.ForeColor = role == "danger" ? P.Danger : P.Text;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = P.Border;
            b.FlatAppearance.MouseOverBackColor = P.Hover;
            b.FlatAppearance.MouseDownBackColor = P.Pressed;
        }
    }

    private static void StyleGrid(DataGridView g)
    {
        g.BackgroundColor = P.Surface;
        g.BorderStyle = BorderStyle.None;
        g.GridColor = P.Border;
        g.EnableHeadersVisualStyles = false;
        g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        g.ColumnHeadersHeight = 34;
        g.RowTemplate.Height = 28;

        var h = g.ColumnHeadersDefaultCellStyle;
        h.BackColor = P.Raised;
        h.ForeColor = P.Muted;
        h.SelectionBackColor = P.Raised;
        h.SelectionForeColor = P.Muted;
        h.Font = HeaderFont;
        h.Padding = new Padding(8, 0, 0, 0);

        var d = g.DefaultCellStyle;
        d.BackColor = P.Surface;
        d.ForeColor = P.Text;
        d.SelectionBackColor = P.Selection;
        d.SelectionForeColor = P.SelectionText;
        d.Font = CodeFont;
        d.Padding = new Padding(8, 0, 0, 0);

        foreach (DataGridViewRow row in g.Rows)
            row.Height = g.RowTemplate.Height;

        foreach (Control child in g.Controls)
            if (child is ScrollBar sb)
                SetExplorerTheme(sb);
    }

    private static void SetExplorerTheme(Control c)
    {
        void Set() => SetWindowTheme(c.Handle, IsDark ? "DarkMode_Explorer" : "Explorer", null);
        if (c.IsHandleCreated) Set();
        else c.HandleCreated += (_, _) => Set();
    }

    private static void SetDarkTitleBar(Form f)
    {
        void Set()
        {
            int on = IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(f.Handle, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(f.Handle, 19, ref on, sizeof(int)); // older Windows 10 builds
        }
        if (f.IsHandleCreated) Set();
        else f.HandleCreated += (_, _) => Set();
    }

    private static Color Hex(string s) => ColorTranslator.FromHtml(s);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);

    private sealed class FlatStripRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var b = new SolidBrush(P.Surface);
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(P.Border);
            e.Graphics.DrawLine(pen, 0, 0, e.ToolStrip.Width, 0);
        }
    }
}

/// <summary>Input box: a borderless TextBox inside a panel that draws a 1 px border (accent while focused).</summary>
internal sealed class FieldPanel : Panel
{
    public FieldPanel()
    {
        Padding = new Padding(8, 6, 8, 6);
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        e.Control!.GotFocus += (_, _) => Invalidate();
        e.Control.LostFocus += (_, _) => Invalidate();
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (Controls.Count > 0) Controls[0].Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        bool focused = ContainsFocus;
        using var pen = new Pen(focused ? Theme.P.Accent : Theme.P.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
}

/// <summary>A panel that draws a 1 px line at its bottom edge (or its left edge when LineAtLeft is set).</summary>
internal sealed class DividerPanel : Panel
{
    public bool LineAtLeft { get; set; }

    public DividerPanel()
    {
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.P.Border);
        if (LineAtLeft)
            e.Graphics.DrawLine(pen, 0, 0, 0, Height);
        else
            e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }
}

/// <summary>ComboBox whose border and drop-down button follow the theme (the system draws them light).</summary>
internal sealed class FlatComboBox : ComboBox
{
    private const int WM_PAINT = 0x000F;

    public FlatComboBox()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = 22;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
        var back = selected && !edit ? Theme.P.Selection : Theme.P.Input;
        var fore = selected && !edit ? Theme.P.SelectionText : (Enabled ? Theme.P.Text : Theme.P.Muted);
        using (var b = new SolidBrush(back))
            e.Graphics.FillRectangle(b, e.Bounds);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font,
            new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height), fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != WM_PAINT) return;

        using var g = Graphics.FromHwnd(Handle);
        var r = ClientRectangle;
        int btn = SystemInformation.VerticalScrollBarWidth;
        var btnRect = new Rectangle(r.Right - btn - 1, r.Top + 1, btn, r.Height - 2);

        using (var b = new SolidBrush(Theme.P.Input))
            g.FillRectangle(b, btnRect);

        int cx = btnRect.Left + btnRect.Width / 2, cy = btnRect.Top + btnRect.Height / 2;
        using (var arrow = new SolidBrush(Theme.P.Muted))
            g.FillPolygon(arrow, new[] { new Point(cx - 4, cy - 2), new Point(cx + 4, cy - 2), new Point(cx, cy + 2) });

        using var pen = new Pen(Focused ? Theme.P.Accent : Theme.P.Border);
        g.DrawRectangle(pen, 0, 0, r.Width - 1, r.Height - 1);
        using var inner = new Pen(Theme.P.Input);
        g.DrawRectangle(inner, 1, 1, r.Width - 3, r.Height - 3);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>CheckBox drawn in the theme colours (a flat system check box keeps a white box).</summary>
internal sealed class ThemedCheckBox : CheckBox
{
    public ThemedCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        Cursor = Cursors.Hand;
    }

    private bool _hover;
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text, Font);
        return new Size(text.Width + 26, Math.Max(20, text.Height + 2));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Parent?.BackColor is { A: > 0 } pc ? pc : Theme.P.Window))
            g.FillRectangle(bg, ClientRectangle);

        int size = 16;
        int top = Padding.Top + (Height - Padding.Top - Padding.Bottom - size) / 2;
        var box = new Rectangle(Padding.Left, top, size, size);

        if (Checked)
        {
            using var fill = new SolidBrush(Enabled ? Theme.P.Accent : Theme.P.Border);
            g.FillRectangle(fill, box);
            using var tick = new Pen(Theme.P.AccentText, 2f);
            g.DrawLines(tick, new[] { new Point(box.Left + 3, box.Top + 8), new Point(box.Left + 6, box.Top + 11), new Point(box.Left + 12, box.Top + 4) });
        }
        else
        {
            using var fill = new SolidBrush(Theme.P.Input);
            g.FillRectangle(fill, box);
            using var pen = new Pen(_hover && Enabled ? Theme.P.Accent : Theme.P.Border);
            g.DrawRectangle(pen, box.X, box.Y, box.Width - 1, box.Height - 1);
        }

        var textRect = new Rectangle(box.Right + 8, 0, Width - box.Right - 8, Height);
        TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? Theme.P.Text : Theme.P.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, new Rectangle(textRect.X - 2, 2, Math.Min(TextRenderer.MeasureText(Text, Font).Width + 4, textRect.Width), Height - 4));
    }
}
