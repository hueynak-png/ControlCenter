using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using LittleTools.Shared;

namespace BatteryHub
{
    public class PopoverWindow : Window
    {
        private enum ViewKind
        {
            Main,
            EditDevice,
            Settings
        }

        private readonly TrayController _controller;
        private readonly Border _shell;

        private ApplePalette _palette;
        private ViewKind _currentView = ViewKind.Main;
        private BatteryDevice _editingDevice;
        private DateTime _lastHiddenUtc = DateTime.MinValue;
        private bool _isClosing;

        private TextBox _editNameBox;
        private DeviceKind _editSelectedKind;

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

        public void OnSnapshotUpdated(BatterySnapshot snap)
        {
            if (_currentView == ViewKind.Main)
            {
                RebuildUI(snap);
            }
        }

        public void RebuildUI()
        {
            RebuildUI(_controller.GetSnapshot());
        }

        private void RebuildUI(BatterySnapshot snap)
        {
            BatteryConfig cfg = _controller.Config;
            bool isDark = ConfigStore.ResolveIsDark(cfg.TrayThemePreference);
            _palette = ApplePalette.Create(isDark);

            _shell.Background = _palette.ShellBackground;
            _shell.BorderBrush = _palette.ShellBorder;
            _shell.Effect = new DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 6,
                Opacity = _palette.ShadowOpacity,
                Color = Colors.Black
            };

            UIElement content;
            if (_currentView == ViewKind.EditDevice && _editingDevice != null)
            {
                content = BuildEditDeviceView();
            }
            else if (_currentView == ViewKind.Settings)
            {
                content = BuildSettingsView(snap);
            }
            else
            {
                content = BuildMainView(snap);
            }

            ScrollViewer scroll = new ScrollViewer();
            scroll.MaxHeight = 680;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroll.Content = content;

            _shell.Child = scroll;
        }

        // ==================== VIEW 1: MAIN ====================
        private UIElement BuildMainView(BatterySnapshot snap)
        {
            StackPanel root = new StackPanel();
            root.Children.Add(BuildMainHeader(snap));

            List<BatteryDevice> devices = snap.VisibleDevices ?? new List<BatteryDevice>();
            if (devices.Count == 0)
            {
                root.Children.Add(BuildEmptyCard());
            }
            else
            {
                StackPanel listPanel = new StackPanel();
                for (int i = 0; i < devices.Count; i++)
                {
                    UIElement card = BuildDeviceCard(devices[i]);
                    if (i < devices.Count - 1)
                    {
                        FrameworkElement fe = card as FrameworkElement;
                        if (fe != null) fe.Margin = new Thickness(0, 0, 0, 8);
                    }
                    listPanel.Children.Add(card);
                }
                root.Children.Add(listPanel);
            }

            root.Children.Add(BuildMainFooter(snap));
            return root;
        }

        private UIElement BuildMainHeader(BatterySnapshot snap)
        {
            DockPanel header = new DockPanel();
            header.Margin = new Thickness(4, 0, 2, 10);

            StackPanel rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightBtns, Dock.Right);

            Border btnRefresh = AppleControls.CreateGhostIconButton("refresh", "立即扫描", _palette, delegate()
            {
                _controller.RequestRefresh();
            }, 30, 15.5);
            btnRefresh.Margin = new Thickness(0, 0, 3, 0);

            Border btnSettings = AppleControls.CreateGhostIconButton("sliders", "偏好设置", _palette, delegate()
            {
                _currentView = ViewKind.Settings;
                RebuildUI();
            }, 30, 15.5);

            rightBtns.Children.Add(btnRefresh);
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
            title.Text = "外设电量";
            title.FontFamily = AppleControls.AppleFont;
            title.FontSize = 15;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = _palette.TextPrimary;
            titleStack.Children.Add(title);

            List<BatteryDevice> list = snap.VisibleDevices ?? new List<BatteryDevice>();
            int onlineCount = 0;
            int sleepCount = 0;
            int lowest = -1;
            for (int i = 0; i < list.Count; i++)
            {
                BatteryDevice d = list[i];
                if (d.State == BatteryState.Sleeping) sleepCount++;
                else onlineCount++;
                if (d.Percent >= 0 && (lowest < 0 || d.Percent < lowest)) lowest = d.Percent;
            }

