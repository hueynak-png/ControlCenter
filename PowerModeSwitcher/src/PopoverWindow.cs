using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using LittleTools.Shared;

namespace PowerModeSwitcher
{
    public class PopoverWindow : Window
    {
        private enum ViewKind
        {
            Main,
            Edit,
            Settings,
            AutoGame
        }

        private static readonly string[] AppleColorSwatches = new string[]
        {
            "#30D158", // Apple Green
            "#0A84FF", // Apple Blue
            "#FF9F0A", // Apple Orange
            "#FF375F", // Apple Pink/Red
            "#5E5CE6", // Apple Indigo
            "#BF5AF2", // Apple Purple
            "#40CBE0"  // Apple Teal
        };

        private static readonly string[] AppleIconKeys = new string[]
        {
            "home", "office", "sun", "gamepad", "moon", "spark"
        };

        private const double ShadowMargin = 20.0;
        private const double CardWidth = 348.0;

        private readonly TrayController _controller;
        private readonly Border _shellBorder;
        private readonly DropShadowEffect _shellShadow;
        private readonly TranslateTransform _slideTransform;
        private readonly ContentPresenter _contentHost;

        private ViewKind _currentView = ViewKind.Main;
        private PowerMode _editingOriginal;
        private PowerMode _editingDraft;
        private bool _batterySectionExpanded;
        private bool _confirmDeleteArmed;
        private bool _confirmResetArmed;
        private bool _confirmBiosArmed;
        private DateTime _lastHiddenUtc = DateTime.MinValue;

        public bool SuppressAutoHide { get; set; }

        public bool WasHiddenVeryRecently
        {
            get { return (DateTime.UtcNow - _lastHiddenUtc).TotalMilliseconds < 240; }
        }

