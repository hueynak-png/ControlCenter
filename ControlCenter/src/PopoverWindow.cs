using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using LittleTools.Shared;

namespace ControlCenter
{
    public sealed class PopoverWindow : Window
    {
        private enum ViewKind
        {
            Main,
            Audio,
            FpsHistory,
            Services,
            Settings
        }

        private sealed class PowerModeBtnRef
        {
            public string Id;
            public Color Accent;
            public Border Pill;
            public TextBlock Label;
        }

        private readonly TrayController _controller;
        private readonly Border _shell;
        private readonly DispatcherTimer _liveTimer;

        private ApplePalette _palette;
        private ViewKind _currentView = ViewKind.Main;
        private DateTime _lastHiddenUtc = DateTime.MinValue;
        private bool _isClosing;
        private bool _expandMultiMonitors;
        private bool _acrylicActive;
        private bool _confirmClearFpsArmed;
        private string _backupFeedbackText = "";
        private bool _backupFeedbackIsError;
        public bool SuppressAutoHide;
        public bool ForceOpaquePreview;
        private string _optimisticPowerModeId;
        private int _optimisticPowerTicks;

        // Cached Main-view live visual refs for flicker-free in-place updates
        private Ellipse _hdrStatusDot;
        private TextBlock _hdrStatusText;

        private Border _pwrBadge;
        private TextBlock _pwrTitle;
        private TextBlock _pwrSub;
        private StackPanel _pwrModeBarHost;
        private string _lastPowerModesSig = "";
        private readonly List<PowerModeBtnRef> _powerModeBtns = new List<PowerModeBtnRef>();

        private Border _audioTileBadge;
        private TextBlock _audioTileSub;

        private Border _micTileCard;
        private Border _micTileBadge;
        private TextBlock _micTileTitle;
        private TextBlock _micTileSub;

        private TextBlock _slidersFoldSummary;
        private TextBlock _slidersFoldToggle;
        private StackPanel _slidersBody;

        private Border _dispRowHost;
        private TextBlock _dispLabel;
        private TextBlock _dispValText;
        private ApplePillSlider _dispSlider;
        private StackPanel _dispMultiHost;
        private string _lastMonitorsSig = "";
        private int _lastPrimaryDispPct = -1;

        private Border _miniRowHost;
        private TextBlock _miniLabel;
        private TextBlock _miniValText;
        private Border _miniThemeBtn;
        private TextBlock _miniThemeBtnText;
        private Border _miniPowerBtn;
        private ApplePillSlider _miniSlider;
        private string _currentMiniThemeId = "apple_dark";
        private bool _currentMiniPowerOn = true;
        private int _lastMiniPct = -1;

        private Border _volRowHost;
        private TextBlock _volValText;
        private ApplePillSlider _volSlider;
        private int _lastVolPct = -1;
        private bool _lastVolMuted;

        private TextBlock _batSummaryText;
        private ContentControl _batBodyHost;
        private string _lastBatterySig = "";

        private TextBlock _hwTopLeft;
        private Border _hwFpsBadge;
        private TextBlock _hwFpsBadgeText;
        private Border _hwAnomalyBadge;
        private TextBlock _hwAnomalyText;

        private TextBlock _hwCpuTitle;
        private TextBlock _hwCpuVal;
        private TextBlock _hwCpuSub;

        private TextBlock _hwGpuTitle;
        private TextBlock _hwGpuVal;
        private TextBlock _hwGpuSub;
        private Border _hwGpuBox;

        private TextBlock _hwRamVal;
        private TextBlock _hwRamSub;
        private Border _hwRamBarFill;

        private TextBlock _hwNetVal;
        private TextBlock _hwNetSub;

        private Border _hwSessionRow;
        private TextBlock _hwSessionText;

        public bool WasHiddenVeryRecently
        {
            get { return (DateTime.UtcNow - _lastHiddenUtc).TotalMilliseconds < 250; }
        }

        public PopoverWindow(TrayController controller)
        {
            _controller = controller;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(0),
                GlassFrameThickness = new Thickness(-1),
                UseAeroCaptionButtons = false
            });

            _shell = new Border();
            _shell.Width = 376;
            _shell.CornerRadius = new CornerRadius(0);
            _shell.BorderThickness = new Thickness(0);
            _shell.Margin = new Thickness(0);
            _shell.Padding = new Thickness(13, 13, 13, 11);

            Content = _shell;

            SourceInitialized += delegate(object s, EventArgs e)
            {
                ApplyWindowBackdrop();
            };