            string subText;
            Brush dotBrush;
            if (list.Count == 0)
            {
                subText = "未检测到无线外设";
                dotBrush = _palette.TextTertiary;
            }
            else if (onlineCount > 0)
            {
                subText = lowest >= 0
                    ? string.Format("{0} 台在线 · 最低 {1}%", onlineCount, lowest)
                    : string.Format("{0} 台已连接", onlineCount);
                dotBrush = (lowest >= 0 && lowest <= _controller.Config.LowBatteryThresholdPct)
                    ? _palette.AccentRed
                    : _palette.AccentGreen;
            }
            else
            {
                subText = string.Format("{0} 台休眠中 · 等待唤醒", sleepCount);
                dotBrush = _palette.AccentAmber;
            }

            StackPanel statusRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            Ellipse dot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = dotBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            TextBlock sub = new TextBlock
            {
                Text = subText,
                FontFamily = AppleControls.AppleFont,
                FontSize = 11.5,
                Foreground = _palette.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusRow.Children.Add(dot);
            statusRow.Children.Add(sub);
            titleStack.Children.Add(statusRow);

            header.Children.Add(titleStack);
            return header;
        }

        private UIElement BuildDeviceCard(BatteryDevice d)
        {
            Brush ringBrush = ResolveDeviceAccentBrush(d);
            bool dimmed = (d.State == BatteryState.Sleeping);

            DockPanel row = new DockPanel();

            // Left: Circular ring + icon
            Grid ringBox = BuildBatteryRing(d, ringBrush, dimmed);
            DockPanel.SetDock(ringBox, Dock.Left);
            row.Children.Add(ringBox);

            // Right: Percentage + hover edit button
            StackPanel rightCol = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            DockPanel.SetDock(rightCol, Dock.Right);

            Border editBtn = AppleControls.CreateGhostIconButton("pencil", "编辑设备", _palette, delegate()
            {
                _editingDevice = d.Clone();
                _editSelectedKind = d.Kind;
                _currentView = ViewKind.EditDevice;
                RebuildUI();
            }, 26, 13.5);
            editBtn.Opacity = 0.0;
            editBtn.Margin = new Thickness(0, 0, 4, 0);

            TextBlock pctText = new TextBlock();
            pctText.Text = d.Percent >= 0 ? (d.Percent.ToString() + "%") : "--";
            pctText.FontFamily = AppleControls.AppleFont;
            pctText.FontSize = 18;
            pctText.FontWeight = FontWeights.SemiBold;
            pctText.VerticalAlignment = VerticalAlignment.Center;
            pctText.Foreground = (d.IsLowBattery && !dimmed)
                ? _palette.AccentRed
                : (dimmed ? _palette.TextSecondary : _palette.TextPrimary);

            rightCol.Children.Add(editBtn);
            rightCol.Children.Add(pctText);
            row.Children.Add(rightCol);

            // Center: Name + connection pill + status
            StackPanel center = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(11, 0, 0, 0)
            };

            TextBlock nameLbl = new TextBlock();
            nameLbl.Text = d.DisplayName;
            nameLbl.FontFamily = AppleControls.AppleFont;
            nameLbl.FontSize = 13.5;
            nameLbl.FontWeight = FontWeights.SemiBold;
            nameLbl.Foreground = dimmed ? _palette.TextSecondary : _palette.TextPrimary;
            nameLbl.TextTrimming = TextTrimming.CharacterEllipsis;
            center.Children.Add(nameLbl);