        public PopoverWindow(TrayController controller)
        {
            _controller = controller;

            Title = "显示与待机";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Width = CardWidth + ShadowMargin * 2;
            SizeToContent = SizeToContent.Height;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            _slideTransform = new TranslateTransform(0, 0);
            _shellShadow = new DropShadowEffect
            {
                BlurRadius = 26,
                ShadowDepth = 8,
                Direction = 270,
                Color = Colors.Black,
                Opacity = 0.48
            };

            _contentHost = new ContentPresenter();

            _shellBorder = new Border();
            _shellBorder.Width = CardWidth;
            _shellBorder.Margin = new Thickness(ShadowMargin);
            _shellBorder.CornerRadius = new CornerRadius(20);
            _shellBorder.BorderThickness = new Thickness(1);
            _shellBorder.Effect = _shellShadow;
            _shellBorder.RenderTransform = _slideTransform;
            _shellBorder.Child = _contentHost;

            Content = _shellBorder;

            Deactivated += PopoverWindow_Deactivated;
            PreviewKeyDown += PopoverWindow_PreviewKeyDown;
            PreviewMouseUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.XButton1)
                {
                    e.Handled = true;
                    if (_currentView == ViewKind.AutoGame)
                    {
                        _currentView = ViewKind.Settings;
                        RenderCurrentView();
                    }
                    else if (_currentView != ViewKind.Main)
                    {
                        _currentView = ViewKind.Main;
                        RenderCurrentView();
                    }
                    else if (ControlCenterBridgeUtil.IsControlCenterAlive())
                    {
                        HidePopover();
                        ControlCenterBridgeUtil.ShowControlCenter();
                    }
                }
            };
            SizeChanged += delegate(object s, SizeChangedEventArgs e)
            {
                if (IsVisible) PositionNearTray();
            };
        }

        public void ShowPopover()
        {
            _currentView = ViewKind.Main;
            _confirmDeleteArmed = false;
            _confirmResetArmed = false;
            _confirmBiosArmed = false;
            RenderCurrentView();

            Opacity = 0;
            _slideTransform.Y = 10;

            Show();
            UpdateLayout();
            PositionNearTray();
            Activate();

            DoubleAnimation fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
            DoubleAnimation slide = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(190));
            slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };

            BeginAnimation(OpacityProperty, fade);
            _slideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        public void HidePopover()
        {
            if (!IsVisible) return;
            _lastHiddenUtc = DateTime.UtcNow;
            Hide();
        }

        public void RenderCurrentView()
        {
            bool isDark = ConfigStore.ResolveIsDark(_controller.Config.ThemePreference);
            ApplePalette palette = ApplePalette.Create(isDark);

            _shellBorder.Background = palette.ShellBackground;
            _shellBorder.BorderBrush = palette.ShellBorder;
            _shellShadow.Opacity = palette.ShadowOpacity;

            if (_currentView == ViewKind.Main)
            {
                _contentHost.Content = BuildMainView(palette);
            }
            else if (_currentView == ViewKind.Edit)
            {
                _contentHost.Content = BuildEditView(palette);
            }
            else if (_currentView == ViewKind.Settings)
            {
                _contentHost.Content = BuildSettingsView(palette);
            }
            else
            {
                _contentHost.Content = BuildAutoGameView(palette);
            }
        }

        public void OpenEditViewForDebug(string modeId)
        {
            PowerMode target = _controller.Config.Modes.Count > 0 ? _controller.Config.Modes[0] : null;
            for (int i = 0; i < _controller.Config.Modes.Count; i++)
            {
                if (_controller.Config.Modes[i].Id == modeId)
                {
                    target = _controller.Config.Modes[i];
                    break;
                }
            }
            if (target != null)
            {
                _editingOriginal = target;
                _editingDraft = target.Clone();
                _currentView = ViewKind.Edit;
                RenderCurrentView();
                UpdateLayout();
                PositionNearTray();
            }
        }

        public void OpenSettingsViewForDebug()
        {
            _currentView = ViewKind.Settings;
            RenderCurrentView();
            UpdateLayout();
            PositionNearTray();
        }

        public void OpenAutoGameViewForDebug()
        {
            _currentView = ViewKind.AutoGame;
            RenderCurrentView();
            UpdateLayout();
            PositionNearTray();
        }

        private void PositionNearTray()
        {
            Rect workArea = SystemParameters.WorkArea;
            double winW = CardWidth + ShadowMargin * 2;
            double winH = ActualHeight > 0 ? ActualHeight : 380;

            double left = workArea.Right - CardWidth - ShadowMargin - 12;
            double top = workArea.Bottom - winH + ShadowMargin - 12;

            int edge = PlatformUtil.GetTaskbarEdge();
            if (edge == 1) // Top
            {
                top = workArea.Top - ShadowMargin + 12;
            }
            else if (edge == 0) // Left
            {
                left = workArea.Left - ShadowMargin + 12;
                top = workArea.Bottom - winH + ShadowMargin - 12;
            }

            if (left < workArea.Left - ShadowMargin + 8) left = workArea.Left - ShadowMargin + 8;
            if (top < workArea.Top - ShadowMargin + 8) top = workArea.Top - ShadowMargin + 8;
            if (left + winW > workArea.Right + ShadowMargin) left = workArea.Right - winW + ShadowMargin - 8;

            Left = Math.Round(left);
            Top = Math.Round(top);
        }

        private void PopoverWindow_Deactivated(object sender, EventArgs e)
        {
            if (!SuppressAutoHide && IsVisible)
            {
                HidePopover();
            }
        }

        private void PopoverWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (_currentView == ViewKind.AutoGame)
                {
                    _currentView = ViewKind.Settings;
                    RenderCurrentView();
                }
                else if (_currentView != ViewKind.Main)
                {
                    _currentView = ViewKind.Main;
                    RenderCurrentView();
                }
                else
                {
                    HidePopover();
                }
            }
        }

        // ==================== VIEW 1: MAIN ====================
        private UIElement BuildMainView(ApplePalette palette)
        {
            PowerStateSnapshot snap = PowerManager.ReadCurrentState();
            PowerMode activeMode = _controller.FindMatchingMode(snap);

            StackPanel root = new StackPanel();

            // Header
            DockPanel header = new DockPanel();
            header.Margin = new Thickness(18, 16, 14, 14);

            StackPanel rightActions = new StackPanel();
            rightActions.Orientation = Orientation.Horizontal;
            rightActions.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(rightActions, Dock.Right);

            Border btnSleepScreen = AppleControls.CreateGhostIconButton(
                "sleep-screen", "立即熄屏", palette, delegate()
                {
                    HidePopover();
                    _controller.TurnOffScreenWithDelay();
                });
            btnSleepScreen.Margin = new Thickness(0, 0, 4, 0);
            rightActions.Children.Add(btnSleepScreen);

            Border btnSettings = AppleControls.CreateGhostIconButton(
                "sliders", "偏好设置", palette, delegate()
                {
                    _confirmResetArmed = false;
                    _confirmBiosArmed = false;
                    _currentView = ViewKind.Settings;
                    RenderCurrentView();
                });
            rightActions.Children.Add(btnSettings);
            header.Children.Add(rightActions);

            if (ControlCenterBridgeUtil.IsControlCenterAlive())
            {
                Border btnBackCc = AppleControls.CreateGhostIconButton("back", "返回控制中心", palette, delegate()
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
            TextBlock titleText = new TextBlock();
            titleText.Text = "显示与待机";
            titleText.FontFamily = AppleControls.AppleFont;
            titleText.FontSize = 15.5;
            titleText.FontWeight = FontWeights.SemiBold;
            titleText.Foreground = palette.TextPrimary;
            titleStack.Children.Add(titleText);

            StackPanel statusLine = new StackPanel();
            statusLine.Orientation = Orientation.Horizontal;
            statusLine.Margin = new Thickness(0, 3, 0, 0);

            Ellipse dot = new Ellipse();
            dot.Width = 6.5;
            dot.Height = 6.5;
            dot.Margin = new Thickness(0, 0, 6, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            dot.Fill = activeMode != null
                ? ApplePalette.FreezeBrush(activeMode.GetMediaColor())
                : palette.TextTertiary;
            statusLine.Children.Add(dot);

            string liveLine;
            if (_controller.Gaming.IsBoostActive)
            {
                int hz = _controller.Gaming.CurrentRefreshRateHz;
                string hzPart = hz > 0 ? (hz + "Hz · ") : "";
                if (_controller.Watcher != null && _controller.Watcher.IsAutoEngaged && !string.IsNullOrEmpty(_controller.Watcher.DetectedGameProcess))
                {
                    liveLine = "自动感应 " + _controller.Watcher.DetectedGameProcess + " · " + hzPart + "1ms";
                }
                else
                {
                    liveLine = snap.SchemeName + " · " + hzPart + "1ms · 免打扰";
                }
            }
            else
            {
                string dispText = snap.AcDisplayMinutes <= 0 ? "永不熄屏" : (PowerManager.FormatMinutes(snap.AcDisplayMinutes) + "熄屏");
                string sleepText = snap.AcSleepMinutes <= 0 ? "不睡眠" : (PowerManager.FormatMinutes(snap.AcSleepMinutes) + "睡眠");
                liveLine = dispText + " · " + sleepText;
            }

            TextBlock subText = new TextBlock();
            subText.Text = liveLine;
            subText.FontFamily = AppleControls.AppleFont;
            subText.FontSize = 11.5;
            subText.Foreground = palette.TextSecondary;
            subText.VerticalAlignment = VerticalAlignment.Center;
            statusLine.Children.Add(subText);

            titleStack.Children.Add(statusLine);
            header.Children.Add(titleStack);
            root.Children.Add(header);

            // Mode tiles list
            StackPanel listPanel = new StackPanel();
            listPanel.Margin = new Thickness(14, 0, 14, 12);

            List<PowerMode> modes = _controller.Config.Modes;
            for (int i = 0; i < modes.Count; i++)
            {
                PowerMode mode = modes[i];
                bool isActive = (activeMode != null && activeMode.Id == mode.Id);
                Border tile = BuildModeTile(mode, snap.HasBattery, isActive, palette);
                if (i < modes.Count - 1)
                {
                    tile.Margin = new Thickness(0, 0, 0, 8);
                }
                listPanel.Children.Add(tile);
            }

            if (modes.Count > 5)
            {
                ScrollViewer sv = new ScrollViewer();
                sv.MaxHeight = 360;
                sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                sv.Content = listPanel;
                root.Children.Add(sv);
            }
            else
            {
                root.Children.Add(listPanel);
            }

            // Hairline + minimalist footer
            root.Children.Add(AppleControls.CreateHairline(palette, new Thickness(16, 2, 16, 0)));

            DockPanel footer = new DockPanel();
            footer.Margin = new Thickness(14, 9, 16, 11);

            int watchedCount = _controller.Config.WatchedGameProcesses != null ? _controller.Config.WatchedGameProcesses.Count : 0;
            string rightFooterText = snap.SchemeName + "方案";
            if (_controller.Config.AutoGameSwitchEnabled && watchedCount > 0)
            {
                rightFooterText = snap.SchemeName + " · 监听 " + watchedCount + " 款游戏";
            }

            TextBlock schemeTag = new TextBlock();
            schemeTag.Text = rightFooterText;
            schemeTag.FontFamily = AppleControls.AppleFont;
            schemeTag.FontSize = 11;
            schemeTag.Foreground = palette.TextTertiary;
            schemeTag.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(schemeTag, Dock.Right);
            footer.Children.Add(schemeTag);

            Border addBtn = new Border();
            addBtn.CornerRadius = new CornerRadius(8);
            addBtn.Padding = new Thickness(8, 5, 10, 5);
            addBtn.Background = Brushes.Transparent;
            addBtn.Cursor = Cursors.Hand;
            addBtn.HorizontalAlignment = HorizontalAlignment.Left;

            StackPanel addContent = new StackPanel { Orientation = Orientation.Horizontal };
            UIElement plusIcon = VectorIcons.Create("plus", palette.TextSecondary, 13, 1.9);
            plusIcon.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 5, 0));
            addContent.Children.Add(plusIcon);

            TextBlock addLabel = new TextBlock();
            addLabel.Text = "新增模式";
            addLabel.FontFamily = AppleControls.AppleFont;
            addLabel.FontSize = 12;
            addLabel.Foreground = palette.TextSecondary;
            addLabel.VerticalAlignment = VerticalAlignment.Center;
            addContent.Children.Add(addLabel);
            addBtn.Child = addContent;

            addBtn.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                addBtn.Background = palette.GhostHover;
                addLabel.Foreground = palette.TextPrimary;
            };
            addBtn.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                addBtn.Background = Brushes.Transparent;
                addLabel.Foreground = palette.TextSecondary;
            };
            addBtn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                StartNewMode();
            };

            footer.Children.Add(addBtn);
            root.Children.Add(footer);

            return root;
        }

        private Border BuildModeTile(PowerMode mode, bool hasBattery, bool isActive, ApplePalette palette)
        {
            Color accent = mode.GetMediaColor();
            Brush accentBrush = ApplePalette.FreezeBrush(accent);
            Brush restBg = isActive ? palette.ActiveTileBackground(accent) : palette.CardBackground;
            Brush restBorder = isActive ? palette.ActiveTileBorder(accent) : palette.CardBorder;

            Border tile = new Border();
            tile.CornerRadius = new CornerRadius(14);
            tile.Background = restBg;
            tile.BorderBrush = restBorder;
            tile.BorderThickness = new Thickness(isActive ? 1.2 : 1.0);
            tile.Padding = new Thickness(12, 11, 14, 11);
            tile.Cursor = Cursors.Hand;

            DockPanel row = new DockPanel();

            Border badge = new Border();
            badge.Width = 36;
            badge.Height = 36;
            badge.CornerRadius = new CornerRadius(18);
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.VerticalAlignment = VerticalAlignment.Center;
            badge.Background = isActive ? accentBrush : palette.InactiveBadgeBackground(accent);
            badge.Child = VectorIcons.Create(
                mode.GetEffectiveIconKey(),
                isActive ? Brushes.White : accentBrush,
                18,
                1.8);
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);

            StackPanel rightZone = new StackPanel();
            rightZone.Orientation = Orientation.Horizontal;
            rightZone.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(rightZone, Dock.Right);

            Border editBtn = AppleControls.CreateGhostIconButton(
                "pencil", "编辑此模式", palette, delegate()
                {
                    StartEditMode(mode);
                }, 26, 13);
            editBtn.Opacity = 0;
            editBtn.Margin = new Thickness(0, 0, isActive ? 4 : 0, 0);
            rightZone.Children.Add(editBtn);

            if (isActive)
            {
                Border checkWrap = new Border();
                checkWrap.Width = 22;
                checkWrap.Height = 22;
                checkWrap.CornerRadius = new CornerRadius(11);
                checkWrap.Background = accentBrush;
                checkWrap.Child = VectorIcons.Create("check", Brushes.White, 12, 2.2);
                rightZone.Children.Add(checkWrap);
            }
            row.Children.Add(rightZone);

            StackPanel info = new StackPanel();
            info.VerticalAlignment = VerticalAlignment.Center;

            TextBlock nameTb = new TextBlock();
            nameTb.Text = mode.Name;
            nameTb.FontFamily = AppleControls.AppleFont;
            nameTb.FontSize = 13.5;
            nameTb.FontWeight = FontWeights.SemiBold;
            nameTb.Foreground = palette.TextPrimary;
            nameTb.TextTrimming = TextTrimming.CharacterEllipsis;
            info.Children.Add(nameTb);

            TextBlock subTb = new TextBlock();
            subTb.Text = mode.GetCompactSubtitle(hasBattery);
            subTb.FontFamily = AppleControls.AppleFont;
            subTb.FontSize = 11.5;
            subTb.Foreground = palette.TextSecondary;
            subTb.Margin = new Thickness(0, 2, 0, 0);
            subTb.TextTrimming = TextTrimming.CharacterEllipsis;
            info.Children.Add(subTb);

            row.Children.Add(info);
            tile.Child = row;

            tile.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                if (!isActive) tile.Background = palette.CardHoverBackground;
                editBtn.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(120)));
            };
            tile.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                tile.Background = restBg;
                editBtn.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(120)));
            };
            tile.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.Handled) return;
                _controller.SwitchToMode(mode, true);
                RenderCurrentView();
            };

            return tile;
        }

        // ==================== VIEW 2: EDIT / ADD ====================
        private void StartNewMode()
        {
            _editingOriginal = null;
            _editingDraft = new PowerMode
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = "",
                Description = "",
                IconKey = "spark",
                ColorHex = AppleColorSwatches[4],
                AcDisplayMinutes = 30,
                DcDisplayMinutes = 15,
                AcSleepMinutes = 0,
                DcSleepMinutes = 30,
                PowerPlanPreference = "balanced",
                GameBoost = false
            };
            _batterySectionExpanded = PowerManager.ReadCurrentState().HasBattery;
            _confirmDeleteArmed = false;
            _currentView = ViewKind.Edit;
            RenderCurrentView();
        }

        private void StartEditMode(PowerMode mode)
        {
            _editingOriginal = mode;
            _editingDraft = mode.Clone();
            _batterySectionExpanded = PowerManager.ReadCurrentState().HasBattery;
            _confirmDeleteArmed = false;
            _currentView = ViewKind.Edit;
            RenderCurrentView();
        }

        private UIElement BuildEditView(ApplePalette palette)
        {
            bool isEdit = (_editingOriginal != null);
            StackPanel root = new StackPanel();

            Grid nav = new Grid();
            nav.Margin = new Thickness(12, 13, 14, 10);

            Border backBtn = BuildNavBackButton(palette, delegate()
            {
                _currentView = ViewKind.Main;
                RenderCurrentView();
            });
            backBtn.HorizontalAlignment = HorizontalAlignment.Left;
            nav.Children.Add(backBtn);

            TextBlock title = new TextBlock();
            title.Text = isEdit ? "编辑模式" : "新增模式";
            title.FontFamily = AppleControls.AppleFont;
            title.FontSize = 14;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = palette.TextPrimary;
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.VerticalAlignment = VerticalAlignment.Center;
            nav.Children.Add(title);

            TextBlock saveBtn = new TextBlock();
            saveBtn.Text = "保存";
            saveBtn.FontFamily = AppleControls.AppleFont;
            saveBtn.FontSize = 13.5;
            saveBtn.FontWeight = FontWeights.SemiBold;
            saveBtn.Foreground = palette.AccentBlue;
            saveBtn.Cursor = Cursors.Hand;
            saveBtn.HorizontalAlignment = HorizontalAlignment.Right;
            saveBtn.VerticalAlignment = VerticalAlignment.Center;
            saveBtn.Padding = new Thickness(6, 4, 4, 4);
            nav.Children.Add(saveBtn);

            root.Children.Add(nav);

            StackPanel body = new StackPanel();
            body.Margin = new Thickness(14, 2, 14, 14);

            // Card 1: Name + Icon + Color
            StackPanel basicStack = new StackPanel();

            Grid nameWrap = new Grid();
            TextBlock placeholder = new TextBlock();
            placeholder.Text = "输入模式名称，例如：游戏模式";
            placeholder.FontFamily = AppleControls.AppleFont;
            placeholder.FontSize = 13.5;
            placeholder.Foreground = palette.TextTertiary;
            placeholder.VerticalAlignment = VerticalAlignment.Center;
            placeholder.IsHitTestVisible = false;
            placeholder.Visibility = string.IsNullOrEmpty(_editingDraft.Name) ? Visibility.Visible : Visibility.Collapsed;

            TextBox txtName = new TextBox();
            txtName.Text = _editingDraft.Name ?? "";
            txtName.FontFamily = AppleControls.AppleFont;
            txtName.FontSize = 13.5;
            txtName.FontWeight = FontWeights.Medium;
            txtName.Foreground = palette.TextPrimary;
            txtName.CaretBrush = palette.AccentBlue;
            txtName.Background = Brushes.Transparent;
            txtName.BorderThickness = new Thickness(0);
            txtName.Padding = new Thickness(0, 2, 0, 2);
            txtName.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                _editingDraft.Name = txtName.Text;
                placeholder.Visibility = string.IsNullOrEmpty(txtName.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            nameWrap.Children.Add(placeholder);
            nameWrap.Children.Add(txtName);
            basicStack.Children.Add(nameWrap);

            basicStack.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 9, 0, 9)));
            basicStack.Children.Add(BuildIconPickerRow(palette));
            basicStack.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 9, 0, 9)));
            basicStack.Children.Add(BuildColorPickerRow(palette));

            Border card1 = AppleControls.CreateCard(palette, basicStack, new Thickness(14, 11, 14, 11));
            card1.Margin = new Thickness(0, 0, 0, 10);
            body.Children.Add(card1);

            // Card 2: Performance & Game Boost
            StackPanel perfStack = new StackPanel();

            TextBlock planTitle = new TextBlock();
            planTitle.Text = "电源性能方案";
            planTitle.FontFamily = AppleControls.AppleFont;
            planTitle.FontSize = 12.5;
            planTitle.Foreground = palette.TextPrimary;
            planTitle.Margin = new Thickness(0, 0, 0, 7);
            perfStack.Children.Add(planTitle);

            string curPlan = _editingDraft.GetEffectivePlan();
            int planIdx = curPlan == "high" ? 1 : (curPlan == "ultimate" ? 2 : 0);
            perfStack.Children.Add(AppleControls.CreateSegmentedControl(
                new string[] { "平衡", "高性能", "卓越性能" },
                planIdx,
                palette,
                delegate(int idx)
                {
                    _editingDraft.PowerPlanPreference = idx == 1 ? "high" : (idx == 2 ? "ultimate" : "balanced");
                }));

            perfStack.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 11, 0, 10)));

            perfStack.Children.Add(BuildSwitchRow(
                "游戏性能增强",
                "1ms 计时 · 免打扰 · 240Hz 校验 · 防外设休眠",
                _editingDraft.GameBoost,
                palette,
                delegate(bool on)
                {
                    _editingDraft.GameBoost = on;
                }));

            perfStack.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 10, 0, 10)));

            perfStack.Children.Add(BuildSwitchRow(
                "显示器 FPS 预设",
                "自动切显示器至「第一人称射击」，退出还原",
                _editingDraft.MonitorFpsPreset,
                palette,
                delegate(bool on)
                {
                    _editingDraft.MonitorFpsPreset = on;
                }));

            perfStack.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 10, 0, 10)));

            perfStack.Children.Add(BuildSwitchRow(
                "锁定英文输入法",
                "进入锁定美式英文防误触，退出切回中文",
                _editingDraft.LockEnglishIme,
                palette,
                delegate(bool on)
                {
                    _editingDraft.LockEnglishIme = on;
                }));

            Border cardPerf = AppleControls.CreateCard(palette, perfStack, new Thickness(14, 11, 14, 11));
            cardPerf.Margin = new Thickness(0, 0, 0, 10);
            body.Children.Add(cardPerf);

            // Card 3: Display & Sleep Timeouts
            StackPanel acStack = new StackPanel();
            acStack.Children.Add(DurationControls.CreateDurationSelector(
                "熄屏时间",
                _editingDraft.AcDisplayMinutes,
                new int[] { 0, 5, 15, 30, 60 },
                new string[] { "从不", "5分", "15分", "30分", "1时" },
                palette,
                delegate(int v) { _editingDraft.AcDisplayMinutes = v; }));

            acStack.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 11, 0, 11)));

            acStack.Children.Add(DurationControls.CreateDurationSelector(
                "进入睡眠",
                _editingDraft.AcSleepMinutes,
                new int[] { 0, 15, 30, 60, 120 },
                new string[] { "从不", "15分", "30分", "1时", "2时" },
                palette,
                delegate(int v) { _editingDraft.AcSleepMinutes = v; }));

            Border card2 = AppleControls.CreateCard(palette, acStack, new Thickness(14, 11, 14, 11));
            card2.Margin = new Thickness(0, 0, 0, 10);
            body.Children.Add(card2);

            // Card 4: Collapsible Battery Settings
            StackPanel dcCardContent = new StackPanel();
            DockPanel dcHeader = new DockPanel { Cursor = Cursors.Hand };

            TextBlock dcChevron = new TextBlock();
            dcChevron.Text = _batterySectionExpanded ? "收起" : "展开";
            dcChevron.FontFamily = AppleControls.AppleFont;
            dcChevron.FontSize = 11.5;
            dcChevron.Foreground = palette.AccentBlue;
            dcChevron.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(dcChevron, Dock.Right);
            dcHeader.Children.Add(dcChevron);

            TextBlock dcTitle = new TextBlock();
            dcTitle.Text = "使用电池设置";
            dcTitle.FontFamily = AppleControls.AppleFont;
            dcTitle.FontSize = 12.5;
            dcTitle.Foreground = palette.TextSecondary;
            dcHeader.Children.Add(dcTitle);

            dcHeader.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _batterySectionExpanded = !_batterySectionExpanded;
                RenderCurrentView();
            };
            dcCardContent.Children.Add(dcHeader);

            if (_batterySectionExpanded)
            {
                dcCardContent.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 10, 0, 10)));
                dcCardContent.Children.Add(DurationControls.CreateDurationSelector(
                    "电池熄屏",
                    _editingDraft.DcDisplayMinutes,
                    new int[] { 0, 3, 5, 15, 30 },
                    new string[] { "从不", "3分", "5分", "15分", "30分" },
                    palette,
                    delegate(int v) { _editingDraft.DcDisplayMinutes = v; }));

                dcCardContent.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 11, 0, 11)));

                dcCardContent.Children.Add(DurationControls.CreateDurationSelector(
                    "电池睡眠",
                    _editingDraft.DcSleepMinutes,
                    new int[] { 0, 10, 15, 30, 60 },
                    new string[] { "从不", "10分", "15分", "30分", "1时" },
                    palette,
                    delegate(int v) { _editingDraft.DcSleepMinutes = v; }));
            }

            Border card3 = AppleControls.CreateCard(palette, dcCardContent, new Thickness(14, 10, 14, 10));
            card3.Margin = new Thickness(0, 0, 0, 10);
            body.Children.Add(card3);

            // Delete Card
            if (isEdit && _controller.Config.Modes.Count > 1)
            {
                TextBlock delText = new TextBlock();
                delText.Text = _confirmDeleteArmed ? "再次点击确认删除" : "删除此模式";
                delText.FontFamily = AppleControls.AppleFont;
                delText.FontSize = 13;
                delText.FontWeight = _confirmDeleteArmed ? FontWeights.SemiBold : FontWeights.Normal;
                delText.Foreground = palette.AccentRed;
                delText.HorizontalAlignment = HorizontalAlignment.Center;

                Border delCard = AppleControls.CreateCard(palette, delText, new Thickness(14, 10, 14, 10));
                delCard.Cursor = Cursors.Hand;
                delCard.MouseEnter += delegate(object s, MouseEventArgs e) { delCard.Background = palette.CardHoverBackground; };
                delCard.MouseLeave += delegate(object s, MouseEventArgs e) { delCard.Background = palette.CardBackground; };
                delCard.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    if (!_confirmDeleteArmed)
                    {
                        _confirmDeleteArmed = true;
                        delText.Text = "再次点击确认删除";
                        delText.FontWeight = FontWeights.SemiBold;
                    }
                    else
                    {
                        _controller.Config.Modes.Remove(_editingOriginal);
                        _controller.SaveAndRefreshTray();
                        _currentView = ViewKind.Main;
                        RenderCurrentView();
                    }
                };
                body.Children.Add(delCard);
            }

            saveBtn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                string cleanName = (_editingDraft.Name ?? "").Trim();
                if (cleanName.Length == 0)
                {
                    txtName.Focus();
                    placeholder.Foreground = palette.AccentRed;
                    placeholder.Text = "请输入模式名称";
                    return;
                }
                _editingDraft.Name = cleanName;

                if (isEdit)
                {
                    int idx = _controller.Config.Modes.IndexOf(_editingOriginal);
                    if (idx >= 0)
                    {
                        PowerStateSnapshot snap = PowerManager.ReadCurrentState();
                        bool wasActive = string.Equals(_controller.Config.LastAppliedModeId, _editingOriginal.Id, StringComparison.OrdinalIgnoreCase)
                            || _editingOriginal.Matches(snap);
                        _controller.Config.Modes[idx] = _editingDraft;
                        _controller.SaveAndRefreshTray();
                        if (wasActive)
                        {
                            _controller.SwitchToMode(_editingDraft, false);
                        }
                    }
                }
                else
                {
                    _controller.Config.Modes.Add(_editingDraft);
                    _controller.SaveAndRefreshTray();
                }

                _currentView = ViewKind.Main;
                RenderCurrentView();
            };

            ScrollViewer scroll = new ScrollViewer();
            scroll.MaxHeight = 730;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.Content = body;
            root.Children.Add(scroll);
            return root;
        }

        private UIElement BuildIconPickerRow(ApplePalette palette)
        {
            DockPanel row = new DockPanel();

            TextBlock lbl = new TextBlock();
            lbl.Text = "图标";
            lbl.FontFamily = AppleControls.AppleFont;
            lbl.FontSize = 12.5;
            lbl.Foreground = palette.TextSecondary;
            lbl.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(lbl, Dock.Left);
            row.Children.Add(lbl);

            StackPanel icons = new StackPanel();
            icons.Orientation = Orientation.Horizontal;
            icons.HorizontalAlignment = HorizontalAlignment.Right;

            string currentKey = _editingDraft.GetEffectiveIconKey();
            Brush accentBrush = ApplePalette.FreezeBrush(_editingDraft.GetMediaColor());

            for (int i = 0; i < AppleIconKeys.Length; i++)
            {
                string key = AppleIconKeys[i];
                bool selected = string.Equals(key, currentKey, StringComparison.OrdinalIgnoreCase);

                Border b = new Border();
                b.Width = 28;
                b.Height = 28;
                b.CornerRadius = new CornerRadius(14);
                b.Margin = new Thickness(5, 0, 0, 0);
                b.Cursor = Cursors.Hand;
                b.Background = selected ? accentBrush : palette.SegmentTrack;
                b.Child = VectorIcons.Create(key, selected ? Brushes.White : palette.TextSecondary, 14.5, 1.8);
                b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    _editingDraft.IconKey = key;
                    RenderCurrentView();
                };
                icons.Children.Add(b);
            }

            row.Children.Add(icons);
            return row;
        }

        private UIElement BuildColorPickerRow(ApplePalette palette)
        {
            DockPanel row = new DockPanel();

            TextBlock lbl = new TextBlock();
            lbl.Text = "颜色";
            lbl.FontFamily = AppleControls.AppleFont;
            lbl.FontSize = 12.5;
            lbl.Foreground = palette.TextSecondary;
            lbl.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(lbl, Dock.Left);
            row.Children.Add(lbl);

            StackPanel dots = new StackPanel();
            dots.Orientation = Orientation.Horizontal;
            dots.HorizontalAlignment = HorizontalAlignment.Right;

            for (int i = 0; i < AppleColorSwatches.Length; i++)
            {
                string hex = AppleColorSwatches[i];
                bool selected = string.Equals(hex, _editingDraft.ColorHex, StringComparison.OrdinalIgnoreCase);
                System.Drawing.Color dc = System.Drawing.ColorTranslator.FromHtml(hex);
                Color mc = Color.FromRgb(dc.R, dc.G, dc.B);

                Border ring = new Border();
                ring.Width = 24;
                ring.Height = 24;
                ring.CornerRadius = new CornerRadius(12);
                ring.Margin = new Thickness(5, 0, 0, 0);
                ring.Cursor = Cursors.Hand;
                ring.BorderThickness = new Thickness(selected ? 2 : 0);
                ring.BorderBrush = selected ? palette.TextPrimary : Brushes.Transparent;
                ring.Padding = new Thickness(2);

                Ellipse dot = new Ellipse();
                dot.Fill = ApplePalette.FreezeBrush(mc);
                ring.Child = dot;

                ring.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    _editingDraft.ColorHex = hex;
                    RenderCurrentView();
                };
                dots.Children.Add(ring);
            }

            row.Children.Add(dots);
            return row;
        }

        // ==================== VIEW 3: PREFERENCES ====================
        private UIElement BuildSettingsView(ApplePalette palette)
        {
            StackPanel root = new StackPanel();

            Grid nav = new Grid();
            nav.Margin = new Thickness(12, 13, 14, 10);

            Border backBtn = BuildNavBackButton(palette, delegate()
            {
                _currentView = ViewKind.Main;
                RenderCurrentView();
            });
            backBtn.HorizontalAlignment = HorizontalAlignment.Left;
            nav.Children.Add(backBtn);

            TextBlock title = new TextBlock();
            title.Text = "偏好设置";
            title.FontFamily = AppleControls.AppleFont;
            title.FontSize = 14;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = palette.TextPrimary;
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.VerticalAlignment = VerticalAlignment.Center;
            nav.Children.Add(title);

            root.Children.Add(nav);

            StackPanel body = new StackPanel();
            body.Margin = new Thickness(14, 2, 14, 14);

            // Auto-Game entry card
            DockPanel autoRow = new DockPanel { Cursor = Cursors.Hand };

            StackPanel autoRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(autoRight, Dock.Right);

            int gameCount = _controller.Config.WatchedGameProcesses != null ? _controller.Config.WatchedGameProcesses.Count : 0;
            TextBlock autoStatus = new TextBlock();
            autoStatus.Text = _controller.Config.AutoGameSwitchEnabled
                ? (gameCount > 0 ? ("已监听 " + gameCount + " 款") : "未添加游戏")
                : "已关闭";
            autoStatus.FontFamily = AppleControls.AppleFont;
            autoStatus.FontSize = 12;
            autoStatus.Foreground = palette.TextSecondary;
            autoStatus.VerticalAlignment = VerticalAlignment.Center;
            autoStatus.Margin = new Thickness(0, 0, 4, 0);
            autoRight.Children.Add(autoStatus);
            autoRight.Children.Add(VectorIcons.Create("chevron-right", palette.TextTertiary, 14, 1.9));
            autoRow.Children.Add(autoRight);

            StackPanel autoLeft = new StackPanel();
            TextBlock autoTitle = new TextBlock();
            autoTitle.Text = "游戏自动感应";
            autoTitle.FontFamily = AppleControls.AppleFont;
            autoTitle.FontSize = 13;
            autoTitle.FontWeight = FontWeights.Medium;
            autoTitle.Foreground = palette.TextPrimary;
            autoLeft.Children.Add(autoTitle);

            TextBlock autoSub = new TextBlock();
            autoSub.Text = "启动指定游戏自动满血，退出自动还原";
            autoSub.FontFamily = AppleControls.AppleFont;
            autoSub.FontSize = 11;
            autoSub.Foreground = palette.TextSecondary;
            autoSub.Margin = new Thickness(0, 2, 0, 0);
            autoLeft.Children.Add(autoSub);
            autoRow.Children.Add(autoLeft);

            Border autoCard = AppleControls.CreateCard(palette, autoRow, new Thickness(14, 12, 12, 12));
            autoCard.Margin = new Thickness(0, 0, 0, 10);
            autoCard.Cursor = Cursors.Hand;
            autoCard.MouseEnter += delegate(object s, MouseEventArgs e) { autoCard.Background = palette.CardHoverBackground; };
            autoCard.MouseLeave += delegate(object s, MouseEventArgs e) { autoCard.Background = palette.CardBackground; };
            autoCard.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _currentView = ViewKind.AutoGame;
                RenderCurrentView();
            };
            body.Children.Add(autoCard);

            // General toggles + Theme
            StackPanel g1 = new StackPanel();

            g1.Children.Add(BuildSwitchRow(
                "开机自动启动",
                "登录 Windows 时静默驻留托盘",
                ConfigStore.IsAutoStartEnabled(),
                palette,
                delegate(bool on)
                {
                    try { ConfigStore.SetAutoStart(on); } catch { }
                }));

            g1.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 11, 0, 11)));

            g1.Children.Add(BuildSwitchRow(
                "切换时通知提醒",
                "切换模式后在系统角落轻提示",
                _controller.Config.ShowNotifications,
                palette,
                delegate(bool on)
                {
                    _controller.Config.ShowNotifications = on;
                    _controller.SaveConfigThreadSafe();
                }));

            g1.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 11, 0, 11)));

            g1.Children.Add(BuildSwitchRow(
                "全局快捷键",
                "Ctrl+Alt+G 切游戏模式 · Ctrl+Alt+L 立即熄屏",
                _controller.Config.GlobalHotkeysEnabled,
                palette,
                delegate(bool on)
                {
                    _controller.Config.GlobalHotkeysEnabled = on;
                    _controller.SaveConfigThreadSafe();
                    _controller.UpdateHotkeys();
                }));

            g1.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 11, 0, 11)));

            // Win key triple-tap guard
            StackPanel winGuardStack = new StackPanel();
            TextBlock winGuardTitle = new TextBlock();
            winGuardTitle.Text = "Win 键防误触";
            winGuardTitle.FontFamily = AppleControls.AppleFont;
            winGuardTitle.FontSize = 13;
            winGuardTitle.Foreground = palette.TextPrimary;
            winGuardStack.Children.Add(winGuardTitle);

            TextBlock winGuardSub = new TextBlock();
            winGuardSub.Text = "拦截单次误按，连续三击 Win 打开开始菜单";
            winGuardSub.FontFamily = AppleControls.AppleFont;
            winGuardSub.FontSize = 11;
            winGuardSub.Foreground = palette.TextSecondary;
            winGuardSub.Margin = new Thickness(0, 2, 0, 8);
            winGuardStack.Children.Add(winGuardSub);

            string wgMode = _controller.Config.WinKeyGuardMode ?? "always";
            int wgIdx = wgMode == "off" ? 0 : (wgMode == "game" ? 1 : 2);
            winGuardStack.Children.Add(AppleControls.CreateSegmentedControl(
                new string[] { "关闭", "仅游戏", "全局" },
                wgIdx,
                palette,
                delegate(int idx)
                {
                    _controller.Config.WinKeyGuardMode = idx == 0 ? "off" : (idx == 1 ? "game" : "always");
                    ConfigStore.Save(_controller.Config);
                    _controller.UpdateWinKeyGuard();
                }));
            g1.Children.Add(winGuardStack);

            g1.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 11, 0, 11)));

            StackPanel themeStack = new StackPanel();
            TextBlock themeLabel = new TextBlock();
            themeLabel.Text = "外观主题";
            themeLabel.FontFamily = AppleControls.AppleFont;
            themeLabel.FontSize = 13;
            themeLabel.Foreground = palette.TextPrimary;
            themeLabel.Margin = new Thickness(0, 0, 0, 8);
            themeStack.Children.Add(themeLabel);

            string pref = _controller.Config.ThemePreference ?? "auto";
            int themeIdx = pref == "light" ? 1 : (pref == "dark" ? 2 : 0);
            themeStack.Children.Add(AppleControls.CreateSegmentedControl(
                new string[] { "跟随系统", "浅色", "深色" },
                themeIdx,
                palette,
                delegate(int idx)
                {
                    _controller.Config.ThemePreference = idx == 1 ? "light" : (idx == 2 ? "dark" : "auto");
                    ConfigStore.Save(_controller.Config);
                    RenderCurrentView();
                }));
            g1.Children.Add(themeStack);

            Border card1 = AppleControls.CreateCard(palette, g1, new Thickness(14, 12, 14, 12));
            card1.Margin = new Thickness(0, 0, 0, 10);
            body.Children.Add(card1);

            // Reboot to BIOS + Reset + Quit
            StackPanel g2 = new StackPanel();

            Border biosRow = new Border { Background = Brushes.Transparent, Padding = new Thickness(0, 2, 0, 2), Cursor = Cursors.Hand };
            TextBlock biosText = new TextBlock();
            biosText.Text = _confirmBiosArmed ? "再次点击确认立即重启进入 BIOS" : "重启进入 BIOS（UEFI）";
            biosText.FontFamily = AppleControls.AppleFont;
            biosText.FontSize = 13;
            biosText.Foreground = _confirmBiosArmed ? ApplePalette.FreezeBrush(Color.FromRgb(255, 159, 10)) : palette.TextPrimary;
            biosText.HorizontalAlignment = HorizontalAlignment.Center;
            biosRow.Child = biosText;

            biosRow.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (!_confirmBiosArmed)
                {
                    _confirmBiosArmed = true;
                    biosText.Text = "再次点击确认立即重启进入 BIOS";
                    biosText.Foreground = ApplePalette.FreezeBrush(Color.FromRgb(255, 159, 10));
                    biosText.FontWeight = FontWeights.SemiBold;
                }
                else
                {
                    _confirmBiosArmed = false;
                    bool prevSuppress = SuppressAutoHide;
                    SuppressAutoHide = true;
                    biosText.Text = "正在请求重启...";
                    biosText.Foreground = palette.TextSecondary;
                    biosText.FontWeight = FontWeights.Normal;
                    ThreadPool.QueueUserWorkItem(delegate(object state)
                    {
                        bool cancelled;
                        string err = PowerManager.RebootToBios(out cancelled);
                        Dispatcher.BeginInvoke(new Action(delegate()
                        {
                            SuppressAutoHide = prevSuppress;
                            if (cancelled)
                            {
                                biosText.Text = "重启进入 BIOS（UEFI）";
                                biosText.Foreground = palette.TextPrimary;
                                biosText.FontWeight = FontWeights.Normal;
                            }
                            else if (!string.IsNullOrEmpty(err))
                            {
                                biosText.Text = err;
                                biosText.Foreground = palette.AccentRed;
                                biosText.FontWeight = FontWeights.Normal;
                            }
                        }));
                    });
                }
            };
            g2.Children.Add(biosRow);

            g2.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 10, 0, 10)));

            Border resetRow = new Border { Background = Brushes.Transparent, Padding = new Thickness(0, 2, 0, 2), Cursor = Cursors.Hand };
            TextBlock resetText = new TextBlock();
            resetText.Text = _confirmResetArmed ? "再次点击确认恢复默认预设" : "恢复默认预设";
            resetText.FontFamily = AppleControls.AppleFont;
            resetText.FontSize = 13;
            resetText.Foreground = _confirmResetArmed ? palette.AccentBlue : palette.TextPrimary;
            resetText.HorizontalAlignment = HorizontalAlignment.Center;
            resetRow.Child = resetText;

            resetRow.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (!_confirmResetArmed)
                {
                    _confirmResetArmed = true;
                    resetText.Text = "再次点击确认恢复默认预设";
                    resetText.Foreground = palette.AccentBlue;
                    resetText.FontWeight = FontWeights.SemiBold;
                }
                else
                {
                    _controller.Config.Modes = ConfigStore.CreateDefaultModes();
                    _controller.SaveAndRefreshTray();
                    _confirmResetArmed = false;
                    _currentView = ViewKind.Main;
                    RenderCurrentView();
                }
            };
            g2.Children.Add(resetRow);

            g2.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 10, 0, 10)));

            Border exitRow = new Border { Background = Brushes.Transparent, Padding = new Thickness(0, 2, 0, 2), Cursor = Cursors.Hand };
            TextBlock exitText = new TextBlock();
            exitText.Text = "退出程序";
            exitText.FontFamily = AppleControls.AppleFont;
            exitText.FontSize = 13;
            exitText.Foreground = palette.AccentRed;
            exitText.HorizontalAlignment = HorizontalAlignment.Center;
            exitRow.Child = exitText;
            exitRow.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _controller.ExitApplication();
            };
            g2.Children.Add(exitRow);

            Border card2 = AppleControls.CreateCard(palette, g2, new Thickness(14, 10, 14, 10));
            body.Children.Add(card2);

            root.Children.Add(body);
            return root;
        }

        // ==================== VIEW 4: AUTO GAME WATCHER ====================
        private UIElement BuildAutoGameView(ApplePalette palette)
        {
            StackPanel root = new StackPanel();

            Grid nav = new Grid();
            nav.Margin = new Thickness(12, 13, 14, 10);

            Border backBtn = BuildNavBackButton(palette, delegate()
            {
                _currentView = ViewKind.Settings;
                RenderCurrentView();
            });
            backBtn.HorizontalAlignment = HorizontalAlignment.Left;
            nav.Children.Add(backBtn);

            TextBlock title = new TextBlock();
            title.Text = "游戏自动感应";
            title.FontFamily = AppleControls.AppleFont;
            title.FontSize = 14;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = palette.TextPrimary;
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.VerticalAlignment = VerticalAlignment.Center;
            nav.Children.Add(title);

            root.Children.Add(nav);

            StackPanel body = new StackPanel();
            body.Margin = new Thickness(14, 2, 14, 14);

            // Card 1: Enable Toggle
            Border cardToggle = AppleControls.CreateCard(palette, BuildSwitchRow(
                "启动游戏自动切换",
                "检测到下列游戏时自动进游戏模式，关闭后还原",
                _controller.Config.AutoGameSwitchEnabled,
                palette,
                delegate(bool on)
                {
                    _controller.Config.AutoGameSwitchEnabled = on;
                    ConfigStore.Save(_controller.Config);
                }), new Thickness(14, 12, 14, 12));
            cardToggle.Margin = new Thickness(0, 0, 0, 10);
            body.Children.Add(cardToggle);

            // Card 2: Watched list + manual add
            StackPanel listStack = new StackPanel();

            DockPanel inputRow = new DockPanel();
            Border btnAdd = new Border();
            btnAdd.CornerRadius = new CornerRadius(8);
            btnAdd.Background = palette.AccentBlue;
            btnAdd.Padding = new Thickness(12, 5, 12, 5);
            btnAdd.Margin = new Thickness(8, 0, 0, 0);
            btnAdd.Cursor = Cursors.Hand;
            TextBlock btnAddText = new TextBlock();
            btnAddText.Text = "添加";
            btnAddText.FontFamily = AppleControls.AppleFont;
            btnAddText.FontSize = 12;
            btnAddText.FontWeight = FontWeights.SemiBold;
            btnAddText.Foreground = Brushes.White;
            btnAdd.Child = btnAddText;
            DockPanel.SetDock(btnAdd, Dock.Right);
            inputRow.Children.Add(btnAdd);

            Border inputBox = new Border();
            inputBox.CornerRadius = new CornerRadius(8);
            inputBox.Background = palette.InputBackground;
            inputBox.BorderBrush = palette.CardBorder;
            inputBox.BorderThickness = new Thickness(1);
            inputBox.Padding = new Thickness(9, 5, 9, 5);

            Grid inputWrap = new Grid();
            TextBlock ph = new TextBlock();
            ph.Text = "输入进程名，如 cs2、GenshinImpact";
            ph.FontFamily = AppleControls.AppleFont;
            ph.FontSize = 12;
            ph.Foreground = palette.TextTertiary;
            ph.VerticalAlignment = VerticalAlignment.Center;
            ph.IsHitTestVisible = false;

            TextBox txtProc = new TextBox();
            txtProc.FontFamily = AppleControls.AppleFont;
            txtProc.FontSize = 12;
            txtProc.Foreground = palette.TextPrimary;
            txtProc.CaretBrush = palette.AccentBlue;
            txtProc.Background = Brushes.Transparent;
            txtProc.BorderThickness = new Thickness(0);
            txtProc.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                ph.Visibility = string.IsNullOrEmpty(txtProc.Text) ? Visibility.Visible : Visibility.Collapsed;
            };

            Action addFromInput = delegate()
            {
                string norm = ConfigStore.NormalizeProcessName(txtProc.Text);
                if (norm.Length == 0) return;
                AddWatchedProcess(norm);
            };
            txtProc.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; addFromInput(); }
            };
            btnAdd.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                addFromInput();
            };

            inputWrap.Children.Add(ph);
            inputWrap.Children.Add(txtProc);
            inputBox.Child = inputWrap;
            inputRow.Children.Add(inputBox);
            listStack.Children.Add(inputRow);

            listStack.Children.Add(AppleControls.CreateHairline(palette, new Thickness(0, 10, 0, 10)));

            List<string> watched = _controller.Config.WatchedGameProcesses ?? new List<string>();
            if (watched.Count == 0)
            {
                TextBlock empty = new TextBlock();
                empty.Text = "暂未添加监听游戏，可在下方从运行中的窗口一键添加";
                empty.FontFamily = AppleControls.AppleFont;
                empty.FontSize = 11.5;
                empty.Foreground = palette.TextTertiary;
                empty.TextWrapping = TextWrapping.Wrap;
                listStack.Children.Add(empty);
            }
            else
            {
                WrapPanel chips = new WrapPanel();
                for (int i = 0; i < watched.Count; i++)
                {
                    string procName = watched[i];
                    chips.Children.Add(BuildWatchedChip(procName, palette));
                }
                listStack.Children.Add(chips);
            }

            Border cardList = AppleControls.CreateCard(palette, listStack, new Thickness(14, 12, 14, 10));
            cardList.Margin = new Thickness(0, 0, 0, 10);
            body.Children.Add(cardList);

            // Card 3: Quick pick from currently running windowed apps
            StackPanel runStack = new StackPanel();
            DockPanel runHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };

            TextBlock refreshLink = new TextBlock();
            refreshLink.Text = "刷新";
            refreshLink.FontFamily = AppleControls.AppleFont;
            refreshLink.FontSize = 11.5;
            refreshLink.Foreground = palette.AccentBlue;
            refreshLink.Cursor = Cursors.Hand;
            refreshLink.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                RenderCurrentView();
            };
            DockPanel.SetDock(refreshLink, Dock.Right);
            runHeader.Children.Add(refreshLink);

            TextBlock runTitle = new TextBlock();
            runTitle.Text = "当前运行窗口 · 点击添加";
            runTitle.FontFamily = AppleControls.AppleFont;
            runTitle.FontSize = 12;
            runTitle.Foreground = palette.TextSecondary;
            runHeader.Children.Add(runTitle);
            runStack.Children.Add(runHeader);

            List<string> running = GameWatcher.GetRunningWindowedProcessNames();
            WrapPanel runChips = new WrapPanel();
            int shown = 0;
            for (int i = 0; i < running.Count && shown < 10; i++)
            {
                string proc = running[i];
                if (IsAlreadyWatched(proc)) continue;
                runChips.Children.Add(BuildQuickAddChip(proc, palette));
                shown++;
            }

            if (shown == 0)
            {
                TextBlock none = new TextBlock();
                none.Text = "打开游戏后点右上角「刷新」，即可一键添加到监听列表";
                none.FontFamily = AppleControls.AppleFont;
                none.FontSize = 11.5;
                none.Foreground = palette.TextTertiary;
                none.TextWrapping = TextWrapping.Wrap;
                runStack.Children.Add(none);
            }
            else
            {
                runStack.Children.Add(runChips);
            }

            Border cardRunning = AppleControls.CreateCard(palette, runStack, new Thickness(14, 11, 14, 9));
            body.Children.Add(cardRunning);

            root.Children.Add(body);
            return root;
        }

        private bool IsAlreadyWatched(string procName)
        {
            List<string> watched = _controller.Config.WatchedGameProcesses;
            if (watched == null) return false;
            for (int i = 0; i < watched.Count; i++)
            {
                if (string.Equals(watched[i], procName, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void AddWatchedProcess(string procName)
        {
            if (_controller.Config.WatchedGameProcesses == null)
            {
                _controller.Config.WatchedGameProcesses = new List<string>();
            }
            if (!IsAlreadyWatched(procName))
            {
                _controller.Config.WatchedGameProcesses.Add(procName);
                _controller.SaveConfigThreadSafe();
            }
            RenderCurrentView();
        }

        private Border BuildWatchedChip(string procName, ApplePalette palette)
        {
            Color pink = Color.FromRgb(255, 55, 95);
            Border chip = new Border();
            chip.CornerRadius = new CornerRadius(11);
            chip.Background = palette.InactiveBadgeBackground(pink);
            chip.Padding = new Thickness(9, 4, 7, 4);
            chip.Margin = new Thickness(0, 0, 6, 6);
            chip.Cursor = Cursors.Hand;
            chip.ToolTip = "点击移除 " + procName;

            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock tb = new TextBlock();
            tb.Text = procName;
            tb.FontFamily = AppleControls.AppleFont;
            tb.FontSize = 11.5;
            tb.FontWeight = FontWeights.Medium;
            tb.Foreground = palette.TextPrimary;
            tb.Margin = new Thickness(0, 0, 5, 0);
            sp.Children.Add(tb);

            UIElement xIcon = VectorIcons.Create("close", palette.TextSecondary, 10, 2.0);
            xIcon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            sp.Children.Add(xIcon);

            chip.Child = sp;
            chip.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _controller.Config.WatchedGameProcesses.Remove(procName);
                _controller.SaveConfigThreadSafe();
                RenderCurrentView();
            };
            return chip;
        }

        private Border BuildQuickAddChip(string procName, ApplePalette palette)
        {
            Border chip = new Border();
            chip.CornerRadius = new CornerRadius(11);
            chip.Background = palette.SegmentTrack;
            chip.Padding = new Thickness(9, 4, 9, 4);
            chip.Margin = new Thickness(0, 0, 6, 6);
            chip.Cursor = Cursors.Hand;

            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
            UIElement plus = VectorIcons.Create("plus", palette.AccentBlue, 10, 2.2);
            plus.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            plus.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 4, 0));
            sp.Children.Add(plus);

            TextBlock tb = new TextBlock();
            tb.Text = procName;
            tb.FontFamily = AppleControls.AppleFont;
            tb.FontSize = 11.5;
            tb.Foreground = palette.TextSecondary;
            sp.Children.Add(tb);

            chip.Child = sp;
            chip.MouseEnter += delegate(object s, MouseEventArgs e)
            {
                chip.Background = palette.GhostHover;
                tb.Foreground = palette.TextPrimary;
            };
            chip.MouseLeave += delegate(object s, MouseEventArgs e)
            {
                chip.Background = palette.SegmentTrack;
                tb.Foreground = palette.TextSecondary;
            };
            chip.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                AddWatchedProcess(procName);
            };
            return chip;
        }

        private DockPanel BuildSwitchRow(
            string title,
            string subtitle,
            bool initial,
            ApplePalette palette,
            Action<bool> onChanged)
        {
            DockPanel row = new DockPanel();

            Border sw = AppleControls.CreateAppleSwitch(initial, palette, onChanged);
            sw.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);

            StackPanel textStack = new StackPanel();
            textStack.Margin = new Thickness(0, 0, 12, 0);

            TextBlock t = new TextBlock();
            t.Text = title;
            t.FontFamily = AppleControls.AppleFont;
            t.FontSize = 13;
            t.Foreground = palette.TextPrimary;
            textStack.Children.Add(t);

            TextBlock s = new TextBlock();
            s.Text = subtitle;
            s.FontFamily = AppleControls.AppleFont;
            s.FontSize = 11;
            s.Foreground = palette.TextSecondary;
            s.Margin = new Thickness(0, 2, 0, 0);
            textStack.Children.Add(s);

            row.Children.Add(textStack);
            return row;
        }

        private Border BuildNavBackButton(ApplePalette palette, Action onBack)
        {
            Border btn = new Border();
            btn.CornerRadius = new CornerRadius(8);
            btn.Padding = new Thickness(4, 4, 8, 4);
            btn.Background = Brushes.Transparent;
            btn.Cursor = Cursors.Hand;

            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
            UIElement icon = VectorIcons.Create("back", palette.AccentBlue, 15, 2.0);
            icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            sp.Children.Add(icon);

            TextBlock tb = new TextBlock();
            tb.Text = "返回";
            tb.FontFamily = AppleControls.AppleFont;
            tb.FontSize = 13;
            tb.Foreground = palette.AccentBlue;
            tb.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(tb);

            btn.Child = sp;
            btn.MouseEnter += delegate(object s, MouseEventArgs e) { btn.Background = palette.GhostHover; };
            btn.MouseLeave += delegate(object s, MouseEventArgs e) { btn.Background = Brushes.Transparent; };
            btn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (onBack != null) onBack();
            };
            return btn;
        }
    }
}
