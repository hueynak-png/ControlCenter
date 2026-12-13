using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LittleTools.Shared;

namespace MiniScreen
{
    public class PopoverWindow : Window
    {
        private enum ViewKind
        {
            Main,
            Settings
        }

        private const string RtssExePath = @"C:\Program Files (x86)\RivaTuner Statistics Server\RTSS.exe";

        private readonly TrayController _controller;
        private readonly Border _shell;
        private readonly DispatcherTimer _liveTimer;

        private ApplePalette _palette;
        private ViewKind _currentView = ViewKind.Main;
        private DateTime _lastHiddenUtc = DateTime.MinValue;
        private bool _isClosing;

        // Live labels updated in place when popover is visible
        private Ellipse _lblStatusDot;
        private TextBlock _lblStatusText;
        private TextBlock _lblTelemetryLine1;
        private TextBlock _lblTelemetryLine2;
        private TextBlock _lblBatteryLine;
        private Border _btnStartRtss;
        private TextBlock _lblBrightnessVal;
        private TextBlock _lblAnomalySummary;
        private readonly List<ModePillRef> _modePills = new List<ModePillRef>();
        private string _pendingOptimisticModeId;

        private sealed class ModePillRef
        {
            public string Id;
            public Color Accent;
            public Border Pill;
            public UIElement Icon;
            public TextBlock Label;
            public bool IsActive;
        }

        public bool WasHiddenVeryRecently
        {
            get { return (DateTime.UtcNow - _lastHiddenUtc).TotalMilliseconds < 250; }
        }

        public PopoverWindow(TrayController controller)
        {
            _controller = controller;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            _shell = new Border();
            _shell.Width = 344;
            _shell.CornerRadius = new CornerRadius(18);
            _shell.BorderThickness = new Thickness(1);
            _shell.Margin = new Thickness(14);
            _shell.Padding = new Thickness(14, 14, 14, 11);

            Content = _shell;

            _liveTimer = new DispatcherTimer();
            _liveTimer.Interval = TimeSpan.FromMilliseconds(900);
            _liveTimer.Tick += delegate(object s, EventArgs e) { UpdateLiveLabels(); };

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    if (_currentView != ViewKind.Main)
                    {
                        _currentView = ViewKind.Main;
                        RebuildUI();
                    }
                    else
                    {
                        HidePopover();
                    }
                }
            };

            PreviewMouseUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.XButton1)
                {
                    e.Handled = true;
                    if (_currentView != ViewKind.Main)
                    {
                        _currentView = ViewKind.Main;
                        RebuildUI();
                    }
                    else if (ControlCenterBridgeUtil.IsControlCenterAlive())
                    {
                        HidePopover();
                        ControlCenterBridgeUtil.ShowControlCenter();
                    }
                }
            };

            Deactivated += delegate(object s, EventArgs e)
            {
                if (IsVisible && !_isClosing) HidePopover();
            };

            SizeChanged += delegate(object s, SizeChangedEventArgs e)
            {
                if (IsVisible) PositionNearTaskbar();
            };

            RebuildUI();
        }

        public void RebuildUI()
        {
            ScreenConfig cfg = _controller.Config;
            bool isDark = ConfigStore.ResolveIsDark(cfg.TrayThemePreference);
            _palette = ApplePalette.Create(isDark);

            _lblStatusDot = null;
            _lblStatusText = null;
            _lblTelemetryLine1 = null;
            _lblTelemetryLine2 = null;
            _lblBatteryLine = null;
            _btnStartRtss = null;
            _lblBrightnessVal = null;
            _lblAnomalySummary = null;
            _modePills.Clear();

            _shell.Background = _palette.ShellBackground;
            _shell.BorderBrush = _palette.ShellBorder;
            _shell.Effect = new DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 6,
                Opacity = _palette.ShadowOpacity,
                Color = Colors.Black
            };

            UIElement content = (_currentView == ViewKind.Settings) ? BuildSettingsView() : BuildMainView();

            ScrollViewer scroll = new ScrollViewer();
            scroll.MaxHeight = 680;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroll.Content = content;

            _shell.Child = scroll;
            UpdateLiveLabels();
        }

        // ==================== VIEW 1: MAIN ====================
        private UIElement BuildMainView()
        {
            StackPanel root = new StackPanel();
            root.Children.Add(BuildHeader());
            root.Children.Add(BuildSectionLabel("副屏主题"));
            root.Children.Add(BuildThemeSection());

            UIElement modeTiles = BuildPowerModeTilesSection();
            if (modeTiles != null)
            {
                root.Children.Add(BuildSectionLabel("电源模式"));
                root.Children.Add(modeTiles);
            }

            root.Children.Add(BuildLiveTelemetryCard());
            root.Children.Add(BuildMainFooter());
            return root;
        }

        private UIElement BuildHeader()
        {
            DockPanel header = new DockPanel();
            header.Margin = new Thickness(4, 0, 2, 10);

            StackPanel rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightBtns, Dock.Right);

            Border btnPower = AppleControls.CreateGhostIconButton("screen-power", "开启 / 关闭副屏背光", _palette, delegate()
            {
                _controller.ToggleScreenPower();
                UpdateLiveLabels();
            }, 30, 15.5);
            btnPower.Margin = new Thickness(0, 0, 3, 0);

            Border btnReconnect = AppleControls.CreateGhostIconButton("refresh", "重新连接副屏", _palette, delegate()
            {
                _controller.ReconnectScreen();
                UpdateLiveLabels();
            }, 30, 15.5);
            btnReconnect.Margin = new Thickness(0, 0, 3, 0);

            Border btnSettings = AppleControls.CreateGhostIconButton("sliders", "偏好设置", _palette, delegate()
            {
                _currentView = ViewKind.Settings;
                RebuildUI();
            }, 30, 15.5);

            rightBtns.Children.Add(btnPower);
            rightBtns.Children.Add(btnReconnect);
            rightBtns.Children.Add(btnSettings);
            header.Children.Add(rightBtns);

            if (ControlCenterBridgeUtil.IsControlCenterAlive())
            {
                Border btnBackCc = AppleControls.CreateGhostIconButton("back", "返回控制中心", _palette, delegate()
                {
                    HidePopover();
                    ControlCenterBridgeUtil.ShowControlCenter();
                }, 28, 15.5);
                btnBackCc.Margin = new Thickness(0, 0, 6, 0);
                btnBackCc.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(btnBackCc, Dock.Left);
                header.Children.Add(btnBackCc);
            }

            StackPanel titleStack = new StackPanel();
            TextBlock title = new TextBlock();
            title.Text = "桌面副屏";
            title.FontFamily = AppleControls.AppleFont;
            title.FontSize = 15;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = _palette.TextPrimary;
            titleStack.Children.Add(title);

            StackPanel statusRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            _lblStatusDot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            _lblStatusText = new TextBlock
            {
                FontFamily = AppleControls.AppleFont,
                FontSize = 11.5,
                Foreground = _palette.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusRow.Children.Add(_lblStatusDot);
            statusRow.Children.Add(_lblStatusText);
            titleStack.Children.Add(statusRow);

            header.Children.Add(titleStack);
            return header;
        }

        private UIElement BuildThemeSection()
        {
            Grid grid = new Grid();
            grid.Margin = new Thickness(0, 0, 0, 10);

            string[] ids = { "apple_dark", "cs2_gaming", "minimal_clock" };
            string[] names = { "极简仪表", "游戏硬核", "极简时钟" };
            string[] icons = { "dashboard", "gamepad", "clock" };
            Color[] accents = { Color.FromRgb(10, 132, 255), Color.FromRgb(255, 69, 58), Color.FromRgb(48, 209, 88) };

            string currentId = _controller.Config.ThemeId;

            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                bool active = string.Equals(currentId, ids[i], StringComparison.OrdinalIgnoreCase);
                Border tile = new Border();
                tile.CornerRadius = new CornerRadius(12);
                tile.Padding = new Thickness(8, 10, 8, 10);
                tile.Margin = new Thickness(i == 0 ? 0 : 4, 0, i == 2 ? 0 : 4, 0);
                tile.BorderThickness = new Thickness(1);
                tile.Cursor = Cursors.Hand;
                tile.Background = active ? _palette.ActiveTileBackground(accents[i]) : _palette.CardBackground;
                tile.BorderBrush = active ? _palette.ActiveTileBorder(accents[i]) : _palette.CardBorder;

                StackPanel sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                Brush iconBr = active ? ApplePalette.FreezeBrush(accents[i]) : _palette.TextSecondary;
                UIElement ic = VectorIcons.Create(icons[i], iconBr, 18, 1.8);
                ic.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                sp.Children.Add(ic);

                TextBlock tb = new TextBlock();
                tb.Text = names[i];
                tb.FontFamily = AppleControls.AppleFont;
                tb.FontSize = 11.5;
                tb.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                tb.Foreground = active ? _palette.TextPrimary : _palette.TextSecondary;
                tb.HorizontalAlignment = HorizontalAlignment.Center;
                tb.Margin = new Thickness(0, 6, 0, 0);
                sp.Children.Add(tb);

                tile.Child = sp;

                tile.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    _controller.SetTheme(ids[idx]);
                    RebuildUI();
                };

                Grid.SetColumn(tile, i);
                grid.Children.Add(tile);
            }

            return grid;
        }

        private UIElement BuildPowerModeTilesSection()
        {
            _modePills.Clear();
            List<PowerModeChoice> choices = _controller.GetPowerModeChoices();
            if (choices == null || choices.Count == 0) return null;

            int count = choices.Count;
            int cols = count <= 4 ? count : 3;
            int rows = (count + cols - 1) / cols;

            Grid grid = new Grid();
            grid.Margin = new Thickness(0, 0, 0, 10);

            for (int c = 0; c < cols; c++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            for (int r = 0; r < rows; r++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            for (int i = 0; i < count; i++)
            {
                PowerModeChoice ch = choices[i];
                int rowIdx = i / cols;
                int colIdx = i % cols;
                Color accent = ParseHexColor(ch.ColorHex, Color.FromRgb(48, 209, 88));

                Border tile = new Border();
                tile.CornerRadius = new CornerRadius(12);
                tile.Padding = new Thickness(8, 10, 8, 10);
                tile.Margin = new Thickness(
                    colIdx == 0 ? 0 : 4,
                    rowIdx == 0 ? 0 : 4,
                    colIdx == cols - 1 ? 0 : 4,
                    rowIdx == rows - 1 ? 0 : 4);
                tile.BorderThickness = new Thickness(1);
                tile.Cursor = Cursors.Hand;
                tile.Background = _palette.CardBackground;
                tile.BorderBrush = _palette.CardBorder;

                StackPanel sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                UIElement ic = VectorIcons.Create(ch.IconKey ?? "spark", _palette.TextSecondary, 18, 1.8);
                ic.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                sp.Children.Add(ic);

                TextBlock tb = new TextBlock();
                tb.Text = ch.Name;
                tb.FontFamily = AppleControls.AppleFont;
                tb.FontSize = 11.5;
                tb.Foreground = _palette.TextSecondary;
                tb.HorizontalAlignment = HorizontalAlignment.Center;
                tb.TextTrimming = TextTrimming.CharacterEllipsis;
                tb.Margin = new Thickness(0, 6, 0, 0);
                sp.Children.Add(tb);

                tile.Child = sp;

                ModePillRef mref = new ModePillRef
                {
                    Id = ch.Id,
                    Accent = accent,
                    Pill = tile,
                    Icon = ic,
                    Label = tb,
                    IsActive = false
                };
                _modePills.Add(mref);

                string modeId = ch.Id;
                tile.MouseEnter += delegate(object s, MouseEventArgs e)
                {
                    if (!mref.IsActive)
                    {
                        tile.Background = _palette.CardHoverBackground;
                    }
                };
                tile.MouseLeave += delegate(object s, MouseEventArgs e)
                {
                    tile.Background = mref.IsActive
                        ? _palette.ActiveTileBackground(mref.Accent)
                        : _palette.CardBackground;
                };
                tile.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    _pendingOptimisticModeId = modeId;
                    ApplyModePillHighlights(modeId);
                    _controller.SwitchPowerMode(modeId);
                };

                Grid.SetRow(tile, rowIdx);
                Grid.SetColumn(tile, colIdx);
                grid.Children.Add(tile);
            }

            return grid;
        }

        private UIElement BuildLiveTelemetryCard()
        {
            DockPanel telemetryRow = new DockPanel();

            _btnStartRtss = new Border();
            _btnStartRtss.CornerRadius = new CornerRadius(8);
            _btnStartRtss.Padding = new Thickness(8, 4, 8, 4);
            _btnStartRtss.Background = _palette.ActiveTileBackground(Color.FromRgb(10, 132, 255));
            _btnStartRtss.BorderBrush = _palette.ActiveTileBorder(Color.FromRgb(10, 132, 255));
            _btnStartRtss.BorderThickness = new Thickness(1);
            _btnStartRtss.Cursor = Cursors.Hand;
            _btnStartRtss.VerticalAlignment = VerticalAlignment.Center;
            TextBlock rtssTxt = new TextBlock
            {
                Text = "启动 RTSS",
                FontFamily = AppleControls.AppleFont,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.AccentBlue
            };
            _btnStartRtss.Child = rtssTxt;
            _btnStartRtss.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                try
                {
                    if (File.Exists(RtssExePath))
                    {
                        Process.Start(new ProcessStartInfo(RtssExePath) { UseShellExecute = true });
                    }
                }
                catch { }
            };
            DockPanel.SetDock(_btnStartRtss, Dock.Right);
            telemetryRow.Children.Add(_btnStartRtss);

            StackPanel textCol = new StackPanel();
            _lblTelemetryLine1 = new TextBlock
            {
                FontFamily = AppleControls.AppleFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.TextPrimary
            };
            _lblTelemetryLine2 = new TextBlock
            {
                FontFamily = AppleControls.AppleFont,
                FontSize = 11,
                Foreground = _palette.TextSecondary,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _lblBatteryLine = new TextBlock
            {
                FontFamily = AppleControls.AppleFont,
                FontSize = 11,
                Foreground = _palette.TextSecondary,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed,
                ToolTip = "点击打开无线外设电量中心"
            };
            _lblBatteryLine.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _controller.OpenBatteryHub();
            };
            textCol.Children.Add(_lblTelemetryLine1);
            textCol.Children.Add(_lblTelemetryLine2);
            textCol.Children.Add(_lblBatteryLine);
            telemetryRow.Children.Add(textCol);

            Border card = AppleControls.CreateCard(_palette, telemetryRow, new Thickness(12, 9, 12, 9));
            card.Margin = new Thickness(0, 0, 0, 8);
            return card;
        }

        private UIElement BuildMainFooter()
        {
            StackPanel wrap = new StackPanel();
            wrap.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(2, 2, 2, 7)));

            DockPanel footer = new DockPanel();
            footer.Margin = new Thickness(2, 0, 2, 0);

            Border btnSettingsLink = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(7, 4, 5, 4),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };
            StackPanel settingsSp = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock settingsTxt = new TextBlock
            {
                Text = "偏好设置",
                FontFamily = AppleControls.AppleFont,
                FontSize = 11.5,
                Foreground = _palette.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 3, 0)
            };
            UIElement chev = VectorIcons.Create("chevron-right", _palette.TextTertiary, 12, 1.9);
            chev.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            settingsSp.Children.Add(settingsTxt);
            settingsSp.Children.Add(chev);
            btnSettingsLink.Child = settingsSp;
            btnSettingsLink.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                btnSettingsLink.Background = _palette.GhostHover;
                settingsTxt.Foreground = _palette.TextPrimary;
            };
            btnSettingsLink.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                btnSettingsLink.Background = Brushes.Transparent;
                settingsTxt.Foreground = _palette.TextSecondary;
            };
            btnSettingsLink.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _currentView = ViewKind.Settings;
                RebuildUI();
            };
            DockPanel.SetDock(btnSettingsLink, Dock.Right);
            footer.Children.Add(btnSettingsLink);

            Border btnLogLink = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 4, 8, 4),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            _lblAnomalySummary = new TextBlock
            {
                FontFamily = AppleControls.AppleFont,
                FontSize = 11.5,
                Foreground = _palette.TextTertiary,
                VerticalAlignment = VerticalAlignment.Center
            };
            btnLogLink.Child = _lblAnomalySummary;
            btnLogLink.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                btnLogLink.Background = _palette.GhostHover;
                _lblAnomalySummary.Foreground = _palette.TextPrimary;
            };
            btnLogLink.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                btnLogLink.Background = Brushes.Transparent;
                _lblAnomalySummary.Foreground = _palette.TextTertiary;
            };
            btnLogLink.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _controller.OpenAnomalyLog();
            };
            footer.Children.Add(btnLogLink);

            wrap.Children.Add(footer);
            return wrap;
        }

        // ==================== VIEW 2: SETTINGS ====================
        private UIElement BuildSettingsView()
        {
            ScreenConfig cfg = _controller.Config;
            StackPanel root = new StackPanel();

            // Navigation Bar
            Grid nav = new Grid();
            nav.Margin = new Thickness(0, 0, 0, 10);

            Border backBtn = BuildNavBackButton(delegate()
            {
                _currentView = ViewKind.Main;
                RebuildUI();
            });
            backBtn.HorizontalAlignment = HorizontalAlignment.Left;
            nav.Children.Add(backBtn);

            TextBlock title = new TextBlock
            {
                Text = "偏好设置",
                FontFamily = AppleControls.AppleFont,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            nav.Children.Add(title);
            root.Children.Add(nav);

            // Group 1: 显示与性能
            root.Children.Add(BuildSectionLabel("显示与性能"));
            StackPanel g1 = new StackPanel();

            DockPanel brHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            _lblBrightnessVal = new TextBlock
            {
                Text = cfg.Brightness.ToString() + "%",
                FontFamily = AppleControls.AppleFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.AccentBlue
            };
            DockPanel.SetDock(_lblBrightnessVal, Dock.Right);
            brHeader.Children.Add(_lblBrightnessVal);

            TextBlock brTitle = new TextBlock
            {
                Text = "屏幕亮度",
                FontFamily = AppleControls.AppleFont,
                FontSize = 12,
                Foreground = _palette.TextSecondary
            };
            brHeader.Children.Add(brTitle);
            g1.Children.Add(brHeader);

            UIElement slider = AppleControls.CreateBrightnessSlider(cfg.Brightness, _palette,
                delegate(int v)
                {
                    if (_lblBrightnessVal != null) _lblBrightnessVal.Text = v.ToString() + "%";
                    _controller.PreviewBrightness(v);
                },
                delegate(int v)
                {
                    if (_lblBrightnessVal != null) _lblBrightnessVal.Text = v.ToString() + "%";
                    _controller.CommitBrightness(v);
                });
            g1.Children.Add(slider);

            g1.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 9, 0, 9)));

            int oriIdx = 0;
            if (string.Equals(cfg.Orientation, "landscape_flipped", StringComparison.OrdinalIgnoreCase)) oriIdx = 1;
            else if (string.Equals(cfg.Orientation, "portrait", StringComparison.OrdinalIgnoreCase)) oriIdx = 2;

            DockPanel oriRow = new DockPanel();
            TextBlock oriLbl = new TextBlock
            {
                Text = "显示方向",
                FontFamily = AppleControls.AppleFont,
                FontSize = 12,
                Foreground = _palette.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                Width = 64
            };
            DockPanel.SetDock(oriLbl, Dock.Left);
            oriRow.Children.Add(oriLbl);
            oriRow.Children.Add(AppleControls.CreateSegmentedControl(new[] { "横屏", "横屏倒置", "竖屏" }, oriIdx, _palette, delegate(int idx)
            {
                string val = idx == 1 ? "landscape_flipped" : (idx == 2 ? "portrait" : "landscape");
                _controller.SetOrientation(val);
            }));
            g1.Children.Add(oriRow);

            g1.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 9, 0, 9)));

            int rateIdx = (cfg.RefreshIntervalMs == 500) ? 1 : 0;
            DockPanel rateRow = new DockPanel();
            TextBlock rateLbl = new TextBlock
            {
                Text = "刷新频率",
                FontFamily = AppleControls.AppleFont,
                FontSize = 12,
                Foreground = _palette.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                Width = 64
            };
            DockPanel.SetDock(rateLbl, Dock.Left);
            rateRow.Children.Add(rateLbl);
            rateRow.Children.Add(AppleControls.CreateSegmentedControl(new[] { "1 Hz 省电", "2 Hz 流畅" }, rateIdx, _palette, delegate(int idx)
            {
                _controller.SetRefreshInterval(idx == 1 ? 500 : 1000);
            }));
            g1.Children.Add(rateRow);

            Border card1 = AppleControls.CreateCard(_palette, g1, new Thickness(12, 10, 12, 10));
            card1.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(card1);

            // Group 2: 智能联动
            root.Children.Add(BuildSectionLabel("智能联动"));
            StackPanel g2 = new StackPanel();
            g2.Children.Add(CreateToggleRow("游戏模式自动切硬核面板", cfg.AutoGameTheme, delegate(bool on)
            {
                _controller.SetAutoGameTheme(on);
            }));
            g2.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
            g2.Children.Add(CreateToggleRow("熄屏/睡眠时自动切极简时钟", cfg.AutoClockOnIdle, delegate(bool on)
            {
                _controller.SetAutoClockOnIdle(on);
            }));
            g2.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
            g2.Children.Add(CreateToggleRow("主屏熄屏时同步关闭副屏", cfg.FollowDisplaySleep, delegate(bool on)
            {
                _controller.SetFollowDisplaySleep(on);
            }));
            g2.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
            g2.Children.Add(CreateToggleRow("副屏显示无线外设电量", cfg.ShowPeripheralBattery, delegate(bool on)
            {
                _controller.SetShowPeripheralBattery(on);
            }));

            Border card2 = AppleControls.CreateCard(_palette, g2, new Thickness(12, 10, 12, 10));
            card2.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(card2);

            // Group 3: 诊断与常规
            root.Children.Add(BuildSectionLabel("诊断与常规"));
            StackPanel g3 = new StackPanel();

            g3.Children.Add(CreateToggleRow("记录网络/掉帧异常日志", cfg.AnomalyLogEnabled, delegate(bool on)
            {
                _controller.SetAnomalyLogEnabled(on);
                UpdateLiveLabels();
            }));

            DockPanel logRow = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
            Border btnViewLog = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 4, 9, 4),
                Background = _palette.SegmentTrack,
                BorderBrush = _palette.CardBorder,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            TextBlock viewLogTxt = new TextBlock
            {
                Text = "查看日志",
                FontFamily = AppleControls.AppleFont,
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = _palette.AccentBlue
            };
            btnViewLog.Child = viewLogTxt;
            btnViewLog.MouseEnter += delegate(object s, MouseEventArgs e) { btnViewLog.Background = _palette.GhostHover; };
            btnViewLog.MouseLeave += delegate(object s, MouseEventArgs e) { btnViewLog.Background = _palette.SegmentTrack; };
            btnViewLog.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _controller.OpenAnomalyLog();
            };
            DockPanel.SetDock(btnViewLog, Dock.Right);
            logRow.Children.Add(btnViewLog);

            _lblAnomalySummary = new TextBlock
            {
                FontFamily = AppleControls.AppleFont,
                FontSize = 11,
                Foreground = _palette.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            logRow.Children.Add(_lblAnomalySummary);
            g3.Children.Add(logRow);

            g3.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));

            DockPanel pingRow = new DockPanel();
            TextBlock pingLbl = new TextBlock
            {
                Text = "延迟探测",
                FontFamily = AppleControls.AppleFont,
                FontSize = 12,
                Foreground = _palette.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                Width = 64
            };
            DockPanel.SetDock(pingLbl, Dock.Left);
            pingRow.Children.Add(pingLbl);

            Border btnApplyPing = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(6, 0, 0, 0),
                Background = _palette.AccentBlue,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            TextBlock applyPingTxt = new TextBlock
            {
                Text = "应用",
                FontFamily = AppleControls.AppleFont,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            };
            btnApplyPing.Child = applyPingTxt;
            DockPanel.SetDock(btnApplyPing, Dock.Right);
            pingRow.Children.Add(btnApplyPing);

            Border pingInputBox = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = _palette.SegmentTrack,
                BorderBrush = _palette.CardBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 4, 8, 4)
            };
            TextBox txtPingHost = new TextBox
            {
                Text = cfg.PingHost ?? "119.29.29.29",
                FontFamily = AppleControls.AppleFont,
                FontSize = 11.5,
                Foreground = _palette.TextPrimary,
                CaretBrush = _palette.AccentBlue,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0)
            };
            pingInputBox.Child = txtPingHost;
            pingRow.Children.Add(pingInputBox);

            Action applyPingHost = delegate()
            {
                string val = (txtPingHost.Text ?? "").Trim();
                if (val.Length == 0)
                {
                    val = "119.29.29.29";
                    txtPingHost.Text = val;
                }
                _controller.SetPingHost(val);
                applyPingTxt.Text = "已应用";
                DispatcherTimer resetTip = new DispatcherTimer();
                resetTip.Interval = TimeSpan.FromMilliseconds(1200);
                resetTip.Tick += delegate(object s2, EventArgs e2)
                {
                    resetTip.Stop();
                    applyPingTxt.Text = "应用";
                };
                resetTip.Start();
            };
            txtPingHost.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    applyPingHost();
                }
            };
            btnApplyPing.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                applyPingHost();
            };
            g3.Children.Add(pingRow);

            g3.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));

            g3.Children.Add(CreateToggleRow("开机自动启动", ConfigStore.IsAutoStartEnabled(), delegate(bool on)
            {
                ConfigStore.SetAutoStart(on);
            }));

            g3.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));

            DockPanel themeRow = new DockPanel();
            TextBlock themeLbl = new TextBlock
            {
                Text = "全局外观",
                FontFamily = AppleControls.AppleFont,
                FontSize = 12,
                Foreground = _palette.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                Width = 64
            };
            DockPanel.SetDock(themeLbl, Dock.Left);
            themeRow.Children.Add(themeLbl);

            int tIdx = 0;
            if (string.Equals(cfg.TrayThemePreference, "light", StringComparison.OrdinalIgnoreCase)) tIdx = 1;
            else if (string.Equals(cfg.TrayThemePreference, "dark", StringComparison.OrdinalIgnoreCase)) tIdx = 2;

            themeRow.Children.Add(AppleControls.CreateSegmentedControl(new[] { "自动", "浅色", "深色" }, tIdx, _palette, delegate(int idx)
            {
                string val = idx == 1 ? "light" : (idx == 2 ? "dark" : "auto");
                _controller.SetTrayTheme(val);
                RebuildUI();
            }));
            g3.Children.Add(themeRow);

            Border card3 = AppleControls.CreateCard(_palette, g3, new Thickness(12, 10, 12, 10));
            root.Children.Add(card3);

            return root;
        }

        private TextBlock BuildSectionLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = AppleControls.AppleFont,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.TextTertiary,
                Margin = new Thickness(4, 0, 0, 5)
            };
        }

        private Border BuildNavBackButton(Action onBack)
        {
            Border btn = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(4, 3, 8, 3),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };

            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
            UIElement icon = VectorIcons.Create("back", _palette.AccentBlue, 15, 2.0);
            icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            sp.Children.Add(icon);

            TextBlock lbl = new TextBlock
            {
                Text = "返回",
                FontFamily = AppleControls.AppleFont,
                FontSize = 13,
                Foreground = _palette.AccentBlue,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 0, 0)
            };
            sp.Children.Add(lbl);
            btn.Child = sp;

            btn.MouseEnter += delegate(object s, MouseEventArgs e) { btn.Background = _palette.GhostHover; };
            btn.MouseLeave += delegate(object s, MouseEventArgs e) { btn.Background = Brushes.Transparent; };
            btn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (onBack != null) onBack();
            };
            return btn;
        }

        private void ApplyModePillHighlights(string activeModeId)
        {
            for (int i = 0; i < _modePills.Count; i++)
            {
                ModePillRef m = _modePills[i];
                bool active = !string.IsNullOrEmpty(activeModeId) &&
                    string.Equals(m.Id, activeModeId, StringComparison.OrdinalIgnoreCase);
                m.IsActive = active;
                m.Pill.Background = active ? _palette.ActiveTileBackground(m.Accent) : _palette.CardBackground;
                m.Pill.BorderBrush = active ? _palette.ActiveTileBorder(m.Accent) : _palette.CardBorder;
                m.Label.Foreground = active ? _palette.TextPrimary : _palette.TextSecondary;
                m.Label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                SetIconBrush(m.Icon, active ? (Brush)ApplePalette.FreezeBrush(m.Accent) : _palette.TextSecondary);
            }
        }

        private static void SetIconBrush(UIElement iconRoot, Brush brush)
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

        private static Color ParseHexColor(string hex, Color fallback)
        {
            try
            {
                if (!string.IsNullOrEmpty(hex))
                {
                    System.Drawing.Color dc = System.Drawing.ColorTranslator.FromHtml(hex);
                    return Color.FromRgb(dc.R, dc.G, dc.B);
                }
            }
            catch { }
            return fallback;
        }

        private UIElement CreateToggleRow(string title, bool initial, Action<bool> onChanged)
        {
            DockPanel row = new DockPanel();
            Border sw = AppleControls.CreateAppleSwitch(initial, _palette, onChanged);
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);

            TextBlock tb = new TextBlock
            {
                Text = title,
                FontFamily = AppleControls.AppleFont,
                FontSize = 12,
                Foreground = _palette.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(tb);
            return row;
        }

        public void UpdateLiveLabels()
        {
            HardwareSnapshot snap = _controller.GetSnapshotCopy();

            if (_lblStatusText != null && _lblStatusDot != null)
            {
                bool conn = _controller.IsLcdConnected;
                bool scrOn = _controller.IsLcdScreenOn;
                string port = _controller.ActiveLcdPort;

                if (!conn)
                {
                    _lblStatusDot.Fill = _palette.AccentRed;
                    _lblStatusText.Text = "未连接（正在自动重连 " + (string.IsNullOrEmpty(port) ? "COM3" : port) + "）";
                }
                else if (!scrOn)
                {
                    _lblStatusDot.Fill = _palette.TextTertiary;
                    _lblStatusText.Text = port + " · 已手动息屏";
                }
                else
                {
                    _lblStatusDot.Fill = _palette.AccentGreen;
                    _lblStatusText.Text = port + " · 已连接 · 480×320";
                    if (string.Equals(_controller.Config.Orientation, "portrait", StringComparison.OrdinalIgnoreCase))
                    {
                        _lblStatusText.Text = port + " · 已连接 · 320×480";
                    }
                }
            }

            if (_lblTelemetryLine1 != null && _lblTelemetryLine2 != null && _btnStartRtss != null)
            {
                string cpuPart = snap.CpuAvailable
                    ? ("CPU " + Math.Round(snap.CpuTempC).ToString("0") + "°C / " + snap.CpuPowerW.ToString("0") + "W")
                    : ("CPU " + Math.Round(snap.CpuLoadPct).ToString("0") + "%");
                string gpuPart = snap.GpuAvailable
                    ? ("GPU " + Math.Round(snap.GpuTempC).ToString("0") + "°C / " + snap.GpuPowerW.ToString("0") + "W")
                    : "GPU --";

                string pingPart = snap.HasPing ? (" · " + snap.PingMs.ToString() + "ms") : "";
                _lblTelemetryLine1.Text = cpuPart + "  ·  " + gpuPart + pingPart;
                _lblTelemetryLine1.ToolTip = (!snap.CpuAvailable && !string.IsNullOrEmpty(snap.CpuSensorNotice))
                    ? snap.CpuSensorNotice
                    : null;

                if (snap.HasFps)
                {
                    if (snap.Fps1PctLow > 0.5f)
                    {
                        _lblTelemetryLine2.Text = "实时帧率: " + Math.Round(snap.Fps).ToString("0") + " FPS · 1%L " + Math.Round(snap.Fps1PctLow).ToString("0") + " (" + snap.FrameTimeMs.ToString("0.0") + " ms) · " + snap.FpsAppName;
                    }
                    else
                    {
                        _lblTelemetryLine2.Text = "实时帧率: " + Math.Round(snap.Fps).ToString("0") + " FPS (" + snap.FrameTimeMs.ToString("0.0") + " ms) · " + snap.FpsAppName;
                    }
                    _btnStartRtss.Visibility = Visibility.Collapsed;
                }
                else if (snap.EtwActive)
                {
                    _lblTelemetryLine2.Text = "ETW 帧率监控已就绪（无需 RTSS，支持 CS2 信任模式）";
                    _btnStartRtss.Visibility = Visibility.Collapsed;
                }
                else if (snap.RtssRunning)
                {
                    _lblTelemetryLine2.Text = "RTSS 已就绪（进入游戏自动显示帧率）";
                    _btnStartRtss.Visibility = Visibility.Collapsed;
                }
                else
                {
                    if (snap.EtwErrorCode == 5)
                    {
                        _lblTelemetryLine2.Text = "ETW 需管理员权限（可右键以管理员运行，或开启 RTSS）";
                    }
                    else if (snap.EtwErrorCode != 0)
                    {
                        _lblTelemetryLine2.Text = "ETW 未就绪（错误码 " + snap.EtwErrorCode.ToString() + "，可开启 RTSS）";
                    }
                    else
                    {
                        _lblTelemetryLine2.Text = "帧率监控未就绪（可开启 RTSS 读取游戏 FPS）";
                    }
                    _btnStartRtss.Visibility = File.Exists(RtssExePath) ? Visibility.Visible : Visibility.Collapsed;
                }
            }

            if (_lblBatteryLine != null)
            {
                if (snap.BatteryLiveConnected && snap.BatteryDeviceCount > 0 && snap.BatteryLowestPct >= 0)
                {
                    string devName = string.IsNullOrEmpty(snap.BatteryLowestDeviceName) ? "无线外设" : snap.BatteryLowestDeviceName;
                    string suffix = snap.BatteryAnyCharging ? "（充电中）" : (snap.BatteryAnySleeping ? "（休眠缓存）" : "");
                    if (snap.BatteryAnyLowAlert)
                    {
                        _lblBatteryLine.Text = "低电量提醒: " + devName + " · " + snap.BatteryLowestPct.ToString() + "%" + suffix;
                        _lblBatteryLine.Foreground = _palette.AccentRed;
                        _lblBatteryLine.FontWeight = FontWeights.SemiBold;
                    }
                    else
                    {
                        _lblBatteryLine.Text = "外设电量: " + devName + " · " + snap.BatteryLowestPct.ToString() + "%" + suffix;
                        _lblBatteryLine.Foreground = snap.BatteryAnyCharging ? _palette.AccentGreen : _palette.TextSecondary;
                        _lblBatteryLine.FontWeight = FontWeights.Normal;
                    }
                    _lblBatteryLine.Visibility = Visibility.Visible;
                }
                else
                {
                    _lblBatteryLine.Visibility = Visibility.Collapsed;
                }
            }

            if (_lblAnomalySummary != null)
            {
                int evtCount = _controller.AnomalySessionEventCount;
                if (_currentView == ViewKind.Main)
                {
                    _lblAnomalySummary.Text = _controller.Config.AnomalyLogEnabled
                        ? ("异常日志 · " + evtCount.ToString() + " 条")
                        : "异常日志 · 已暂停";
                }
                else
                {
                    _lblAnomalySummary.Text = _controller.Config.AnomalyLogEnabled
                        ? ("本次会话 " + evtCount.ToString() + " 条异常")
                        : "异常日志已暂停记录";
                }
            }

            if (_modePills.Count > 0)
            {
                string activeId = snap.ActivePowerModeId;
                if (!string.IsNullOrEmpty(_pendingOptimisticModeId))
                {
                    if (string.Equals(_pendingOptimisticModeId, activeId, StringComparison.OrdinalIgnoreCase))
                    {
                        _pendingOptimisticModeId = null;
                    }
                    else
                    {
                        activeId = _pendingOptimisticModeId;
                    }
                }
                ApplyModePillHighlights(activeId);
            }
        }

        public void ShowPopover()
        {
            if (IsVisible) return;
            _isClosing = false;
            _pendingOptimisticModeId = null;
            _currentView = ViewKind.Main;
            RebuildUI();

            Opacity = 0;
            Show();
            UpdateLayout();
            PositionNearTaskbar();
            Activate();
            _liveTimer.Start();

            DoubleAnimation fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140));
            BeginAnimation(OpacityProperty, fade);
        }

        public void HidePopover()
        {
            if (!IsVisible || _isClosing) return;
            _isClosing = true;
            _liveTimer.Stop();
            _lastHiddenUtc = DateTime.UtcNow;
            Hide();
            _isClosing = false;
        }

        private void PositionNearTaskbar()
        {
            Rect work = SystemParameters.WorkArea;
            double winW = ActualWidth > 0 ? ActualWidth : 372;
            double winH = ActualHeight > 0 ? ActualHeight : 420;

            double left = work.Right - winW - 8;
            double top = work.Bottom - winH - 6;

            int edge = PlatformUtil.GetTaskbarEdge();
            if (edge == 1) // Top
            {
                top = work.Top + 6;
            }
            else if (edge == 0) // Left
            {
                left = work.Left + 6;
                top = work.Bottom - winH - 6;
            }

            Left = Math.Max(work.Left, left);
            Top = Math.Max(work.Top, top);
        }
    }
}