            StackPanel metaRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 3, 0, 0)
            };

            Border connPill = new Border();
            connPill.CornerRadius = new CornerRadius(5);
            connPill.Padding = new Thickness(5, 1.5, 5, 1.5);
            connPill.Background = _palette.SegmentTrack;
            connPill.Margin = new Thickness(0, 0, 6, 0);
            TextBlock connTxt = new TextBlock();
            connTxt.Text = ConfigStore.ConnectionLabel(d.Connection);
            connTxt.FontFamily = AppleControls.AppleFont;
            connTxt.FontSize = 10;
            connTxt.FontWeight = FontWeights.SemiBold;
            connTxt.Foreground = _palette.TextSecondary;
            connPill.Child = connTxt;
            metaRow.Children.Add(connPill);

            TextBlock stateLbl = new TextBlock();
            stateLbl.Text = FormatDeviceStateText(d);
            stateLbl.FontFamily = AppleControls.AppleFont;
            stateLbl.FontSize = 11;
            stateLbl.VerticalAlignment = VerticalAlignment.Center;
            stateLbl.Foreground = d.State == BatteryState.Charging
                ? _palette.AccentGreen
                : (d.IsLowBattery ? _palette.AccentRed : _palette.TextSecondary);
            metaRow.Children.Add(stateLbl);

            center.Children.Add(metaRow);
            row.Children.Add(center);

            Border card = AppleControls.CreateCard(_palette, row, new Thickness(11, 10, 12, 10));
            if (d.IsLowBattery && !dimmed)
            {
                card.BorderBrush = _palette.ActiveTileBorder(Color.FromRgb(255, 69, 58));
            }
            card.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                card.Background = _palette.CardHoverBackground;
                editBtn.Opacity = 1.0;
            };
            card.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                card.Background = _palette.CardBackground;
                editBtn.Opacity = 0.0;
            };
            return card;
        }

        private Grid BuildBatteryRing(BatteryDevice d, Brush accentBrush, bool dimmed)
        {
            double size = 40;
            double stroke = 3.2;
            double radius = (size - stroke) / 2.0;
            double cx = size / 2.0;
            double cy = size / 2.0;

            Grid box = new Grid { Width = size, Height = size };

            Ellipse track = new Ellipse();
            track.Width = size - stroke;
            track.Height = size - stroke;
            track.Stroke = _palette.SegmentTrack;
            track.StrokeThickness = stroke;
            box.Children.Add(track);

            int pct = d.Percent;
            if (pct > 0)
            {
                if (pct >= 100)
                {
                    Ellipse full = new Ellipse();
                    full.Width = size - stroke;
                    full.Height = size - stroke;
                    full.Stroke = accentBrush;
                    full.StrokeThickness = stroke;
                    if (dimmed) full.Opacity = 0.45;
                    box.Children.Add(full);
                }
                else
                {
                    double angle = 360.0 * pct / 100.0;
                    Path arc = CreateArcPath(cx, cy, radius, -90.0, angle, accentBrush, stroke);
                    if (dimmed) arc.Opacity = 0.45;
                    box.Children.Add(arc);
                }
            }

            UIElement icon = VectorIcons.Create(
                ConfigStore.KindIconKey(d.Kind),
                dimmed ? _palette.TextTertiary : _palette.TextPrimary,
                16.5,
                1.7);
            icon.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            box.Children.Add(icon);

            if (d.State == BatteryState.Charging)
            {
                Border badge = new Border();
                badge.Width = 15;
                badge.Height = 15;
                badge.CornerRadius = new CornerRadius(7.5);
                badge.Background = _palette.AccentGreen;
                badge.BorderBrush = _palette.CardBackground;
                badge.BorderThickness = new Thickness(1.5);
                badge.HorizontalAlignment = HorizontalAlignment.Right;
                badge.VerticalAlignment = VerticalAlignment.Bottom;
                UIElement bolt = VectorIcons.Create("spark", Brushes.White, 9, 1.8);
                bolt.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                bolt.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                badge.Child = bolt;
                box.Children.Add(badge);
            }

            return box;
        }

        private static Path CreateArcPath(double cx, double cy, double r, double startDeg, double sweepDeg, Brush stroke, double thickness)
        {
            double startRad = startDeg * Math.PI / 180.0;
            double endRad = (startDeg + sweepDeg) * Math.PI / 180.0;
            Point p1 = new Point(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad));
            Point p2 = new Point(cx + r * Math.Cos(endRad), cy + r * Math.Sin(endRad));
            bool largeArc = sweepDeg > 180.0;

            PathFigure fig = new PathFigure();
            fig.StartPoint = p1;
            fig.IsClosed = false;
            fig.Segments.Add(new ArcSegment(p2, new Size(r, r), 0, largeArc, SweepDirection.Clockwise, true));

            PathGeometry geo = new PathGeometry();
            geo.Figures.Add(fig);

            Path path = new Path();
            path.Data = geo;
            path.Stroke = stroke;
            path.StrokeThickness = thickness;
            path.StrokeStartLineCap = PenLineCap.Round;
            path.StrokeEndLineCap = PenLineCap.Round;
            return path;
        }

        private Brush ResolveDeviceAccentBrush(BatteryDevice d)
        {
            if (d.State == BatteryState.Charging || d.State == BatteryState.Full) return _palette.AccentGreen;
            if (d.State == BatteryState.Sleeping) return _palette.TextTertiary;
            if (d.Percent < 0) return _palette.TextTertiary;
            if (d.Percent <= _controller.Config.LowBatteryThresholdPct) return _palette.AccentRed;
            if (d.Percent <= _controller.Config.LowBatteryThresholdPct + 15) return _palette.AccentAmber;
            return _palette.AccentGreen;
        }

        private static string FormatDeviceStateText(BatteryDevice d)
        {
            if (d.State == BatteryState.Charging) return "正在充电";
            if (d.State == BatteryState.Full) return "已充满";
            if (d.State == BatteryState.Sleeping)
            {
                if (d.IsFromCache && d.Percent >= 0)
                {
                    return "休眠中 · 上次记录";
                }
                return "休眠中 · 移动唤醒";
            }
            if (d.IsLowBattery) return "电量偏低";
            return "正在使用";
        }

        private UIElement BuildEmptyCard()
        {
            StackPanel stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(4, 10, 4, 10)
            };

            UIElement icon = VectorIcons.Create("battery", _palette.TextTertiary, 28, 1.7);
            icon.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            stack.Children.Add(icon);

            TextBlock main = new TextBlock
            {
                Text = "暂未检测到支持的无线外设",
                FontFamily = AppleControls.AppleFont,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 4)
            };
            stack.Children.Add(main);

            TextBlock tip = new TextBlock
            {
                Text = "支持迈从 2.4G / 蓝牙耳机键鼠 / Xbox 手柄 / 罗技 HID++；若鼠标正在休眠，移动鼠标后将自动唤醒读取。",
                FontFamily = AppleControls.AppleFont,
                FontSize = 11,
                Foreground = _palette.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(6, 0, 6, 10)
            };
            stack.Children.Add(tip);

            Border retryBtn = BuildActionPill("重新扫描", _palette.AccentBlue, Brushes.White, delegate()
            {
                _controller.RequestRefresh();
            });
            retryBtn.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(retryBtn);

            return AppleControls.CreateCard(_palette, stack, new Thickness(10));
        }

        private UIElement BuildMainFooter(BatterySnapshot snap)
        {
            DockPanel footer = new DockPanel();
            footer.Margin = new Thickness(4, 10, 4, 0);

            string timeStr = snap.LastScanUtc != DateTime.MinValue
                ? ("更新于 " + snap.LastScanUtc.ToLocalTime().ToString("HH:mm:ss"))
                : "正在扫描…";

            TextBlock left = new TextBlock
            {
                Text = timeStr,
                FontFamily = AppleControls.AppleFont,
                FontSize = 11,
                Foreground = _palette.TextTertiary,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(left, Dock.Left);
            footer.Children.Add(left);

            TextBlock right = new TextBlock
            {
                Text = string.Format("每 {0}s 自动刷新", _controller.Config.PollIntervalSec),
                FontFamily = AppleControls.AppleFont,
                FontSize = 11,
                Foreground = _palette.TextTertiary,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            footer.Children.Add(right);

            return footer;
        }

        // ==================== VIEW 2: EDIT DEVICE ====================
        private UIElement BuildEditDeviceView()
        {
            StackPanel root = new StackPanel();
            root.Children.Add(BuildSubHeader("编辑外设", delegate()
            {
                _currentView = ViewKind.Main;
                RebuildUI();
            }));

            StackPanel body = new StackPanel();

            TextBlock rawHint = new TextBlock
            {
                Text = string.Format("原始名称: {0} ({1})", _editingDevice.RawName, _editingDevice.ProviderName),
                FontFamily = AppleControls.AppleFont,
                FontSize = 11,
                Foreground = _palette.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 8)
            };
            body.Children.Add(rawHint);

            body.Children.Add(BuildFieldLabel("显示名称"));
            _editNameBox = new TextBox
            {
                Text = _editingDevice.DisplayName,
                FontFamily = AppleControls.AppleFont,
                FontSize = 13,
                Padding = new Thickness(8, 6, 8, 6),
                Background = _palette.InputBackground,
                Foreground = _palette.TextPrimary,
                BorderBrush = _palette.CardBorder,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 4, 0, 12)
            };
            body.Children.Add(_editNameBox);

            body.Children.Add(BuildFieldLabel("图标类型"));
            DeviceKind[] kinds = { DeviceKind.Mouse, DeviceKind.Keyboard, DeviceKind.Headset, DeviceKind.Gamepad, DeviceKind.Other };
            string[] kindLabels = { "鼠标", "键盘", "耳机", "手柄", "其他" };
            int selIdx = 4;
            for (int i = 0; i < kinds.Length; i++)
            {
                if (kinds[i] == _editSelectedKind)
                {
                    selIdx = i;
                    break;
                }
            }
            Border seg = AppleControls.CreateSegmentedControl(kindLabels, selIdx, _palette, delegate(int idx)
            {
                _editSelectedKind = kinds[idx];
            });
            seg.Margin = new Thickness(0, 4, 0, 10);
            body.Children.Add(seg);

            if (!string.IsNullOrEmpty(_editingDevice.DetailNote))
            {
                TextBlock detail = new TextBlock
                {
                    Text = _editingDevice.DetailNote,
                    FontFamily = AppleControls.AppleFont,
                    FontSize = 11,
                    Foreground = _palette.TextTertiary,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                body.Children.Add(detail);
            }

            root.Children.Add(AppleControls.CreateCard(_palette, body, new Thickness(12)));

            DockPanel actions = new DockPanel { Margin = new Thickness(0, 12, 0, 2) };

            Border hideBtn = BuildActionPill("隐藏此设备", _palette.SegmentTrack, _palette.AccentRed, delegate()
            {
                _controller.SaveOverride(_editingDevice.Id, _editNameBox.Text, _editSelectedKind, true);
                _currentView = ViewKind.Main;
                RebuildUI();
            });
            DockPanel.SetDock(hideBtn, Dock.Left);
            actions.Children.Add(hideBtn);

            Border saveBtn = BuildActionPill("保存", _palette.AccentBlue, Brushes.White, delegate()
            {
                _controller.SaveOverride(_editingDevice.Id, _editNameBox.Text, _editSelectedKind, false);
                _currentView = ViewKind.Main;
                RebuildUI();
            });
            saveBtn.HorizontalAlignment = HorizontalAlignment.Right;
            actions.Children.Add(saveBtn);

            root.Children.Add(actions);
            return root;
        }

        // ==================== VIEW 3: SETTINGS ====================
        private UIElement BuildSettingsView(BatterySnapshot snap)
        {
            BatteryConfig cfg = _controller.Config;
            StackPanel root = new StackPanel();
            root.Children.Add(BuildSubHeader("偏好设置", delegate()
            {
                _currentView = ViewKind.Main;
                RebuildUI();
            }));

            // Card 1: Display & Tray
            StackPanel displayCard = new StackPanel();
            displayCard.Children.Add(BuildFieldLabel("托盘图标样式"));
            int modeIdx = string.Equals(cfg.TrayIconMode, "percent", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            Border modeSeg = AppleControls.CreateSegmentedControl(new[] { "电池图标", "数字百分比" }, modeIdx, _palette, delegate(int idx)
            {
                _controller.SetTrayIconMode(idx == 1 ? "percent" : "battery");
            });
            modeSeg.Margin = new Thickness(0, 5, 0, 10);
            displayCard.Children.Add(modeSeg);

            displayCard.Children.Add(BuildSwitchRow("显示休眠中设备", "鼠标休眠时保留卡片并显示缓存电量", cfg.ShowSleepingDevices, delegate(bool val)
            {
                _controller.SetShowSleepingDevices(val);
            }));

            displayCard.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));

            displayCard.Children.Add(BuildFieldLabel("外观主题"));
            int themeIdx = string.Equals(cfg.TrayThemePreference, "light", StringComparison.OrdinalIgnoreCase)
                ? 1
                : (string.Equals(cfg.TrayThemePreference, "dark", StringComparison.OrdinalIgnoreCase) ? 2 : 0);
            Border themeSeg = AppleControls.CreateSegmentedControl(new[] { "跟随系统", "浅色", "深色" }, themeIdx, _palette, delegate(int idx)
            {
                string pref = idx == 1 ? "light" : (idx == 2 ? "dark" : "auto");
                _controller.SetTrayTheme(pref);
                RebuildUI();
            });
            themeSeg.Margin = new Thickness(0, 5, 0, 0);
            displayCard.Children.Add(themeSeg);

            Border c1 = AppleControls.CreateCard(_palette, displayCard, new Thickness(12));
            c1.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(c1);

            // Card 2: Alerts & Polling
            StackPanel alertCard = new StackPanel();
            alertCard.Children.Add(BuildSwitchRow("低电量系统提醒", "电量低于阈值时弹出托盘提示", cfg.LowBatteryAlertEnabled, delegate(bool val)
            {
                _controller.SetLowBatteryAlertEnabled(val);
            }));

            alertCard.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));

            alertCard.Children.Add(BuildFieldLabel("低电量阈值"));
            int[] thresholds = { 15, 20, 30 };
            int thIdx = cfg.LowBatteryThresholdPct <= 15 ? 0 : (cfg.LowBatteryThresholdPct >= 30 ? 2 : 1);
            Border thSeg = AppleControls.CreateSegmentedControl(new[] { "15%", "20%", "30%" }, thIdx, _palette, delegate(int idx)
            {
                _controller.SetLowBatteryThresholdPct(thresholds[idx]);
            });
            thSeg.Margin = new Thickness(0, 5, 0, 10);
            alertCard.Children.Add(thSeg);

            alertCard.Children.Add(BuildFieldLabel("后台刷新频率"));
            int[] intervals = { 15, 30, 60 };
            int ivIdx = cfg.PollIntervalSec <= 15 ? 0 : (cfg.PollIntervalSec >= 60 ? 2 : 1);
            Border ivSeg = AppleControls.CreateSegmentedControl(new[] { "15 秒", "30 秒", "60 秒" }, ivIdx, _palette, delegate(int idx)
            {
                _controller.SetPollIntervalSec(intervals[idx]);
            });
            ivSeg.Margin = new Thickness(0, 5, 0, 0);
            alertCard.Children.Add(ivSeg);

            Border c2 = AppleControls.CreateCard(_palette, alertCard, new Thickness(12));
            c2.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(c2);

            // Card 3: System & Restore Hidden
            StackPanel sysCard = new StackPanel();
            sysCard.Children.Add(BuildSwitchRow("开机自动启动", "登录 Windows 时静默入驻系统托盘", ConfigStore.IsAutoStartEnabled(), delegate(bool val)
            {
                ConfigStore.SetAutoStart(val);
            }));

            int hiddenCount = _controller.HiddenDeviceCount();
            if (hiddenCount > 0)
            {
                sysCard.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
                DockPanel restoreRow = new DockPanel();
                Border restoreBtn = BuildActionPill("恢复显示", _palette.SegmentTrack, _palette.AccentBlue, delegate()
                {
                    _controller.RestoreAllHiddenDevices();
                    RebuildUI();
                });
                DockPanel.SetDock(restoreBtn, Dock.Right);
                restoreRow.Children.Add(restoreBtn);

                TextBlock hiddenLbl = new TextBlock
                {
                    Text = string.Format("已隐藏 {0} 台设备", hiddenCount),
                    FontFamily = AppleControls.AppleFont,
                    FontSize = 12.5,
                    Foreground = _palette.TextPrimary,
                    VerticalAlignment = VerticalAlignment.Center
                };
                restoreRow.Children.Add(hiddenLbl);
                sysCard.Children.Add(restoreRow);
            }

            Border c3 = AppleControls.CreateCard(_palette, sysCard, new Thickness(12));
            c3.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(c3);

            // Card 4: Diagnostics
            StackPanel diagCard = new StackPanel();
            DockPanel diagTop = new DockPanel();
            Border copyBtn = BuildActionPill("复制诊断", _palette.SegmentTrack, _palette.TextPrimary, delegate()
            {
                StringBuilder sb = new StringBuilder();
                List<string> lines = snap.Diagnostics ?? new List<string>();
                for (int i = 0; i < lines.Count; i++) sb.AppendLine(lines[i]);
                try { Clipboard.SetText(sb.ToString()); } catch { }
            });
            DockPanel.SetDock(copyBtn, Dock.Right);
            diagTop.Children.Add(copyBtn);

            TextBlock diagTitle = new TextBlock
            {
                Text = "硬件扫描诊断",
                FontFamily = AppleControls.AppleFont,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            diagTop.Children.Add(diagTitle);
            diagCard.Children.Add(diagTop);

            StringBuilder preview = new StringBuilder();
            List<string> dLines = snap.Diagnostics ?? new List<string>();
            int maxLines = Math.Min(6, dLines.Count);
            for (int i = 0; i < maxLines; i++)
            {
                if (i > 0) preview.AppendLine();
                preview.Append(dLines[i]);
            }
            TextBlock diagBody = new TextBlock
            {
                Text = preview.Length > 0 ? preview.ToString() : "暂无扫描日志",
                FontFamily = AppleControls.AppleFont,
                FontSize = 10.5,
                Foreground = _palette.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            };
            diagCard.Children.Add(diagBody);

            root.Children.Add(AppleControls.CreateCard(_palette, diagCard, new Thickness(12)));
            return root;
        }

        private UIElement BuildSubHeader(string titleText, Action onBack)
        {
            DockPanel header = new DockPanel();
            header.Margin = new Thickness(2, 0, 2, 10);

            Border backBtn = AppleControls.CreateGhostIconButton("back", "返回", _palette, onBack, 30, 16);
            DockPanel.SetDock(backBtn, Dock.Left);
            header.Children.Add(backBtn);

            TextBlock title = new TextBlock
            {
                Text = titleText,
                FontFamily = AppleControls.AppleFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            header.Children.Add(title);
            return header;
        }

        private UIElement BuildSwitchRow(string titleText, string subText, bool initial, Action<bool> onChanged)
        {
            DockPanel row = new DockPanel();
            Border sw = AppleControls.CreateAppleSwitch(initial, _palette, onChanged);
            sw.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);

            StackPanel left = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            left.Children.Add(new TextBlock
            {
                Text = titleText,
                FontFamily = AppleControls.AppleFont,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = _palette.TextPrimary
            });
            if (!string.IsNullOrEmpty(subText))
            {
                left.Children.Add(new TextBlock
                {
                    Text = subText,
                    FontFamily = AppleControls.AppleFont,
                    FontSize = 10.5,
                    Foreground = _palette.TextSecondary,
                    Margin = new Thickness(0, 2, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
            }
            row.Children.Add(left);
            return row;
        }

        private TextBlock BuildFieldLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = AppleControls.AppleFont,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.TextSecondary
            };
        }

        private static Border BuildActionPill(string text, Brush bg, Brush fg, Action onClick)
        {
            Border pill = new Border();
            pill.CornerRadius = new CornerRadius(9);
            pill.Background = bg;
            pill.Padding = new Thickness(12, 6, 12, 6);
            pill.Cursor = Cursors.Hand;

            TextBlock tb = new TextBlock
            {
                Text = text,
                FontFamily = AppleControls.AppleFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = fg
            };
            pill.Child = tb;

            pill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (onClick != null) onClick();
            };
            return pill;
        }

        public void ShowPopover()
        {
            if (IsVisible) return;
            _isClosing = false;
            _currentView = ViewKind.Main;
            RebuildUI();

            Opacity = 0;
            Show();
            UpdateLayout();
            PositionNearTaskbar();
            Activate();
            _controller.RequestRefresh();

            DoubleAnimation fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140));
            BeginAnimation(OpacityProperty, fade);
        }

        public void HidePopover()
        {
            if (!IsVisible || _isClosing) return;
            _isClosing = true;
            _lastHiddenUtc = DateTime.UtcNow;
            Hide();
            _isClosing = false;
        }

        private void PositionNearTaskbar()
        {
            Rect work = SystemParameters.WorkArea;
            double winW = ActualWidth > 0 ? ActualWidth : 372;
            double winH = ActualHeight > 0 ? ActualHeight : 320;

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