            _liveTimer = new DispatcherTimer();
            _liveTimer.Interval = TimeSpan.FromMilliseconds(900);
            _liveTimer.Tick += delegate(object s, EventArgs e)
            {
                if (_currentView == ViewKind.Main)
                {
                    UpdateMainLiveInPlace();
                }
            };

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
                if (e.ChangedButton == MouseButton.XButton1 && _currentView != ViewKind.Main)
                {
                    e.Handled = true;
                    _currentView = ViewKind.Main;
                    RebuildUI();
                }
            };

            Deactivated += delegate(object s, EventArgs e)
            {
                if (IsVisible && !_isClosing && !SuppressAutoHide) HidePopover();
            };

            SizeChanged += delegate(object s, SizeChangedEventArgs e)
            {
                if (IsVisible) PositionNearTaskbar();
            };

            RebuildUI();
        }

        public void ShowPopover()
        {
            _currentView = ViewKind.Main;
            _confirmClearFpsArmed = false;
            _backupFeedbackText = "";
            _controller.Display.RequestRefreshAsync();
            RebuildUI();

            _isClosing = false;
            _shell.Opacity = 0.0;
            TranslateTransform tt = new TranslateTransform(0, 8);
            _shell.RenderTransform = tt;

            Show();
            ApplyWindowBackdrop();
            UpdateShellGlassVisuals();
            UpdateLayout();
            PositionNearTaskbar();
            Activate();
            Focus();

            DoubleAnimation fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(150));
            fade.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            _shell.BeginAnimation(UIElement.OpacityProperty, fade);

            DoubleAnimation slide = new DoubleAnimation(8.0, 0.0, TimeSpan.FromMilliseconds(170));
            slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            tt.BeginAnimation(TranslateTransform.YProperty, slide);

            _liveTimer.Start();
        }

        public void HidePopover()
        {
            if (!IsVisible || _isClosing) return;
            _isClosing = true;
            _liveTimer.Stop();
            _lastHiddenUtc = DateTime.UtcNow;

            DoubleAnimation fade = new DoubleAnimation(_shell.Opacity, 0.0, TimeSpan.FromMilliseconds(100));
            fade.Completed += delegate(object s, EventArgs e)
            {
                Hide();
                _shell.BeginAnimation(UIElement.OpacityProperty, null);
                _shell.Opacity = 1.0;
                _isClosing = false;
            };
            _shell.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void ApplyWindowBackdrop()
        {
            bool isDark = ConfigStore.ResolveIsDark(_controller.Config.ThemePreference);
            bool wantAcrylic = !ForceOpaquePreview && _controller.Config.EnableAcrylicBackdrop;
            _acrylicActive = Win11Backdrop.Apply(this, wantAcrylic, isDark);
        }

        private void UpdateShellGlassVisuals()
        {
            if (_palette == null) return;
            if (_acrylicActive && !ForceOpaquePreview)
            {
                _shell.Background = _palette.IsDark
                    ? ApplePalette.FreezeBrush(Color.FromArgb(146, 26, 26, 30))
                    : ApplePalette.FreezeBrush(Color.FromArgb(172, 246, 246, 250));
                _shell.BorderBrush = Brushes.Transparent;
                _shell.BorderThickness = new Thickness(0);
                _shell.CornerRadius = new CornerRadius(0);
                _shell.Effect = null;
            }
            else
            {
                _shell.Background = _palette.ShellBackground;
                _shell.BorderBrush = _palette.ShellBorder;
                _shell.BorderThickness = new Thickness(ForceOpaquePreview ? 1 : 0);
                _shell.CornerRadius = new CornerRadius(ForceOpaquePreview ? 14 : 0);
                _shell.Effect = null;
            }
        }

        public void OnExternalAudioUpdated()
        {
            if (_currentView == ViewKind.Main)
            {
                UpdateAudioVisuals(_controller.Audio.GetSnapshot());
            }
            else if (_currentView == ViewKind.Audio)
            {
                RebuildUI();
            }
        }

        public void OnExternalDisplayUpdated()
        {
            if (_currentView == ViewKind.Main)
            {
                UpdateDisplayVisuals(_controller.Display.GetMonitorsSnapshot());
            }
        }

        private void PositionNearTaskbar()
        {
            Rect wa = SystemParameters.WorkArea;
            double w = ActualWidth > 0 ? ActualWidth : _shell.Width;
            double h = ActualHeight > 0 ? ActualHeight : 540;

            int edge = PlatformUtil.GetTaskbarEdge();
            double gap = 12.0;
            double left, top;

            if (edge == 0) // Left
            {
                left = wa.Left + gap;
                top = wa.Bottom - h - gap;
            }
            else if (edge == 1) // Top
            {
                left = wa.Right - w - gap;
                top = wa.Top + gap;
            }
            else if (edge == 2) // Right
            {
                left = wa.Right - w - gap;
                top = wa.Bottom - h - gap;
            }
            else // Bottom (default)
            {
                left = wa.Right - w - gap;
                top = wa.Bottom - h - gap;
            }

            if (left < wa.Left + 4) left = wa.Left + 4;
            if (top < wa.Top + 4) top = wa.Top + 4;

            Left = left;
            Top = top;
        }

        public void ShowViewForDebug(string viewName)
        {
            if (string.Equals(viewName, "audio", StringComparison.OrdinalIgnoreCase)) _currentView = ViewKind.Audio;
            else if (string.Equals(viewName, "fps", StringComparison.OrdinalIgnoreCase)) _currentView = ViewKind.FpsHistory;
            else if (string.Equals(viewName, "services", StringComparison.OrdinalIgnoreCase)) _currentView = ViewKind.Services;
            else if (string.Equals(viewName, "settings", StringComparison.OrdinalIgnoreCase)) _currentView = ViewKind.Settings;
            else _currentView = ViewKind.Main;
            RebuildUI();
        }

        public void RebuildUI()
        {
            bool isDark = ConfigStore.ResolveIsDark(_controller.Config.ThemePreference);
            _palette = ApplePalette.Create(isDark);

            ApplyWindowBackdrop();
            if (_acrylicActive && !ForceOpaquePreview)
            {
                if (isDark)
                {
                    _palette.CardBackground = ApplePalette.FreezeBrush(Color.FromArgb(30, 255, 255, 255));
                    _palette.CardHoverBackground = ApplePalette.FreezeBrush(Color.FromArgb(46, 255, 255, 255));
                    _palette.CardBorder = ApplePalette.FreezeBrush(Color.FromArgb(32, 255, 255, 255));
                    _palette.SegmentTrack = ApplePalette.FreezeBrush(Color.FromArgb(52, 0, 0, 0));
                }
                else
                {
                    _palette.CardBackground = ApplePalette.FreezeBrush(Color.FromArgb(165, 255, 255, 255));
                    _palette.CardHoverBackground = ApplePalette.FreezeBrush(Color.FromArgb(205, 255, 255, 255));
                    _palette.CardBorder = ApplePalette.FreezeBrush(Color.FromArgb(24, 0, 0, 0));
                    _palette.SegmentTrack = ApplePalette.FreezeBrush(Color.FromArgb(24, 0, 0, 0));
                }
            }

            ClearMainRefs();
            UpdateShellGlassVisuals();

            UIElement content;
            if (_currentView == ViewKind.Audio)
            {
                content = BuildAudioView();
            }
            else if (_currentView == ViewKind.FpsHistory)
            {
                content = BuildFpsHistoryView();
            }
            else if (_currentView == ViewKind.Services)
            {
                content = BuildServicesView();
            }
            else if (_currentView == ViewKind.Settings)
            {
                content = BuildSettingsView();
            }
            else
            {
                content = BuildMainView();
            }

            ScrollViewer scroll = new ScrollViewer();
            scroll.MaxHeight = 720;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroll.Content = content;
            _shell.Child = scroll;

            if (_currentView == ViewKind.Main)
            {
                UpdateMainLiveInPlace();
            }
        }

        private void ClearMainRefs()
        {
            _hdrStatusDot = null;
            _hdrStatusText = null;
            _pwrBadge = null;
            _pwrTitle = null;
            _pwrSub = null;
            _pwrModeBarHost = null;
            _lastPowerModesSig = "";
            _powerModeBtns.Clear();

            _audioTileBadge = null;
            _audioTileSub = null;

            _micTileCard = null;
            _micTileBadge = null;
            _micTileTitle = null;
            _micTileSub = null;

            _slidersFoldSummary = null;
            _slidersFoldToggle = null;
            _slidersBody = null;

            _dispRowHost = null;
            _dispLabel = null;
            _dispValText = null;
            _dispSlider = null;
            _dispMultiHost = null;
            _lastMonitorsSig = "";

            _miniRowHost = null;
            _miniLabel = null;
            _miniValText = null;
            _miniThemeBtn = null;
            _miniThemeBtnText = null;
            _miniPowerBtn = null;
            _miniSlider = null;

            _volRowHost = null;
            _volValText = null;
            _volSlider = null;

            _batSummaryText = null;
            _batBodyHost = null;
            _lastBatterySig = "";

            _hwTopLeft = null;
            _hwFpsBadge = null;
            _hwFpsBadgeText = null;
            _hwAnomalyBadge = null;
            _hwAnomalyText = null;
            _hwCpuTitle = null;
            _hwCpuVal = null;
            _hwCpuSub = null;
            _hwGpuTitle = null;
            _hwGpuVal = null;
            _hwGpuSub = null;
            _hwGpuBox = null;
            _hwRamVal = null;
            _hwRamSub = null;
            _hwRamBarFill = null;
            _hwNetVal = null;
            _hwNetSub = null;
            _hwSessionRow = null;
            _hwSessionText = null;
        }

        // ==================== VIEW 1: MAIN BENTO CONTROL CENTER ====================
        private UIElement BuildMainView()
        {
            StackPanel root = new StackPanel();
            root.Children.Add(BuildMainHeader());
            root.Children.Add(BuildTopBentoRow());

            UIElement slidersCard = BuildSlidersCard();
            if (slidersCard != null)
            {
                root.Children.Add(slidersCard);
            }

            root.Children.Add(BuildBatteryCard());
            root.Children.Add(BuildHardwareSummaryCard());
            return root;
        }

        private UIElement BuildMainHeader()
        {
            Grid bar = new Grid();
            bar.Margin = new Thickness(2, 0, 2, 10);
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock title = CreateText(UiLocalizer.T("控制中心", "ControlCenter"), 14.5, FontWeights.SemiBold, _palette.TextPrimary);
            title.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(title);

            _hdrStatusDot = new Ellipse
            {
                Width = 6.5,
                Height = 6.5,
                Fill = _palette.AccentGreen,
                Margin = new Thickness(9, 1, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            left.Children.Add(_hdrStatusDot);

            _hdrStatusText = CreateText(UiLocalizer.T("同步中", "Syncing"), 11, FontWeights.Normal, _palette.TextSecondary);
            _hdrStatusText.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(_hdrStatusText);

            Grid.SetColumn(left, 0);
            bar.Children.Add(left);

            StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            Border btnSleep = AppleControls.CreateGhostIconButton("sleep-screen", UiLocalizer.T("立即熄屏", "Turn Off Display"), _palette, delegate()
            {
                HidePopover();
                _controller.Bridge.TurnOffScreen();
            }, 28, 15);
            actions.Children.Add(btnSleep);

            Border btnServices = AppleControls.CreateGhostIconButton("layers", UiLocalizer.T("后台服务状态", "Background Services"), _palette, delegate()
            {
                _currentView = ViewKind.Services;
                RebuildUI();
            }, 28, 15);
            btnServices.Margin = new Thickness(3, 0, 0, 0);
            actions.Children.Add(btnServices);

            Border btnSettings = AppleControls.CreateGhostIconButton("sliders", UiLocalizer.T("偏好设置", "Preferences"), _palette, delegate()
            {
                _currentView = ViewKind.Settings;
                RebuildUI();
            }, 28, 15);
            btnSettings.Margin = new Thickness(3, 0, 0, 0);
            actions.Children.Add(btnSettings);

            Grid.SetColumn(actions, 1);
            bar.Children.Add(actions);

            return bar;
        }

        private UIElement BuildTopBentoRow()
        {
            Grid row = new Grid();
            row.Margin = new Thickness(0, 0, 0, 9);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // LEFT BIG TILE: Power Mode
            Grid pwrGrid = new Grid();
            pwrGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            pwrGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            pwrGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid pwrHeader = new Grid();
            pwrHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pwrHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pwrHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _pwrBadge = CreateCircleBadge("home", Color.FromRgb(48, 209, 88), true, 32, 15);
            Grid.SetColumn(_pwrBadge, 0);
            pwrHeader.Children.Add(_pwrBadge);

            StackPanel pwrText = new StackPanel { Margin = new Thickness(9, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
            _pwrTitle = CreateText(UiLocalizer.T("电源模式", "Power Mode"), 12.5, FontWeights.SemiBold, _palette.TextPrimary);
            _pwrTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            _pwrSub = CreateText(UiLocalizer.T("等待连接", "Connecting..."), 10.5, FontWeights.Normal, _palette.TextSecondary);
            _pwrSub.TextTrimming = TextTrimming.CharacterEllipsis;
            _pwrSub.Margin = new Thickness(0, 1, 0, 0);
            pwrText.Children.Add(_pwrTitle);
            pwrText.Children.Add(_pwrSub);
            Grid.SetColumn(pwrText, 1);
            pwrHeader.Children.Add(pwrText);

            Border pwrDetailBtn = AppleControls.CreateGhostIconButton("chevron-right", UiLocalizer.T("打开电源模式详细面板", "Open PowerModeSwitcher"), _palette, delegate()
            {
                HidePopover();
                _controller.Bridge.OpenServicePopover("PowerModeSwitcher");
            }, 22, 12);
            Grid.SetColumn(pwrDetailBtn, 2);
            pwrHeader.Children.Add(pwrDetailBtn);

            Grid.SetRow(pwrHeader, 0);
            pwrGrid.Children.Add(pwrHeader);

            _pwrModeBarHost = new StackPanel();
            _pwrModeBarHost.Margin = new Thickness(0, 12, 0, 0);
            Grid.SetRow(_pwrModeBarHost, 2);
            pwrGrid.Children.Add(_pwrModeBarHost);

            Border pwrCard = AppleControls.CreateCard(_palette, pwrGrid, new Thickness(11, 10, 9, 10));
            pwrCard.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetColumn(pwrCard, 0);
            row.Children.Add(pwrCard);

            // RIGHT STACKED TILES: Audio Output + Mic Mute
            Grid rightCol = new Grid();
            rightCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rightCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            rightCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Top-right: Audio Output Switcher Tile
            Grid audioInner = new Grid();
            audioInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            audioInner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            audioInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _audioTileBadge = CreateCircleBadge("speaker", Color.FromRgb(10, 132, 255), true, 30, 14);
            Grid.SetColumn(_audioTileBadge, 0);
            audioInner.Children.Add(_audioTileBadge);

            StackPanel audioTxt = new StackPanel { Margin = new Thickness(9, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            audioTxt.Children.Add(CreateText(UiLocalizer.T("音频输出", "Audio Output"), 12, FontWeights.SemiBold, _palette.TextPrimary));
            _audioTileSub = CreateText(UiLocalizer.T("读取中...", "Loading..."), 10.5, FontWeights.Normal, _palette.TextSecondary);
            _audioTileSub.TextTrimming = TextTrimming.CharacterEllipsis;
            _audioTileSub.Margin = new Thickness(0, 1, 0, 0);
            audioTxt.Children.Add(_audioTileSub);
            Grid.SetColumn(audioTxt, 1);
            audioInner.Children.Add(audioTxt);

            UIElement audioArrow = VectorIcons.Create("chevron-right", _palette.TextTertiary, 12, 1.8);
            audioArrow.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            Grid.SetColumn(audioArrow, 2);
            audioInner.Children.Add(audioArrow);

            Border audioCard = AppleControls.CreateCard(_palette, audioInner, new Thickness(10, 9, 9, 9));
            audioCard.Cursor = Cursors.Hand;
            AddCardHoverEffect(audioCard);
            audioCard.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _currentView = ViewKind.Audio;
                RebuildUI();
            };
            Grid.SetRow(audioCard, 0);
            rightCol.Children.Add(audioCard);

            // Bottom-right: One-click Mute All Mics Tile
            Grid micInner = new Grid();
            micInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            micInner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _micTileBadge = CreateCircleBadge("mic", Color.FromRgb(48, 209, 88), false, 30, 14);
            Grid.SetColumn(_micTileBadge, 0);
            micInner.Children.Add(_micTileBadge);

            StackPanel micTxt = new StackPanel { Margin = new Thickness(9, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
            _micTileTitle = CreateText(UiLocalizer.T("一键闭麦", "Mic Mute"), 12, FontWeights.SemiBold, _palette.TextPrimary);
            _micTileSub = CreateText(UiLocalizer.T("收音正常", "Mic Active"), 10.5, FontWeights.Normal, _palette.TextSecondary);
            _micTileSub.TextTrimming = TextTrimming.CharacterEllipsis;
            _micTileSub.Margin = new Thickness(0, 1, 0, 0);
            micTxt.Children.Add(_micTileTitle);
            micTxt.Children.Add(_micTileSub);
            Grid.SetColumn(micTxt, 1);
            micInner.Children.Add(micTxt);

            _micTileCard = AppleControls.CreateCard(_palette, micInner, new Thickness(10, 9, 10, 9));
            _micTileCard.Cursor = Cursors.Hand;
            _micTileCard.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _controller.Audio.ToggleMicrophoneMute();
                UpdateAudioVisuals(_controller.Audio.GetSnapshot());
            };
            Grid.SetRow(_micTileCard, 2);
            rightCol.Children.Add(_micTileCard);

            Grid.SetColumn(rightCol, 2);
            row.Children.Add(rightCol);

            return row;
        }

        private UIElement BuildSlidersCard()
        {
            ControlCenterConfig cfg = _controller.Config;
            if (!cfg.ShowMainMonitorSlider && !cfg.ShowMiniScreenSlider && !cfg.ShowVolumeSlider)
            {
                return null;
            }

            StackPanel outer = new StackPanel();

            // Compact collapsible header row
            Grid hdr = new Grid();
            hdr.Cursor = Cursors.Hand;
            hdr.Background = Brushes.Transparent;
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock title = CreateText(UiLocalizer.T("亮度与音量", "Display & Sound"), 11, FontWeights.SemiBold, _palette.TextPrimary);
            title.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(title, 0);
            hdr.Children.Add(title);

            _slidersFoldSummary = CreateText("", 10, FontWeights.Normal, _palette.TextSecondary);
            _slidersFoldSummary.VerticalAlignment = VerticalAlignment.Center;
            _slidersFoldSummary.Margin = new Thickness(8, 0, 6, 0);
            _slidersFoldSummary.TextTrimming = TextTrimming.CharacterEllipsis;
            _slidersFoldSummary.Visibility = cfg.SlidersCollapsed ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumn(_slidersFoldSummary, 1);
            hdr.Children.Add(_slidersFoldSummary);

            _slidersFoldToggle = CreateText(cfg.SlidersCollapsed ? UiLocalizer.T("展开 ▾", "Expand ▾") : UiLocalizer.T("收起 ▴", "Collapse ▴"), 10, FontWeights.Normal, _palette.TextSecondary);
            _slidersFoldToggle.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_slidersFoldToggle, 2);
            hdr.Children.Add(_slidersFoldToggle);

            hdr.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                cfg.SlidersCollapsed = !cfg.SlidersCollapsed;
                _controller.SaveConfig();
                if (_slidersBody != null)
                {
                    _slidersBody.Visibility = cfg.SlidersCollapsed ? Visibility.Collapsed : Visibility.Visible;
                }
                if (_slidersFoldSummary != null)
                {
                    _slidersFoldSummary.Visibility = cfg.SlidersCollapsed ? Visibility.Visible : Visibility.Collapsed;
                }
                if (_slidersFoldToggle != null)
                {
                    _slidersFoldToggle.Text = cfg.SlidersCollapsed ? UiLocalizer.T("展开 ▾", "Expand ▾") : UiLocalizer.T("收起 ▴", "Collapse ▴");
                }
                UpdateSlidersCollapsedSummary();
            };
            outer.Children.Add(hdr);

            // Compact inline slider rows (20px pill height, tight 6px spacing)
            _slidersBody = new StackPanel();
            _slidersBody.Margin = new Thickness(0, 7, 0, 0);
            _slidersBody.Visibility = cfg.SlidersCollapsed ? Visibility.Collapsed : Visibility.Visible;

            bool anyAdded = false;
            if (cfg.ShowMainMonitorSlider)
            {
                _slidersBody.Children.Add(BuildMainMonitorSliderSection());
                anyAdded = true;
            }
            if (cfg.ShowMiniScreenSlider)
            {
                UIElement miniSec = BuildMiniScreenSliderSection();
                if (anyAdded) ((FrameworkElement)miniSec).Margin = new Thickness(0, 6, 0, 0);
                _slidersBody.Children.Add(miniSec);
                anyAdded = true;
            }
            if (cfg.ShowVolumeSlider)
            {
                UIElement volSec = BuildVolumeSliderSection();
                if (anyAdded) ((FrameworkElement)volSec).Margin = new Thickness(0, 6, 0, 0);
                _slidersBody.Children.Add(volSec);
            }

            outer.Children.Add(_slidersBody);

            Border card = AppleControls.CreateCard(_palette, outer, new Thickness(11, 8, 11, 8));
            card.Margin = new Thickness(0, 0, 0, 8);
            return card;
        }

        private UIElement BuildMainMonitorSliderSection()
        {
            StackPanel sec = new StackPanel();

            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

            _dispLabel = CreateText(UiLocalizer.T("主屏", "Main"), 10.5, FontWeights.SemiBold, _palette.TextSecondary);
            _dispLabel.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_dispLabel, 0);
            row.Children.Add(_dispLabel);

            Brush sunFill = _palette.IsDark
                ? ApplePalette.FreezeBrush(Color.FromRgb(245, 245, 248))
                : _palette.AccentAmber;
            _dispSlider = new ApplePillSlider(
                "sun",
                70,
                _palette,
                sunFill,
                delegate(int v)
                {
                    _lastPrimaryDispPct = v;
                    if (_dispValText != null) _dispValText.Text = v.ToString() + "%";
                    UpdateSlidersCollapsedSummary();
                    _controller.Display.SetAllBrightnessAsync(v);
                },
                delegate(int v)
                {
                    _lastPrimaryDispPct = v;
                    if (_dispValText != null) _dispValText.Text = v.ToString() + "%";
                    UpdateSlidersCollapsedSummary();
                    _controller.Display.SetAllBrightnessAsync(v);
                },
                null,
                20.0);
            Grid.SetColumn(_dispSlider, 1);
            row.Children.Add(_dispSlider);

            _dispValText = CreateText("--", 10.5, FontWeights.SemiBold, _palette.TextSecondary);
            _dispValText.HorizontalAlignment = HorizontalAlignment.Right;
            _dispValText.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_dispValText, 2);
            row.Children.Add(_dispValText);

            _dispRowHost = new Border { Background = Brushes.Transparent, Child = row };
            sec.Children.Add(_dispRowHost);

            _dispMultiHost = new StackPanel();
            sec.Children.Add(_dispMultiHost);

            return sec;
        }

        private UIElement BuildMiniScreenSliderSection()
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

            _miniLabel = CreateText(UiLocalizer.T("副屏", "LCD"), 10.5, FontWeights.SemiBold, _palette.TextSecondary);
            _miniLabel.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_miniLabel, 0);
            row.Children.Add(_miniLabel);

            _miniSlider = new ApplePillSlider(
                "mini-screen",
                75,
                _palette,
                _palette.AccentCyan,
                delegate(int v)
                {
                    _lastMiniPct = v;
                    if (_miniValText != null) _miniValText.Text = v.ToString() + "%";
                    UpdateSlidersCollapsedSummary();
                    _controller.Bridge.PreviewMiniScreenBrightness(v);
                },
                delegate(int v)
                {
                    _lastMiniPct = v;
                    if (_miniValText != null) _miniValText.Text = v.ToString() + "%";
                    UpdateSlidersCollapsedSummary();
                    _controller.Bridge.CommitMiniScreenBrightness(v);
                },
                null,
                20.0);
            Grid.SetColumn(_miniSlider, 1);
            row.Children.Add(_miniSlider);

            StackPanel miniBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) };

            _miniThemeBtnText = CreateText(UiLocalizer.T("仪表", "Dash"), 9.5, FontWeights.SemiBold, _palette.TextSecondary);
            _miniThemeBtn = new Border();
            _miniThemeBtn.CornerRadius = new CornerRadius(6);
            _miniThemeBtn.Padding = new Thickness(5.5, 2, 5.5, 2);
            _miniThemeBtn.Margin = new Thickness(0, 0, 4, 0);
            _miniThemeBtn.Background = _palette.SegmentTrack;
            _miniThemeBtn.Cursor = Cursors.Hand;
            _miniThemeBtn.ToolTip = UiLocalizer.T("点击轮切副屏主题（仪表 / 游戏 / 时钟）", "Cycle MiniScreen theme (Dash / Game / Clock)");
            _miniThemeBtn.Child = _miniThemeBtnText;
            _miniThemeBtn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                CycleMiniScreenTheme();
            };
            miniBtns.Children.Add(_miniThemeBtn);

            _miniPowerBtn = new Border();
            _miniPowerBtn.Width = 20;
            _miniPowerBtn.Height = 20;
            _miniPowerBtn.CornerRadius = new CornerRadius(10);
            _miniPowerBtn.Cursor = Cursors.Hand;
            _miniPowerBtn.ToolTip = UiLocalizer.T("开关副屏背光", "Toggle MiniScreen Backlight");
            _miniPowerBtn.Background = _palette.SegmentTrack;
            _miniPowerBtn.Child = VectorIcons.Create("screen-power", _palette.AccentCyan, 11, 1.85);
            _miniPowerBtn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _currentMiniPowerOn = !_currentMiniPowerOn;
                UpdateMiniPowerBtnVisual(_currentMiniPowerOn, true);
                _controller.Bridge.ToggleMiniScreenPower();
            };
            miniBtns.Children.Add(_miniPowerBtn);

            Grid.SetColumn(miniBtns, 2);
            row.Children.Add(miniBtns);

            _miniValText = CreateText("--", 10.5, FontWeights.SemiBold, _palette.TextSecondary);
            _miniValText.HorizontalAlignment = HorizontalAlignment.Right;
            _miniValText.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_miniValText, 3);
            row.Children.Add(_miniValText);

            _miniRowHost = new Border { Background = Brushes.Transparent, Child = row };
            return _miniRowHost;
        }

        private UIElement BuildVolumeSliderSection()
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

            TextBlock volLbl = CreateText(UiLocalizer.T("音量", "Vol"), 10.5, FontWeights.SemiBold, _palette.TextSecondary);
            volLbl.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(volLbl, 0);
            row.Children.Add(volLbl);

            _volSlider = new ApplePillSlider(
                "speaker",
                50,
                _palette,
                _palette.AccentBlue,
                delegate(int v)
                {
                    _lastVolPct = v;
                    _lastVolMuted = false;
                    if (_volValText != null)
                    {
                        _volValText.Text = v.ToString() + "%";
                        _volValText.Foreground = _palette.TextSecondary;
                    }
                    UpdateSlidersCollapsedSummary();
                    _controller.Audio.SetMasterVolumePct(v);
                },
                delegate(int v)
                {
                    _lastVolPct = v;
                    UpdateSlidersCollapsedSummary();
                    _controller.Audio.SetMasterVolumePct(v);
                },
                delegate()
                {
                    _controller.Audio.ToggleMasterMute();
                    UpdateAudioVisuals(_controller.Audio.GetSnapshot());
                },
                20.0);
            Grid.SetColumn(_volSlider, 1);
            row.Children.Add(_volSlider);

            _volValText = CreateText("--", 10.5, FontWeights.SemiBold, _palette.TextSecondary);
            _volValText.HorizontalAlignment = HorizontalAlignment.Right;
            _volValText.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_volValText, 2);
            row.Children.Add(_volValText);

            _volRowHost = new Border { Background = Brushes.Transparent, Child = row };
            return _volRowHost;
        }

        private void UpdateSlidersCollapsedSummary()
        {
            if (_slidersFoldSummary == null) return;
            List<string> parts = new List<string>();
            ControlCenterConfig cfg = _controller.Config;
            if (cfg.ShowMainMonitorSlider && _lastPrimaryDispPct >= 0)
            {
                parts.Add(UiLocalizer.T("主屏 ", "Main ") + _lastPrimaryDispPct.ToString() + "%");
            }
            if (cfg.ShowMiniScreenSlider && _lastMiniPct >= 0)
            {
                parts.Add(UiLocalizer.T("副屏 ", "LCD ") + (_currentMiniPowerOn ? (_lastMiniPct.ToString() + "%") : UiLocalizer.T("熄屏", "Off")));
            }
            if (cfg.ShowVolumeSlider && _lastVolPct >= 0)
            {
                parts.Add(_lastVolMuted ? UiLocalizer.T("静音", "Muted") : (UiLocalizer.T("音量 ", "Vol ") + _lastVolPct.ToString() + "%"));
            }
            _slidersFoldSummary.Text = parts.Count > 0 ? string.Join(" · ", parts.ToArray()) : "";
        }

        private UIElement BuildBatteryCard()
        {
            StackPanel inner = new StackPanel();

            Grid hdr = new Grid();
            hdr.Margin = new Thickness(1, 0, 0, 8);
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(CreateText(UiLocalizer.T("外设电量", "Peripheral Battery"), 11.5, FontWeights.SemiBold, _palette.TextPrimary));
            _batSummaryText = CreateText("", 10.5, FontWeights.Normal, _palette.TextSecondary);
            _batSummaryText.Margin = new Thickness(7, 1, 0, 0);
            left.Children.Add(_batSummaryText);
            Grid.SetColumn(left, 0);
            hdr.Children.Add(left);

            StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(AppleControls.CreateGhostIconButton("refresh", UiLocalizer.T("刷新外设电量", "Refresh Batteries"), _palette, delegate()
            {
                _controller.Bridge.RefreshBatteryHub();
            }, 22, 12));

            Border openBat = AppleControls.CreateGhostIconButton("chevron-right", UiLocalizer.T("打开外设电量详细面板", "Open BatteryHub"), _palette, delegate()
            {
                HidePopover();
                _controller.Bridge.OpenServicePopover("BatteryHub");
            }, 22, 12);
            openBat.Margin = new Thickness(2, 0, 0, 0);
            right.Children.Add(openBat);

            Grid.SetColumn(right, 1);
            hdr.Children.Add(right);
            inner.Children.Add(hdr);

            _batBodyHost = new ContentControl();
            inner.Children.Add(_batBodyHost);

            Border card = AppleControls.CreateCard(_palette, inner, new Thickness(12, 10, 10, 10));
            card.Margin = new Thickness(0, 0, 0, 9);
            return card;
        }

        private UIElement BuildHardwareSummaryCard()
        {
            StackPanel inner = new StackPanel();

            Grid topRow = new Grid();
            topRow.Margin = new Thickness(0, 0, 0, 8);
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel topLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _hwTopLeft = CreateText(UiLocalizer.T("实时硬件", "Live Telemetry"), 11.5, FontWeights.SemiBold, _palette.TextPrimary);
            _hwTopLeft.VerticalAlignment = VerticalAlignment.Center;
            topLeft.Children.Add(_hwTopLeft);

            _hwFpsBadgeText = CreateText("", 10, FontWeights.SemiBold, Brushes.White);
            _hwFpsBadge = new Border();
            _hwFpsBadge.CornerRadius = new CornerRadius(6);
            _hwFpsBadge.Padding = new Thickness(6, 1.5, 6, 1.5);
            _hwFpsBadge.Margin = new Thickness(7, 0, 0, 0);
            _hwFpsBadge.Background = _palette.AccentGreen;
            _hwFpsBadge.Visibility = Visibility.Collapsed;
            _hwFpsBadge.Child = _hwFpsBadgeText;
            topLeft.Children.Add(_hwFpsBadge);

            Grid.SetColumn(topLeft, 0);
            topRow.Children.Add(topLeft);

            StackPanel topRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _hwAnomalyText = CreateText("", 10, FontWeights.SemiBold, _palette.AccentAmber);
            _hwAnomalyBadge = new Border();
            _hwAnomalyBadge.CornerRadius = new CornerRadius(6);
            _hwAnomalyBadge.Padding = new Thickness(6, 1.5, 6, 1.5);
            _hwAnomalyBadge.Margin = new Thickness(0, 0, 6, 0);
            _hwAnomalyBadge.Background = _palette.InactiveBadgeBackground(Color.FromRgb(255, 159, 10));
            _hwAnomalyBadge.Cursor = Cursors.Hand;
            _hwAnomalyBadge.ToolTip = UiLocalizer.T("点击打开异常诊断日志", "Open Anomaly Diagnostic Log");
            _hwAnomalyBadge.Visibility = Visibility.Collapsed;
            _hwAnomalyBadge.Child = _hwAnomalyText;
            _hwAnomalyBadge.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _controller.Bridge.OpenMiniScreenAnomalyLog();
            };
            topRight.Children.Add(_hwAnomalyBadge);

            TextBlock detailHint = CreateText(UiLocalizer.T("副屏详情", "MiniScreen"), 10, FontWeights.Normal, _palette.TextSecondary);
            detailHint.VerticalAlignment = VerticalAlignment.Center;
            detailHint.Margin = new Thickness(0, 0, 3, 0);
            topRight.Children.Add(detailHint);

            UIElement arrow = VectorIcons.Create("chevron-right", _palette.TextTertiary, 12, 1.8);
            arrow.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            topRight.Children.Add(arrow);

            Grid.SetColumn(topRight, 1);
            topRow.Children.Add(topRight);
            inner.Children.Add(topRow);

            // 2x2 Rich Hardware Telemetry Grid
            Grid statsGrid = new Grid();
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            statsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            statsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
            statsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border cpuBox = CreateRichHwTile("CPU", out _hwCpuTitle, out _hwCpuVal, out _hwCpuSub);
            Grid.SetRow(cpuBox, 0);
            Grid.SetColumn(cpuBox, 0);
            statsGrid.Children.Add(cpuBox);

            _hwGpuBox = CreateRichHwTile("GPU", out _hwGpuTitle, out _hwGpuVal, out _hwGpuSub);
            Grid.SetRow(_hwGpuBox, 0);
            Grid.SetColumn(_hwGpuBox, 2);
            statsGrid.Children.Add(_hwGpuBox);

            Border ramBox = CreateRamHwTile();
            Grid.SetRow(ramBox, 2);
            Grid.SetColumn(ramBox, 0);
            statsGrid.Children.Add(ramBox);

            TextBlock netTitleUnused;
            Border netBox = CreateRichHwTile(UiLocalizer.T("网络与延迟", "Network & Ping"), out netTitleUnused, out _hwNetVal, out _hwNetSub);
            Grid.SetRow(netBox, 2);
            Grid.SetColumn(netBox, 2);
            statsGrid.Children.Add(netBox);

            inner.Children.Add(statsGrid);

            Grid sessGrid = new Grid();
            sessGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sessGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _hwSessionText = CreateText(UiLocalizer.T("帧率会话 · 退游自动记录 (7天/30条)", "FPS Sessions · Auto-logged (7d / 30 max)"), 10, FontWeights.Normal, _palette.TextSecondary);
            _hwSessionText.TextTrimming = TextTrimming.CharacterEllipsis;
            _hwSessionText.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_hwSessionText, 0);
            sessGrid.Children.Add(_hwSessionText);

            TextBlock sessLink = CreateText(UiLocalizer.T("记录 ›", "History ›"), 10, FontWeights.SemiBold, _palette.AccentBlue);
            sessLink.Margin = new Thickness(6, 0, 0, 0);
            sessLink.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(sessLink, 1);
            sessGrid.Children.Add(sessLink);

            _hwSessionRow = new Border();
            _hwSessionRow.Margin = new Thickness(0, 7, 0, 0);
            _hwSessionRow.Padding = new Thickness(8, 5, 8, 5);
            _hwSessionRow.CornerRadius = new CornerRadius(8);
            _hwSessionRow.Background = _palette.SegmentTrack;
            _hwSessionRow.Cursor = Cursors.Hand;
            _hwSessionRow.ToolTip = UiLocalizer.T("点击查看最近 7 天游戏帧率历史记录（最多 30 条）", "View recent 7-day game FPS session history (up to 30)");
            _hwSessionRow.Child = sessGrid;
            _hwSessionRow.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _confirmClearFpsArmed = false;
                _currentView = ViewKind.FpsHistory;
                RebuildUI();
            };
            inner.Children.Add(_hwSessionRow);

            Border card = AppleControls.CreateCard(_palette, inner, new Thickness(11, 10, 11, 10));
            card.Cursor = Cursors.Hand;
            AddCardHoverEffect(card);
            card.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                HidePopover();
                _controller.Bridge.OpenServicePopover("MiniScreen");
            };
            return card;
        }

        private Border CreateRichHwTile(string initialTitle, out TextBlock titleText, out TextBlock mainVal, out TextBlock subVal)
        {
            StackPanel sp = new StackPanel();
            titleText = CreateText(initialTitle, 9.5, FontWeights.SemiBold, _palette.TextTertiary);
            titleText.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(titleText);

            mainVal = CreateText("--", 12.5, FontWeights.SemiBold, _palette.TextPrimary);
            mainVal.Margin = new Thickness(0, 2, 0, 0);
            mainVal.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(mainVal);

            subVal = CreateText("--", 10, FontWeights.Normal, _palette.TextSecondary);
            subVal.Margin = new Thickness(0, 1.5, 0, 0);
            subVal.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(subVal);

            Border box = new Border();
            box.CornerRadius = new CornerRadius(9);
            box.Background = _palette.SegmentTrack;
            box.Padding = new Thickness(9, 6.5, 9, 6.5);
            box.Child = sp;
            return box;
        }

        private Border CreateRamHwTile()
        {
            StackPanel sp = new StackPanel();

            Grid top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.Children.Add(CreateText(UiLocalizer.T("内存 RAM", "RAM"), 9.5, FontWeights.SemiBold, _palette.TextTertiary));
            _hwRamSub = CreateText("--", 9.5, FontWeights.SemiBold, _palette.TextSecondary);
            Grid.SetColumn(_hwRamSub, 1);
            top.Children.Add(_hwRamSub);
            sp.Children.Add(top);

            _hwRamVal = CreateText("--", 12.5, FontWeights.SemiBold, _palette.TextPrimary);
            _hwRamVal.Margin = new Thickness(0, 2, 0, 0);
            sp.Children.Add(_hwRamVal);

            Grid barWrap = new Grid { Height = 4, Margin = new Thickness(0, 5.5, 0, 1) };
            Border barBg = new Border
            {
                CornerRadius = new CornerRadius(2),
                Background = _palette.CardBorder
            };
            barWrap.Children.Add(barBg);

            _hwRamBarFill = new Border
            {
                CornerRadius = new CornerRadius(2),
                Background = _palette.AccentBlue,
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = 0
            };
            barWrap.Children.Add(_hwRamBarFill);
            sp.Children.Add(barWrap);

            Border box = new Border();
            box.CornerRadius = new CornerRadius(9);
            box.Background = _palette.SegmentTrack;
            box.Padding = new Thickness(9, 6.5, 9, 6.5);
            box.Child = sp;
            return box;
        }

        // ==================== LIVE IN-PLACE UPDATES ====================
        private void UpdateMainLiveInPlace()
        {
            AggregatedTelemetry tel = _controller.Bridge.ReadTelemetry();
            AudioSnapshot audio = _controller.Audio.GetSnapshot();
            List<DisplayBrightnessItem> monitors = _controller.Display.GetMonitorsSnapshot();

            UpdateHeaderStatus(tel, audio);
            UpdatePowerTile(tel);
            UpdateAudioVisuals(audio);
            UpdateDisplayVisuals(monitors);
            UpdateMiniScreenSlider(tel);
            UpdateBatterySection(tel);
            UpdateHardwareSection(tel);
        }

        private void UpdateHeaderStatus(AggregatedTelemetry tel, AudioSnapshot audio)
        {
            if (_hdrStatusDot == null || _hdrStatusText == null) return;

            int online = 0;
            if (tel.PowerConnected) online++;
            if (tel.MiniScreenConnected) online++;
            if (tel.BatteryConnected) online++;

            if (audio.MicMuted && audio.ActiveMicCount > 0)
            {
                _hdrStatusDot.Fill = _palette.AccentRed;
                _hdrStatusText.Text = UiLocalizer.T("闭麦中 · ", "Mic Muted · ") + online.ToString() + UiLocalizer.T("/3 在线", "/3 online");
                _hdrStatusText.Foreground = _palette.AccentRed;
            }
            else if (tel.BatteryConnected && tel.Battery != null && tel.Battery.AnyLowAlert)
            {
                _hdrStatusDot.Fill = _palette.AccentAmber;
                _hdrStatusText.Text = UiLocalizer.T("外设低电量 · ", "Low Battery · ") + online.ToString() + UiLocalizer.T("/3 在线", "/3 online");
                _hdrStatusText.Foreground = _palette.AccentAmber;
            }
            else
            {
                _hdrStatusDot.Fill = online == 3 ? _palette.AccentGreen : (online > 0 ? _palette.AccentBlue : _palette.TextTertiary);
                _hdrStatusText.Text = online == 3
                    ? UiLocalizer.T("3 项服务就绪", "All 3 ready")
                    : (online.ToString() + UiLocalizer.T("/3 服务在线", "/3 online"));
                _hdrStatusText.Foreground = _palette.TextSecondary;
            }
        }

        private void UpdatePowerTile(AggregatedTelemetry tel)
        {
            if (_pwrTitle == null || _pwrSub == null || _pwrModeBarHost == null) return;

            if (!tel.PowerConnected || tel.Power == null)
            {
                _pwrTitle.Text = UiLocalizer.T("电源服务未运行", "Power Mode");
                _pwrSub.Text = UiLocalizer.T("点击下方启动", "Service off");
                UpdateCircleBadge(_pwrBadge, "bolt", Color.FromRgb(142, 142, 147), false, 15);

                if (_lastPowerModesSig != "OFFLINE")
                {
                    _lastPowerModesSig = "OFFLINE";
                    _powerModeBtns.Clear();
                    _pwrModeBarHost.Children.Clear();
                    _pwrModeBarHost.Children.Add(CreateCompactActionPill(UiLocalizer.T("启动电源服务", "Start Service"), _palette.AccentBlue, delegate()
                    {
                        _controller.Bridge.StartServiceAsync("PowerModeSwitcher");
                    }));
                }
                return;
            }

            PowerModeSnapshotDto p = tel.Power;
            string effectiveId = p.ActiveModeId;
            if (!string.IsNullOrEmpty(_optimisticPowerModeId))
            {
                if (string.Equals(_optimisticPowerModeId, p.ActiveModeId, StringComparison.OrdinalIgnoreCase) || _optimisticPowerTicks <= 0)
                {
                    _optimisticPowerModeId = null;
                }
                else
                {
                    effectiveId = _optimisticPowerModeId;
                    _optimisticPowerTicks--;
                }
            }

            Color accent = ParseHexColor(p.ActiveModeColorHex, Color.FromRgb(48, 209, 88));
            string activeIcon = "home";
            string activeName = !string.IsNullOrEmpty(p.ActiveModeName)
                ? UiLocalizer.TranslateModeName(p.ActiveModeName, effectiveId)
                : UiLocalizer.T("电源模式", "Power Mode");

            if (p.Modes != null)
            {
                for (int i = 0; i < p.Modes.Count; i++)
                {
                    if (string.Equals(p.Modes[i].Id, effectiveId, StringComparison.OrdinalIgnoreCase))
                    {
                        accent = ParseHexColor(p.Modes[i].ColorHex, accent);
                        activeIcon = !string.IsNullOrEmpty(p.Modes[i].IconKey) ? p.Modes[i].IconKey : activeIcon;
                        activeName = UiLocalizer.TranslateModeName(p.Modes[i].Name, p.Modes[i].Id);
                        break;
                    }
                }
            }

            _pwrTitle.Text = activeName;
            if (p.BoostActive)
            {
                List<string> tags = new List<string>();
                if (p.ImeEnglishLocked) tags.Add("EN");
                if (p.WinKeyGuarded) tags.Add("WIN");
                if (p.MonitorFpsActive) tags.Add("FPS");
                if (tags.Count == 0) tags.Add("1ms");
                _pwrSub.Text = string.Join(" · ", tags.ToArray());
                _pwrSub.Foreground = ApplePalette.FreezeBrush(accent);
            }
            else
            {
                _pwrSub.Text = !string.IsNullOrEmpty(p.SchemeName) ? UiLocalizer.TranslateModeSubtitle(p.SchemeName) : UiLocalizer.T("平衡", "Balanced");
                _pwrSub.Foreground = _palette.TextSecondary;
            }
            UpdateCircleBadge(_pwrBadge, activeIcon, accent, true, 15);

            // Rebuild mode switcher row only if available modes list changed
            string sig = BuildPowerModesSig(p.Modes);
            if (!string.Equals(sig, _lastPowerModesSig, StringComparison.Ordinal))
            {
                _lastPowerModesSig = sig;
                _powerModeBtns.Clear();
                _pwrModeBarHost.Children.Clear();

                if (p.Modes != null && p.Modes.Count > 0)
                {
                    Border track = new Border();
                    track.CornerRadius = new CornerRadius(9);
                    track.Background = _palette.SegmentTrack;
                    track.Padding = new Thickness(2.5);

                    Grid g = new Grid();
                    int count = Math.Min(3, p.Modes.Count);
                    for (int i = 0; i < count; i++)
                    {
                        PowerModeSummaryItem m = p.Modes[i];
                        string capId = m.Id;
                        Color mCol = ParseHexColor(m.ColorHex, Color.FromRgb(10, 132, 255));

                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                        Border pill = new Border();
                        pill.CornerRadius = new CornerRadius(7);
                        pill.Padding = new Thickness(2, 5, 2, 5);
                        pill.Cursor = Cursors.Hand;
                        string dispName = UiLocalizer.TranslateModeName(m.Name, m.Id);
                        string dispSub = UiLocalizer.TranslateModeSubtitle(m.Subtitle);
                        pill.ToolTip = dispName + (string.IsNullOrEmpty(dispSub) ? "" : (" · " + dispSub));

                        TextBlock tb = CreateText(ShortPowerLabel(m.Name), 11, FontWeights.Normal, _palette.TextSecondary);
                        tb.HorizontalAlignment = HorizontalAlignment.Center;
                        tb.VerticalAlignment = VerticalAlignment.Center;
                        pill.Child = tb;

                        pill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                        {
                            e.Handled = true;
                            _optimisticPowerModeId = capId;
                            _optimisticPowerTicks = 4;
                            ApplyPowerModePillStates(capId);
                            _controller.Bridge.ApplyPowerMode(capId);
                        };

                        Grid.SetColumn(pill, i);
                        g.Children.Add(pill);

                        _powerModeBtns.Add(new PowerModeBtnRef
                        {
                            Id = capId,
                            Accent = mCol,
                            Pill = pill,
                            Label = tb
                        });
                    }
                    track.Child = g;
                    _pwrModeBarHost.Children.Add(track);
                }
            }

            ApplyPowerModePillStates(effectiveId);
        }

        private void ApplyPowerModePillStates(string activeId)
        {
            for (int i = 0; i < _powerModeBtns.Count; i++)
            {
                PowerModeBtnRef r = _powerModeBtns[i];
                bool sel = string.Equals(r.Id, activeId, StringComparison.OrdinalIgnoreCase);
                r.Pill.Background = sel ? ApplePalette.FreezeBrush(r.Accent) : Brushes.Transparent;
                r.Label.Foreground = sel ? Brushes.White : _palette.TextSecondary;
                r.Label.FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        private void UpdateAudioVisuals(AudioSnapshot audio)
        {
            if (audio == null) return;

            if (_audioTileSub != null)
            {
                _audioTileSub.Text = audio.DefaultOutputShortName;
            }
            if (_audioTileBadge != null)
            {
                UpdateCircleBadge(
                    _audioTileBadge,
                    audio.MasterMuted ? "speaker-mute" : "speaker",
                    audio.MasterMuted ? Color.FromRgb(142, 142, 147) : Color.FromRgb(10, 132, 255),
                    !audio.MasterMuted,
                    14);
            }

            if (_micTileCard != null && _micTileBadge != null && _micTileTitle != null && _micTileSub != null)
            {
                Color red = Color.FromRgb(255, 69, 58);
                Color green = Color.FromRgb(48, 209, 88);

                if (audio.ActiveMicCount == 0)
                {
                    _micTileCard.Background = _palette.CardBackground;
                    _micTileCard.BorderBrush = _palette.CardBorder;
                    UpdateCircleBadge(_micTileBadge, "mic-off", Color.FromRgb(142, 142, 147), false, 14);
                    _micTileTitle.Text = UiLocalizer.T("麦克风", "Microphone");
                    _micTileTitle.Foreground = _palette.TextSecondary;
                    _micTileSub.Text = UiLocalizer.T("未检测到设备", "No device");
                    _micTileSub.Foreground = _palette.TextTertiary;
                }
                else if (audio.MicMuted)
                {
                    _micTileCard.Background = _palette.ActiveTileBackground(red);
                    _micTileCard.BorderBrush = _palette.ActiveTileBorder(red);
                    UpdateCircleBadge(_micTileBadge, "mic-off", red, true, 14);
                    _micTileTitle.Text = UiLocalizer.T("已闭麦", "Mic Muted");
                    _micTileTitle.Foreground = _palette.AccentRed;
                    _micTileSub.Text = string.Format(UiLocalizer.T("全部 {0} 台已静音", "All {0} muted"), audio.ActiveMicCount);
                    _micTileSub.Foreground = _palette.TextPrimary;
                }
                else
                {
                    _micTileCard.Background = _palette.CardBackground;
                    _micTileCard.BorderBrush = _palette.CardBorder;
                    UpdateCircleBadge(_micTileBadge, "mic", green, false, 14);
                    _micTileTitle.Text = UiLocalizer.T("一键闭麦", "Mic Mute");
                    _micTileTitle.Foreground = _palette.TextPrimary;
                    _micTileSub.Text = audio.MutedMicCount > 0
                        ? string.Format(UiLocalizer.T("{0}/{1} 静音中", "{0}/{1} muted"), audio.MutedMicCount, audio.ActiveMicCount)
                        : string.Format(UiLocalizer.T("收音中 · {0} 台", "Active · {0}"), audio.ActiveMicCount);
                    _micTileSub.Foreground = _palette.TextSecondary;
                }
            }

            _lastVolPct = audio.MasterVolumePct;
            _lastVolMuted = audio.MasterMuted;
            if (_volRowHost != null)
            {
                _volRowHost.ToolTip = UiLocalizer.T("系统音量 · ", "Volume · ") + audio.DefaultOutputName + UiLocalizer.T("（点击左侧喇叭图标可静音）", " (click speaker icon to mute)");
            }
            if (_volSlider != null && _volValText != null)
            {
                _volSlider.SetIconAndBrush(
                    audio.MasterMuted ? "speaker-mute" : "speaker",
                    audio.MasterMuted ? _palette.TextTertiary : _palette.AccentBlue);
                _volSlider.SetExternalValue(audio.MasterVolumePct);

                if (!_volSlider.IsDragging)
                {
                    _volValText.Text = audio.MasterMuted ? UiLocalizer.T("静音", "Mute") : (audio.MasterVolumePct.ToString() + "%");
                    _volValText.Foreground = audio.MasterMuted ? _palette.AccentRed : _palette.TextSecondary;
                }
            }
            UpdateSlidersCollapsedSummary();
        }

        private void UpdateDisplayVisuals(List<DisplayBrightnessItem> monitors)
        {
            if (_dispSlider == null || _dispLabel == null || _dispValText == null || _dispMultiHost == null) return;

            List<DisplayBrightnessItem> controllable = new List<DisplayBrightnessItem>();
            if (monitors != null)
            {
                for (int i = 0; i < monitors.Count; i++)
                {
                    if (monitors[i].SupportsControl) controllable.Add(monitors[i]);
                }
            }

            if (controllable.Count == 0)
            {
                _lastPrimaryDispPct = -1;
                _dispLabel.Text = UiLocalizer.T("主屏", "Main");
                _dispValText.Text = UiLocalizer.T("无", "N/A");
                if (_dispRowHost != null) _dispRowHost.ToolTip = UiLocalizer.T("未检测到 DDC/CI 亮度支持（点击可重新探测）", "No DDC/CI display detected");
                _dispSlider.SetEnabledState(false);
                _dispMultiHost.Children.Clear();
                _lastMonitorsSig = "NONE";
                UpdateSlidersCollapsedSummary();
                return;
            }

            DisplayBrightnessItem primary = controllable[0];
            _lastPrimaryDispPct = primary.CurrentPct;
            _dispSlider.SetEnabledState(true);
            _dispLabel.Text = UiLocalizer.T("主屏", "Main");
            if (_dispRowHost != null)
            {
                _dispRowHost.ToolTip = controllable.Count == 1
                    ? (UiLocalizer.T("主显示器 · ", "Main Display · ") + primary.Name)
                    : string.Format(UiLocalizer.T("同步调节 {0} 台显示器（主屏: {1}）", "Syncing {0} displays (Main: {1})"), controllable.Count, primary.Name);
            }

            if (!_dispSlider.IsDragging)
            {
                _dispSlider.SetExternalValue(primary.CurrentPct);
                _dispValText.Text = primary.CurrentPct.ToString() + "%";
            }
            UpdateSlidersCollapsedSummary();

            // If 2+ controllable monitors exist, show optional per-monitor toggle & sliders
            string sig = controllable.Count.ToString() + "|" + (_expandMultiMonitors ? "1" : "0");
            for (int i = 0; i < controllable.Count; i++) sig += "|" + controllable[i].Id;

            if (!string.Equals(sig, _lastMonitorsSig, StringComparison.Ordinal))
            {
                _lastMonitorsSig = sig;
                _dispMultiHost.Children.Clear();
                if (controllable.Count > 1)
                {
                    TextBlock toggle = CreateText(
                        _expandMultiMonitors ? UiLocalizer.T("收起分屏调节 ▴", "Hide per-display ▴") : UiLocalizer.T("展开分屏单独调节 ▾", "Per-display sliders ▾"),
                        10, FontWeights.Normal, _palette.AccentBlue);
                    toggle.Margin = new Thickness(36, 4, 0, 0);
                    toggle.Cursor = Cursors.Hand;
                    toggle.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                    {
                        e.Handled = true;
                        _expandMultiMonitors = !_expandMultiMonitors;
                        _lastMonitorsSig = "";
                        UpdateDisplayVisuals(_controller.Display.GetMonitorsSnapshot());
                    };
                    _dispMultiHost.Children.Add(toggle);

                    if (_expandMultiMonitors)
                    {
                        for (int i = 0; i < controllable.Count; i++)
                        {
                            DisplayBrightnessItem mon = controllable[i];
                            string capId = mon.Id;
                            Grid subRow = new Grid { Margin = new Thickness(0, 5, 0, 0) };
                            subRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
                            subRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            subRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

                            TextBlock mn = CreateText(UiLocalizer.T("屏", "D") + (i + 1).ToString(), 10, FontWeights.Normal, _palette.TextTertiary);
                            mn.VerticalAlignment = VerticalAlignment.Center;
                            mn.ToolTip = mon.Name;
                            TextBlock mv = CreateText(mon.CurrentPct.ToString() + "%", 10, FontWeights.SemiBold, _palette.TextSecondary);
                            mv.HorizontalAlignment = HorizontalAlignment.Right;
                            mv.VerticalAlignment = VerticalAlignment.Center;

                            ApplePillSlider subSlider = new ApplePillSlider(
                                "monitor",
                                mon.CurrentPct,
                                _palette,
                                _palette.AccentAmber,
                                delegate(int v)
                                {
                                    mv.Text = v.ToString() + "%";
                                    _controller.Display.SetMonitorBrightnessAsync(capId, v);
                                },
                                delegate(int v)
                                {
                                    mv.Text = v.ToString() + "%";
                                    _controller.Display.SetMonitorBrightnessAsync(capId, v);
                                },
                                null,
                                18.0);
                            Grid.SetColumn(mn, 0);
                            Grid.SetColumn(subSlider, 1);
                            Grid.SetColumn(mv, 2);
                            subRow.Children.Add(mn);
                            subRow.Children.Add(subSlider);
                            subRow.Children.Add(mv);
                            _dispMultiHost.Children.Add(subRow);
                        }
                    }
                }
            }
        }

        private void UpdateMiniScreenSlider(AggregatedTelemetry tel)
        {
            if (_miniSlider == null || _miniLabel == null || _miniValText == null) return;

            if (!tel.MiniScreenConnected || tel.MiniScreen == null)
            {
                _lastMiniPct = -1;
                _miniLabel.Text = UiLocalizer.T("副屏", "LCD");
                _miniLabel.Foreground = _palette.AccentBlue;
                _miniLabel.Cursor = Cursors.Hand;
                _miniLabel.ToolTip = UiLocalizer.T("MiniScreen 未运行，点击启动", "MiniScreen offline — click to start");
                _miniLabel.MouseLeftButtonUp -= StartMiniScreenClick;
                _miniLabel.MouseLeftButtonUp += StartMiniScreenClick;

                _miniValText.Text = UiLocalizer.T("离线", "Off");
                _miniSlider.SetEnabledState(false);
                if (_miniThemeBtn != null) _miniThemeBtn.Visibility = Visibility.Collapsed;
                UpdateMiniPowerBtnVisual(false, false);
                UpdateSlidersCollapsedSummary();
                return;
            }

            _miniLabel.Foreground = _palette.TextSecondary;
            _miniLabel.Cursor = Cursors.Arrow;
            _miniLabel.MouseLeftButtonUp -= StartMiniScreenClick;

            MiniScreenSnapshotDto m = tel.MiniScreen;
            _currentMiniThemeId = string.IsNullOrEmpty(m.ThemeId) ? "apple_dark" : m.ThemeId;
            _currentMiniPowerOn = m.ScreenOn;
            _lastMiniPct = m.Brightness;

            if (_miniRowHost != null)
            {
                string st = !m.LcdConnected
                    ? UiLocalizer.T("未连接", "Disconnected")
                    : (m.ScreenOn ? (UiLocalizer.T("已连接 ", "Connected ") + m.ActivePort) : (UiLocalizer.T("已熄屏 ", "Backlight off ") + m.ActivePort));
                _miniRowHost.ToolTip = UiLocalizer.T("桌面副屏 · ", "MiniScreen · ") + st;
            }

            if (_miniThemeBtn != null && _miniThemeBtnText != null)
            {
                _miniThemeBtn.Visibility = Visibility.Visible;
                _miniThemeBtnText.Text = FormatMiniThemeLabel(_currentMiniThemeId);
            }

            UpdateMiniPowerBtnVisual(m.ScreenOn, m.LcdConnected);
            _miniSlider.SetEnabledState(m.LcdConnected && m.ScreenOn);

            if (!_miniSlider.IsDragging)
            {
                _miniSlider.SetExternalValue(m.Brightness);
                _miniValText.Text = !m.LcdConnected
                    ? UiLocalizer.T("断开", "N/A")
                    : (m.ScreenOn ? (m.Brightness.ToString() + "%") : UiLocalizer.T("熄屏", "Off"));
            }
            UpdateSlidersCollapsedSummary();
        }

        private void StartMiniScreenClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            _controller.Bridge.StartServiceAsync("MiniScreen");
        }

        private void UpdateMiniPowerBtnVisual(bool on, bool online)
        {
            if (_miniPowerBtn == null) return;
            if (!online)
            {
                _miniPowerBtn.Background = _palette.SegmentTrack;
                _miniPowerBtn.Child = VectorIcons.Create("screen-power", _palette.TextTertiary, 12, 1.85);
            }
            else if (on)
            {
                _miniPowerBtn.Background = _palette.InactiveBadgeBackground(Color.FromRgb(56, 210, 255));
                _miniPowerBtn.Child = VectorIcons.Create("screen-power", _palette.AccentCyan, 12, 1.85);
            }
            else
            {
                _miniPowerBtn.Background = _palette.SegmentTrack;
                _miniPowerBtn.Child = VectorIcons.Create("screen-power", _palette.TextSecondary, 12, 1.85);
            }
        }

        private void CycleMiniScreenTheme()
        {
            string next;
            if (string.Equals(_currentMiniThemeId, "apple_dark", StringComparison.OrdinalIgnoreCase)) next = "cs2_gaming";
            else if (string.Equals(_currentMiniThemeId, "cs2_gaming", StringComparison.OrdinalIgnoreCase)) next = "minimal_clock";
            else next = "apple_dark";

            _currentMiniThemeId = next;
            if (_miniThemeBtnText != null) _miniThemeBtnText.Text = FormatMiniThemeLabel(next);
            _controller.Bridge.SetMiniScreenTheme(next);
        }

        private void UpdateBatterySection(AggregatedTelemetry tel)
        {
            if (_batSummaryText == null || _batBodyHost == null) return;

            if (!tel.BatteryConnected || tel.Battery == null)
            {
                _batSummaryText.Text = UiLocalizer.T("服务未运行", "Offline");
                if (_lastBatterySig != "OFFLINE")
                {
                    _lastBatterySig = "OFFLINE";
                    Grid row = new Grid();
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    TextBlock msg = CreateText(UiLocalizer.T("BatteryHub 未运行，无法获取无线外设电量", "BatteryHub is not running"), 11, FontWeights.Normal, _palette.TextSecondary);
                    msg.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(msg, 0);
                    row.Children.Add(msg);

                    Border btn = CreateCompactActionPill(UiLocalizer.T("启动服务", "Start"), _palette.AccentGreen, delegate()
                    {
                        _controller.Bridge.StartServiceAsync("BatteryHub");
                    });
                    Grid.SetColumn(btn, 1);
                    row.Children.Add(btn);
                    _batBodyHost.Content = row;
                }
                return;
            }

            BatteryHubSnapshotDto b = tel.Battery;
            List<BatteryDeviceDto> devs = b.Devices ?? new List<BatteryDeviceDto>();

            if (devs.Count == 0)
            {
                _batSummaryText.Text = UiLocalizer.T("0 台外设", "0 devices");
                if (_lastBatterySig != "EMPTY")
                {
                    _lastBatterySig = "EMPTY";
                    TextBlock empty = CreateText(UiLocalizer.T("未检测到无线外设（点击右上角刷新可重新扫描）", "No wireless peripherals detected (click refresh)"), 11, FontWeights.Normal, _palette.TextSecondary);
                    empty.Margin = new Thickness(1, 2, 0, 2);
                    _batBodyHost.Content = empty;
                }
                return;
            }

            string devUnit = devs.Count == 1 ? "device" : "devices";
            _batSummaryText.Text = b.LowestPercent >= 0
                ? string.Format(UiLocalizer.T("{0} 台 · 最低 {1}%", "{0} " + devUnit + " · min {1}%"), devs.Count, b.LowestPercent)
                : string.Format(UiLocalizer.T("{0} 台 · 休眠中", "{0} " + devUnit + " · sleeping"), devs.Count);
            _batSummaryText.Foreground = b.AnyLowAlert ? _palette.AccentRed : _palette.TextSecondary;

            string sig = BuildBatterySig(devs);
            if (string.Equals(sig, _lastBatterySig, StringComparison.Ordinal)) return;
            _lastBatterySig = sig;

            if (devs.Count == 1)
            {
                _batBodyHost.Content = BuildSingleBatteryHorizontalRow(devs[0]);
                return;
            }

            int cols = Math.Max(2, Math.Min(4, devs.Count));
            UniformGrid grid = new UniformGrid();
            grid.Columns = cols;

            int showCount = Math.Min(8, devs.Count);
            for (int i = 0; i < showCount; i++)
            {
                grid.Children.Add(BuildBatteryRingCell(devs[i], cols));
            }
            _batBodyHost.Content = grid;
        }

        private UIElement BuildSingleBatteryHorizontalRow(BatteryDeviceDto d)
        {
            bool charging = string.Equals(d.State, "Charging", StringComparison.OrdinalIgnoreCase);
            bool sleeping = string.Equals(d.State, "Sleeping", StringComparison.OrdinalIgnoreCase);
            Brush ringBrush = ResolveBatteryRingBrush(d, charging, sleeping);

            Grid row = new Grid { Margin = new Thickness(2, 1, 2, 1) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            UIElement ring = BuildRingGraphic(d, ringBrush, charging, sleeping, 44);
            Grid.SetColumn(ring, 0);
            row.Children.Add(ring);

            StackPanel info = new StackPanel { Margin = new Thickness(11, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            TextBlock name = CreateText(d.DisplayName, 12.5, FontWeights.SemiBold, _palette.TextPrimary);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            info.Children.Add(name);

            string subLine = FormatConnectionCn(d.Connection) + " · " + FormatBatteryStateCn(d.State, d.IsFromCache);
            TextBlock sub = CreateText(subLine, 10.5, FontWeights.Normal, _palette.TextSecondary);
            sub.Margin = new Thickness(0, 2, 0, 0);
            info.Children.Add(sub);
            Grid.SetColumn(info, 1);
            row.Children.Add(info);

            string pctStr = d.Percent >= 0 ? (d.Percent.ToString() + "%") : "--";
            TextBlock pct = CreateText(pctStr, 17, FontWeights.SemiBold,
                d.IsLowBattery && !charging ? _palette.AccentRed : (sleeping ? _palette.TextSecondary : _palette.TextPrimary));
            pct.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(pct, 2);
            row.Children.Add(pct);

            return row;
        }

        private Brush ResolveBatteryRingBrush(BatteryDeviceDto d, bool charging, bool sleeping)
        {
            if (charging) return _palette.AccentGreen;
            if (sleeping || d.Percent < 0) return _palette.TextTertiary;
            if (d.IsLowBattery || d.Percent <= 20) return _palette.AccentRed;
            if (d.Percent <= 35) return _palette.AccentAmber;
            return _palette.AccentGreen;
        }

        private UIElement BuildRingGraphic(BatteryDeviceDto d, Brush ringBrush, bool charging, bool sleeping, double size)
        {
            Grid ringWrap = new Grid();
            ringWrap.Width = size;
            ringWrap.Height = size;
            ringWrap.HorizontalAlignment = HorizontalAlignment.Center;

            double stroke = 4.0;
            double circleSize = size - stroke;
            Ellipse track = new Ellipse();
            track.Width = circleSize;
            track.Height = circleSize;
            track.Stroke = _palette.SegmentTrack;
            track.StrokeThickness = stroke;
            ringWrap.Children.Add(track);

            if (d.Percent > 0)
            {
                double sweep = 360.0 * Math.Min(100, d.Percent) / 100.0;
                Path arc = new Path();
                arc.Data = AppleControls.CreateArcGeometry(size / 2.0, size / 2.0, (circleSize - stroke) / 2.0, 0.0, sweep);
                arc.Stroke = ringBrush;
                arc.StrokeThickness = stroke;
                arc.StrokeStartLineCap = PenLineCap.Round;
                arc.StrokeEndLineCap = PenLineCap.Round;
                ringWrap.Children.Add(arc);
            }

            UIElement devIcon = VectorIcons.Create(
                BatteryKindIconKey(d.Kind),
                sleeping ? _palette.TextTertiary : _palette.TextPrimary,
                16,
                1.75);
            devIcon.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            devIcon.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            ringWrap.Children.Add(devIcon);

            if (charging)
            {
                Border boltBadge = new Border();
                boltBadge.Width = 15;
                boltBadge.Height = 15;
                boltBadge.CornerRadius = new CornerRadius(7.5);
                boltBadge.Background = _palette.AccentGreen;
                boltBadge.HorizontalAlignment = HorizontalAlignment.Right;
                boltBadge.VerticalAlignment = VerticalAlignment.Bottom;
                boltBadge.Child = VectorIcons.Create("bolt", Brushes.White, 9, 1.9);
                ringWrap.Children.Add(boltBadge);
            }
            return ringWrap;
        }

        private UIElement BuildBatteryRingCell(BatteryDeviceDto d, int cols)
        {
            bool charging = string.Equals(d.State, "Charging", StringComparison.OrdinalIgnoreCase);
            bool sleeping = string.Equals(d.State, "Sleeping", StringComparison.OrdinalIgnoreCase);
            Brush ringBrush = ResolveBatteryRingBrush(d, charging, sleeping);

            StackPanel cell = new StackPanel();
            cell.HorizontalAlignment = HorizontalAlignment.Center;
            cell.Margin = new Thickness(2, 2, 2, 2);
            cell.ToolTip = string.Format(UiLocalizer.T("{0}\n状态: {1} · 电量: {2}", "{0}\nStatus: {1} · Battery: {2}"),
                d.DisplayName,
                FormatBatteryStateCn(d.State, d.IsFromCache),
                d.Percent >= 0 ? (d.Percent.ToString() + "%") : "--");

            cell.Children.Add(BuildRingGraphic(d, ringBrush, charging, sleeping, 46));

            string pctStr = d.Percent >= 0 ? (d.Percent.ToString() + "%") : "--";
            TextBlock pctTb = CreateText(pctStr, 11.5, FontWeights.SemiBold,
                d.IsLowBattery && !charging ? _palette.AccentRed : (sleeping ? _palette.TextSecondary : _palette.TextPrimary));
            pctTb.HorizontalAlignment = HorizontalAlignment.Center;
            pctTb.Margin = new Thickness(0, 3, 0, 0);
            cell.Children.Add(pctTb);

            int maxChars = cols <= 2 ? 14 : (cols == 3 ? 10 : 8);
            double maxW = cols <= 2 ? 140 : (cols == 3 ? 98 : 76);
            TextBlock nameTb = CreateText(TrimLabel(d.DisplayName, maxChars), 10, FontWeights.Normal, _palette.TextSecondary);
            nameTb.HorizontalAlignment = HorizontalAlignment.Center;
            nameTb.TextTrimming = TextTrimming.CharacterEllipsis;
            nameTb.MaxWidth = maxW;
            cell.Children.Add(nameTb);

            return cell;
        }

        private void UpdateHardwareSection(AggregatedTelemetry tel)
        {
            if (_hwCpuVal == null || _hwGpuVal == null || _hwRamVal == null || _hwNetVal == null) return;

            if (!tel.MiniScreenConnected || tel.MiniScreen == null)
            {
                _hwTopLeft.Text = UiLocalizer.T("实时硬件（基础模式）", "Telemetry (Basic)");
                _hwFpsBadge.Visibility = Visibility.Collapsed;
                _hwAnomalyBadge.Visibility = Visibility.Collapsed;
                if (_hwCpuTitle != null) _hwCpuTitle.Text = "CPU";
                _hwCpuVal.Text = string.Format(UiLocalizer.T("占用 {0:0}%", "Load {0:0}%"), tel.FallbackCpuLoadPct);
                _hwCpuSub.Text = UiLocalizer.T("副屏服务未运行", "MiniScreen offline");
                if (_hwGpuTitle != null) _hwGpuTitle.Text = "GPU";
                _hwGpuVal.Text = "--";
                _hwGpuSub.Text = UiLocalizer.T("启动 MiniScreen 获取", "Start MiniScreen");
                _hwRamVal.Text = tel.FallbackRamTotalGB > 0
                    ? string.Format("{0:0.0} / {1:0} GB", tel.FallbackRamUsedGB, tel.FallbackRamTotalGB)
                    : "--";
                if (_hwRamSub != null) _hwRamSub.Text = string.Format("{0:0}%", tel.FallbackRamPct);
                UpdateRamBar(tel.FallbackRamPct);
                _hwNetVal.Text = "--";
                _hwNetSub.Text = UiLocalizer.T("离线", "Offline");
                if (_hwSessionRow != null) _hwSessionRow.Visibility = Visibility.Collapsed;
                return;
            }

            MiniScreenSnapshotDto m = tel.MiniScreen;

            if (m.HasFps && m.Fps >= 10f)
            {
                _hwTopLeft.Text = string.IsNullOrEmpty(m.FpsAppName) ? UiLocalizer.T("游戏中", "In-Game") : TrimLabel(m.FpsAppName, 12);
                string fpsTxt = m.Fps1PctLow > 0f
                    ? string.Format("{0:0} FPS · 1%L {1:0}", m.Fps, m.Fps1PctLow)
                    : string.Format("{0:0} FPS", m.Fps);
                _hwFpsBadgeText.Text = fpsTxt;
                _hwFpsBadge.Background = m.Fps >= 90f ? _palette.AccentGreen : (m.Fps >= 50f ? _palette.AccentAmber : _palette.AccentRed);
                _hwFpsBadge.Visibility = Visibility.Visible;
            }
            else
            {
                _hwTopLeft.Text = m.EtwActive
                    ? UiLocalizer.T("实时硬件 · ETW", "Telemetry · ETW")
                    : (m.RtssRunning ? UiLocalizer.T("实时硬件 · RTSS", "Telemetry · RTSS") : UiLocalizer.T("实时硬件", "Telemetry"));
                _hwFpsBadge.Visibility = Visibility.Collapsed;
            }

            if (m.AnomalySessionCount > 0)
            {
                _hwAnomalyText.Text = UiLocalizer.T("异常 ", "Alerts ") + m.AnomalySessionCount.ToString();
                _hwAnomalyBadge.Visibility = Visibility.Visible;
            }
            else
            {
                _hwAnomalyBadge.Visibility = Visibility.Collapsed;
            }

            // CPU rich tile
            if (_hwCpuTitle != null)
            {
                _hwCpuTitle.Text = ShortCpuLabel(m.CpuName);
            }
            if (m.CpuAvailable)
            {
                _hwCpuVal.Text = m.CpuTempC > 0f
                    ? string.Format("{0:0}°C · {1:0}%", m.CpuTempC, m.CpuLoadPct)
                    : string.Format(UiLocalizer.T("负载 {0:0}%", "Load {0:0}%"), m.CpuLoadPct);
                _hwCpuSub.Text = m.CpuPowerW > 0f
                    ? string.Format("{0:0.00} GHz · {1:0}W", m.CpuClockGHz, m.CpuPowerW)
                    : string.Format("{0:0.00} GHz", m.CpuClockGHz);
            }
            else
            {
                _hwCpuVal.Text = string.Format(UiLocalizer.T("负载 {0:0}%", "Load {0:0}%"), m.CpuLoadPct);
                _hwCpuSub.Text = UiLocalizer.T("温度传感器未就绪", "Temp sensor unavailable");
            }

            // GPU rich tile
            if (_hwGpuTitle != null)
            {
                _hwGpuTitle.Text = ShortGpuLabel(m.GpuName);
            }
            if (m.GpuAvailable)
            {
                _hwGpuVal.Text = m.GpuTempC > 0f
                    ? string.Format("{0:0}°C · {1:0}%", m.GpuTempC, m.GpuLoadPct)
                    : string.Format(UiLocalizer.T("负载 {0:0}%", "Load {0:0}%"), m.GpuLoadPct);
                _hwGpuSub.Text = m.GpuPowerW > 0f
                    ? string.Format(UiLocalizer.T("显存 {0:0.0}/{1:0}G · {2:0}W", "VRAM {0:0.0}/{1:0}G · {2:0}W"), m.GpuVramUsedGB, m.GpuVramTotalGB, m.GpuPowerW)
                    : string.Format(UiLocalizer.T("显存 {0:0.0}/{1:0}G", "VRAM {0:0.0}/{1:0}G"), m.GpuVramUsedGB, m.GpuVramTotalGB);
                if (_hwGpuBox != null)
                {
                    _hwGpuBox.ToolTip = string.Format(
                        UiLocalizer.T("{0}\n核心频率: {1:0} MHz · 功耗: {2:0.0}W · 风扇: {3:0}%", "{0}\nCore Clock: {1:0} MHz · Power: {2:0.0}W · Fan: {3:0}%"),
                        m.GpuName, m.GpuClockMHz, m.GpuPowerW, m.GpuFanPct);
                }
            }
            else
            {
                _hwGpuVal.Text = "--";
                _hwGpuSub.Text = UiLocalizer.T("未检测到显卡", "No GPU detected");
            }

            // RAM rich tile
            _hwRamVal.Text = m.RamTotalGB > 0f
                ? string.Format("{0:0.0} / {1:0} GB", m.RamUsedGB, m.RamTotalGB)
                : string.Format("{0:0}%", m.RamPct);
            if (_hwRamSub != null) _hwRamSub.Text = string.Format("{0:0}%", m.RamPct);
            UpdateRamBar(m.RamPct);

            // Network & Latency tile
            if (m.HasPing)
            {
                _hwNetVal.Text = "Ping " + m.PingMs.ToString() + "ms";
                _hwNetVal.Foreground = m.PingMs >= 80
                    ? _palette.AccentRed
                    : (m.PingMs >= 50 ? _palette.AccentAmber : _palette.AccentGreen);
            }
            else
            {
                _hwNetVal.Text = UiLocalizer.T("Ping 超时", "Ping timeout");
                _hwNetVal.Foreground = _palette.AccentRed;
            }
            _hwNetSub.Text = string.Format("↓ {0} · ↑ {1}", FormatRateCompact(m.NetDownBytesPerSec), FormatRateCompact(m.NetUpBytesPerSec));

            // Session summary row
            if (_hwSessionRow != null && _hwSessionText != null)
            {
                _hwSessionRow.Visibility = Visibility.Visible;
                if (m.HasLiveSession && m.LiveSessionAvgFps > 0f)
                {
                    _hwSessionText.Text = string.Format(
                        UiLocalizer.T("本局 {0} ({1}) · 均 {2:0} · Low {3:0} / 均L {4:0}", "Live {0} ({1}) · Avg {2:0} · 1%L {3:0}/{4:0}"),
                        TrimLabel(m.LiveSessionApp, 10),
                        FormatShortDur(m.LiveSessionDurationSec),
                        m.LiveSessionAvgFps,
                        m.LiveSession1PctLow,
                        m.LiveSessionAvg1PctLow);
                }
                else if (m.HasLastSession && m.LastSessionAvgFps > 0f)
                {
                    _hwSessionText.Text = string.Format(
                        UiLocalizer.T("上局 {0} ({1}) · 均 {2:0} · Low {3:0} / 均L {4:0}", "Last {0} ({1}) · Avg {2:0} · 1%L {3:0}/{4:0}"),
                        TrimLabel(m.LastSessionApp, 10),
                        FormatShortDur(m.LastSessionDurationSec),
                        m.LastSessionAvgFps,
                        m.LastSession1PctLow,
                        m.LastSessionAvg1PctLow);
                }
                else
                {
                    _hwSessionText.Text = UiLocalizer.T("帧率会话 · 退游自动统计 (保留7天/30条)", "FPS Sessions · Auto-logged (7d / 30 max)");
                }
            }
        }

        private void UpdateRamBar(float ramPct)
        {
            if (_hwRamBarFill == null) return;
            double clamped = Math.Max(0.0, Math.Min(100.0, ramPct));
            // Each tile inside 376px shell has ~145px usable inner width
            double parentW = 142.0;
            FrameworkElement parent = _hwRamBarFill.Parent as FrameworkElement;
            if (parent != null && parent.ActualWidth > 20.0) parentW = parent.ActualWidth;
            _hwRamBarFill.Width = Math.Max(4.0, parentW * clamped / 100.0);
            _hwRamBarFill.Background = clamped >= 85.0
                ? _palette.AccentRed
                : (clamped >= 70.0 ? _palette.AccentAmber : _palette.AccentBlue);
        }

        private static string ShortCpuLabel(string name)
        {
            if (string.IsNullOrEmpty(name)) return "CPU";
            string s = name.Replace("AMD ", "").Replace("Intel ", "").Replace("Core ", "").Trim();
            if (s.StartsWith("Ryzen ", StringComparison.OrdinalIgnoreCase) && s.Length > 10)
            {
                // "Ryzen 7 7800X3D" -> "CPU · 7800X3D"
                int lastSp = s.LastIndexOf(' ');
                if (lastSp > 0 && lastSp < s.Length - 2) return "CPU · " + s.Substring(lastSp + 1);
            }
            return "CPU · " + TrimLabel(s, 14);
        }

        private static string ShortGpuLabel(string name)
        {
            if (string.IsNullOrEmpty(name)) return "GPU";
            string s = name.Replace("NVIDIA ", "").Replace("GeForce ", "").Trim();
            return "GPU · " + TrimLabel(s, 14);
        }

        private static string FormatRateCompact(double bytesPerSec)
        {
            if (bytesPerSec >= 1024.0 * 1024.0)
            {
                return string.Format("{0:0.0}M", bytesPerSec / (1024.0 * 1024.0));
            }
            if (bytesPerSec >= 1024.0)
            {
                return string.Format("{0:0}K", bytesPerSec / 1024.0);
            }
            return "0K";
        }

        private static string FormatShortDur(int sec)
        {
            if (sec < 60) return sec.ToString() + "s";
            int m = sec / 60;
            if (m < 60) return m.ToString() + "m";
            return (m / 60).ToString() + "h" + (m % 60).ToString() + "m";
        }

        // ==================== VIEW 2: AUDIO DEVICES SUB-VIEW ====================
        private UIElement BuildAudioView()
        {
            AudioSnapshot snap = _controller.Audio.GetSnapshot();
            StackPanel root = new StackPanel();

            root.Children.Add(BuildSubViewHeader(UiLocalizer.T("音频设备", "Audio Devices"), delegate()
            {
                _currentView = ViewKind.Main;
                RebuildUI();
            }));

            // Playback outputs
            TextBlock outTitle = CreateText(UiLocalizer.T("输出设备（点击切换默认播放）", "Output Devices (click to set default)"), 11, FontWeights.SemiBold, _palette.TextSecondary);
            outTitle.Margin = new Thickness(3, 2, 0, 6);
            root.Children.Add(outTitle);

            StackPanel outStack = new StackPanel();
            if (snap.OutputDevices.Count == 0)
            {
                outStack.Children.Add(CreateText(UiLocalizer.T("未检测到活动播放设备", "No active playback devices"), 11.5, FontWeights.Normal, _palette.TextSecondary));
            }
            else
            {
                for (int i = 0; i < snap.OutputDevices.Count; i++)
                {
                    if (i > 0) outStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 4, 0, 4)));
                    AudioDeviceItem dev = snap.OutputDevices[i];
                    string capId = dev.Id;

                    Grid row = new Grid();
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    Border iconBadge = CreateCircleBadge(
                        dev.IsMuted ? "speaker-mute" : "speaker",
                        dev.IsDefault ? Color.FromRgb(10, 132, 255) : Color.FromRgb(142, 142, 147),
                        dev.IsDefault,
                        28,
                        13);
                    Grid.SetColumn(iconBadge, 0);
                    row.Children.Add(iconBadge);

                    StackPanel txt = new StackPanel { Margin = new Thickness(9, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                    TextBlock nm = CreateText(dev.ShortName, 12, dev.IsDefault ? FontWeights.SemiBold : FontWeights.Normal, _palette.TextPrimary);
                    nm.TextTrimming = TextTrimming.CharacterEllipsis;
                    TextBlock full = CreateText(dev.Name, 10, FontWeights.Normal, _palette.TextTertiary);
                    full.TextTrimming = TextTrimming.CharacterEllipsis;
                    txt.Children.Add(nm);
                    txt.Children.Add(full);
                    Grid.SetColumn(txt, 1);
                    row.Children.Add(txt);

                    if (dev.IsDefault)
                    {
                        UIElement chk = VectorIcons.Create("check", _palette.AccentBlue, 15, 2.0);
                        chk.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
                        Grid.SetColumn(chk, 2);
                        row.Children.Add(chk);
                    }

                    Border itemWrap = new Border();
                    itemWrap.CornerRadius = new CornerRadius(10);
                    itemWrap.Padding = new Thickness(6, 6, 8, 6);
                    itemWrap.Background = Brushes.Transparent;
                    itemWrap.Cursor = Cursors.Hand;
                    itemWrap.Child = row;
                    itemWrap.MouseEnter += delegate(object s, MouseEventArgs e) { itemWrap.Background = _palette.GhostHover; };
                    itemWrap.MouseLeave += delegate(object s, MouseEventArgs e) { itemWrap.Background = Brushes.Transparent; };
                    itemWrap.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                    {
                        e.Handled = true;
                        _controller.Audio.SetDefaultOutputDevice(capId);
                        RebuildUI();
                    };

                    outStack.Children.Add(itemWrap);
                }
            }
            Border outCard = AppleControls.CreateCard(_palette, outStack, new Thickness(8, 8, 8, 8));
            outCard.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(outCard);

            // Per-App Volume Mixer (CoreAudio IAudioSessionManager2)
            List<AudioAppSessionItem> appSessions = _controller.Audio.GetAppSessions();
            TextBlock mixTitle = CreateText(
                appSessions.Count > 0
                    ? string.Format(UiLocalizer.T("应用音量混音器（{0} 个应用）", "App Volume Mixer ({0})"), appSessions.Count)
                    : UiLocalizer.T("应用音量混音器", "App Volume Mixer"),
                11,
                FontWeights.SemiBold,
                _palette.TextSecondary);
            mixTitle.Margin = new Thickness(3, 0, 0, 6);
            root.Children.Add(mixTitle);

            StackPanel mixStack = new StackPanel();
            if (appSessions.Count == 0)
            {
                mixStack.Children.Add(CreateText(UiLocalizer.T("当前无发声应用会话", "No active audio sessions"), 11, FontWeights.Normal, _palette.TextSecondary));
            }
            else
            {
                for (int i = 0; i < appSessions.Count; i++)
                {
                    if (i > 0) mixStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 7, 0, 7)));
                    AudioAppSessionItem app = appSessions[i];
                    string capKey = app.GroupKey;
                    bool capMuted = app.IsMuted;

                    StackPanel appRow = new StackPanel();

                    Grid topLine = new Grid { Margin = new Thickness(1, 0, 1, 4) };
                    topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    StackPanel nameWrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    if (app.IsActive)
                    {
                        nameWrap.Children.Add(new Ellipse
                        {
                            Width = 6,
                            Height = 6,
                            Fill = _palette.AccentGreen,
                            Margin = new Thickness(0, 1, 5, 0),
                            VerticalAlignment = VerticalAlignment.Center
                        });
                    }
                    TextBlock appName = CreateText(app.DisplayName, 11.5, app.IsActive ? FontWeights.SemiBold : FontWeights.Normal, _palette.TextPrimary);
                    appName.TextTrimming = TextTrimming.CharacterEllipsis;
                    appName.MaxWidth = 220;
                    nameWrap.Children.Add(appName);
                    Grid.SetColumn(nameWrap, 0);
                    topLine.Children.Add(nameWrap);

                    TextBlock pctTxt = CreateText(
                        capMuted ? UiLocalizer.T("静音", "Muted") : (app.VolumePct.ToString() + "%"),
                        10.5,
                        FontWeights.SemiBold,
                        capMuted ? _palette.AccentRed : _palette.TextSecondary);
                    Grid.SetColumn(pctTxt, 1);
                    topLine.Children.Add(pctTxt);
                    appRow.Children.Add(topLine);

                    ApplePillSlider appSlider = null;
                    appSlider = new ApplePillSlider(
                        capMuted ? "speaker-mute" : "speaker",
                        app.VolumePct,
                        _palette,
                        capMuted ? _palette.TextTertiary : _palette.AccentBlue,
                        delegate(int v)
                        {
                            pctTxt.Text = v.ToString() + "%";
                            pctTxt.Foreground = _palette.TextSecondary;
                            appSlider.SetIconAndBrush("speaker", _palette.AccentBlue);
                            _controller.Audio.SetAppSessionVolumePct(capKey, v);
                        },
                        delegate(int v)
                        {
                            _controller.Audio.SetAppSessionVolumePct(capKey, v);
                        },
                        delegate()
                        {
                            _controller.Audio.ToggleAppSessionMute(capKey);
                            RebuildUI();
                        },
                        19.0);
                    appRow.Children.Add(appSlider);
                    mixStack.Children.Add(appRow);
                }
            }
            Border mixCard = AppleControls.CreateCard(_palette, mixStack, new Thickness(11, 9, 11, 10));
            mixCard.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(mixCard);

            // Microphones summary & quick toggle
            Grid micHdr = new Grid { Margin = new Thickness(3, 2, 3, 6) };
            micHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            micHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            micHdr.Children.Add(CreateText(
                string.Format(UiLocalizer.T("输入麦克风（{0} 台活动）", "Microphones ({0} active)"), snap.InputDevices.Count),
                11, FontWeights.SemiBold, _palette.TextSecondary));

            Border micAllBtn = CreateCompactActionPill(
                snap.MicMuted ? UiLocalizer.T("全部取消闭麦", "Unmute All") : UiLocalizer.T("一键全部闭麦", "Mute All"),
                snap.MicMuted ? _palette.AccentGreen : _palette.AccentRed,
                delegate()
                {
                    _controller.Audio.ToggleMicrophoneMute();
                    RebuildUI();
                });
            Grid.SetColumn(micAllBtn, 1);
            micHdr.Children.Add(micAllBtn);
            root.Children.Add(micHdr);

            StackPanel inStack = new StackPanel();
            if (snap.InputDevices.Count == 0)
            {
                inStack.Children.Add(CreateText(UiLocalizer.T("未检测到活动麦克风", "No active microphones"), 11.5, FontWeights.Normal, _palette.TextSecondary));
            }
            else
            {
                for (int i = 0; i < snap.InputDevices.Count; i++)
                {
                    if (i > 0) inStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 6, 0, 6)));
                    AudioDeviceItem mic = snap.InputDevices[i];
                    Grid r = new Grid();
                    r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    r.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    TextBlock mn = CreateText(mic.ShortName + (mic.IsDefault ? UiLocalizer.T("（默认）", " (Default)") : ""), 11.5, FontWeights.Normal, _palette.TextPrimary);
                    mn.TextTrimming = TextTrimming.CharacterEllipsis;
                    TextBlock ms = CreateText(
                        mic.IsMuted ? UiLocalizer.T("已静音", "Muted") : UiLocalizer.T("收音中", "Active"),
                        11, FontWeights.SemiBold, mic.IsMuted ? _palette.AccentRed : _palette.AccentGreen);
                    Grid.SetColumn(mn, 0);
                    Grid.SetColumn(ms, 1);
                    r.Children.Add(mn);
                    r.Children.Add(ms);
                    inStack.Children.Add(r);
                }
            }
            root.Children.Add(AppleControls.CreateCard(_palette, inStack, new Thickness(12, 10, 12, 10)));

            return root;
        }

        // ==================== VIEW 2B: FPS SESSION HISTORY SUB-VIEW ====================
        private UIElement BuildFpsHistoryView()
        {
            List<FpsSessionRecord> records = _controller.Bridge.ReadFpsSessionHistory();
            StackPanel root = new StackPanel();

            root.Children.Add(BuildSubViewHeader(UiLocalizer.T("帧率会话记录", "FPS Session History"), delegate()
            {
                _confirmClearFpsArmed = false;
                _currentView = ViewKind.Main;
                RebuildUI();
            }));

            Grid bar = new Grid { Margin = new Thickness(2, 0, 2, 8) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock summary = CreateText(
                string.Format(UiLocalizer.T("最近 7 天共 {0} 局（上限 30 条）", "{0} sessions in last 7 days (max 30)"), records.Count),
                10.5,
                FontWeights.Normal,
                _palette.TextSecondary);
            summary.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(summary, 0);
            bar.Children.Add(summary);

            StackPanel barBtns = new StackPanel { Orientation = Orientation.Horizontal };
            barBtns.Children.Add(CreateSubtlePillButton(UiLocalizer.T("原始日志", "Raw Log"), delegate()
            {
                _controller.Bridge.OpenMiniScreenFpsLog();
            }));

            if (records.Count > 0)
            {
                Border clearBtn = _confirmClearFpsArmed
                    ? CreateCompactActionPill(UiLocalizer.T("确认清空", "Confirm"), _palette.AccentRed, delegate()
                    {
                        _confirmClearFpsArmed = false;
                        _controller.Bridge.ClearMiniScreenFpsLog();
                        RebuildUI();
                    })
                    : CreateSubtlePillButton(UiLocalizer.T("清空", "Clear"), delegate()
                    {
                        _confirmClearFpsArmed = true;
                        RebuildUI();
                    });
                clearBtn.Margin = new Thickness(6, 0, 0, 0);
                barBtns.Children.Add(clearBtn);
            }

            Grid.SetColumn(barBtns, 1);
            bar.Children.Add(barBtns);
            root.Children.Add(bar);

            if (records.Count == 0)
            {
                StackPanel empty = new StackPanel();
                empty.Children.Add(CreateText(UiLocalizer.T("暂无游戏帧率会话记录", "No FPS sessions recorded yet"), 12, FontWeights.SemiBold, _palette.TextPrimary));
                TextBlock hint = CreateText(
                    UiLocalizer.T(
                        "游玩任意游戏 ≥ 15 秒并退出后，MiniScreen 会通过 ETW 自动结算本局平均帧、整局 1% Low 与每秒平均 Low 并记录在此。",
                        "Play any game for ≥ 15s and exit; MiniScreen automatically records average FPS and 1% Low via ETW."),
                    10.5, FontWeights.Normal, _palette.TextSecondary);
                hint.TextWrapping = TextWrapping.Wrap;
                hint.Margin = new Thickness(0, 4, 0, 0);
                empty.Children.Add(hint);
                root.Children.Add(AppleControls.CreateCard(_palette, empty, new Thickness(12, 12, 12, 12)));
                return root;
            }

            int showMax = Math.Min(20, records.Count);
            for (int i = 0; i < showMax; i++)
            {
                FpsSessionRecord rec = records[i];
                StackPanel sp = new StackPanel();

                // Header: AppName + ETW badge | Duration + Timestamp
                Grid hdr = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(CreateText(rec.AppName, 12.5, FontWeights.SemiBold, _palette.TextPrimary));

                Border srcBadge = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    Background = _palette.InactiveBadgeBackground(Color.FromRgb(48, 209, 88)),
                    Child = CreateText(rec.Source, 9.5, FontWeights.SemiBold, _palette.AccentGreen)
                };
                left.Children.Add(srcBadge);
                Grid.SetColumn(left, 0);
                hdr.Children.Add(left);

                TextBlock meta = CreateText(rec.DurationText + " · " + rec.TimestampText, 10, FontWeights.Normal, _palette.TextSecondary);
                meta.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(meta, 1);
                hdr.Children.Add(meta);
                sp.Children.Add(hdr);

                // 3-column metrics strip: Avg / 1% Low / Avg 1% Low
                Grid metrics = new Grid();
                metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                Border avgBox = CreateSessionMetricBox(UiLocalizer.T("平均帧", "Avg FPS"), string.Format("{0:0.0}", rec.AvgFps), _palette.AccentBlue);
                Grid.SetColumn(avgBox, 0);
                metrics.Children.Add(avgBox);

                Border lowBox = CreateSessionMetricBox(UiLocalizer.T("整局 1% Low", "1% Low"), string.Format("{0:0.0}", rec.OnePctLow), _palette.AccentGreen);
                Grid.SetColumn(lowBox, 2);
                metrics.Children.Add(lowBox);

                Border avgLowBox = CreateSessionMetricBox(UiLocalizer.T("每秒均 Low", "Avg 1% Low"), string.Format("{0:0.0}", rec.AvgOnePctLow), _palette.AccentCyan);
                Grid.SetColumn(avgLowBox, 4);
                metrics.Children.Add(avgLowBox);
                sp.Children.Add(metrics);

                string foot = string.Format(
                    UiLocalizer.T("最大帧时 {0:0.0}ms · CPU {1} · GPU {2} · Ping {3}", "Max {0:0.0}ms · CPU {1} · GPU {2} · Ping {3}"),
                    rec.MaxFrameTimeMs, rec.CpuTempText, rec.GpuTempText, rec.PingText);
                TextBlock footTxt = CreateText(foot, 9.5, FontWeights.Normal, _palette.TextTertiary);
                footTxt.Margin = new Thickness(1, 6, 0, 0);
                sp.Children.Add(footTxt);

                Border card = AppleControls.CreateCard(_palette, sp, new Thickness(11, 9, 11, 9));
                card.Margin = new Thickness(0, 0, 0, 8);
                root.Children.Add(card);
            }

            return root;
        }

        private Border CreateSessionMetricBox(string label, string val, Brush valBrush)
        {
            StackPanel sp = new StackPanel();
            sp.Children.Add(CreateText(label, 9.5, FontWeights.Normal, _palette.TextTertiary));
            TextBlock v = CreateText(val, 13.5, FontWeights.SemiBold, valBrush);
            v.Margin = new Thickness(0, 1, 0, 0);
            sp.Children.Add(v);
            return new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = _palette.SegmentTrack,
                Padding = new Thickness(8, 5, 8, 5),
                Child = sp
            };
        }

        // ==================== VIEW 3: BACKGROUND SERVICES SUB-VIEW ====================
        private UIElement BuildServicesView()
        {
            ServiceStatusInfo[] services = _controller.Bridge.GetServiceStatuses();
            StackPanel root = new StackPanel();

            root.Children.Add(BuildSubViewHeader(UiLocalizer.T("后台解耦服务", "Background Services"), delegate()
            {
                _currentView = ViewKind.Main;
                RebuildUI();
            }));

            // Self-healing watchdog status strip
            string healSummary = _controller.Config.SelfHealingEnabled
                ? (_controller.Bridge.SelfHealCount > 0
                    ? string.Format(
                        UiLocalizer.T("30秒闪退自愈已开启 · {0}（累计 {1} 次）", "30s self-healing active · {0} ({1} total)"),
                        _controller.Bridge.LastSelfHealNote, _controller.Bridge.SelfHealCount)
                    : UiLocalizer.T("30秒闪退自愈已开启 · 后台服务状态正常", "30s self-healing active · All workers healthy"))
                : UiLocalizer.T("自动守护已关闭（可在偏好设置中开启）", "Self-healing disabled (enable in Preferences)");
            Border healPill = new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = _palette.SegmentTrack,
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 8),
                Child = CreateText(healSummary, 10.5, FontWeights.Normal, _palette.TextSecondary)
            };
            root.Children.Add(healPill);

            for (int i = 0; i < services.Length; i++)
            {
                ServiceStatusInfo svc = services[i];
                string capKey = svc.Key;

                StackPanel sp = new StackPanel();

                Grid top = new Grid();
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                StackPanel left = new StackPanel();
                StackPanel nameLine = new StackPanel { Orientation = Orientation.Horizontal };
                nameLine.Children.Add(new Ellipse
                {
                    Width = 7.5,
                    Height = 7.5,
                    Fill = svc.SnapshotConnected ? _palette.AccentGreen : (svc.Running ? _palette.AccentAmber : _palette.AccentRed),
                    Margin = new Thickness(0, 1, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                string svcTitle = UiLocalizer.IsEnglish
                    ? (svc.Key == "PowerModeSwitcher" ? "Power & Gaming Automation" : (svc.Key == "MiniScreen" ? "USB LCD & Telemetry" : "Peripheral Battery Hub"))
                    : svc.DisplayName;
                nameLine.Children.Add(CreateText(svcTitle, 12.5, FontWeights.SemiBold, _palette.TextPrimary));
                left.Children.Add(nameLine);

                string stLine = svc.SnapshotConnected
                    ? (svc.TrayVisible ? UiLocalizer.T("运行中 · 独立托盘已显示", "Running · Tray visible") : UiLocalizer.T("运行中 · 托盘已收口", "Running · Tray managed"))
                    : (svc.Running ? UiLocalizer.T("进程运行中 · 等待快照", "Running · Waiting for IPC") : UiLocalizer.T("未运行", "Stopped"));
                TextBlock sub = CreateText(svc.Key + " · " + stLine, 10.5, FontWeights.Normal, _palette.TextSecondary);
                sub.Margin = new Thickness(13.5, 2, 0, 0);
                left.Children.Add(sub);

                Grid.SetColumn(left, 0);
                top.Children.Add(left);
                sp.Children.Add(top);

                StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(13, 9, 0, 0) };
                btns.Children.Add(CreateSubtlePillButton(UiLocalizer.T("打开原面板", "Open Panel"), delegate()
                {
                    HidePopover();
                    _controller.Bridge.OpenServicePopover(capKey);
                }));

                Border restartBtn = CreateSubtlePillButton(UiLocalizer.T("重启", "Restart"), delegate()
                {
                    _controller.Bridge.RestartServiceAsync(capKey);
                    ScheduleDelayedRebuild(950);
                });
                restartBtn.Margin = new Thickness(6, 0, 0, 0);
                btns.Children.Add(restartBtn);

                Border toggleBtn = CreateSubtlePillButton(svc.Running ? UiLocalizer.T("停止", "Stop") : UiLocalizer.T("启动", "Start"), delegate()
                {
                    if (svc.Running) _controller.Bridge.StopServiceAsync(capKey);
                    else _controller.Bridge.StartServiceAsync(capKey);
                    ScheduleDelayedRebuild(800);
                });
                toggleBtn.Margin = new Thickness(6, 0, 0, 0);
                btns.Children.Add(toggleBtn);

                sp.Children.Add(btns);

                Border card = AppleControls.CreateCard(_palette, sp, new Thickness(12, 10, 12, 10));
                card.Margin = new Thickness(0, 0, 0, 8);
                root.Children.Add(card);
            }

            Grid footer = new Grid { Margin = new Thickness(0, 2, 0, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border pullBtn = CreateCompactActionPill(UiLocalizer.T("拉起并收口全部托盘", "Start & Manage All"), _palette.AccentBlue, delegate()
            {
                _controller.Bridge.EnsureManagedServicesRunningAsync();
                ScheduleDelayedRebuild(1100);
            });
            pullBtn.Padding = new Thickness(10, 7, 10, 7);
            Grid.SetColumn(pullBtn, 0);
            footer.Children.Add(pullBtn);

            Border restoreBtn = CreateSubtlePillButton(UiLocalizer.T("临时显示全部子托盘", "Show Worker Trays"), delegate()
            {
                _controller.Bridge.RestoreWorkerTrayIconsSync();
                ScheduleDelayedRebuild(400);
            });
            restoreBtn.Padding = new Thickness(10, 7, 10, 7);
            Grid.SetColumn(restoreBtn, 2);
            footer.Children.Add(restoreBtn);

            root.Children.Add(footer);
            return root;
        }

        // ==================== VIEW 4: SETTINGS SUB-VIEW ====================
        private UIElement BuildSettingsView()
        {
            ControlCenterConfig cfg = _controller.Config;
            StackPanel root = new StackPanel();

            root.Children.Add(BuildSubViewHeader(UiLocalizer.T("偏好设置", "Preferences"), delegate()
            {
                _currentView = ViewKind.Main;
                RebuildUI();
            }));

            // Appearance & Language card
            StackPanel themeCard = new StackPanel();
            themeCard.Children.Add(CreateText(UiLocalizer.T("面板外观主题", "Appearance"), 11.5, FontWeights.SemiBold, _palette.TextPrimary));
            int themeIdx = string.Equals(cfg.ThemePreference, "light", StringComparison.OrdinalIgnoreCase)
                ? 1
                : (string.Equals(cfg.ThemePreference, "dark", StringComparison.OrdinalIgnoreCase) ? 2 : 0);
            Border seg = AppleControls.CreateSegmentedControl(
                new string[] { UiLocalizer.T("跟随系统", "Auto"), UiLocalizer.T("浅色", "Light"), UiLocalizer.T("深色", "Dark") },
                themeIdx,
                _palette,
                delegate(int idx)
                {
                    string pref = idx == 1 ? "light" : (idx == 2 ? "dark" : "auto");
                    _controller.SetThemePreference(pref);
                    RebuildUI();
                });
            seg.Margin = new Thickness(0, 7, 0, 0);
            themeCard.Children.Add(seg);
            themeCard.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 9, 0, 8)));

            themeCard.Children.Add(CreateText(UiLocalizer.T("界面语言 / Language", "Language / 界面语言"), 11.5, FontWeights.SemiBold, _palette.TextPrimary));
            int langIdx = string.Equals(cfg.LanguagePreference, "zh", StringComparison.OrdinalIgnoreCase)
                ? 1
                : (string.Equals(cfg.LanguagePreference, "en", StringComparison.OrdinalIgnoreCase) ? 2 : 0);
            Border langSeg = AppleControls.CreateSegmentedControl(
                new string[] { UiLocalizer.T("自动", "Auto"), "中文", "English" },
                langIdx,
                _palette,
                delegate(int idx)
                {
                    string pref = idx == 1 ? "zh" : (idx == 2 ? "en" : "auto");
                    cfg.LanguagePreference = pref;
                    UiLocalizer.SetPreference(pref);
                    _controller.SaveConfig();
                    RebuildUI();
                });
            langSeg.Margin = new Thickness(0, 7, 0, 0);
            themeCard.Children.Add(langSeg);
            themeCard.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 9, 0, 8)));

            themeCard.Children.Add(BuildSwitchRow(
                UiLocalizer.T("Win11 原生毛玻璃背景", "Windows 11 Acrylic Backdrop"),
                UiLocalizer.T("启用系统 Acrylic 磨砂透明质感", "Enable native Acrylic translucent background"),
                cfg.EnableAcrylicBackdrop, delegate(bool v)
            {
                cfg.EnableAcrylicBackdrop = v;
                _controller.SaveConfig();
                RebuildUI();
            }));
            Border c1 = AppleControls.CreateCard(_palette, themeCard, new Thickness(12, 10, 12, 10));
            c1.Margin = new Thickness(0, 0, 0, 9);
            root.Children.Add(c1);

            // Auto-start & Consolidation card
            StackPanel autoStack = new StackPanel();
            autoStack.Children.Add(BuildSwitchRow(
                UiLocalizer.T("ControlCenter 开机自动启动", "Launch ControlCenter at Startup"),
                UiLocalizer.T("仅需保留此一项，自动托管后台工具", "Automatically supervises all background workers"),
                ConfigStore.IsAutoStartEnabled(), delegate(bool v)
            {
                ConfigStore.SetAutoStart(v);
            }));

            int legacyCount = ConfigStore.CountLegacyAutoStartEntries();
            if (legacyCount > 0)
            {
                autoStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
                Border migrateBtn = CreateCompactActionPill(
                    string.Format(UiLocalizer.T("一键收口开机自启（清除 {0} 个旧自启项并仅保留总控）", "Consolidate Startup ({0} legacy entries)"), legacyCount),
                    _palette.AccentBlue,
                    delegate()
                    {
                        _controller.ConsolidateAutoStart();
                        RebuildUI();
                    });
                migrateBtn.Padding = new Thickness(10, 7, 10, 7);
                autoStack.Children.Add(migrateBtn);
            }

            autoStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
            autoStack.Children.Add(BuildSwitchRow(
                UiLocalizer.T("统一转发子工具气泡通知", "Relay Worker Notifications"),
                UiLocalizer.T("低电量与游戏切换由总控图标统一提示", "Show low-battery and game alerts from ControlCenter"),
                cfg.RelayNotifications, delegate(bool v)
            {
                cfg.RelayNotifications = v;
                _controller.SaveConfig();
            }));

            autoStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
            autoStack.Children.Add(BuildSwitchRow(
                UiLocalizer.T("后台服务 30 秒闪退自愈", "30s Worker Crash Self-Healing"),
                UiLocalizer.T("子工具意外退出时自动静默拉起（手动停止除外）", "Silently restarts crashed workers (except manual stop)"),
                cfg.SelfHealingEnabled, delegate(bool v)
            {
                cfg.SelfHealingEnabled = v;
                _controller.SaveConfig();
            }));

            autoStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
            autoStack.Children.Add(BuildSwitchRow(
                UiLocalizer.T("仅退出总控时恢复子托盘", "Restore Worker Trays on Exit"),
                UiLocalizer.T("防止关闭总控后后台工具找不到入口", "Restores hidden worker tray icons when exiting"),
                cfg.RestoreWorkerTraysOnExit, delegate(bool v)
            {
                cfg.RestoreWorkerTraysOnExit = v;
                _controller.SaveConfig();
            }));

            Border c2 = AppleControls.CreateCard(_palette, autoStack, new Thickness(12, 10, 12, 10));
            c2.Margin = new Thickness(0, 0, 0, 9);
            root.Children.Add(c2);

            // Unified single-file backup & restore card (placed prominently above toggle groups)
            StackPanel bkStack = new StackPanel();
            bkStack.Children.Add(CreateText(UiLocalizer.T("统一配置备份与还原", "Unified Config Backup & Restore"), 11.5, FontWeights.SemiBold, _palette.TextPrimary));
            TextBlock bkSub = CreateText(
                UiLocalizer.T("一键打包导出/还原全部 4 个工具的 JSON 配置（电源模式、游戏名单、副屏、外设与总控）", "Export or restore JSON configs for all 4 tools in one file"),
                10, FontWeights.Normal, _palette.TextSecondary);
            bkSub.TextWrapping = TextWrapping.Wrap;
            bkSub.Margin = new Thickness(0, 2, 0, 8);
            bkStack.Children.Add(bkSub);

            Grid bkBtns = new Grid();
            bkBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bkBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            bkBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border exportBtn = CreateCompactActionPill(UiLocalizer.T("导出全部配置", "Export All"), _palette.AccentBlue, delegate()
            {
                RunExportConfigDialog();
            });
            exportBtn.Padding = new Thickness(10, 6.5, 10, 6.5);
            Grid.SetColumn(exportBtn, 0);
            bkBtns.Children.Add(exportBtn);

            Border importBtn = CreateSubtlePillButton(UiLocalizer.T("从备份还原", "Restore Backup"), delegate()
            {
                RunImportConfigDialog();
            });
            importBtn.Padding = new Thickness(10, 6.5, 10, 6.5);
            Grid.SetColumn(importBtn, 2);
            bkBtns.Children.Add(importBtn);
            bkStack.Children.Add(bkBtns);

            if (!string.IsNullOrEmpty(_backupFeedbackText))
            {
                TextBlock fb = CreateText(_backupFeedbackText, 10, FontWeights.SemiBold,
                    _backupFeedbackIsError ? _palette.AccentRed : _palette.AccentGreen);
                fb.TextWrapping = TextWrapping.Wrap;
                fb.Margin = new Thickness(0, 7, 0, 0);
                bkStack.Children.Add(fb);
            }

            Border cBackup = AppleControls.CreateCard(_palette, bkStack, new Thickness(12, 10, 12, 10));
            cBackup.Margin = new Thickness(0, 0, 0, 9);
            root.Children.Add(cBackup);

            // Sliders & Mic card
            StackPanel optStack = new StackPanel();
            optStack.Children.Add(BuildSwitchRow(
                UiLocalizer.T("一键闭麦静音全部麦克风", "Mute All Microphones"),
                UiLocalizer.T("关闭时仅静音系统默认通讯麦克风", "When off, mutes only the default comms mic"),
                cfg.MuteAllMicrophones, delegate(bool v)
            {
                cfg.MuteAllMicrophones = v;
                _controller.SaveConfig();
            }));
            optStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
            optStack.Children.Add(BuildSwitchRow(
                UiLocalizer.T("显示主显示器亮度滑块", "Show Main Display Brightness Slider"),
                UiLocalizer.T("DDC/CI 硬件亮度调节", "Hardware DDC/CI & WMI brightness control"),
                cfg.ShowMainMonitorSlider, delegate(bool v)
            {
                cfg.ShowMainMonitorSlider = v;
                _controller.SaveConfig();
            }));
            optStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
            optStack.Children.Add(BuildSwitchRow(
                UiLocalizer.T("显示桌面副屏亮度滑块", "Show MiniScreen Brightness Slider"),
                UiLocalizer.T("联动 MiniScreen 亮度与背光开关", "Controls MiniScreen brightness and backlight"),
                cfg.ShowMiniScreenSlider, delegate(bool v)
            {
                cfg.ShowMiniScreenSlider = v;
                _controller.SaveConfig();
            }));
            optStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
            optStack.Children.Add(BuildSwitchRow(
                UiLocalizer.T("显示系统音量滑块", "Show System Volume Slider"),
                UiLocalizer.T("联动当前默认音频输出音量", "Controls default playback device volume"),
                cfg.ShowVolumeSlider, delegate(bool v)
            {
                cfg.ShowVolumeSlider = v;
                _controller.SaveConfig();
            }));
            Border c3 = AppleControls.CreateCard(_palette, optStack, new Thickness(12, 10, 12, 10));
            c3.Margin = new Thickness(0, 0, 0, 9);
            root.Children.Add(c3);

            // Managed services toggles
            StackPanel svcStack = new StackPanel();
            svcStack.Children.Add(BuildSwitchRow(
                UiLocalizer.T("随总控启动 PowerModeSwitcher", "Manage PowerModeSwitcher"),
                UiLocalizer.T("电源模式、游戏增强与 Win 键防误触", "Power plans, GameWatcher, IME lock & WinKeyGuard"),
                cfg.ManagePowerModeSwitcher, delegate(bool v)
            {
                cfg.ManagePowerModeSwitcher = v;
                _controller.SaveConfig();
            }));
            svcStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
            svcStack.Children.Add(BuildSwitchRow(
                UiLocalizer.T("随总控启动 MiniScreen", "Manage MiniScreen"),
                UiLocalizer.T("USB 副屏推帧与 ETW 实时硬件采集", "USB LCD companion & ETW hardware telemetry"),
                cfg.ManageMiniScreen, delegate(bool v)
            {
                cfg.ManageMiniScreen = v;
                _controller.SaveConfig();
            }));
            svcStack.Children.Add(AppleControls.CreateHairline(_palette, new Thickness(0, 8, 0, 8)));
            svcStack.Children.Add(BuildSwitchRow(
                UiLocalizer.T("随总控启动 BatteryHub", "Manage BatteryHub"),
                UiLocalizer.T("无线外设电量轮询与低电量提醒", "Wireless peripheral battery polling & alerts"),
                cfg.ManageBatteryHub, delegate(bool v)
            {
                cfg.ManageBatteryHub = v;
                _controller.SaveConfig();
            }));
            root.Children.Add(AppleControls.CreateCard(_palette, svcStack, new Thickness(12, 10, 12, 10)));

            return root;
        }

        private void RunExportConfigDialog()
        {
            bool prevSuppress = SuppressAutoHide;
            SuppressAutoHide = true;
            try
            {
                SaveFileDialog dlg = new SaveFileDialog();
                dlg.Title = UiLocalizer.T("导出 ControlCenter 全部配置", "Export ControlCenter Config Backup");
                dlg.Filter = UiLocalizer.T("JSON 备份文件 (*.json)|*.json", "JSON Backup (*.json)|*.json");
                dlg.FileName = "ControlCenter-backup-" + DateTime.Now.ToString("yyyyMMdd") + ".json";
                if (dlg.ShowDialog(this) == true)
                {
                    int count;
                    string err;
                    if (ConfigBackupManager.ExportAll(_controller.Config, dlg.FileName, out count, out err))
                    {
                        _backupFeedbackIsError = false;
                        _backupFeedbackText = string.Format(
                            UiLocalizer.T("已成功导出 {0} 份配置至 {1}", "Exported {0} configs to {1}"),
                            count, System.IO.Path.GetFileName(dlg.FileName));
                    }
                    else
                    {
                        _backupFeedbackIsError = true;
                        _backupFeedbackText = UiLocalizer.T("导出失败：", "Export failed: ") + err;
                    }
                    RebuildUI();
                }
            }
            finally
            {
                SuppressAutoHide = prevSuppress;
                Activate();
            }
        }

        private void RunImportConfigDialog()
        {
            bool prevSuppress = SuppressAutoHide;
            SuppressAutoHide = true;
            try
            {
                OpenFileDialog dlg = new OpenFileDialog();
                dlg.Title = UiLocalizer.T("从备份还原 ControlCenter 配置", "Restore ControlCenter Config Backup");
                dlg.Filter = UiLocalizer.T("JSON 备份文件 (*.json)|*.json", "JSON Backup (*.json)|*.json");
                if (dlg.ShowDialog(this) == true)
                {
                    int count;
                    string err;
                    if (ConfigBackupManager.ImportAll(_controller.Config, dlg.FileName, out count, out err))
                    {
                        _controller.ReloadConfigAfterRestore();
                        _backupFeedbackIsError = false;
                        _backupFeedbackText = string.Format(
                            UiLocalizer.T("已还原 {0} 份配置并自动重启后台服务生效", "Restored {0} configs and restarted workers"),
                            count);
                    }
                    else
                    {
                        _backupFeedbackIsError = true;
                        _backupFeedbackText = UiLocalizer.T("还原失败：", "Restore failed: ") + err;
                    }
                    RebuildUI();
                }
            }
            finally
            {
                SuppressAutoHide = prevSuppress;
                Activate();
            }
        }

        // ==================== UI HELPERS ====================
        private UIElement BuildSubViewHeader(string title, Action onBack)
        {
            Grid hdr = new Grid();
            hdr.Margin = new Thickness(0, 0, 0, 10);
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Entire back pill is easily clickable to return to ControlCenter home
            StackPanel backContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement backIcon = VectorIcons.Create("back", _palette.AccentBlue, 14, 2.0);
            backIcon.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            backContent.Children.Add(backIcon);
            TextBlock backTxt = CreateText(UiLocalizer.T("控制中心", "ControlCenter"), 12, FontWeights.SemiBold, _palette.AccentBlue);
            backTxt.VerticalAlignment = VerticalAlignment.Center;
            backTxt.Margin = new Thickness(2, 0, 0, 0);
            backContent.Children.Add(backTxt);

            Border backPill = new Border();
            backPill.CornerRadius = new CornerRadius(12);
            backPill.Padding = new Thickness(6, 4, 9, 4);
            backPill.Background = Brushes.Transparent;
            backPill.Cursor = Cursors.Hand;
            backPill.ToolTip = UiLocalizer.T("返回控制中心主面板 (Esc / 鼠标侧键返回)", "Back to ControlCenter (Esc / Mouse Back)");
            backPill.Child = backContent;
            backPill.MouseEnter += delegate(object s, MouseEventArgs e) { backPill.Background = _palette.GhostHover; };
            backPill.MouseLeave += delegate(object s, MouseEventArgs e) { backPill.Background = Brushes.Transparent; };
            backPill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (onBack != null) onBack();
            };
            Grid.SetColumn(backPill, 0);
            hdr.Children.Add(backPill);

            TextBlock tb = CreateText(title, 13.5, FontWeights.SemiBold, _palette.TextPrimary);
            tb.HorizontalAlignment = HorizontalAlignment.Right;
            tb.VerticalAlignment = VerticalAlignment.Center;
            tb.Margin = new Thickness(8, 0, 4, 0);
            Grid.SetColumn(tb, 1);
            hdr.Children.Add(tb);

            return hdr;
        }

        private UIElement BuildSwitchRow(string title, string subtitle, bool initial, Action<bool> onChange)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            left.Children.Add(CreateText(title, 12, FontWeights.Normal, _palette.TextPrimary));
            if (!string.IsNullOrEmpty(subtitle))
            {
                TextBlock sub = CreateText(subtitle, 10, FontWeights.Normal, _palette.TextSecondary);
                sub.Margin = new Thickness(0, 1.5, 0, 0);
                left.Children.Add(sub);
            }
            Grid.SetColumn(left, 0);
            g.Children.Add(left);

            Border sw = AppleControls.CreateAppleSwitch(initial, _palette, onChange);
            sw.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(sw, 1);
            g.Children.Add(sw);
            return g;
        }

        private Border CreateCircleBadge(string iconKey, Color accent, bool filled, double boxSize, double iconSize)
        {
            Border b = new Border();
            b.Width = boxSize;
            b.Height = boxSize;
            b.CornerRadius = new CornerRadius(boxSize / 2.0);
            UpdateCircleBadge(b, iconKey, accent, filled, iconSize);
            return b;
        }

        private void UpdateCircleBadge(Border badge, string iconKey, Color accent, bool filled, double iconSize)
        {
            if (badge == null) return;
            badge.Background = filled
                ? ApplePalette.FreezeBrush(accent)
                : _palette.InactiveBadgeBackground(accent);
            Brush fg = filled ? Brushes.White : ApplePalette.FreezeBrush(accent);
            UIElement ic = VectorIcons.Create(iconKey, fg, iconSize, 1.85);
            ic.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            ic.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            badge.Child = ic;
        }

        private Border CreateCompactActionPill(string text, Brush bg, Action onClick)
        {
            Border btn = new Border();
            btn.CornerRadius = new CornerRadius(8);
            btn.Background = bg;
            btn.Padding = new Thickness(9, 4.5, 9, 4.5);
            btn.Cursor = Cursors.Hand;

            TextBlock tb = CreateText(text, 11, FontWeights.SemiBold, Brushes.White);
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            btn.Child = tb;

            btn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (onClick != null) onClick();
            };
            return btn;
        }

        private Border CreateSubtlePillButton(string text, Action onClick)
        {
            Border btn = new Border();
            btn.CornerRadius = new CornerRadius(8);
            btn.Background = _palette.SegmentTrack;
            btn.BorderBrush = _palette.CardBorder;
            btn.BorderThickness = new Thickness(1);
            btn.Padding = new Thickness(9, 4.5, 9, 4.5);
            btn.Cursor = Cursors.Hand;

            TextBlock tb = CreateText(text, 11, FontWeights.Normal, _palette.TextPrimary);
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            btn.Child = tb;

            btn.MouseEnter += delegate(object s, MouseEventArgs e) { btn.Background = _palette.GhostHover; };
            btn.MouseLeave += delegate(object s, MouseEventArgs e) { btn.Background = _palette.SegmentTrack; };
            btn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (onClick != null) onClick();
            };
            return btn;
        }

        private void AddCardHoverEffect(Border card)
        {
            card.MouseEnter += delegate(object s, MouseEventArgs e) { card.Background = _palette.CardHoverBackground; };
            card.MouseLeave += delegate(object s, MouseEventArgs e) { card.Background = _palette.CardBackground; };
        }

        private void ScheduleDelayedRebuild(int ms)
        {
            DispatcherTimer t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(ms);
            t.Tick += delegate(object s, EventArgs e)
            {
                t.Stop();
                if (IsVisible) RebuildUI();
            };
            t.Start();
        }

        private static TextBlock CreateText(string text, double size, FontWeight weight, Brush fg)
        {
            return new TextBlock
            {
                Text = text ?? "",
                FontFamily = AppleControls.AppleFont,
                FontSize = size,
                FontWeight = weight,
                Foreground = fg
            };
        }

        private static Color ParseHexColor(string hex, Color fallback)
        {
            try
            {
                if (!string.IsNullOrEmpty(hex))
                {
                    object o = ColorConverter.ConvertFromString(hex);
                    if (o is Color) return (Color)o;
                }
            }
            catch { }
            return fallback;
        }

        private static string ShortPowerLabel(string name)
        {
            if (string.IsNullOrEmpty(name)) return UiLocalizer.T("模式", "Mode");
            string s = name.Trim();
            if (UiLocalizer.IsEnglish)
            {
                string en = UiLocalizer.TranslateModeName(s, "");
                return en.Length > 8 ? en.Substring(0, 7) + "…" : en;
            }
            if (s.EndsWith("模式", StringComparison.Ordinal) && s.Length > 2)
            {
                s = s.Substring(0, s.Length - 2);
            }
            if (s.Length > 2) return s.Substring(0, 2);
            return s;
        }

        private static string FormatConnectionCn(string conn)
        {
            if (string.Equals(conn, "Wireless24G", StringComparison.OrdinalIgnoreCase)) return "2.4G";
            if (string.Equals(conn, "Bluetooth", StringComparison.OrdinalIgnoreCase)) return UiLocalizer.T("蓝牙", "BLE");
            if (string.Equals(conn, "Wired", StringComparison.OrdinalIgnoreCase)) return UiLocalizer.T("有线", "Wired");
            if (string.Equals(conn, "XboxWireless", StringComparison.OrdinalIgnoreCase)) return UiLocalizer.T("Xbox 无线", "Xbox");
            return UiLocalizer.T("无线", "Wireless");
        }

        private static string FormatMiniThemeLabel(string themeId)
        {
            if (string.Equals(themeId, "cs2_gaming", StringComparison.OrdinalIgnoreCase)) return UiLocalizer.T("游戏", "Game");
            if (string.Equals(themeId, "minimal_clock", StringComparison.OrdinalIgnoreCase)) return UiLocalizer.T("时钟", "Clock");
            return UiLocalizer.T("仪表", "Dash");
        }

        private static string BatteryKindIconKey(string kind)
        {
            if (string.Equals(kind, "Mouse", StringComparison.OrdinalIgnoreCase)) return "mouse";
            if (string.Equals(kind, "Keyboard", StringComparison.OrdinalIgnoreCase)) return "keyboard";
            if (string.Equals(kind, "Headset", StringComparison.OrdinalIgnoreCase)) return "headset";
            if (string.Equals(kind, "Gamepad", StringComparison.OrdinalIgnoreCase)) return "gamepad";
            if (string.Equals(kind, "Speaker", StringComparison.OrdinalIgnoreCase)) return "speaker";
            return "battery";
        }

        private static string FormatBatteryStateCn(string state, bool cached)
        {
            if (string.Equals(state, "Charging", StringComparison.OrdinalIgnoreCase)) return UiLocalizer.T("充电中", "Charging");
            if (string.Equals(state, "Full", StringComparison.OrdinalIgnoreCase)) return UiLocalizer.T("已充满", "Full");
            if (string.Equals(state, "Sleeping", StringComparison.OrdinalIgnoreCase)) return cached ? UiLocalizer.T("休眠(上次记录)", "Sleeping (cached)") : UiLocalizer.T("休眠中", "Sleeping");
            return UiLocalizer.T("使用中", "Active");
        }

        private static string BuildPowerModesSig(List<PowerModeSummaryItem> modes)
        {
            if (modes == null || modes.Count == 0) return "EMPTY";
            string sig = modes.Count.ToString();
            for (int i = 0; i < modes.Count && i < 3; i++)
            {
                sig += "|" + modes[i].Id + ":" + modes[i].Name + ":" + modes[i].ColorHex;
            }
            return sig;
        }

        private static string BuildBatterySig(List<BatteryDeviceDto> devs)
        {
            string sig = devs.Count.ToString();
            for (int i = 0; i < devs.Count && i < 8; i++)
            {
                BatteryDeviceDto d = devs[i];
                sig += "|" + d.Id + ":" + d.DisplayName + ":" + d.Kind + ":" + d.State + ":" + d.Percent.ToString() + ":" + (d.IsLowBattery ? "1" : "0");
            }
            return sig;
        }

        private static string TrimLabel(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (text.Length <= maxLen) return text;
            return text.Substring(0, maxLen - 1) + "…";
        }

        private static string FormatNetSpeed(double bytesPerSec)
        {
            if (bytesPerSec >= 1024.0 * 1024.0)
            {
                return string.Format("↓ {0:0.0}M/s", bytesPerSec / (1024.0 * 1024.0));
            }
            if (bytesPerSec >= 1024.0)
            {
                return string.Format("↓ {0:0}K/s", bytesPerSec / 1024.0);
            }
            return "↓ 0K/s";
        }
    }
}
