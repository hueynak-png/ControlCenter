using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace MiniScreen
{
    public sealed class ScreenRenderer : IDisposable
    {
        private sealed class LcdPalette : IDisposable
        {
            public bool IsDark;
            public Color BgDashboard;
            public Color BgGaming;
            public Color BgClock;

            public SolidBrush Card;
            public SolidBrush CardAlt;
            public SolidBrush PillBg;
            public SolidBrush Track;
            public SolidBrush CardGaming;
            public SolidBrush CardGamingAlt;
            public SolidBrush TrackGaming;
            public SolidBrush PillGaming;
            public SolidBrush FpsHeaderTint;
            public SolidBrush TextPrimary;
            public SolidBrush TextSecondary;
            public SolidBrush TextMuted;

            public SolidBrush Cyan;
            public SolidBrush Green;
            public SolidBrush Blue;
            public SolidBrush Amber;
            public SolidBrush Gold;
            public SolidBrush Red;
            public SolidBrush Violet;
            public SolidBrush Sky;

            public Pen Border;
            public Pen BorderGameRose;
            public Pen BorderGaming;
            public Pen BorderGamingHero;
            public Pen BorderFps;
            public Pen BorderCpu;
            public Pen BorderGpu;
            public Pen BorderRam;
            public Pen BorderNet;
            public Pen ArcTrack;
            public Pen ArcCyan;
            public Pen ArcGreen;
            public Pen ArcAmber;
            public Pen ArcRed;
            public Pen ArcTrackGaming;
            public Pen ArcGamingCpu;
            public Pen ArcGamingGpu;
            public Pen BatOutline;
            public Pen BatLowOutline;
            public Pen BatChargeOutline;
            public SolidBrush BatLowBg;

            public LinearGradientBrush BgGamingGrad;
            public LinearGradientBrush RamBarGrad;

            public static LcdPalette Create(bool isDark)
            {
                LcdPalette p = new LcdPalette();
                p.IsDark = isDark;

                if (isDark)
                {
                    p.BgDashboard = Color.FromArgb(10, 12, 18);
                    p.BgGaming = Color.FromArgb(19, 3, 6);
                    p.BgClock = Color.Black;

                    p.Card = new SolidBrush(Color.FromArgb(20, 24, 36));
                    p.CardAlt = new SolidBrush(Color.FromArgb(16, 19, 30));
                    p.PillBg = new SolidBrush(Color.FromArgb(27, 32, 48));
                    p.Track = new SolidBrush(Color.FromArgb(38, 44, 62));
                    p.CardGaming = new SolidBrush(Color.FromArgb(19, 9, 14));
                    p.CardGamingAlt = new SolidBrush(Color.FromArgb(16, 8, 12));
                    p.TrackGaming = new SolidBrush(Color.FromArgb(45, 23, 32));
                    p.PillGaming = new SolidBrush(Color.FromArgb(48, 13, 24));
                    p.FpsHeaderTint = new SolidBrush(Color.FromArgb(72, 16, 32));
                    p.TextPrimary = new SolidBrush(Color.FromArgb(245, 247, 252));
                    p.TextSecondary = new SolidBrush(Color.FromArgb(178, 182, 198));
                    p.TextMuted = new SolidBrush(Color.FromArgb(124, 122, 138));

                    p.Cyan = new SolidBrush(Color.FromArgb(0, 245, 212));
                    p.Green = new SolidBrush(Color.FromArgb(57, 255, 20));
                    p.Blue = new SolidBrush(Color.FromArgb(10, 132, 255));
                    p.Amber = new SolidBrush(Color.FromArgb(255, 159, 10));
                    p.Gold = new SolidBrush(Color.FromArgb(255, 214, 10));
                    p.Red = new SolidBrush(Color.FromArgb(255, 46, 99));
                    p.Violet = new SolidBrush(Color.FromArgb(224, 158, 255));
                    p.Sky = new SolidBrush(Color.FromArgb(0, 212, 255));

                    p.Border = new Pen(Color.FromArgb(37, 43, 61), 1f);
                    p.BorderGameRose = new Pen(Color.FromArgb(255, 46, 99), 1f);
                    p.BorderGaming = new Pen(Color.FromArgb(107, 29, 48), 1f);
                    p.BorderGamingHero = new Pen(Color.FromArgb(166, 38, 66), 1f);
                    p.BorderFps = new Pen(Color.FromArgb(230, 46, 94), 1.4f);
                    p.BorderCpu = new Pen(Color.FromArgb(196, 118, 16), 1.25f);
                    p.BorderGpu = new Pen(Color.FromArgb(156, 86, 224), 1.25f);
                    p.BorderRam = new Pen(Color.FromArgb(36, 168, 84), 1.25f);
                    p.BorderNet = new Pen(Color.FromArgb(18, 152, 198), 1.25f);
                    p.ArcTrack = new Pen(Color.FromArgb(38, 44, 62), 8f);
                    p.ArcCyan = MakeArcPen(Color.FromArgb(0, 212, 255), 8f);
                    p.ArcGreen = MakeArcPen(Color.FromArgb(57, 255, 20), 8f);
                    p.ArcAmber = MakeArcPen(Color.FromArgb(255, 159, 10), 8f);
                    p.ArcRed = MakeArcPen(Color.FromArgb(255, 46, 99), 8f);
                    p.ArcTrackGaming = MakeArcPen(Color.FromArgb(54, 22, 34), 7f);
                    p.ArcGamingCpu = MakeArcPen(Color.FromArgb(255, 159, 10), 7f);
                    p.ArcGamingGpu = MakeArcPen(Color.FromArgb(0, 229, 255), 7f);
                    p.BatOutline = new Pen(Color.FromArgb(186, 194, 212), 1.25f);
                    p.BatLowOutline = new Pen(Color.FromArgb(255, 46, 99), 1.35f);
                    p.BatChargeOutline = new Pen(Color.FromArgb(57, 255, 20), 1.3f);
                    p.BatLowBg = new SolidBrush(Color.FromArgb(62, 16, 26));

                    p.BgGamingGrad = new LinearGradientBrush(new RectangleF(0f, 0f, 480f, 320f),
                        Color.FromArgb(43, 6, 14), Color.FromArgb(71, 10, 24), 35f);
                    p.RamBarGrad = new LinearGradientBrush(new RectangleF(22f, 287f, 114f, 8f),
                        Color.FromArgb(0, 200, 83), Color.FromArgb(57, 255, 20), 0f);
                }
                else
                {
                    p.BgDashboard = Color.FromArgb(238, 241, 247);
                    p.BgGaming = Color.FromArgb(251, 241, 243);
                    p.BgClock = Color.FromArgb(244, 246, 250);

                    p.Card = new SolidBrush(Color.White);
                    p.CardAlt = new SolidBrush(Color.FromArgb(247, 249, 252));
                    p.PillBg = new SolidBrush(Color.FromArgb(238, 242, 250));
                    p.Track = new SolidBrush(Color.FromArgb(224, 230, 242));
                    p.CardGaming = new SolidBrush(Color.White);
                    p.CardGamingAlt = new SolidBrush(Color.FromArgb(253, 249, 250));
                    p.TrackGaming = new SolidBrush(Color.FromArgb(242, 224, 229));
                    p.PillGaming = new SolidBrush(Color.FromArgb(255, 234, 239));
                    p.FpsHeaderTint = new SolidBrush(Color.FromArgb(255, 228, 234));
                    p.TextPrimary = new SolidBrush(Color.FromArgb(20, 23, 32));
                    p.TextSecondary = new SolidBrush(Color.FromArgb(82, 92, 114));
                    p.TextMuted = new SolidBrush(Color.FromArgb(132, 143, 166));

                    p.Cyan = new SolidBrush(Color.FromArgb(0, 134, 201));
                    p.Green = new SolidBrush(Color.FromArgb(16, 163, 74));
                    p.Blue = new SolidBrush(Color.FromArgb(0, 102, 255));
                    p.Amber = new SolidBrush(Color.FromArgb(234, 88, 12));
                    p.Gold = new SolidBrush(Color.FromArgb(217, 119, 6));
                    p.Red = new SolidBrush(Color.FromArgb(225, 29, 72));
                    p.Violet = new SolidBrush(Color.FromArgb(139, 44, 245));
                    p.Sky = new SolidBrush(Color.FromArgb(2, 132, 199));

                    p.Border = new Pen(Color.FromArgb(214, 222, 236), 1f);
                    p.BorderGameRose = new Pen(Color.FromArgb(225, 29, 72), 1f);
                    p.BorderGaming = new Pen(Color.FromArgb(232, 198, 206), 1f);
                    p.BorderGamingHero = new Pen(Color.FromArgb(225, 29, 72), 1f);
                    p.BorderFps = new Pen(Color.FromArgb(225, 29, 72), 1.4f);
                    p.BorderCpu = new Pen(Color.FromArgb(234, 88, 12), 1.25f);
                    p.BorderGpu = new Pen(Color.FromArgb(147, 51, 234), 1.25f);
                    p.BorderRam = new Pen(Color.FromArgb(22, 163, 74), 1.25f);
                    p.BorderNet = new Pen(Color.FromArgb(2, 132, 199), 1.25f);
                    p.ArcTrack = new Pen(Color.FromArgb(224, 230, 242), 8f);
                    p.ArcCyan = MakeArcPen(Color.FromArgb(2, 132, 199), 8f);
                    p.ArcGreen = MakeArcPen(Color.FromArgb(22, 163, 74), 8f);
                    p.ArcAmber = MakeArcPen(Color.FromArgb(234, 88, 12), 8f);
                    p.ArcRed = MakeArcPen(Color.FromArgb(225, 29, 72), 8f);
                    p.ArcTrackGaming = MakeArcPen(Color.FromArgb(234, 212, 218), 7f);
                    p.ArcGamingCpu = MakeArcPen(Color.FromArgb(234, 88, 12), 7f);
                    p.ArcGamingGpu = MakeArcPen(Color.FromArgb(2, 132, 199), 7f);
                    p.BatOutline = new Pen(Color.FromArgb(96, 106, 126), 1.25f);
                    p.BatLowOutline = new Pen(Color.FromArgb(225, 29, 72), 1.35f);
                    p.BatChargeOutline = new Pen(Color.FromArgb(16, 163, 74), 1.3f);
                    p.BatLowBg = new SolidBrush(Color.FromArgb(255, 232, 238));

                    p.BgGamingGrad = new LinearGradientBrush(new RectangleF(0f, 0f, 480f, 320f),
                        Color.FromArgb(249, 230, 234), Color.FromArgb(242, 214, 220), 35f);
                    p.RamBarGrad = new LinearGradientBrush(new RectangleF(22f, 287f, 114f, 8f),
                        Color.FromArgb(22, 163, 74), Color.FromArgb(34, 197, 94), 0f);
                }

                p.ArcTrack.StartCap = LineCap.Round;
                p.ArcTrack.EndCap = LineCap.Round;
                return p;
            }

            private static Pen MakeArcPen(Color c, float width)
            {
                Pen pen = new Pen(c, width);
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                return pen;
            }

            public void Dispose()
            {
                Card.Dispose();
                CardAlt.Dispose();
                PillBg.Dispose();
                Track.Dispose();
                CardGaming.Dispose();
                CardGamingAlt.Dispose();
                TrackGaming.Dispose();
                PillGaming.Dispose();
                FpsHeaderTint.Dispose();
                TextPrimary.Dispose();
                TextSecondary.Dispose();
                TextMuted.Dispose();

                Cyan.Dispose();
                Green.Dispose();
                Blue.Dispose();
                Amber.Dispose();
                Gold.Dispose();
                Red.Dispose();
                Violet.Dispose();
                Sky.Dispose();

                Border.Dispose();
                BorderGameRose.Dispose();
                BorderGaming.Dispose();
                BorderGamingHero.Dispose();
                BorderFps.Dispose();
                BorderCpu.Dispose();
                BorderGpu.Dispose();
                BorderRam.Dispose();
                BorderNet.Dispose();
                ArcTrack.Dispose();
                ArcCyan.Dispose();
                ArcGreen.Dispose();
                ArcAmber.Dispose();
                ArcRed.Dispose();
                ArcTrackGaming.Dispose();
                ArcGamingCpu.Dispose();
                ArcGamingGpu.Dispose();
                BatOutline.Dispose();
                BatLowOutline.Dispose();
                BatChargeOutline.Dispose();
                BatLowBg.Dispose();

                BgGamingGrad.Dispose();
                RamBarGrad.Dispose();
            }
        }

        private const int SPARK_LEN = 20;
        private readonly float[] _fpsHistory = new float[SPARK_LEN];
        private int _fpsHistHead;
        private readonly PointF[] _triPts = new PointF[3];
        private readonly PointF[] _boltPts = new PointF[6];

        private Bitmap _bmp;
        private Graphics _g;
        private int _width;
        private int _height;
        private readonly GraphicsPath _path = new GraphicsPath();

        private readonly LcdPalette _dark;
        private readonly LcdPalette _light;

        private readonly Font _fTitle;
        private readonly Font _fBold10;
        private readonly Font _fLabel;
        private readonly Font _fBigNum;
        private readonly Font _fFpsGiant;
        private readonly Font _fClockHuge;
        private readonly Font _fClockSub;
        private readonly Font _fBadge;

        private readonly StringFormat _sfLeft;
        private readonly StringFormat _sfRight;
        private readonly StringFormat _sfCenter;

        private static readonly string[] WeekDaysZh = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };

        public ScreenRenderer()
        {
            _dark = LcdPalette.Create(true);
            _light = LcdPalette.Create(false);

            _fTitle = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
            _fBold10 = new Font("Segoe UI", 10.5f, FontStyle.Bold, GraphicsUnit.Point);
            _fLabel = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
            _fBigNum = new Font("Segoe UI", 26f, FontStyle.Bold, GraphicsUnit.Point);
            _fFpsGiant = new Font("Segoe UI", 42f, FontStyle.Bold, GraphicsUnit.Point);
            _fClockHuge = new Font("Segoe UI", 54f, FontStyle.Bold, GraphicsUnit.Point);
            _fClockSub = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Regular, GraphicsUnit.Point);
            _fBadge = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold, GraphicsUnit.Point);

            _sfLeft = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };
            _sfRight = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
            _sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        }

        private void EnsureSurface(int width, int height)
        {
            if (_bmp != null && _width == width && _height == height) return;

            if (_g != null) { _g.Dispose(); _g = null; }
            if (_bmp != null) { _bmp.Dispose(); _bmp = null; }

            _width = width;
            _height = height;
            _bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            _g = Graphics.FromImage(_bmp);
            _g.SmoothingMode = SmoothingMode.AntiAlias;
            _g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            _g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        public Bitmap Render(
            HardwareSnapshot snap,
            string themeId,
            string orientation,
            bool autoGameTheme,
            bool isDark,
            bool forceIdleClock,
            bool showPeripheralBattery)
        {
            int w, h;
            TuringLcdClient.ResolveDimensions(orientation, out w, out h);
            EnsureSurface(w, h);

            bool effectiveDark = forceIdleClock ? true : isDark;
            LcdPalette p = effectiveDark ? _dark : _light;

            string effectiveTheme;
            if (forceIdleClock)
            {
                effectiveTheme = "minimal_clock";
            }
            else if (autoGameTheme && snap.IsGameModeActive && !string.Equals(themeId, "minimal_clock", StringComparison.OrdinalIgnoreCase))
            {
                effectiveTheme = "cs2_gaming";
            }
            else
            {
                effectiveTheme = themeId;
            }

            bool showBat = showPeripheralBattery && snap.BatteryLiveConnected && snap.BatteryDeviceCount > 0 && snap.BatteryLowestPct >= 0;

            if (string.Equals(effectiveTheme, "minimal_clock", StringComparison.OrdinalIgnoreCase))
            {
                RenderMinimalClock(snap, p, w, h, forceIdleClock, showBat);
            }
            else if (string.Equals(effectiveTheme, "cs2_gaming", StringComparison.OrdinalIgnoreCase))
            {
                if (w >= h) RenderGamingLandscape(snap, p, showBat);
                else RenderDashboardPortrait(snap, p, true, showBat);
            }
            else
            {
                if (w >= h) RenderDashboardLandscape(snap, p, showBat);
                else RenderDashboardPortrait(snap, p, false, showBat);
            }

            return _bmp;
        }

        private void RenderDashboardLandscape(HardwareSnapshot snap, LcdPalette p, bool showBat)
        {
            _g.Clear(p.BgDashboard);

            // Header bar (y=8..38)
            string dateStr = snap.Timestamp.ToString("HH:mm") + "  ·  " + snap.Timestamp.ToString("MM/dd") + " " + WeekDaysZh[(int)snap.Timestamp.DayOfWeek];
            SolidBrush modeBr = snap.IsGameModeActive ? p.Red : (snap.ActivePowerModeId == "office" ? p.Blue : p.Green);

            if (showBat)
            {
                _g.DrawString(dateStr, _fTitle, p.TextPrimary, new RectangleF(12, 10, 158, 26), _sfLeft);
                DrawBatteryPill(p, snap, 176f, 11f, 78f, 24f, false, null);

                DrawPill(260, 11, 96, 24, p.PillBg, p.Border);
                _g.FillEllipse(modeBr, 269, 19, 8, 8);
                _g.DrawString(TruncateText(snap.ActivePowerModeName, 5), _fBadge, p.TextPrimary, new RectangleF(281, 11, 70, 24), _sfLeft);

                DrawPill(362, 11, 108, 24, p.PillBg, p.Border);
                if (snap.HasFps)
                {
                    _g.FillEllipse(p.Cyan, 371, 19, 8, 8);
                    _g.DrawString(Math.Round(snap.Fps).ToString("0") + " FPS", _fBadge, p.Cyan, new RectangleF(383, 11, 82, 24), _sfLeft);
                }
                else
                {
                    _g.FillEllipse(p.TextMuted, 371, 19, 8, 8);
                    _g.DrawString((snap.EtwActive || snap.RtssRunning) ? "FPS 待机" : "FPS --", _fBadge, p.TextMuted, new RectangleF(383, 11, 82, 24), _sfLeft);
                }
            }
            else
            {
                _g.DrawString(dateStr, _fTitle, p.TextPrimary, new RectangleF(12, 10, 214, 26), _sfLeft);

                DrawPill(238, 11, 108, 24, p.PillBg, p.Border);
                _g.FillEllipse(modeBr, 248, 19, 8, 8);
                _g.DrawString(TruncateText(snap.ActivePowerModeName, 6), _fBadge, p.TextPrimary, new RectangleF(260, 11, 80, 24), _sfLeft);

                DrawPill(354, 11, 116, 24, p.PillBg, p.Border);
                if (snap.HasFps)
                {
                    _g.FillEllipse(p.Cyan, 364, 19, 8, 8);
                    _g.DrawString(Math.Round(snap.Fps).ToString("0") + " FPS", _fBadge, p.Cyan, new RectangleF(376, 11, 88, 24), _sfLeft);
                }
                else
                {
                    _g.FillEllipse(p.TextMuted, 364, 19, 8, 8);
                    _g.DrawString((snap.EtwActive || snap.RtssRunning) ? "FPS 待机" : "FPS --", _fBadge, p.TextMuted, new RectangleF(376, 11, 88, 24), _sfLeft);
                }
            }

            // Left Card: CPU (x=10, y=44, w=225, h=194)
            DrawRoundedCard(10, 44, 225, 194, 14, p.Card, p.Border);
            _g.DrawString("CPU  " + snap.CpuName, _fTitle, p.TextSecondary, new RectangleF(22, 54, 200, 22), _sfLeft);

            SolidBrush cpuTempBr = TempBrush(p, snap.CpuTempC, 65f, 82f);
            string cpuTempText = snap.CpuAvailable ? (Math.Round(snap.CpuTempC).ToString("0") + "°") : "--°";
            _g.DrawString(cpuTempText, _fBigNum, cpuTempBr, new RectangleF(22, 84, 106, 48), _sfLeft);
            _g.DrawString("核心温度", _fLabel, p.TextMuted, new RectangleF(24, 134, 80, 18), _sfLeft);

            DrawArcGauge(p, 143, 80, 74, 74, snap.CpuLoadPct, LoadPen(p, snap.CpuLoadPct));
            _g.DrawString(Math.Round(snap.CpuLoadPct).ToString("0") + "%", _fTitle, p.TextPrimary, new RectangleF(143, 104, 74, 26), _sfCenter);
            _g.DrawString("负载", _fLabel, p.TextMuted, new RectangleF(143, 158, 74, 18), _sfCenter);

            DrawPill(22, 190, 94, 34, p.CardAlt, p.Border);
            _g.DrawString(snap.CpuAvailable ? (snap.CpuPowerW.ToString("0.0") + " W") : "-- W", _fTitle, p.TextPrimary, new RectangleF(22, 190, 94, 34), _sfCenter);

            DrawPill(123, 190, 100, 34, p.CardAlt, p.Border);
            _g.DrawString(snap.CpuAvailable ? (snap.CpuClockGHz.ToString("0.00") + " GHz") : "-- GHz", _fTitle, p.TextPrimary, new RectangleF(123, 190, 100, 34), _sfCenter);

            // Right Card: GPU (x=245, y=44, w=225, h=194)
            DrawRoundedCard(245, 44, 225, 194, 14, p.Card, p.Border);
            _g.DrawString("GPU  " + snap.GpuName, _fTitle, p.TextSecondary, new RectangleF(257, 54, 200, 22), _sfLeft);

            SolidBrush gpuTempBr = TempBrush(p, snap.GpuTempC, 65f, 80f);
            string gpuTempText = snap.GpuAvailable ? (Math.Round(snap.GpuTempC).ToString("0") + "°") : "--°";
            _g.DrawString(gpuTempText, _fBigNum, gpuTempBr, new RectangleF(257, 84, 106, 48), _sfLeft);
            _g.DrawString("显存 " + snap.GpuVramUsedGB.ToString("0.0") + "/" + snap.GpuVramTotalGB.ToString("0") + "G", _fLabel, p.TextMuted, new RectangleF(257, 134, 114, 18), _sfLeft);

            DrawArcGauge(p, 378, 80, 74, 74, snap.GpuLoadPct, LoadPen(p, snap.GpuLoadPct));
            _g.DrawString(Math.Round(snap.GpuLoadPct).ToString("0") + "%", _fTitle, p.TextPrimary, new RectangleF(378, 104, 74, 26), _sfCenter);
            _g.DrawString("负载", _fLabel, p.TextMuted, new RectangleF(378, 158, 74, 18), _sfCenter);

            float vramRatio = snap.GpuVramTotalGB > 0 ? (snap.GpuVramUsedGB / snap.GpuVramTotalGB) : 0f;
            DrawProgressBar(p, 257, 158, 106, 6, vramRatio, p.Sky);

            DrawPill(257, 190, 94, 34, p.CardAlt, p.Border);
            _g.DrawString(snap.GpuAvailable ? (snap.GpuPowerW.ToString("0.0") + " W") : "-- W", _fTitle, p.TextPrimary, new RectangleF(257, 190, 94, 34), _sfCenter);

            DrawPill(358, 190, 100, 34, p.CardAlt, p.Border);
            _g.DrawString(snap.GpuAvailable ? ("风扇 " + Math.Round(snap.GpuFanPct).ToString("0") + "%") : "--", _fTitle, p.TextPrimary, new RectangleF(358, 190, 100, 34), _sfCenter);

            // Bottom Strip (y=246, h=64)
            DrawRoundedCard(10, 246, 225, 64, 14, p.Card, p.Border);
            _g.DrawString("内存 RAM", _fLabel, p.TextSecondary, new RectangleF(22, 255, 80, 20), _sfLeft);
            _g.DrawString(snap.RamUsedGB.ToString("0.0") + " / " + Math.Round(snap.RamTotalGB).ToString("0") + "G (" + Math.Round(snap.RamPct).ToString("0") + "%)",
                _fTitle, p.TextPrimary, new RectangleF(98, 255, 125, 20), _sfRight);
            DrawProgressBar(p, 22, 286, 201, 8, snap.RamPct / 100f, snap.RamPct > 85 ? p.Amber : p.Green);

            DrawRoundedCard(245, 246, 225, 64, 14, p.Card, p.Border);
            _g.DrawString("网络 NET", _fLabel, p.TextSecondary, new RectangleF(257, 255, 80, 20), _sfLeft);
            string pingLabel = snap.HasPing ? ("PING " + snap.PingMs.ToString() + "ms") : "PING --";
            _g.DrawString(pingLabel, _fBadge, PingBrush(p, snap.HasPing, snap.PingMs), new RectangleF(345, 255, 113, 20), _sfRight);
            _g.DrawString("↓ " + FormatRate(snap.NetDownBytesPerSec) + "/s", _fTitle, p.Sky, new RectangleF(257, 280, 102, 22), _sfLeft);
            _g.DrawString("↑ " + FormatRate(snap.NetUpBytesPerSec) + "/s", _fTitle, p.Green, new RectangleF(358, 280, 100, 22), _sfRight);
        }

        private void RenderGamingLandscape(HardwareSnapshot snap, LcdPalette p, bool showBat)
        {
            _g.FillRectangle(p.BgGamingGrad, 0, 0, 480, 320);

            // Top Slim Header Bar (y=8..36)
            DrawPill(10, 10, 118, 24, p.PillGaming, p.BorderGameRose);
            _g.FillEllipse(p.Red, 20, 18, 8, 8);
            string gameTag = snap.HasFps ? TruncateText(snap.FpsAppName, 9) : "GAMING HUD";
            _g.DrawString(gameTag, _fBadge, p.TextPrimary, new RectangleF(32, 10, 92, 24), _sfLeft);

            DrawPill(134, 10, 88, 24, p.CardGamingAlt, p.BorderGaming);
            _g.FillEllipse(snap.IsGameModeActive ? p.Red : p.Green, 144, 18, 8, 8);
            _g.DrawString(TruncateText(snap.ActivePowerModeName, 5), _fBadge, p.TextPrimary, new RectangleF(156, 10, 62, 24), _sfLeft);

            bool anyBadge = false;
            int badgeX = 226;
            if (snap.PmsLiveConnected)
            {
                if (snap.PmsImeEnglishLocked)
                {
                    DrawPill(badgeX, 12, 26, 20, p.CardGamingAlt, p.BorderNet);
                    _g.DrawString("EN", _fBadge, p.Cyan, new RectangleF(badgeX, 12, 26, 20), _sfCenter);
                    badgeX += 30;
                    anyBadge = true;
                }
                if (snap.PmsWinKeyGuarded)
                {
                    DrawPill(badgeX, 12, 32, 20, p.CardGamingAlt, p.BorderCpu);
                    _g.DrawString("WIN", _fBadge, p.Amber, new RectangleF(badgeX, 12, 32, 20), _sfCenter);
                    badgeX += 36;
                    anyBadge = true;
                }
                if (snap.PmsMonitorFpsActive)
                {
                    DrawPill(badgeX, 12, 30, 20, p.CardGamingAlt, p.BorderFps);
                    _g.DrawString("FPS", _fBadge, p.Red, new RectangleF(badgeX, 12, 30, 20), _sfCenter);
                    badgeX += 34;
                    anyBadge = true;
                }
            }

            if (showBat)
            {
                int batW = snap.BatteryAnyCharging ? 72 : 66;
                DrawBatteryPill(p, snap, badgeX, 12f, batW, 20f, true, null);
                badgeX += batW + 4;
                anyBadge = true;
            }

            if (!anyBadge)
            {
                string rightClock = snap.Timestamp.ToString("MM/dd") + " " + WeekDaysZh[(int)snap.Timestamp.DayOfWeek] + "  ·  " + snap.Timestamp.ToString("HH:mm");
                _g.DrawString(rightClock, _fTitle, p.TextPrimary, new RectangleF(236, 10, 234, 24), _sfRight);
            }
            else if (badgeX > 368)
            {
                string compactClock = snap.Timestamp.ToString("HH:mm");
                _g.DrawString(compactClock, _fTitle, p.TextPrimary, new RectangleF(badgeX, 10, Math.Max(40, 470 - badgeX), 24), _sfRight);
            }
            else
            {
                string shortClock = snap.Timestamp.ToString("MM/dd  HH:mm");
                _g.DrawString(shortClock, _fTitle, p.TextPrimary, new RectangleF(badgeX, 10, Math.Max(60, 470 - badgeX), 24), _sfRight);
            }

            // Left Column Hero Card: FPS + Live Sparkline (x=10, y=42, w=178, h=200)
            DrawRoundedCard(10, 42, 178, 200, 14, p.CardGaming, p.BorderFps);
            DrawRoundedCard(16, 48, 166, 24, 7, p.FpsHeaderTint, null);

            _g.DrawString("FPS", _fTitle, p.Red, new RectangleF(22, 48, 34, 24), _sfLeft);
            if (snap.HasFps && snap.Fps1PctLow > 0.5f)
            {
                SolidBrush lowBr = snap.Fps1PctLow >= 120f ? p.Cyan : (snap.Fps1PctLow >= 60f ? p.Green : (snap.Fps1PctLow >= 30f ? p.Gold : p.Red));
                string ftText = "1%L " + Math.Round(snap.Fps1PctLow).ToString("0") + " · " + snap.FrameTimeMs.ToString("0.0") + "ms";
                _g.DrawString(ftText, _fBadge, lowBr, new RectangleF(56, 48, 120, 24), _sfRight);
            }
            else
            {
                string ftText = snap.HasFps ? (snap.FrameTimeMs.ToString("0.0") + " ms") : (snap.EtwActive ? "ETW READY" : "STANDBY");
                _g.DrawString(ftText, _fBadge, snap.HasFps ? p.Green : p.TextSecondary, new RectangleF(56, 48, 120, 24), _sfRight);
            }

            if (snap.HasFps)
            {
                SolidBrush fpsBr = snap.Fps >= 120f ? p.Cyan : (snap.Fps >= 60f ? p.Green : p.Gold);
                _g.DrawString(Math.Round(snap.Fps).ToString("0"), _fFpsGiant, fpsBr, new RectangleF(14, 72, 170, 64), _sfCenter);
            }
            else
            {
                _g.DrawString("--", _fFpsGiant, p.TextMuted, new RectangleF(14, 72, 170, 64), _sfCenter);
            }

            // Record FPS history sample and draw 20-bar sparkline (x=22, y=144, w=154, h=62)
            _fpsHistory[_fpsHistHead] = snap.HasFps ? snap.Fps : 0f;
            _fpsHistHead = (_fpsHistHead + 1) % SPARK_LEN;

            DrawRoundedCard(22, 144, 154, 62, 8, p.CardGamingAlt, p.BorderGaming);
            float maxVal = 60f;
            for (int i = 0; i < SPARK_LEN; i++)
            {
                if (_fpsHistory[i] > maxVal) maxVal = _fpsHistory[i];
            }

            for (int i = 0; i < SPARK_LEN; i++)
            {
                int idx = (_fpsHistHead + i) % SPARK_LEN;
                float val = _fpsHistory[idx];
                float bx = 29f + i * 7f;
                if (val > 1f)
                {
                    float bh = Math.Max(4f, Math.Min(44f, (val / maxVal) * 44f));
                    Brush barBr = val >= 120f ? p.Cyan : (val >= 60f ? p.Green : p.Gold);
                    _g.FillRectangle(barBr, bx, 198f - bh, 5f, bh);
                }
                else
                {
                    _g.FillRectangle(p.TrackGaming, bx, 195f, 5f, 3f);
                }
            }

            string gpuMini = snap.GpuAvailable
                ? ("GPU " + Math.Round(snap.GpuClockMHz).ToString("0") + "MHz · 风扇 " + Math.Round(snap.GpuFanPct).ToString("0") + "%")
                : "GPU 监控就绪";
            _g.DrawString(gpuMini, _fBadge, p.Sky, new RectangleF(16, 214, 166, 20), _sfCenter);

            // Right Column Top Card: CPU Horizontal Gauge (x=196, y=42, w=274, h=96)
            DrawRoundedCard(196, 42, 274, 96, 14, p.CardGaming, p.BorderCpu);
            _g.FillRectangle(p.Amber, 197, 54, 4, 72);

            DrawArcGauge(p.ArcTrackGaming, 210, 58, 64, 64, snap.CpuLoadPct, snap.CpuLoadPct >= 85f ? p.ArcRed : p.ArcGamingCpu);
            _g.DrawString(Math.Round(snap.CpuLoadPct).ToString("0") + "%", _fTitle, p.TextPrimary, new RectangleF(210, 77, 64, 24), _sfCenter);

            _g.DrawString("CPU · " + TruncateText(snap.CpuName, 11), _fBadge, p.Amber, new RectangleF(284, 52, 116, 18), _sfLeft);
            _g.DrawString(snap.CpuAvailable ? (Math.Round(snap.CpuTempC).ToString("0") + "°C") : "--°C",
                _fBigNum, TempBrush(p, snap.CpuTempC, 65f, 82f), new RectangleF(282, 74, 104, 46), _sfLeft);

            _g.DrawString(snap.CpuAvailable ? (snap.CpuPowerW.ToString("0.0") + " W") : "-- W",
                _fBold10, p.TextPrimary, new RectangleF(382, 68, 76, 22), _sfRight);
            _g.DrawString(snap.CpuAvailable ? (snap.CpuClockGHz.ToString("0.00") + " GHz") : "-- GHz",
                _fLabel, p.Gold, new RectangleF(382, 94, 76, 20), _sfRight);

            // Right Column Middle Card: GPU Horizontal Gauge (x=196, y=146, w=274, h=96)
            DrawRoundedCard(196, 146, 274, 96, 14, p.CardGaming, p.BorderGpu);
            _g.FillRectangle(p.Violet, 197, 158, 4, 72);

            DrawArcGauge(p.ArcTrackGaming, 210, 162, 64, 64, snap.GpuLoadPct, snap.GpuLoadPct >= 85f ? p.ArcRed : p.ArcGamingGpu);
            _g.DrawString(Math.Round(snap.GpuLoadPct).ToString("0") + "%", _fTitle, p.TextPrimary, new RectangleF(210, 181, 64, 24), _sfCenter);

            _g.DrawString("GPU · " + TruncateText(snap.GpuName, 11), _fBadge, p.Violet, new RectangleF(284, 156, 126, 18), _sfLeft);
            _g.DrawString(snap.GpuAvailable ? (Math.Round(snap.GpuTempC).ToString("0") + "°C") : "--°C",
                _fBigNum, TempBrush(p, snap.GpuTempC, 65f, 80f), new RectangleF(282, 178, 104, 46), _sfLeft);

            _g.DrawString(snap.GpuAvailable ? (snap.GpuPowerW.ToString("0.0") + " W") : "-- W",
                _fBold10, p.TextPrimary, new RectangleF(376, 168, 82, 22), _sfRight);
            _g.DrawString(snap.GpuVramUsedGB.ToString("0.0") + "/" + snap.GpuVramTotalGB.ToString("0") + "G",
                _fLabel, p.Cyan, new RectangleF(376, 192, 82, 18), _sfRight);
            float vramRatio = snap.GpuVramTotalGB > 0 ? (snap.GpuVramUsedGB / snap.GpuVramTotalGB) : 0f;
            DrawProgressBar(p.TrackGaming, 388, 216, 70, 5, vramRatio, p.Sky);

            // Bottom Row: Strictly Aligned 178px Left + 274px Right (y=250, h=60)
            DrawRoundedCard(10, 250, 178, 60, 13, p.CardGamingAlt, p.BorderRam);
            _g.FillRectangle(p.Green, 11, 260, 4, 40);
            _g.DrawString("内存", _fTitle, p.Green, new RectangleF(22, 257, 40, 20), _sfLeft);
            _g.DrawString(snap.RamUsedGB.ToString("0.0") + "/" + Math.Round(snap.RamTotalGB).ToString("0") + "G",
                _fTitle, p.TextPrimary, new RectangleF(62, 257, 114, 20), _sfRight);
            DrawProgressBar(p.TrackGaming, 22, 287, 114, 8, snap.RamPct / 100f, p.RamBarGrad);
            _g.DrawString(Math.Round(snap.RamPct).ToString("0") + "%", _fTitle, p.Green, new RectangleF(138, 280, 38, 22), _sfRight);

            DrawRoundedCard(196, 250, 274, 60, 13, p.CardGamingAlt, p.BorderNet);
            _g.FillRectangle(p.Sky, 197, 260, 4, 40);
            _g.DrawString("网络 NET", _fTitle, p.Sky, new RectangleF(208, 257, 82, 20), _sfLeft);

            DrawPill(358, 256, 100, 22, p.PillGaming, p.BorderNet);
            SolidBrush pingBr = PingBrush(p, snap.HasPing, snap.PingMs);
            _g.FillEllipse(pingBr, 367, 264, 6, 6);
            string pingStr = snap.HasPing ? ("PING " + snap.PingMs.ToString() + "ms") : "PING --";
            _g.DrawString(pingStr, _fBadge, pingBr, new RectangleF(375, 256, 78, 22), _sfCenter);

            DrawTriangle(p.Cyan, 214, 293, false);
            _g.DrawString(FormatRate(snap.NetDownBytesPerSec) + "/s", _fBold10, p.Cyan, new RectangleF(224, 282, 108, 22), _sfLeft);

            DrawTriangle(p.Green, 352, 293, true);
            _g.DrawString(FormatRate(snap.NetUpBytesPerSec) + "/s", _fBold10, p.Green, new RectangleF(362, 282, 98, 22), _sfLeft);
        }

        private void RenderDashboardPortrait(HardwareSnapshot snap, LcdPalette p, bool gamingAccent, bool showBat)
        {
            _g.Clear(gamingAccent ? p.BgGaming : p.BgDashboard);

            Brush cardBr = gamingAccent ? p.CardGaming : p.Card;
            Pen cardPen = gamingAccent ? p.BorderGaming : p.Border;

            // Header (y=10..42)
            if (showBat)
            {
                _g.DrawString(snap.Timestamp.ToString("HH:mm"), _fTitle, p.TextPrimary, new RectangleF(12, 12, 50, 26), _sfLeft);
                DrawPill(66, 12, 80, 24, gamingAccent ? p.PillGaming : p.PillBg, cardPen);
                _g.DrawString(TruncateText(snap.ActivePowerModeName, 4), _fBadge, gamingAccent ? p.Red : p.Green, new RectangleF(66, 12, 80, 24), _sfCenter);
                DrawBatteryPill(p, snap, 152f, 12f, 72f, 24f, gamingAccent, null);
                DrawPill(230, 12, 78, 24, gamingAccent ? p.PillGaming : p.PillBg, cardPen);
                _g.DrawString(snap.HasFps ? (Math.Round(snap.Fps).ToString("0") + " FPS") : "FPS --",
                    _fBadge, snap.HasFps ? p.Cyan : p.TextMuted, new RectangleF(230, 12, 78, 24), _sfCenter);
            }
            else
            {
                _g.DrawString(snap.Timestamp.ToString("HH:mm"), _fTitle, p.TextPrimary, new RectangleF(14, 12, 76, 26), _sfLeft);
                DrawPill(94, 12, 102, 24, gamingAccent ? p.PillGaming : p.PillBg, cardPen);
                _g.DrawString(TruncateText(snap.ActivePowerModeName, 6), _fBadge, gamingAccent ? p.Red : p.Green, new RectangleF(94, 12, 102, 24), _sfCenter);
                DrawPill(204, 12, 104, 24, gamingAccent ? p.PillGaming : p.PillBg, cardPen);
                _g.DrawString(snap.HasFps ? (Math.Round(snap.Fps).ToString("0") + " FPS") : "FPS --",
                    _fBadge, snap.HasFps ? p.Cyan : p.TextMuted, new RectangleF(204, 12, 104, 24), _sfCenter);
            }

            // CPU Card (y=48, h=144)
            DrawRoundedCard(12, 48, 296, 144, 14, cardBr, cardPen);
            if (gamingAccent) _g.FillRectangle(p.Amber, 26, 48, 268, 3);
            _g.DrawString("CPU  " + snap.CpuName, _fTitle, gamingAccent ? p.Amber : p.TextSecondary, new RectangleF(24, 58, 200, 22), _sfLeft);
            _g.DrawString(snap.CpuAvailable ? (Math.Round(snap.CpuTempC).ToString("0") + "°C") : "--°C",
                _fBigNum, TempBrush(p, snap.CpuTempC, 65f, 82f), new RectangleF(24, 88, 124, 48), _sfLeft);
            DrawArcGauge(p, 220, 74, 68, 68, snap.CpuLoadPct, LoadPen(p, snap.CpuLoadPct));
            _g.DrawString(Math.Round(snap.CpuLoadPct).ToString("0") + "%", _fTitle, p.TextPrimary, new RectangleF(220, 96, 68, 24), _sfCenter);
            _g.DrawString(snap.CpuPowerW.ToString("0.0") + " W · " + snap.CpuClockGHz.ToString("0.00") + " GHz", _fTitle, p.TextPrimary, new RectangleF(24, 152, 270, 24), _sfLeft);

            // GPU Card (y=202, h=144)
            DrawRoundedCard(12, 202, 296, 144, 14, cardBr, cardPen);
            if (gamingAccent) _g.FillRectangle(p.Violet, 26, 202, 268, 3);
            _g.DrawString("GPU  " + snap.GpuName, _fTitle, gamingAccent ? p.Violet : p.TextSecondary, new RectangleF(24, 212, 200, 22), _sfLeft);
            _g.DrawString(snap.GpuAvailable ? (Math.Round(snap.GpuTempC).ToString("0") + "°C") : "--°C",
                _fBigNum, TempBrush(p, snap.GpuTempC, 65f, 80f), new RectangleF(24, 242, 124, 48), _sfLeft);
            DrawArcGauge(p, 220, 228, 68, 68, snap.GpuLoadPct, LoadPen(p, snap.GpuLoadPct));
            _g.DrawString(Math.Round(snap.GpuLoadPct).ToString("0") + "%", _fTitle, p.TextPrimary, new RectangleF(220, 250, 68, 24), _sfCenter);
            _g.DrawString(snap.GpuPowerW.ToString("0.0") + " W · 显存 " + snap.GpuVramUsedGB.ToString("0.0") + "/" + snap.GpuVramTotalGB.ToString("0") + "G",
                _fTitle, p.TextPrimary, new RectangleF(24, 306, 270, 24), _sfLeft);

            // Bottom Card (y=356, h=112)
            DrawRoundedCard(12, 356, 296, 112, 14, gamingAccent ? p.CardGamingAlt : p.Card, cardPen);
            _g.DrawString("内存 " + snap.RamUsedGB.ToString("0.0") + "/" + Math.Round(snap.RamTotalGB).ToString("0") + "G (" + Math.Round(snap.RamPct).ToString("0") + "%)",
                _fTitle, p.TextPrimary, new RectangleF(24, 368, 190, 24), _sfLeft);
            _g.DrawString(snap.HasPing ? (snap.PingMs.ToString() + "ms") : "--ms",
                _fBadge, PingBrush(p, snap.HasPing, snap.PingMs), new RectangleF(220, 368, 76, 24), _sfRight);
            DrawProgressBar(gamingAccent ? p.TrackGaming : p.Track, 24, 398, 272, 8, snap.RamPct / 100f, p.Green);
            _g.DrawString("↓ " + FormatRate(snap.NetDownBytesPerSec) + "/s", _fTitle, p.Cyan, new RectangleF(24, 422, 134, 28), _sfLeft);
            _g.DrawString("↑ " + FormatRate(snap.NetUpBytesPerSec) + "/s", _fTitle, p.Green, new RectangleF(162, 422, 134, 28), _sfRight);
        }

        private void RenderMinimalClock(HardwareSnapshot snap, LcdPalette p, int w, int h, bool forceIdleClock, bool showBat)
        {
            _g.Clear(p.BgClock);

            if (showBat)
            {
                if (snap.BatteryAnyLowAlert && !string.IsNullOrEmpty(snap.BatteryLowestDeviceName))
                {
                    string devTag = TruncateText(snap.BatteryLowestDeviceName, w >= 400 ? 8 : 5);
                    float pillW = Math.Min(w - 28f, w >= 400 ? 172f : 148f);
                    DrawBatteryPill(p, snap, w - 14f - pillW, 10f, pillW, 24f, false, devTag);
                }
                else
                {
                    float pillW = snap.BatteryAnyCharging ? 86f : 78f;
                    DrawBatteryPill(p, snap, w - 14f - pillW, 10f, pillW, 24f, false, null);
                }
            }

            int centerH = h - 76;
            string timeText = snap.Timestamp.ToString("HH:mm:ss");
            _g.DrawString(timeText, _fClockHuge, p.TextPrimary, new RectangleF(0, centerH * 0.16f, w, 92), _sfCenter);

            string modeTag = forceIdleClock ? "待机时钟" : snap.ActivePowerModeName;
            string dateLine = snap.Timestamp.ToString("yyyy年MM月dd日") + "  " + WeekDaysZh[(int)snap.Timestamp.DayOfWeek] + "  ·  " + modeTag;
            _g.DrawString(dateLine, _fClockSub, p.TextSecondary, new RectangleF(0, centerH * 0.62f, w, 34), _sfCenter);

            DrawRoundedCard(14, h - 58, w - 28, 42, 14, p.CardAlt, p.Border);
            string fpsPart = snap.HasFps ? (" · " + Math.Round(snap.Fps).ToString("0") + " FPS") : "";
            string pingPart = snap.HasPing ? (" · " + snap.PingMs.ToString() + "ms") : "";
            string summary = "CPU " + Math.Round(snap.CpuTempC).ToString("0") + "°C   GPU " + Math.Round(snap.GpuTempC).ToString("0") + "°C   RAM " + Math.Round(snap.RamPct).ToString("0") + "%" + pingPart + fpsPart;
            _g.DrawString(summary, _fTitle, p.TextSecondary, new RectangleF(14, h - 58, w - 28, 42), _sfCenter);
        }

        private void DrawBatteryIcon(LcdPalette p, float x, float y, float w, float h, int pct, bool isLow, bool isCharging, bool isSleeping)
        {
            float bodyW = w - 3f;
            Pen outlinePen = isLow ? p.BatLowOutline : (isCharging ? p.BatChargeOutline : p.BatOutline);
            AddRoundedRect(_path, x, y, bodyW, h, 2f);
            _g.DrawPath(outlinePen, _path);

            Brush nubBr = isLow ? p.Red : (isCharging ? p.Green : p.TextSecondary);
            _g.FillRectangle(nubBr, x + bodyW + 0.8f, y + h * 0.28f, 2.2f, h * 0.44f);

            int clamped = pct < 0 ? 0 : (pct > 100 ? 100 : pct);
            if (clamped > 0)
            {
                float innerMaxW = bodyW - 4f;
                float fillW = Math.Max(2f, innerMaxW * clamped / 100f);
                Brush fillBr = isLow ? p.Red : (isCharging ? p.Green : (clamped <= 35 ? p.Amber : (isSleeping ? p.TextMuted : p.Green)));
                _g.FillRectangle(fillBr, x + 2f, y + 2f, fillW, h - 4f);
            }
        }

        private void DrawChargingBolt(Brush fill, float x, float y, float h)
        {
            float w = 5.5f;
            _boltPts[0] = new PointF(x + w * 0.65f, y);
            _boltPts[1] = new PointF(x + 0.3f, y + h * 0.54f);
            _boltPts[2] = new PointF(x + w * 0.52f, y + h * 0.54f);
            _boltPts[3] = new PointF(x + w * 0.32f, y + h);
            _boltPts[4] = new PointF(x + w, y + h * 0.44f);
            _boltPts[5] = new PointF(x + w * 0.50f, y + h * 0.44f);
            _g.FillPolygon(fill, _boltPts);
        }

        private void DrawBatteryPill(LcdPalette p, HardwareSnapshot snap, float x, float y, float w, float h, bool gamingStyle, string optionalPrefix)
        {
            Brush fill = snap.BatteryAnyLowAlert
                ? (gamingStyle ? p.PillGaming : p.BatLowBg)
                : (gamingStyle ? p.CardGamingAlt : p.PillBg);
            Pen border = snap.BatteryAnyLowAlert
                ? (gamingStyle ? p.BorderFps : p.BorderGameRose)
                : (snap.BatteryAnyCharging ? p.BorderRam : (gamingStyle ? p.BorderGaming : p.Border));
            DrawPill(x, y, w, h, fill, border);

            float iconW = 16f;
            float iconH = 9f;
            float iconX = x + 7f;
            float iconY = y + (h - iconH) * 0.5f;
            DrawBatteryIcon(p, iconX, iconY, iconW, iconH, snap.BatteryLowestPct, snap.BatteryAnyLowAlert, snap.BatteryAnyCharging, snap.BatteryAnySleeping);

            float textStartX = iconX + iconW + 4f;
            if (snap.BatteryAnyCharging)
            {
                DrawChargingBolt(p.Green, iconX + iconW + 2f, y + (h - 9f) * 0.5f, 9f);
                textStartX = iconX + iconW + 9f;
            }

            float textW = Math.Max(10f, (x + w - 5f) - textStartX);
            string pctStr = snap.BatteryLowestPct.ToString() + "%";
            string text = string.IsNullOrEmpty(optionalPrefix) ? pctStr : (optionalPrefix + " " + pctStr);
            Brush textBr = snap.BatteryAnyLowAlert
                ? p.Red
                : (snap.BatteryAnyCharging
                    ? p.Green
                    : (snap.BatteryLowestPct <= 35
                        ? p.Amber
                        : (snap.BatteryAnySleeping ? p.TextSecondary : p.TextPrimary)));
            _g.DrawString(text, _fBadge, textBr, new RectangleF(textStartX, y, textW, h), _sfCenter);
        }

        private void DrawRoundedCard(float x, float y, float w, float h, float r, Brush fill, Pen border)
        {
            AddRoundedRect(_path, x, y, w, h, r);
            _g.FillPath(fill, _path);
            if (border != null) _g.DrawPath(border, _path);
        }

        private void DrawPill(float x, float y, float w, float h, Brush fill, Pen border)
        {
            AddRoundedRect(_path, x, y, w, h, h * 0.5f);
            _g.FillPath(fill, _path);
            if (border != null) _g.DrawPath(border, _path);
        }

        private static void AddRoundedRect(GraphicsPath gp, float x, float y, float w, float h, float r)
        {
            gp.Reset();
            float d = r * 2f;
            gp.AddArc(x, y, d, d, 180, 90);
            gp.AddArc(x + w - d, y, d, d, 270, 90);
            gp.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            gp.AddArc(x, y + h - d, d, d, 90, 90);
            gp.CloseFigure();
        }

        private void DrawTriangle(Brush fill, float cx, float cy, bool pointUp)
        {
            if (pointUp)
            {
                _triPts[0] = new PointF(cx, cy - 4.5f);
                _triPts[1] = new PointF(cx - 4f, cy + 3.5f);
                _triPts[2] = new PointF(cx + 4f, cy + 3.5f);
            }
            else
            {
                _triPts[0] = new PointF(cx - 4f, cy - 3.5f);
                _triPts[1] = new PointF(cx + 4f, cy - 3.5f);
                _triPts[2] = new PointF(cx, cy + 4.5f);
            }
            _g.FillPolygon(fill, _triPts);
        }

        private void DrawArcGauge(LcdPalette p, float x, float y, float w, float h, float pct, Pen activePen)
        {
            DrawArcGauge(p.ArcTrack, x, y, w, h, pct, activePen);
        }

        private void DrawArcGauge(Pen trackPen, float x, float y, float w, float h, float pct, Pen activePen)
        {
            float clamped = Math.Max(0f, Math.Min(100f, pct));
            _g.DrawArc(trackPen, x, y, w, h, 135f, 270f);
            if (clamped > 0.5f)
            {
                _g.DrawArc(activePen, x, y, w, h, 135f, 270f * (clamped / 100f));
            }
        }

        private void DrawProgressBar(LcdPalette p, float x, float y, float w, float h, float ratio, Brush fill)
        {
            DrawProgressBar(p.Track, x, y, w, h, ratio, fill);
        }

        private void DrawProgressBar(Brush trackBrush, float x, float y, float w, float h, float ratio, Brush fill)
        {
            float r = h * 0.5f;
            AddRoundedRect(_path, x, y, w, h, r);
            _g.FillPath(trackBrush, _path);

            float clamped = Math.Max(0f, Math.Min(1f, ratio));
            float fw = w * clamped;
            if (fw >= h)
            {
                AddRoundedRect(_path, x, y, fw, h, r);
                _g.FillPath(fill, _path);
            }
        }

        private static SolidBrush TempBrush(LcdPalette p, float t, float warn, float hot)
        {
            if (t >= hot) return p.Red;
            if (t >= warn) return p.Amber;
            return p.TextPrimary;
        }

        private static Pen LoadPen(LcdPalette p, float pct)
        {
            if (pct >= 85f) return p.ArcRed;
            if (pct >= 60f) return p.ArcAmber;
            return p.ArcCyan;
        }

        private static SolidBrush PingBrush(LcdPalette p, bool hasPing, int pingMs)
        {
            if (!hasPing) return p.TextMuted;
            if (pingMs >= 100) return p.Red;
            if (pingMs >= 50) return p.Gold;
            return p.Green;
        }

        private static string FormatRate(double bytesPerSec)
        {
            if (bytesPerSec >= 1048576.0) return (bytesPerSec / 1048576.0).ToString("0.0") + "M";
            if (bytesPerSec >= 1024.0) return (bytesPerSec / 1024.0).ToString("0") + "K";
            return Math.Round(bytesPerSec).ToString("0") + "B";
        }

        private static string TruncateText(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length <= maxLen) return s;
            return s.Substring(0, maxLen);
        }

        public void Dispose()
        {
            if (_g != null) { _g.Dispose(); _g = null; }
            if (_bmp != null) { _bmp.Dispose(); _bmp = null; }
            _path.Dispose();

            _dark.Dispose();
            _light.Dispose();

            _fTitle.Dispose();
            _fBold10.Dispose();
            _fLabel.Dispose();
            _fBigNum.Dispose();
            _fFpsGiant.Dispose();
            _fClockHuge.Dispose();
            _fClockSub.Dispose();
            _fBadge.Dispose();

            _sfLeft.Dispose();
            _sfRight.Dispose();
            _sfCenter.Dispose();
        }
    }
}
