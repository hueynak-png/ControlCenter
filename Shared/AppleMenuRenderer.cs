using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LittleTools.Shared
{
    public sealed class AppleMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly bool _isDark;

        public AppleMenuRenderer(bool isDark)
            : base(new AppleColorTable(isDark))
        {
            _isDark = isDark;
            RoundedEdges = true;
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            Rectangle rect = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            if (e.Item.Selected && e.Item.Enabled)
            {
                Color fill = _isDark ? Color.FromArgb(58, 58, 62) : Color.FromArgb(232, 232, 237);
                using (GraphicsPath path = CreateRoundedRect(rect, 5f))
                using (SolidBrush b = new SolidBrush(fill))
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.FillPath(b, path);
                }
            }
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            Color line = _isDark ? Color.FromArgb(58, 58, 62) : Color.FromArgb(226, 226, 230);
            int y = e.Item.Height / 2;
            using (Pen p = new Pen(line))
            {
                e.Graphics.DrawLine(p, 10, y, e.Item.Width - 10, y);
            }
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
        }

        public static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
        {
            float d = radius * 2f;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static Bitmap CreateColorDotBitmap(Color color, int size)
        {
            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush b = new SolidBrush(color))
                {
                    g.FillEllipse(b, 3, 3, size - 6, size - 6);
                }
            }
            return bmp;
        }
    }

    internal sealed class AppleColorTable : ProfessionalColorTable
    {
        private readonly bool _isDark;
        public AppleColorTable(bool isDark) { _isDark = isDark; }

        public override Color ToolStripDropDownBackground
        {
            get { return _isDark ? Color.FromArgb(36, 36, 38) : Color.FromArgb(248, 248, 250); }
        }

        public override Color MenuBorder
        {
            get { return _isDark ? Color.FromArgb(68, 68, 72) : Color.FromArgb(215, 215, 220); }
        }
    }
}
