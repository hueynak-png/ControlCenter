using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using LittleTools.Shared;

namespace PowerModeSwitcher
{
    public static class IconHelper
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public static Icon CreateTrayIcon(Color accentColor)
        {
            const int size = 32;
            using (Bitmap bmp = new Bitmap(size, size))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                // Minimalist Apple squircle badge
                using (GraphicsPath path = CreateRoundedRect(new RectangleF(2f, 2f, size - 4f, size - 4f), 9f))
                using (SolidBrush bgBrush = new SolidBrush(accentColor))
                {
                    g.FillPath(bgBrush, path);
                }

                // Crisp minimalist power ring + stem
                using (Pen whitePen = new Pen(Color.White, 2.5f))
                {
                    whitePen.StartCap = LineCap.Round;
                    whitePen.EndCap = LineCap.Round;
                    g.DrawArc(whitePen, 8.5f, 9f, 15f, 15f, -52f, 284f);
                    g.DrawLine(whitePen, 16f, 6.8f, 16f, 14.5f);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        public static Bitmap CreateColorDotBitmap(Color color, int size)
        {
            return AppleMenuRenderer.CreateColorDotBitmap(color, size);
        }

        public static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
        {
            return AppleMenuRenderer.CreateRoundedRect(bounds, radius);
        }
    }
}
