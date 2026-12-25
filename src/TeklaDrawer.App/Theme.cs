using System.Drawing;
using System.Windows.Forms;

namespace TeklaDrawer
{
    public static class Theme
    {
        public static readonly Color Background = Color.FromArgb(32, 32, 36);
        public static readonly Color Surface = Color.FromArgb(42, 42, 48);
        public static readonly Color Field = Color.FromArgb(28, 28, 32);
        public static readonly Color Accent = Color.FromArgb(0, 122, 204);
        public static readonly Color White = Color.FromArgb(230, 230, 230);
        public static readonly Color Muted = Color.FromArgb(160, 160, 170);
    }

    public sealed class AccentButton : Button
    {
        public AccentButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Theme.Accent;
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            Height = 36;
            Cursor = Cursors.Hand;
        }
    }
}
