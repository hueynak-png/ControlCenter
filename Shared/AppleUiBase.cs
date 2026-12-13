using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace LittleTools.Shared
{
    public class ApplePalette
    {
        public bool IsDark;
        public Brush ShellBackground;
        public Brush ShellBorder;
        public Brush CardBackground;
        public Brush CardHoverBackground;
        public Brush CardBorder;
        public Brush TextPrimary;
        public Brush TextSecondary;
        public Brush TextTertiary;
        public Brush Hairline;
        public Brush GhostHover;
        public Brush SegmentTrack;
        public Brush SegmentActive;
        public Brush InputBackground;
        public Brush AccentBlue;
        public Brush AccentGreen;
        public Brush AccentRed;
        public Brush AccentAmber;
        public Brush AccentCyan;
        public double ShadowOpacity;

        public static ApplePalette Create(bool isDark)
        {
            ApplePalette p = new ApplePalette();
            p.IsDark = isDark;

            if (isDark)
            {
                LinearGradientBrush shell = new LinearGradientBrush();
                shell.StartPoint = new Point(0, 0);
                shell.EndPoint = new Point(0, 1);
                shell.GradientStops.Add(new GradientStop(Color.FromArgb(250, 38, 38, 41), 0.0));
                shell.GradientStops.Add(new GradientStop(Color.FromArgb(248, 28, 28, 30), 1.0));
                shell.Freeze();

                p.ShellBackground = shell;
                p.ShellBorder = FreezeBrush(Color.FromArgb(42, 255, 255, 255));
                p.CardBackground = FreezeBrush(Color.FromRgb(44, 44, 46));
                p.CardHoverBackground = FreezeBrush(Color.FromRgb(56, 56, 60));
                p.CardBorder = FreezeBrush(Color.FromArgb(22, 255, 255, 255));
                p.TextPrimary = FreezeBrush(Color.FromRgb(245, 245, 247));
                p.TextSecondary = FreezeBrush(Color.FromRgb(152, 152, 157));
                p.TextTertiary = FreezeBrush(Color.FromRgb(110, 110, 115));
                p.Hairline = FreezeBrush(Color.FromArgb(24, 255, 255, 255));
                p.GhostHover = FreezeBrush(Color.FromArgb(26, 255, 255, 255));
                p.SegmentTrack = FreezeBrush(Color.FromRgb(28, 28, 30));
                p.SegmentActive = FreezeBrush(Color.FromRgb(72, 72, 74));
                p.InputBackground = FreezeBrush(Color.FromRgb(28, 28, 30));
                p.AccentBlue = FreezeBrush(Color.FromRgb(10, 132, 255));
                p.AccentGreen = FreezeBrush(Color.FromRgb(48, 209, 88));
                p.AccentRed = FreezeBrush(Color.FromRgb(255, 69, 58));
                p.AccentAmber = FreezeBrush(Color.FromRgb(255, 159, 10));
                p.AccentCyan = FreezeBrush(Color.FromRgb(56, 210, 255));
                p.ShadowOpacity = 0.55;
            }
            else
            {
                LinearGradientBrush shell = new LinearGradientBrush();
                shell.StartPoint = new Point(0, 0);
                shell.EndPoint = new Point(0, 1);
                shell.GradientStops.Add(new GradientStop(Color.FromArgb(252, 248, 248, 250), 0.0));
                shell.GradientStops.Add(new GradientStop(Color.FromArgb(250, 242, 242, 247), 1.0));
                shell.Freeze();

                p.ShellBackground = shell;
                p.ShellBorder = FreezeBrush(Color.FromArgb(28, 0, 0, 0));
                p.CardBackground = FreezeBrush(Color.FromRgb(255, 255, 255));
                p.CardHoverBackground = FreezeBrush(Color.FromRgb(250, 250, 252));
                p.CardBorder = FreezeBrush(Color.FromArgb(16, 0, 0, 0));
                p.TextPrimary = FreezeBrush(Color.FromRgb(29, 29, 31));
                p.TextSecondary = FreezeBrush(Color.FromRgb(110, 110, 115));
                p.TextTertiary = FreezeBrush(Color.FromRgb(142, 142, 147));
                p.Hairline = FreezeBrush(Color.FromArgb(18, 0, 0, 0));
                p.GhostHover = FreezeBrush(Color.FromArgb(16, 0, 0, 0));
                p.SegmentTrack = FreezeBrush(Color.FromRgb(229, 229, 234));
                p.SegmentActive = FreezeBrush(Color.FromRgb(255, 255, 255));
                p.InputBackground = FreezeBrush(Color.FromRgb(242, 242, 247));
                p.AccentBlue = FreezeBrush(Color.FromRgb(0, 122, 255));
                p.AccentGreen = FreezeBrush(Color.FromRgb(52, 199, 89));
                p.AccentRed = FreezeBrush(Color.FromRgb(255, 59, 48));
                p.AccentAmber = FreezeBrush(Color.FromRgb(255, 149, 0));
                p.AccentCyan = FreezeBrush(Color.FromRgb(0, 160, 220));
                p.ShadowOpacity = 0.20;
            }

            return p;
        }

        public static SolidColorBrush FreezeBrush(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public Brush ActiveTileBackground(Color accent)
        {
            return FreezeBrush(Color.FromArgb(IsDark ? (byte)46 : (byte)26, accent.R, accent.G, accent.B));
        }

        public Brush ActiveTileBorder(Color accent)
        {
            return FreezeBrush(Color.FromArgb(IsDark ? (byte)130 : (byte)110, accent.R, accent.G, accent.B));
        }

        public Brush InactiveBadgeBackground(Color accent)
        {
            return FreezeBrush(Color.FromArgb(IsDark ? (byte)36 : (byte)26, accent.R, accent.G, accent.B));
        }
    }

    public static class VectorIcons
    {
        public static UIElement Create(string key, Brush strokeBrush, double size, double strokeThickness)
        {
            Canvas canvas = new Canvas();
            canvas.Width = 24;
            canvas.Height = 24;

            if (key == "home")
            {
                AddStrokePath(canvas, "M 4,11 L 12,4 L 20,11", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 6.5,9.5 L 6.5,19.5 L 17.5,19.5 L 17.5,9.5", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 10,19.5 L 10,14.5 L 14,14.5 L 14,19.5", strokeBrush, strokeThickness);
            }
            else if (key == "office")
            {
                AddStrokePath(canvas, "M 4,9.5 C 4,8.4 4.9,7.5 6,7.5 L 18,7.5 C 19.1,7.5 20,8.4 20,9.5 L 20,17.5 C 20,18.6 19.1,19.5 18,19.5 L 6,19.5 C 4.9,19.5 4,18.6 4,17.5 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 9,7.5 L 9,5.8 C 9,5.1 9.6,4.5 10.3,4.5 L 13.7,4.5 C 14.4,4.5 15,5.1 15,5.8 L 15,7.5", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 4,12.5 L 20,12.5", strokeBrush, strokeThickness);
            }
            else if (key == "sun")
            {
                Ellipse core = new Ellipse();
                core.Width = 8;
                core.Height = 8;
                core.Stroke = strokeBrush;
                core.StrokeThickness = strokeThickness;
                Canvas.SetLeft(core, 8);
                Canvas.SetTop(core, 8);
                canvas.Children.Add(core);

                AddStrokePath(canvas, "M 12,3 L 12,5 M 12,19 L 12,21 M 3,12 L 5,12 M 19,12 L 21,12", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 5.6,5.6 L 7.1,7.1 M 16.9,16.9 L 18.4,18.4 M 18.4,5.6 L 16.9,7.1 M 7.1,16.9 L 5.6,18.4", strokeBrush, strokeThickness);
            }
            else if (key == "moon")
            {
                AddStrokePath(canvas, "M 18.5,14.5 A 7,7 0 1 1 9.5,5.5 A 5.5,5.5 0 0 0 18.5,14.5 Z", strokeBrush, strokeThickness);
            }
            else if (key == "sleep-screen")
            {
                AddStrokePath(canvas, "M 3.5,6.5 C 3.5,5.4 4.4,4.5 5.5,4.5 L 18.5,4.5 C 19.6,4.5 20.5,5.4 20.5,6.5 L 20.5,14.5 C 20.5,15.6 19.6,16.5 18.5,16.5 L 5.5,16.5 C 4.4,16.5 3.5,15.6 3.5,14.5 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 8.5,19.5 L 15.5,19.5 M 12,16.5 L 12,19.5", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 9.2,10.5 L 14.8,10.5", strokeBrush, strokeThickness);
            }
            else if (key == "sliders")
            {
                AddStrokePath(canvas, "M 4,7.5 L 9,7.5 M 13,7.5 L 20,7.5", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 4,16.5 L 11,16.5 M 15,16.5 L 20,16.5", strokeBrush, strokeThickness);
                Ellipse c1 = new Ellipse { Width = 4.4, Height = 4.4, Stroke = strokeBrush, StrokeThickness = strokeThickness };
                Canvas.SetLeft(c1, 8.8);
                Canvas.SetTop(c1, 5.3);
                canvas.Children.Add(c1);
                Ellipse c2 = new Ellipse { Width = 4.4, Height = 4.4, Stroke = strokeBrush, StrokeThickness = strokeThickness };
                Canvas.SetLeft(c2, 10.8);
                Canvas.SetTop(c2, 14.3);
                canvas.Children.Add(c2);
            }
            else if (key == "pencil")
            {
                AddStrokePath(canvas, "M 5.5,18.5 L 7,14.2 L 15.8,5.4 C 16.5,4.7 17.6,4.7 18.3,5.4 L 18.6,5.7 C 19.3,6.4 19.3,7.5 18.6,8.2 L 9.8,17 Z", strokeBrush, strokeThickness);
            }
            else if (key == "check")
            {
                AddStrokePath(canvas, "M 5.5,12.5 L 10,17 L 18.5,7.5", strokeBrush, strokeThickness * 1.15);
            }
            else if (key == "plus")
            {
                AddStrokePath(canvas, "M 12,5.5 L 12,18.5 M 5.5,12 L 18.5,12", strokeBrush, strokeThickness);
            }
            else if (key == "back")
            {
                AddStrokePath(canvas, "M 14.5,6 L 8.5,12 L 14.5,18", strokeBrush, strokeThickness * 1.1);
            }
            else if (key == "chevron-right")
            {
                AddStrokePath(canvas, "M 9.5,6 L 15.5,12 L 9.5,18", strokeBrush, strokeThickness * 1.1);
            }
            else if (key == "close")
            {
                AddStrokePath(canvas, "M 7,7 L 17,17 M 17,7 L 7,17", strokeBrush, strokeThickness * 1.1);
            }
            else if (key == "gamepad")
            {
                AddStrokePath(canvas, "M 6.5,8.5 L 17.5,8.5 C 19.6,8.5 21,10.2 21,12.5 L 20.4,16.4 C 20.2,17.8 19.1,18.6 17.9,18.2 L 15.5,16.2 L 8.5,16.2 L 6.1,18.2 C 4.9,18.6 3.8,17.8 3.6,16.4 L 3,12.5 C 3,10.2 4.4,8.5 6.5,8.5 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 7.5,12.2 L 10.5,12.2 M 9,10.7 L 9,13.7", strokeBrush, strokeThickness * 0.9);
                AddDot(canvas, 15.3, 11.6, 1.1, strokeBrush);
                AddDot(canvas, 17.5, 13.5, 1.1, strokeBrush);
            }
            else if (key == "screen-power")
            {
                AddStrokePath(canvas, "M 18.5,7.5 A 8,8 0 1 1 5.5,7.5", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 12,3.5 L 12,11.5", strokeBrush, strokeThickness);
            }
            else if (key == "refresh")
            {
                AddStrokePath(canvas, "M 19,12 A 7,7 0 1 1 16.5,6.5", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 16.5,3.5 L 17,7 L 13.5,7.2", strokeBrush, strokeThickness);
            }
            else if (key == "clock")
            {
                Ellipse ring = new Ellipse();
                ring.Width = 17;
                ring.Height = 17;
                ring.Stroke = strokeBrush;
                ring.StrokeThickness = strokeThickness;
                Canvas.SetLeft(ring, 3.5);
                Canvas.SetTop(ring, 3.5);
                canvas.Children.Add(ring);
                AddStrokePath(canvas, "M 12,7.5 L 12,12 L 15.5,14", strokeBrush, strokeThickness);
            }
            else if (key == "dashboard")
            {
                AddStrokePath(canvas, "M 12,3.5 L 14,9.5 L 20,12 L 14,14.5 L 12,20.5 L 10,14.5 L 4,12 L 10,9.5 Z", strokeBrush, strokeThickness);
            }
            else if (key == "mouse")
            {
                AddStrokePath(canvas, "M 7,8.5 C 7,5.7 9.2,3.5 12,3.5 C 14.8,3.5 17,5.7 17,8.5 L 17,15.5 C 17,18.3 14.8,20.5 12,20.5 C 9.2,20.5 7,18.3 7,15.5 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 12,6.5 L 12,10", strokeBrush, strokeThickness);
            }
            else if (key == "keyboard")
            {
                AddStrokePath(canvas, "M 3.5,8 C 3.5,6.9 4.4,6 5.5,6 L 18.5,6 C 19.6,6 20.5,6.9 20.5,8 L 20.5,16 C 20.5,17.1 19.6,18 18.5,18 L 5.5,18 C 4.4,18 3.5,17.1 3.5,16 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 6.5,10 L 8.5,10 M 11,10 L 13,10 M 15.5,10 L 17.5,10", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 6.5,14 L 17.5,14", strokeBrush, strokeThickness);
            }
            else if (key == "headset")
            {
                AddStrokePath(canvas, "M 4.5,14 L 4.5,11.5 C 4.5,7.4 7.9,4 12,4 C 16.1,4 19.5,7.4 19.5,11.5 L 19.5,14", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 4.5,13 C 3.7,13 3,13.7 3,14.5 L 3,17.5 C 3,18.3 3.7,19 4.5,19 L 6.5,19 C 7.3,19 8,18.3 8,17.5 L 8,14.5 C 8,13.7 7.3,13 6.5,13 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 17.5,13 C 16.7,13 16,13.7 16,14.5 L 16,17.5 C 16,18.3 16.7,19 17.5,19 L 19.5,19 C 20.3,19 21,18.3 21,17.5 L 21,14.5 C 21,13.7 20.3,13 19.5,13 Z", strokeBrush, strokeThickness);
            }
            else if (key == "bluetooth")
            {
                AddStrokePath(canvas, "M 7.5,7.5 L 16.5,16 L 12,20.5 L 12,3.5 L 16.5,8 L 7.5,16.5", strokeBrush, strokeThickness);
            }
            else if (key == "battery")
            {
                AddStrokePath(canvas, "M 3.5,8.5 C 3.5,7.7 4.2,7 5,7 L 17,7 C 17.8,7 18.5,7.7 18.5,8.5 L 18.5,15.5 C 18.5,16.3 17.8,17 17,17 L 5,17 C 4.2,17 3.5,16.3 3.5,15.5 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 20.5,10.5 L 20.5,13.5", strokeBrush, strokeThickness * 1.1);
            }
            else if (key == "eye-off")
            {
                AddStrokePath(canvas, "M 3.5,12 C 5.8,8.5 8.7,7 12,7 C 15.3,7 18.2,8.5 20.5,12 C 18.2,15.5 15.3,17 12,17 C 8.7,17 5.8,15.5 3.5,12 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 4.5,19.5 L 19.5,4.5", strokeBrush, strokeThickness);
            }
            else if (key == "speaker")
            {
                AddStrokePath(canvas, "M 4.5,9.5 L 8.5,9.5 L 13.5,5.5 L 13.5,18.5 L 8.5,14.5 L 4.5,14.5 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 16.5,9.2 C 17.8,10.5 17.8,13.5 16.5,14.8", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 19,6.8 C 21.5,9.5 21.5,14.5 19,17.2", strokeBrush, strokeThickness);
            }
            else if (key == "speaker-mute")
            {
                AddStrokePath(canvas, "M 4.5,9.5 L 8.5,9.5 L 13.5,5.5 L 13.5,18.5 L 8.5,14.5 L 4.5,14.5 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 16.5,9.5 L 21,14.5 M 21,9.5 L 16.5,14.5", strokeBrush, strokeThickness);
            }
            else if (key == "mic")
            {
                AddStrokePath(canvas, "M 9,6.5 C 9,4.8 10.3,3.5 12,3.5 C 13.7,3.5 15,4.8 15,6.5 L 15,11.5 C 15,13.2 13.7,14.5 12,14.5 C 10.3,14.5 9,13.2 9,11.5 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 6.5,11.5 C 6.5,14.6 8.9,17 12,17 C 15.1,17 17.5,14.6 17.5,11.5", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 12,17 L 12,20.5 M 9,20.5 L 15,20.5", strokeBrush, strokeThickness);
            }
            else if (key == "mic-off")
            {
                AddStrokePath(canvas, "M 9,6.5 C 9,4.8 10.3,3.5 12,3.5 C 13.7,3.5 15,4.8 15,6.5 L 15,10.5", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 9,11.5 C 9,13.2 10.3,14.5 12,14.5 C 12.6,14.5 13.2,14.3 13.7,14", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 6.5,11.5 C 6.5,14.6 8.9,17 12,17 C 13.7,17 15.2,16.3 16.2,15.2", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 12,17 L 12,20.5 M 9,20.5 L 15,20.5", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 4.5,19.5 L 19.5,4.5", strokeBrush, strokeThickness);
            }
            else if (key == "monitor")
            {
                AddStrokePath(canvas, "M 3.5,6 C 3.5,4.9 4.4,4 5.5,4 L 18.5,4 C 19.6,4 20.5,4.9 20.5,6 L 20.5,15 C 20.5,16.1 19.6,17 18.5,17 L 5.5,17 C 4.4,17 3.5,16.1 3.5,15 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 8.5,20 L 15.5,20 M 12,17 L 12,20", strokeBrush, strokeThickness);
            }
            else if (key == "mini-screen")
            {
                AddStrokePath(canvas, "M 4,6.5 C 4,5.4 4.9,4.5 6,4.5 L 18,4.5 C 19.1,4.5 20,5.4 20,6.5 L 20,15.5 C 20,16.6 19.1,17.5 18,17.5 L 6,17.5 C 4.9,17.5 4,16.6 4,15.5 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 7.5,13.5 L 7.5,10.5 M 11.5,13.5 L 11.5,8.5 M 15.5,13.5 L 15.5,11.5", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 9,20 L 15,20", strokeBrush, strokeThickness);
            }
            else if (key == "layers")
            {
                AddStrokePath(canvas, "M 12,4 L 20,8.5 L 12,13 L 4,8.5 Z", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 4,12.5 L 12,17 L 20,12.5", strokeBrush, strokeThickness);
                AddStrokePath(canvas, "M 4,16.5 L 12,21 L 20,16.5", strokeBrush, strokeThickness);
            }
            else if (key == "bolt")
            {
                AddStrokePath(canvas, "M 13,3.5 L 6,13 L 11.5,13 L 10.5,20.5 L 18,11 L 12.5,11 Z", strokeBrush, strokeThickness);
            }
            else
            {
                // spark / bolt
                AddStrokePath(canvas, "M 13,3.5 L 6,13 L 11.5,13 L 10.5,20.5 L 18,11 L 12.5,11 Z", strokeBrush, strokeThickness);
            }

            Viewbox vb = new Viewbox();
            vb.Width = size;
            vb.Height = size;
            vb.Stretch = Stretch.Uniform;
            vb.Child = canvas;
            return vb;
        }

        private static void AddStrokePath(Canvas canvas, string data, Brush stroke, double thickness)
        {
            Path path = new Path();
            path.Data = Geometry.Parse(data);
            path.Stroke = stroke;
            path.StrokeThickness = thickness;
            path.StrokeStartLineCap = PenLineCap.Round;
            path.StrokeEndLineCap = PenLineCap.Round;
            path.StrokeLineJoin = PenLineJoin.Round;
            canvas.Children.Add(path);
        }

        private static void AddDot(Canvas canvas, double cx, double cy, double r, Brush fill)
        {
            Ellipse e = new Ellipse();
            e.Width = r * 2;
            e.Height = r * 2;
            e.Fill = fill;
            Canvas.SetLeft(e, cx - r);
            Canvas.SetTop(e, cy - r);
            canvas.Children.Add(e);
        }
    }

    public static class AppleControls
    {
        public static readonly FontFamily AppleFont = new FontFamily("PingFang SC, Microsoft YaHei UI, Segoe UI");

        public static Border CreateGhostIconButton(
            string iconKey,
            string tooltip,
            ApplePalette palette,
            Action onClick,
            double boxSize = 30,
            double iconSize = 16)
        {
            Border btn = new Border();
            btn.Width = boxSize;
            btn.Height = boxSize;
            btn.CornerRadius = new CornerRadius(boxSize / 2.0);
            btn.Background = Brushes.Transparent;
            btn.Cursor = Cursors.Hand;
            btn.ToolTip = tooltip;

            UIElement icon = VectorIcons.Create(iconKey, palette.TextSecondary, iconSize, 1.75);
            icon.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            btn.Child = icon;

            btn.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                btn.Background = palette.GhostHover;
                UpdateIconBrush(btn.Child, palette.TextPrimary);
            };
            btn.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                btn.Background = Brushes.Transparent;
                UpdateIconBrush(btn.Child, palette.TextSecondary);
            };
            btn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (onClick != null) onClick();
            };
            return btn;
        }

        private static void UpdateIconBrush(UIElement iconRoot, Brush brush)
        {
            Viewbox vb = iconRoot as Viewbox;
            if (vb == null) return;
            Canvas canvas = vb.Child as Canvas;
            if (canvas == null) return;
            for (int i = 0; i < canvas.Children.Count; i++)
            {
                Shape shape = canvas.Children[i] as Shape;
                if (shape != null)
                {
                    if (shape.Stroke != null) shape.Stroke = brush;
                    if (shape.Fill != null) shape.Fill = brush;
                }
            }
        }

        public static Border CreateCard(ApplePalette palette, UIElement child, Thickness padding)
        {
            Border card = new Border();
            card.CornerRadius = new CornerRadius(14);
            card.Background = palette.CardBackground;
            card.BorderBrush = palette.CardBorder;
            card.BorderThickness = new Thickness(1);
            card.Padding = padding;
            card.Child = child;
            return card;
        }

        public static Border CreateHairline(ApplePalette palette, Thickness margin)
        {
            Border line = new Border();
            line.Height = 1;
            line.Background = palette.Hairline;
            line.Margin = margin;
            return line;
        }

        public static Border CreateAppleSwitch(bool initialState, ApplePalette palette, Action<bool> onChanged)
        {
            bool state = initialState;

            Border track = new Border();
            track.Width = 40;
            track.Height = 23;
            track.CornerRadius = new CornerRadius(11.5);
            track.Cursor = Cursors.Hand;
            track.Background = state ? palette.AccentGreen : palette.SegmentTrack;
            track.BorderBrush = state ? Brushes.Transparent : palette.CardBorder;
            track.BorderThickness = new Thickness(1);

            Canvas canvas = new Canvas();
            canvas.Width = 38;
            canvas.Height = 21;

            Ellipse thumb = new Ellipse();
            thumb.Width = 17;
            thumb.Height = 17;
            thumb.Fill = Brushes.White;
            thumb.Effect = new DropShadowEffect
            {
                BlurRadius = 4,
                ShadowDepth = 1,
                Opacity = 0.25,
                Color = Colors.Black
            };
            Canvas.SetTop(thumb, 2);
            Canvas.SetLeft(thumb, state ? 19 : 2);
            canvas.Children.Add(thumb);
            track.Child = canvas;

            track.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                state = !state;
                track.Background = state ? palette.AccentGreen : palette.SegmentTrack;
                track.BorderBrush = state ? Brushes.Transparent : palette.CardBorder;

                DoubleAnimation anim = new DoubleAnimation();
                anim.To = state ? 19.0 : 2.0;
                anim.Duration = TimeSpan.FromMilliseconds(160);
                anim.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                thumb.BeginAnimation(Canvas.LeftProperty, anim);

                if (onChanged != null) onChanged(state);
            };

            return track;
        }

        public static Border CreateSegmentedControl(
            string[] labels,
            int selectedIndex,
            ApplePalette palette,
            Action<int> onSelect)
        {
            Border track = new Border();
            track.CornerRadius = new CornerRadius(9);
            track.Background = palette.SegmentTrack;
            track.Padding = new Thickness(2.5);

            Grid grid = new Grid();
            Border[] pills = new Border[labels.Length];
            TextBlock[] texts = new TextBlock[labels.Length];

            Action<int> applySelection = delegate(int activeIdx)
            {
                for (int i = 0; i < labels.Length; i++)
                {
                    bool isSel = (i == activeIdx);
                    pills[i].Background = isSel ? palette.SegmentActive : Brushes.Transparent;
                    pills[i].Effect = (isSel && !palette.IsDark)
                        ? new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.12, Color = Colors.Black }
                        : null;
                    texts[i].Foreground = isSel ? palette.TextPrimary : palette.TextSecondary;
                    texts[i].FontWeight = isSel ? FontWeights.SemiBold : FontWeights.Normal;
                }
            };

            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                Border pill = new Border();
                pill.CornerRadius = new CornerRadius(7);
                pill.Padding = new Thickness(4, 5, 4, 5);
                pill.Cursor = Cursors.Hand;

                TextBlock tb = new TextBlock();
                tb.Text = labels[i];
                tb.FontFamily = AppleFont;
                tb.FontSize = 11.5;
                tb.HorizontalAlignment = HorizontalAlignment.Center;
                tb.VerticalAlignment = VerticalAlignment.Center;
                pill.Child = tb;

                pill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    applySelection(idx);
                    if (onSelect != null) onSelect(idx);
                };

                Grid.SetColumn(pill, i);
                grid.Children.Add(pill);
                pills[i] = pill;
                texts[i] = tb;
            }

            applySelection(selectedIndex);
            track.Child = grid;
            return track;
        }

        public static UIElement CreateBrightnessSlider(
            int initialValue,
            ApplePalette palette,
            Action<int> onPreviewChanged,
            Action<int> onCommit)
        {
            int current = Math.Max(0, Math.Min(100, initialValue));

            Grid wrap = new Grid();
            wrap.Height = 24;
            wrap.Cursor = Cursors.Hand;

            Border trackBg = new Border();
            trackBg.Height = 8;
            trackBg.CornerRadius = new CornerRadius(4);
            trackBg.Background = palette.SegmentTrack;
            trackBg.VerticalAlignment = VerticalAlignment.Center;
            wrap.Children.Add(trackBg);

            Border trackFill = new Border();
            trackFill.Height = 8;
            trackFill.CornerRadius = new CornerRadius(4);
            trackFill.Background = palette.AccentBlue;
            trackFill.HorizontalAlignment = HorizontalAlignment.Left;
            trackFill.VerticalAlignment = VerticalAlignment.Center;
            wrap.Children.Add(trackFill);

            Ellipse knob = new Ellipse();
            knob.Width = 18;
            knob.Height = 18;
            knob.Fill = Brushes.White;
            knob.HorizontalAlignment = HorizontalAlignment.Left;
            knob.VerticalAlignment = VerticalAlignment.Center;
            knob.Effect = new DropShadowEffect
            {
                BlurRadius = 6,
                ShadowDepth = 1,
                Opacity = 0.30,
                Color = Colors.Black
            };
            wrap.Children.Add(knob);

            Action updateVisual = delegate()
            {
                double w = wrap.ActualWidth;
                if (w <= 18) return;
                double ratio = current / 100.0;
                double usable = w - 18.0;
                double left = usable * ratio;
                trackFill.Width = Math.Max(8.0, left + 9.0);
                knob.Margin = new Thickness(left, 0, 0, 0);
            };

            wrap.SizeChanged += delegate(object s, SizeChangedEventArgs e)
            {
                updateVisual();
            };

            Action<Point> updateFromPoint = delegate(Point pt)
            {
                double w = wrap.ActualWidth;
                if (w <= 18) return;
                double ratio = (pt.X - 9.0) / (w - 18.0);
                if (ratio < 0.0) ratio = 0.0;
                if (ratio > 1.0) ratio = 1.0;
                int val = (int)Math.Round(ratio * 100.0);
                if (val != current)
                {
                    current = val;
                    updateVisual();
                    if (onPreviewChanged != null) onPreviewChanged(current);
                }
            };

            bool dragging = false;
            wrap.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                dragging = true;
                wrap.CaptureMouse();
                updateFromPoint(e.GetPosition(wrap));
            };
            wrap.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (dragging)
                {
                    updateFromPoint(e.GetPosition(wrap));
                }
            };
            wrap.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (dragging)
                {
                    dragging = false;
                    wrap.ReleaseMouseCapture();
                    updateFromPoint(e.GetPosition(wrap));
                    if (onCommit != null) onCommit(current);
                }
            };

            return wrap;
        }

        public static Geometry CreateArcGeometry(double cx, double cy, double radius, double startAngleDeg, double sweepAngleDeg)
        {
            if (sweepAngleDeg <= 0.5) return Geometry.Empty;
            if (sweepAngleDeg >= 359.5) sweepAngleDeg = 359.5;

            double startRad = (startAngleDeg - 90.0) * Math.PI / 180.0;
            double endRad = (startAngleDeg + sweepAngleDeg - 90.0) * Math.PI / 180.0;

            Point start = new Point(cx + radius * Math.Cos(startRad), cy + radius * Math.Sin(startRad));
            Point end = new Point(cx + radius * Math.Cos(endRad), cy + radius * Math.Sin(endRad));

            PathFigure fig = new PathFigure();
            fig.StartPoint = start;
            fig.IsClosed = false;

            ArcSegment seg = new ArcSegment();
            seg.Point = end;
            seg.Size = new Size(radius, radius);
            seg.IsLargeArc = (sweepAngleDeg > 180.0);
            seg.SweepDirection = SweepDirection.Clockwise;
            fig.Segments.Add(seg);

            PathGeometry geo = new PathGeometry();
            geo.Figures.Add(fig);
            geo.Freeze();
            return geo;
        }
    }

    public sealed class ApplePillSlider : Grid
    {
        private readonly Border _trackBg;
        private readonly Border _trackFill;
        private readonly Border _iconHost;
        private readonly ApplePalette _palette;
        private readonly Action<int> _onPreview;
        private readonly Action<int> _onCommit;
        private readonly Action _onIconClick;

        private string _iconKey;
        private Brush _fillBrush;
        private readonly double _pillHeight;
        private int _value;
        private bool _dragging;
        private bool _enabled = true;

        public int Value { get { return _value; } }
        public bool IsDragging { get { return _dragging; } }

        public ApplePillSlider(
            string iconKey,
            int initialValue,
            ApplePalette palette,
            Brush fillBrush,
            Action<int> onPreview,
            Action<int> onCommit,
            Action onIconClick)
            : this(iconKey, initialValue, palette, fillBrush, onPreview, onCommit, onIconClick, 26.0)
        {
        }

        public ApplePillSlider(
            string iconKey,
            int initialValue,
            ApplePalette palette,
            Brush fillBrush,
            Action<int> onPreview,
            Action<int> onCommit,
            Action onIconClick,
            double pillHeight)
        {
            _iconKey = iconKey;
            _palette = palette;
            _pillHeight = Math.Max(18.0, pillHeight);
            _fillBrush = fillBrush ?? (palette.IsDark ? ApplePalette.FreezeBrush(Color.FromRgb(242, 242, 247)) : palette.AccentBlue);
            _onPreview = onPreview;
            _onCommit = onCommit;
            _onIconClick = onIconClick;
            _value = Math.Max(0, Math.Min(100, initialValue));

            Height = _pillHeight;
            Cursor = Cursors.Hand;
            ClipToBounds = true;

            _trackBg = new Border();
            _trackBg.Height = _pillHeight;
            _trackBg.CornerRadius = new CornerRadius(_pillHeight / 2.0);
            _trackBg.Background = palette.SegmentTrack;
            _trackBg.BorderBrush = palette.CardBorder;
            _trackBg.BorderThickness = new Thickness(1);
            Children.Add(_trackBg);

            _trackFill = new Border();
            _trackFill.Height = _pillHeight - 2.0;
            _trackFill.Margin = new Thickness(1);
            _trackFill.CornerRadius = new CornerRadius((_pillHeight - 2.0) / 2.0);
            _trackFill.Background = _fillBrush;
            _trackFill.HorizontalAlignment = HorizontalAlignment.Left;
            _trackFill.VerticalAlignment = VerticalAlignment.Center;
            Children.Add(_trackFill);

            _iconHost = new Border();
            _iconHost.Width = _pillHeight;
            _iconHost.Height = _pillHeight;
            _iconHost.HorizontalAlignment = HorizontalAlignment.Left;
            _iconHost.VerticalAlignment = VerticalAlignment.Center;
            _iconHost.Background = Brushes.Transparent;
            if (_onIconClick != null)
            {
                _iconHost.Cursor = Cursors.Hand;
                _iconHost.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    _onIconClick();
                };
            }
            Children.Add(_iconHost);

            RebuildIcon();

            SizeChanged += delegate(object s, SizeChangedEventArgs e) { UpdateVisual(); };

            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (!_enabled) return;
                e.Handled = true;
                _dragging = true;
                CaptureMouse();
                UpdateFromPoint(e.GetPosition(this));
            };
            MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (_dragging && _enabled)
                {
                    UpdateFromPoint(e.GetPosition(this));
                }
            };
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (_dragging)
                {
                    _dragging = false;
                    ReleaseMouseCapture();
                    if (_enabled)
                    {
                        UpdateFromPoint(e.GetPosition(this));
                        if (_onCommit != null) _onCommit(_value);
                    }
                }
            };
        }

        public void SetEnabledState(bool enabled)
        {
            _enabled = enabled;
            Opacity = enabled ? 1.0 : 0.45;
            Cursor = enabled ? Cursors.Hand : Cursors.Arrow;
        }

        public void SetIconAndBrush(string iconKey, Brush fillBrush)
        {
            bool needIcon = !string.Equals(_iconKey, iconKey, StringComparison.Ordinal);
            _iconKey = iconKey;
            if (fillBrush != null)
            {
                _fillBrush = fillBrush;
                _trackFill.Background = fillBrush;
            }
            if (needIcon)
            {
                RebuildIcon();
            }
        }

        public void SetExternalValue(int val)
        {
            if (_dragging) return;
            int clamped = Math.Max(0, Math.Min(100, val));
            if (clamped != _value)
            {
                _value = clamped;
                UpdateVisual();
            }
        }

        private void RebuildIcon()
        {
            Brush iconBrush = Brushes.White;
            SolidColorBrush scb = _fillBrush as SolidColorBrush;
            if (scb != null)
            {
                Color c = scb.Color;
                double lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
                if (lum > 175.0)
                {
                    iconBrush = ApplePalette.FreezeBrush(Color.FromRgb(28, 28, 30));
                }
            }
            double iconSz = _pillHeight <= 21.0 ? 11.0 : 13.0;
            UIElement icon = VectorIcons.Create(_iconKey, iconBrush, iconSz, 1.85);
            icon.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            icon.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            _iconHost.Child = icon;
        }

        private void UpdateVisual()
        {
            double w = ActualWidth - 2.0;
            double minFill = _pillHeight - 2.0;
            if (w <= minFill) return;
            double usable = w - minFill;
            _trackFill.Width = minFill + usable * (_value / 100.0);
        }

        private void UpdateFromPoint(Point pt)
        {
            double w = ActualWidth - 2.0;
            double minFill = _pillHeight - 2.0;
            if (w <= minFill) return;
            double ratio = (pt.X - (_pillHeight / 2.0)) / (w - minFill);
            if (ratio < 0.0) ratio = 0.0;
            if (ratio > 1.0) ratio = 1.0;
            int next = (int)Math.Round(ratio * 100.0);
            if (next != _value)
            {
                _value = next;
                UpdateVisual();
                if (_onPreview != null) _onPreview(_value);
            }
        }
    }
}
