using System.Runtime.InteropServices;

namespace LcdPanelApp;

internal static class AppAppearance
{
    internal const int DarkMode = 20, BorderColor = 34, CaptionColor = 35, TextColor = 36;
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    internal static Icon LoadIcon(int size)
    {
        using var stream = typeof(AppAppearance).Assembly.GetManifestResourceStream("LcdPanelApp.Assets.app.ico")
            ?? throw new InvalidOperationException("Application icon resource is missing.");
        using var source = new Icon(stream, new Size(size, size));
        return (Icon)source.Clone();
    }
    internal static int ColorRef(Color color) => color.R | color.G << 8 | color.B << 16;
    internal static bool ApplyTitleBar(IntPtr handle)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;
        bool highContrast = SystemInformation.HighContrast;
        int dark = highContrast ? 0 : 1;
        int caption = highContrast ? -1 : ColorRef(DashboardRenderer.Background);
        int border = highContrast ? -1 : ColorRef(DashboardRenderer.Card);
        int text = highContrast ? -1 : ColorRef(Color.FromArgb(240, 245, 250));
        int darkResult = DwmSetWindowAttribute(handle, DarkMode, ref dark, sizeof(int));
        int captionResult = DwmSetWindowAttribute(handle, CaptionColor, ref caption, sizeof(int));
        int borderResult = DwmSetWindowAttribute(handle, BorderColor, ref border, sizeof(int));
        int textResult = DwmSetWindowAttribute(handle, TextColor, ref text, sizeof(int));
        return darkResult >= 0 && captionResult >= 0 && borderResult >= 0 && textResult >= 0;
    }

    internal static void ThemeInputs(Control parent)
    {
        if (SystemInformation.HighContrast) return;
        foreach (Control control in parent.Controls)
        {
            if (control is TextBoxBase or ComboBox or NumericUpDown)
            { control.BackColor = DashboardRenderer.Card; control.ForeColor = Color.FromArgb(240, 245, 250); }
            if (control is ComboBox combo)
            {
                combo.FlatStyle = FlatStyle.Flat;
                combo.DrawMode = DrawMode.OwnerDrawFixed;
                combo.ItemHeight = Math.Max(22, combo.Font.Height + 4);
                combo.DrawItem += (_, e) =>
                {
                    Color background = (e.State & DrawItemState.Selected) != 0 ? Color.FromArgb(43, 57, 73) : DashboardRenderer.Card;
                    using var brush = new SolidBrush(background);
                    e.Graphics.FillRectangle(brush, e.Bounds);
                    string text = e.Index >= 0 ? combo.GetItemText(combo.Items[e.Index]) ?? "" : combo.Text;
                    TextRenderer.DrawText(e.Graphics, text, combo.Font, e.Bounds, combo.ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                    e.DrawFocusRectangle();
                };
            }
        }
    }
    internal static void ThemeMenu(ContextMenuStrip menu)
    {
        if (SystemInformation.HighContrast) return;
        menu.BackColor = DashboardRenderer.Card; menu.ForeColor = Color.FromArgb(240, 245, 250);
        menu.Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors());
    }
    private sealed class DarkMenuColors : ProfessionalColorTable
    {
        public DarkMenuColors() { UseSystemColors = false; }
        public override Color ToolStripDropDownBackground => DashboardRenderer.Card;
        public override Color ImageMarginGradientBegin => DashboardRenderer.Card;
        public override Color ImageMarginGradientMiddle => DashboardRenderer.Card;
        public override Color ImageMarginGradientEnd => DashboardRenderer.Card;
        public override Color MenuItemSelected => Color.FromArgb(43, 57, 73);
        public override Color MenuItemBorder => DashboardRenderer.CodexColor;
        public override Color MenuBorder => Color.FromArgb(66, 82, 100);
        public override Color SeparatorDark => Color.FromArgb(66, 82, 100);
        public override Color SeparatorLight => DashboardRenderer.Card;
    }
}
