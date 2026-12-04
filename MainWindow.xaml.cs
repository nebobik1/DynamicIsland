using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using DynamicIsland.Services;
using MediaState = DynamicIsland.Services.MediaState;

namespace DynamicIsland;

public partial class MainWindow : Window
{
    private const double CompactWidth = 264;
    private const double CompactHeight = 38;
    private const double ExpandedWidth = 492;
    private const double ExpandedHeight = 284;
    private const double CompactEar = 16;
    private const double ExpandedEar = 20;
    private const double ExpandedBarY = -37;
    private const double CompactSleepY = -6;

    // Animated ring DependencyProperties for 60fps smooth arc interpolation
    public static readonly DependencyProperty CpuRingPercentProperty =
        DependencyProperty.Register(nameof(CpuRingPercent), typeof(double), typeof(MainWindow),
            new PropertyMetadata(0.0, OnCpuRingPercentChanged));

    public static readonly DependencyProperty RamRingPercentProperty =
        DependencyProperty.Register(nameof(RamRingPercent), typeof(double), typeof(MainWindow),
            new PropertyMetadata(0.0, OnRamRingPercentChanged));

    public double CpuRingPercent
    {
        get => (double)GetValue(CpuRingPercentProperty);
        set => SetValue(CpuRingPercentProperty, value);
    }

    public double RamRingPercent
    {
        get => (double)GetValue(RamRingPercentProperty);
        set => SetValue(RamRingPercentProperty, value);
    }

    private readonly MediaService _mediaService = new();
    private readonly SystemMonitorService _systemMonitor = new();
    private readonly ClipboardService _clipboardService = new();
    private readonly KeepAwakeService _keepAwake = new();
    private readonly AntigravityWatcherService _antigravityWatcher = new();
    private readonly ObservableCollection<FileShelfItem> _shelfItems = new();
    private readonly List<double> _cpuHistory = new(Enumerable.Repeat(4.0, 18));
    private readonly string _noteFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DynamicIsland", "note.txt");

    private readonly DispatcherTimer _sysTimer = new() { Interval = TimeSpan.FromSeconds(1.0) };
    private readonly DispatcherTimer _timelineTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _collapseTimer = new() { Interval = TimeSpan.FromMilliseconds(420) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private readonly DispatcherTimer _eqTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly DispatcherTimer _catTimer = new() { Interval = TimeSpan.FromMilliseconds(55) };
    private readonly DispatcherTimer _waveTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Random _rng = new();

    private bool _isExpanded;
    private bool _isPinned;
    private bool _isSettingsOpen;
    private bool _isUpdatingSettingsUi;
    private bool _isNotchMode = true;
    private bool _wasNotchActive = true;
    private bool _isToastActive;
    private bool _isHiddenForFullscreen;
    private bool _isPeekingInFullscreen;
    private int _topEdgeHoverTicks;
    private nint _myHwnd;
    private AppSettings _settings = new();
    private int _activeTabIndex;
    private int _sysTick;
    private double _lastCpuPercent;
    private Color _currentAccentColor = Color.FromRgb(10, 132, 255);

    // Liquid wave & audio peak state
    private double _smoothedPeak;
    private double _wavePhase;
    private double _dropletBulge;
    private double _dropletOscPhase;

    // Seek & volume drag state
    private bool _isSeeking;
    private bool _isDraggingVolume;

    // Home position & window drag state
    private double _homeLeft;
    private double _homeTop;
    private bool _isMouseDownOnIsland;
    private bool _isDraggingWindow;
    private POINT _dragMouseStartScreen;
    private double _dragWinStartLeft;
    private double _dragWinStartTop;

    // CapsLock & power live activity tracking
    private bool _lastCapsState;
    private byte _lastAcStatus = 255;

    // Cat roaming state
    private double _catX = 212;
    private int _catDir = 1;
    private int _catWalkTick;
    private int _catSleepRestCount;
    private DateTime _catTransitionUntil = DateTime.MinValue;
    private DateTime _catStretchUntil = DateTime.MinValue;
    private DateTime _catSitUntil = DateTime.MinValue;
    private DateTime _catSleepUntil = DateTime.MinValue;
    private DateTime _catNextPause = DateTime.UtcNow.AddSeconds(4);
    private DateTime _catHappyUntil = DateTime.MinValue;
    private DateTime _lastZzzAt = DateTime.MinValue;

    private Point _dragStartPoint;
    private FileShelfItem? _dragCandidate;
    private Point _clipDragStartPoint;
    private ClipboardEntry? _clipDragCandidate;
    private Point _batchDragStartPoint;
    private bool _batchDragReady;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    public MainWindow()
    {
        InitializeComponent();

        ShelfItemsControl.ItemsSource = _shelfItems;
        ClipboardItemsControl.ItemsSource = _clipboardService.Items;

        _sysTimer.Tick += (_, _) =>
        {
            UpdateSystemStats();
            if (_settings.WatchAntigravity)
                _antigravityWatcher.Poll();
            _sysTick++;
            if (_sysTick % 2 == 0)
            {
                UpdatePrivacyIndicator();
                UpdateVolumeUI();
                if (!_isHiddenForFullscreen)
                    FullscreenWatcher.EnsureTopmostNoActivate(_myHwnd);
            }
        };

        _timelineTimer.Tick += (_, _) =>
        {
            UpdateTimelineUI();
            CheckFullscreenState();
        };

        _collapseTimer.Tick += (_, _) =>
        {
            _collapseTimer.Stop();
            if (!_isPinned && !_isDraggingWindow && !IslandBorder.IsMouseOver && !NoteTextBox.IsKeyboardFocusWithin)
                SetExpanded(false);
        };

        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            _isToastActive = false;
            UpdateCompactMedia(_mediaService.CurrentState);
            if (!_isExpanded)
                AnimateIslandSize(CompactWidth, CompactHeight, spring: false);
        };

        _eqTimer.Tick += (_, _) => AnimateEqualizerBars();
        _waveTimer.Tick += (_, _) => UpdateLiquidWaveTick();
        _catTimer.Tick += (_, _) =>
        {
            AnimatePixelCat();
            if (_catWalkTick % 3 == 0)
            {
                CheckCapsLockActivity();
                if (_isHiddenForFullscreen)
                    CheckFullscreenPeek();
            }
        };
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _myHwnd = new WindowInteropHelper(this).Handle;
        _settings = AppSettingsService.LoadOrCreateDefault();
        _isNotchMode = _settings.NotchMode;
        SyncSettingsUI();
        ApplySurfaceTheme(_settings.SurfaceTheme, save: false);
        ApplyShowCat(_settings.ShowCat, save: false);

        ComputeHomePosition();
        Left = _homeLeft;
        Top = _homeTop;
        UpdateHomeVisibility();
        ApplyVisualStyle();
        UpdateTabIndicator(TabMedia, animate: false);
        UpdateVolumeUI();
        UpdatePrivacyIndicator();

        _lastCapsState = IsCapsLockOn();
        if (GetSystemPowerStatus(out var pwr))
            _lastAcStatus = pwr.ACLineStatus;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _catX = GetCompactSleepX();
        CatWalkTransform.X = _catX;
        CatWalkTransform.Y = CompactSleepY;
        RoamingCatImage.Source = PixelCat.Sleep1;
        _catTimer.Start();

        LoadNote();
        UpdateClipboardVisibility();

        _clipboardService.Attach(this);
        _clipboardService.NewEntryAdded += entry =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                UpdateClipboardVisibility();
                if (!_isExpanded)
                    ShowCompactToast(entry.IsImage ? "Скриншот в буфер" : entry.IsFiles ? "Файлы в буфере" : "Скопировано в буфер");
            });
        };

        _mediaService.MediaChanged += state =>
        {
            UpdateCompactMedia(state);
            UpdateExpandedMedia(state);
            UpdateTimelineUI();
            AnimateAccentColor(state.AccentColor);
        };
        await _mediaService.InitializeAsync();

        _antigravityWatcher.StateChanged += (aiState, becameReady) =>
        {
            Dispatcher.BeginInvoke(() => UpdateAntigravityUI(aiState, becameReady));
        };
        if (_settings.WatchAntigravity)
            _antigravityWatcher.Poll();

        UpdateSystemStats();
        _sysTimer.Start();
        _timelineTimer.Start();
        _waveTimer.Start();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _sysTimer.Stop();
        _timelineTimer.Stop();
        _eqTimer.Stop();
        _waveTimer.Stop();
        _catTimer.Stop();
        _keepAwake.Dispose();
        AudioVolumeService.Cleanup();
        _mediaService.Dispose();
        _clipboardService.Dispose();
    }

    // --- HOME POSITION, DRAGGING & NOTCH MODE ---

    private void ComputeHomePosition()
    {
        double screenWidth = SystemParameters.PrimaryScreenWidth;
        _homeLeft = (screenWidth - Width) / 2.0;
        _homeTop = 0;
    }

    private bool IsAtHome() => Math.Abs(Left - _homeLeft) <= 8 && Math.Abs(Top - _homeTop) <= 8;

    private void UpdateHomeVisibility()
    {
        bool away = !IsAtHome();
        HomeButton.IsEnabled = away;
        HomeButton.Background = new SolidColorBrush(away ? Color.FromArgb(30, 10, 132, 255) : Color.FromArgb(14, 255, 255, 255));
        HomeIconPath.Stroke = new SolidColorBrush(away ? Color.FromRgb(100, 210, 255) : Color.FromRgb(110, 110, 115));
        HomeStatusLabel.Foreground = new SolidColorBrush(away ? Color.FromRgb(100, 210, 255) : Color.FromRgb(142, 142, 147));
        HomeStatusLabel.Text = away ? "Вернуть домой" : "На месте";
        HomeMenuItem.IsEnabled = away;
        if (IsNotchActive() != _wasNotchActive)
            ApplyVisualStyle();
    }

    private bool IsNotchActive() => _isNotchMode && IsAtHome();

    private void ApplyVisualStyle()
    {
        bool notchActive = IsNotchActive();
        _wasNotchActive = notchActive;
        IslandBorder.Margin = new Thickness(0, notchActive ? 0 : 16, 0, 0);
        TopSpecularLine.Visibility = notchActive ? Visibility.Collapsed : Visibility.Visible;

        double targetW = (_isExpanded ? ExpandedWidth : CompactWidth) + (notchActive ? (_isExpanded ? ExpandedEar : CompactEar) * 2 : 0);
        double targetH = _isExpanded ? ExpandedHeight : CompactHeight;
        IslandBorder.BeginAnimation(WidthProperty, null);
        IslandBorder.BeginAnimation(HeightProperty, null);
        IslandBorder.Width = targetW;
        IslandBorder.Height = targetH;
        UpdateIslandGeometry(targetW, targetH);
    }

    private void SyncSettingsUI()
    {
        _isUpdatingSettingsUi = true;
        try
        {
            NotchMenuItem.IsChecked = _settings.NotchMode;
            SegNotchRadio.IsChecked = _settings.NotchMode;
            SegPillRadio.IsChecked = !_settings.NotchMode;

            LiquidEdgeMenuItem.IsChecked = _settings.LiquidEdge;
            LiquidEdgeSwitch.IsChecked = _settings.LiquidEdge;

            ShowCatMenuItem.IsChecked = _settings.ShowCat;
            ShowCatSwitch.IsChecked = _settings.ShowCat;

            WatchAntigravityMenuItem.IsChecked = _settings.WatchAntigravity;
            WatchAntigravitySwitch.IsChecked = _settings.WatchAntigravity;

            HideFullscreenMenuItem.IsChecked = _settings.HideInFullscreen;
            HideFullscreenSwitch.IsChecked = _settings.HideInFullscreen;

            PeekFullscreenMenuItem.IsChecked = _settings.PeekInFullscreen;
            PeekFullscreenSwitch.IsChecked = _settings.PeekInFullscreen;

            bool autoStart = AppSettingsService.IsAutoStartEnabled();
            AutoStartMenuItem.IsChecked = autoStart;
            AutoStartSwitch.IsChecked = autoStart;
        }
        finally
        {
            _isUpdatingSettingsUi = false;
        }
    }

    private void StyleSeg_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _isUpdatingSettingsUi) return;
        ApplyNotchMode(SegNotchRadio.IsChecked == true);
    }

    private void NotchMenuItem_Click(object sender, RoutedEventArgs e) => ApplyNotchMode(NotchMenuItem.IsChecked);

    private void ApplyNotchMode(bool notchMode)
    {
        _isNotchMode = notchMode;
        _settings.NotchMode = notchMode;
        AppSettingsService.Save(_settings);
        SyncSettingsUI();

        if (_isNotchMode && !IsAtHome())
            ReturnHome();
        else
            ApplyVisualStyle();
    }

    private void HideFullscreenMenuItem_Click(object sender, RoutedEventArgs e) => SetHideFullscreen(HideFullscreenMenuItem.IsChecked);
    private void HideFullscreenSwitch_Click(object sender, RoutedEventArgs e) => SetHideFullscreen(HideFullscreenSwitch.IsChecked == true);

    private void SetHideFullscreen(bool enabled)
    {
        if (_isUpdatingSettingsUi) return;
        _settings.HideInFullscreen = enabled;
        AppSettingsService.Save(_settings);
        SyncSettingsUI();
        CheckFullscreenState();
    }

    private void LiquidEdgeMenuItem_Click(object sender, RoutedEventArgs e) => SetLiquidEdge(LiquidEdgeMenuItem.IsChecked);
    private void LiquidEdgeSwitch_Click(object sender, RoutedEventArgs e) => SetLiquidEdge(LiquidEdgeSwitch.IsChecked == true);

    private void SetLiquidEdge(bool enabled)
    {
        if (_isUpdatingSettingsUi) return;
        _settings.LiquidEdge = enabled;
        AppSettingsService.Save(_settings);
        SyncSettingsUI();
        UpdateIslandGeometry(IslandBorder.ActualWidth, IslandBorder.ActualHeight);
    }

    private void ShowCatMenuItem_Click(object sender, RoutedEventArgs e) => ApplyShowCat(ShowCatMenuItem.IsChecked, save: true);
    private void ShowCatSwitch_Click(object sender, RoutedEventArgs e) => ApplyShowCat(ShowCatSwitch.IsChecked == true, save: true);

    private void ApplyShowCat(bool visible, bool save)
    {
        RoamingCatContainer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        CompactCatSpacer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (save)
        {
            _settings.ShowCat = visible;
            AppSettingsService.Save(_settings);
            SyncSettingsUI();
        }
    }

    private void WatchAntigravityMenuItem_Click(object sender, RoutedEventArgs e) => ApplyWatchAntigravity(WatchAntigravityMenuItem.IsChecked, save: true);
    private void WatchAntigravitySwitch_Click(object sender, RoutedEventArgs e) => ApplyWatchAntigravity(WatchAntigravitySwitch.IsChecked == true, save: true);

    private void ApplyWatchAntigravity(bool enabled, bool save)
    {
        if (save)
        {
            _settings.WatchAntigravity = enabled;
            AppSettingsService.Save(_settings);
            SyncSettingsUI();
        }

        if (!enabled)
            UpdateAntigravityUI(new AgentActivityState(AgentActivityKind.Idle, ""), becameReady: false);
        else
            _antigravityWatcher.Poll();
    }

    private void PeekFullscreenMenuItem_Click(object sender, RoutedEventArgs e) => SetPeekFullscreen(PeekFullscreenMenuItem.IsChecked);
    private void PeekFullscreenSwitch_Click(object sender, RoutedEventArgs e) => SetPeekFullscreen(PeekFullscreenSwitch.IsChecked == true);

    private void SetPeekFullscreen(bool enabled)
    {
        if (_isUpdatingSettingsUi) return;
        _settings.PeekInFullscreen = enabled;
        AppSettingsService.Save(_settings);
        SyncSettingsUI();
        if (!_settings.PeekInFullscreen && _isPeekingInFullscreen)
        {
            _isPeekingInFullscreen = false;
            Visibility = Visibility.Hidden;
            IslandSlideTransform.Y = 0;
        }
    }

    private void SurfaceThemeMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string theme)
            ApplySurfaceTheme(theme, save: true);
    }

    private void ApplySurfaceTheme(string? theme, bool save)
    {
        string resolved = theme is "Graphite" or "Midnight" or "Warm" ? theme : "Oled";
        Color fill = resolved switch
        {
            "Graphite" => Color.FromArgb(0xF6, 0x13, 0x14, 0x19),
            "Midnight" => Color.FromArgb(0xF6, 0x0B, 0x10, 0x1C),
            "Warm" => Color.FromArgb(0xF6, 0x14, 0x11, 0x10),
            _ => Color.FromArgb(0xF7, 0x07, 0x07, 0x0A)
        };

        var brush = new SolidColorBrush(fill);
        brush.Freeze();
        IslandFillPath.Fill = brush;
        GooeyDroplet.Fill = brush;

        ThemeOledMenu.IsChecked = resolved == "Oled";
        ThemeGraphiteMenu.IsChecked = resolved == "Graphite";
        ThemeMidnightMenu.IsChecked = resolved == "Midnight";
        ThemeWarmMenu.IsChecked = resolved == "Warm";

        UpdateSwatchBorder(SwatchOled, resolved == "Oled");
        UpdateSwatchBorder(SwatchGraphite, resolved == "Graphite");
        UpdateSwatchBorder(SwatchMidnight, resolved == "Midnight");
        UpdateSwatchBorder(SwatchWarm, resolved == "Warm");

        if (save)
        {
            _settings.SurfaceTheme = resolved;
            AppSettingsService.Save(_settings);
        }
    }

    private static void UpdateSwatchBorder(Border swatch, bool active)
    {
        swatch.BorderBrush = new SolidColorBrush(active ? Colors.White : Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
        swatch.BorderThickness = new Thickness(active ? 2 : 1.2);
    }

    private void AutoStartMenuItem_Click(object sender, RoutedEventArgs e) => SetAutoStartSetting(AutoStartMenuItem.IsChecked);
    private void AutoStartSwitch_Click(object sender, RoutedEventArgs e) => SetAutoStartSetting(AutoStartSwitch.IsChecked == true);

    private void SetAutoStartSetting(bool enabled)
    {
        if (_isUpdatingSettingsUi) return;
        AppSettingsService.SetAutoStart(enabled);
        SyncSettingsUI();
    }

    // --- SETTINGS OVERLAY NAVIGATION ---

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => SetSettingsOpen(!_isSettingsOpen);
    private void SettingsDone_Click(object sender, RoutedEventArgs e) => SetSettingsOpen(false);

    private void SettingsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!_isExpanded)
            SetExpanded(true);
        SetSettingsOpen(true);
    }

    private void SetSettingsOpen(bool open)
    {
        if (_isSettingsOpen == open) return;
        _isSettingsOpen = open;
        if (open && NoteTextBox.IsKeyboardFocusWithin)
            Keyboard.ClearFocus();

        SettingsButton.Background = new SolidColorBrush(open ? Color.FromArgb(38, 10, 132, 255) : Color.FromArgb(18, 255, 255, 255));
        SettingsIconPath.Stroke = new SolidColorBrush(open ? Color.FromRgb(100, 210, 255) : Color.FromRgb(174, 174, 178));
        TabIndicatorPill.Opacity = open ? 0.45 : 1.0;

        RadioButton active = GetActiveTab();
        if (open)
        {
            SwitchPanel(MediaPanel, false, 1);
            SwitchPanel(ShelfPanel, false, 1);
            SwitchPanel(ClipboardPanel, false, 1);
            SwitchPanel(NotePanel, false, 1);
            SwitchPanel(SystemPanel, false, 1);
            SwitchPanel(SettingsPanel, true, 1);
        }
        else
        {
            SwitchPanel(SettingsPanel, false, -1);
            SwitchPanel(MediaPanel, active == TabMedia, -1);
            SwitchPanel(ShelfPanel, active == TabShelf, -1);
            SwitchPanel(ClipboardPanel, active == TabClipboard, -1);
            SwitchPanel(NotePanel, active == TabNote, -1);
            SwitchPanel(SystemPanel, active == TabSystem, -1);
        }
    }

    // --- CAFFEINE (KEEP AWAKE) & ANTIGRAVITY LIVE STATUS ---

    private void CaffeineToggle_Click(object sender, RoutedEventArgs e)
    {
        bool active = _keepAwake.Toggle();
        CaffeineMenuItem.IsChecked = active;
        CaffeineDot.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        CaffeineQuickButton.Background = new SolidColorBrush(active ? Color.FromArgb(42, 255, 159, 10) : Color.FromArgb(18, 255, 255, 255));
        CaffeineIconPath.Stroke = new SolidColorBrush(active ? Color.FromRgb(255, 179, 64) : Color.FromRgb(174, 174, 178));
        CaffeineStatusLabel.Foreground = new SolidColorBrush(active ? Color.FromRgb(255, 214, 10) : Color.FromRgb(235, 235, 240));
        CaffeineStatusLabel.Text = active ? "Кофеин: Вкл" : "Кофеин: Выкл";

        if (!_isExpanded)
            ShowCompactToast(active ? "Кофеин Вкл — экран не уснёт" : "Кофеин Выкл");
    }

    private void AiBadge_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        AntigravityWatcherService.FocusAntigravityWindow();
    }

    private void AiButton_Click(object sender, RoutedEventArgs e)
    {
        AntigravityWatcherService.FocusAntigravityWindow();
    }

    private void UpdateAntigravityUI(AgentActivityState ai, bool becameReady)
    {
        if (!_settings.WatchAntigravity || ai.Kind == AgentActivityKind.Idle)
        {
            CompactAiDot.Visibility = Visibility.Collapsed;
            CompactAiDot.BeginAnimation(OpacityProperty, null);
            ExpandedAiButton.Visibility = Visibility.Collapsed;
            CompactIdleDot.BeginAnimation(OpacityProperty, null);
            CompactIdleDot.Opacity = 1;
            if (!_mediaService.CurrentState.HasMedia && !_isToastActive)
            {
                CompactTitleText.Text = GetClockText();
                CompactIdleDot.Fill = new SolidColorBrush(Color.FromRgb(10, 132, 255));
            }
            return;
        }

        bool working = ai.Kind == AgentActivityKind.Working;
        Color accent = working ? Color.FromRgb(191, 90, 242) : Color.FromRgb(48, 209, 88);

        ExpandedAiButton.Visibility = Visibility.Visible;
        ExpandedAiDot.Fill = new SolidColorBrush(accent);
        ExpandedAiButton.ToolTip = working ? $"Antigravity: {ai.Label} (клик — открыть)" : "Antigravity готов (клик — открыть)";

        if (_mediaService.CurrentState.HasMedia)
        {
            CompactAiDot.Visibility = Visibility.Visible;
            CompactAiDot.Fill = new SolidColorBrush(accent);
            CompactAiDotGlow.Color = accent;
            CompactAiDot.ToolTip = working ? $"Antigravity: {ai.Label}" : "Antigravity готов";
            if (working)
            {
                var pulse = new DoubleAnimation(1.0, 0.35, TimeSpan.FromMilliseconds(550))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };
                CompactAiDot.BeginAnimation(OpacityProperty, pulse);
            }
            else
            {
                CompactAiDot.BeginAnimation(OpacityProperty, null);
                CompactAiDot.Opacity = 1;
            }
        }
        else
        {
            CompactAiDot.Visibility = Visibility.Collapsed;
            if (!_isToastActive)
            {
                CompactTitleText.Text = ai.Label;
                CompactIdleDot.Fill = new SolidColorBrush(accent);
                if (working)
                {
                    var pulse = new DoubleAnimation(1.0, 0.3, TimeSpan.FromMilliseconds(550))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever
                    };
                    CompactIdleDot.BeginAnimation(OpacityProperty, pulse);
                }
                else
                {
                    CompactIdleDot.BeginAnimation(OpacityProperty, null);
                    CompactIdleDot.Opacity = 1;
                }
            }
        }

        if (becameReady)
        {
            _catSleepUntil = DateTime.MinValue;
            _catHappyUntil = DateTime.UtcNow.AddSeconds(1.8);
            RoamingCatImage.Source = PixelCat.Happy;
            if (!_isExpanded)
                ShowCompactToast("Antigravity готов");
        }
    }

    private void CheckFullscreenState()
    {
        if (_isDraggingWindow || _myHwnd == nint.Zero) return;

        bool shouldHide = _settings.HideInFullscreen && FullscreenWatcher.IsFullscreenAppActive(_myHwnd);
        if (shouldHide == _isHiddenForFullscreen) return;

        _isHiddenForFullscreen = shouldHide;
        _topEdgeHoverTicks = 0;

        if (shouldHide)
        {
            _isPeekingInFullscreen = false;
            if (_isExpanded)
            {
                _isPinned = false;
                PinMenuItem.IsChecked = false;
                SetExpanded(false);
            }
            IslandBorder.IsHitTestVisible = false;
            var fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
            fadeOut.Completed += (_, _) =>
            {
                if (_isHiddenForFullscreen && !_isPeekingInFullscreen)
                {
                    Visibility = Visibility.Hidden;
                    IslandSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
                    IslandSlideTransform.Y = -CompactHeight - 18;
                }
            };
            IslandBorder.BeginAnimation(OpacityProperty, fadeOut);
        }
        else
        {
            _isPeekingInFullscreen = false;
            Visibility = Visibility.Visible;
            IslandBorder.IsHitTestVisible = true;
            Topmost = true;
            FullscreenWatcher.EnsureTopmostNoActivate(_myHwnd);

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            IslandSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            IslandBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        }
    }

    private void CheckFullscreenPeek()
    {
        if (!_isHiddenForFullscreen || !_settings.PeekInFullscreen || _isDraggingWindow)
            return;

        if (!GetCursorPos(out var pt)) return;

        double scaleX = 1.0, scaleY = 1.0;
        var src = PresentationSource.FromVisual(this);
        if (src?.CompositionTarget != null)
        {
            scaleX = src.CompositionTarget.TransformFromDevice.M11;
            scaleY = src.CompositionTarget.TransformFromDevice.M22;
        }

        double dipX = pt.X * scaleX;
        double dipY = pt.Y * scaleY;
        double centerX = Left + Width / 2.0;

        if (!_isPeekingInFullscreen)
        {
            if (dipY <= 3 && Math.Abs(dipX - centerX) <= 220)
            {
                _topEdgeHoverTicks++;
                if (_topEdgeHoverTicks >= 2)
                {
                    _isPeekingInFullscreen = true;
                    _topEdgeHoverTicks = 0;
                    Visibility = Visibility.Visible;
                    IslandBorder.IsHitTestVisible = true;
                    FullscreenWatcher.EnsureTopmostNoActivate(_myHwnd);

                    var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    IslandSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
                    IslandBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
                }
            }
            else
            {
                _topEdgeHoverTicks = 0;
            }
        }
        else
        {
            if (!IslandBorder.IsMouseOver && dipY > 24 && !_isExpanded)
            {
                _isPeekingInFullscreen = false;
                IslandBorder.IsHitTestVisible = false;
                var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
                IslandSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-CompactHeight - 18, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
                fade.Completed += (_, _) =>
                {
                    if (_isHiddenForFullscreen && !_isPeekingInFullscreen)
                        Visibility = Visibility.Hidden;
                };
                IslandBorder.BeginAnimation(OpacityProperty, fade);
            }
        }
    }

    private void HomeButton_Click(object sender, RoutedEventArgs e) => ReturnHome();

    private void ReturnHome()
    {
        var dur = TimeSpan.FromMilliseconds(380);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var animL = new DoubleAnimation(Left, _homeLeft, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd };
        var animT = new DoubleAnimation(Top, _homeTop, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd };

        animL.Completed += (_, _) =>
        {
            BeginAnimation(LeftProperty, null);
            Left = _homeLeft;
            UpdateHomeVisibility();
        };
        animT.Completed += (_, _) =>
        {
            BeginAnimation(TopProperty, null);
            Top = _homeTop;
            UpdateHomeVisibility();
        };

        BeginAnimation(LeftProperty, animL);
        BeginAnimation(TopProperty, animT);
    }

    private static bool IsInteractiveElement(DependencyObject? source)
    {
        DependencyObject? cur = source;
        while (cur != null)
        {
            if (cur is ButtonBase || cur is ScrollBar || cur is TextBox)
                return true;
            if (cur is FrameworkElement fe && fe.Name is "ContentHost" or "SeekBarHost" or "VolumeBarHost" or "RoamingCatContainer" or "CompactAiDot" or "ShelfDragAllBadge" or "ClipDragAllBadge")
                return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void Island_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInteractiveElement(e.OriginalSource as DependencyObject))
            return;

        if (e.ClickCount == 2 && !IsAtHome())
        {
            ReturnHome();
            e.Handled = true;
            return;
        }

        _isMouseDownOnIsland = true;
        _isDraggingWindow = false;
        GetCursorPos(out _dragMouseStartScreen);
        _dragWinStartLeft = Left;
        _dragWinStartTop = Top;
    }

    private void Island_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isMouseDownOnIsland) return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            ResetWindowDrag();
            return;
        }

        GetCursorPos(out var cur);
        double scaleX = 1.0, scaleY = 1.0;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            scaleX = source.CompositionTarget.TransformFromDevice.M11;
            scaleY = source.CompositionTarget.TransformFromDevice.M22;
        }

        double dx = (cur.X - _dragMouseStartScreen.X) * scaleX;
        double dy = (cur.Y - _dragMouseStartScreen.Y) * scaleY;

        if (!_isDraggingWindow && (Math.Abs(dx) > 6 || Math.Abs(dy) > 6))
        {
            _isDraggingWindow = true;
            _collapseTimer.Stop();
            IslandBorder.CaptureMouse();
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
        }

        if (_isDraggingWindow)
        {
            double newLeft = Math.Clamp(_dragWinStartLeft + dx, -Width / 2 + 60, SystemParameters.VirtualScreenWidth - Width / 2 - 60);
            double newTop = Math.Clamp(_dragWinStartTop + dy, 0, SystemParameters.VirtualScreenHeight - 80);

            Left = newLeft;
            Top = newTop;
            UpdateHomeVisibility();
        }
    }

    private void Island_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isMouseDownOnIsland) return;
        bool wasDragging = _isDraggingWindow;
        ResetWindowDrag();

        if (wasDragging)
        {
            if (Math.Abs(Left - _homeLeft) < 12 && Math.Abs(Top - _homeTop) < 12)
                ReturnHome();
            else
                UpdateHomeVisibility();
            e.Handled = true;
        }
        else if (!_isExpanded)
        {
            SetExpanded(true);
        }
    }

    private void Island_LostMouseCapture(object sender, MouseEventArgs e)
    {
        ResetWindowDrag();
    }

    private void ResetWindowDrag()
    {
        _isMouseDownOnIsland = false;
        _isDraggingWindow = false;
        if (IslandBorder.IsMouseCaptured)
            IslandBorder.ReleaseMouseCapture();
    }

    // --- UNIFIED SEAMLESS NOTCH / PILL GEOMETRY & LIQUID WAVE ---

    private void UpdateLiquidWaveTick()
    {
        if (_isHiddenForFullscreen && !_isPeekingInFullscreen) return;

        bool isPlaying = _mediaService.CurrentState.HasMedia && _mediaService.CurrentState.IsPlaying;
        if (isPlaying)
        {
            float rawPeak = AudioVolumeService.GetAudioPeak();
            double target = rawPeak > 0.005f ? rawPeak : 0.12;
            _smoothedPeak = _smoothedPeak * 0.62 + target * 0.38;
        }
        else
        {
            _smoothedPeak *= 0.82;
            if (_smoothedPeak < 0.005) _smoothedPeak = 0;
        }

        if (_dropletBulge > 0.05)
        {
            _dropletOscPhase += 0.45;
            _dropletBulge *= 0.88;
        }
        else
        {
            _dropletBulge = 0;
        }

        _wavePhase += 0.14 + _smoothedPeak * 0.22;

        if (isPlaying)
            UpdateAudioReactiveEqualizer();

        if (_settings.LiquidEdge || _dropletBulge > 0)
        {
            double w = IslandBorder.ActualWidth;
            double h = IslandBorder.ActualHeight;
            if (w > 0 && h > 0)
                UpdateIslandGeometry(w, h);
        }
    }

    private void UpdateAudioReactiveEqualizer()
    {
        double p = Math.Clamp(_smoothedPeak * 1.4, 0.12, 1.0);
        CEq1.Height = 4 + 9 * p * (0.55 + 0.45 * Math.Sin(_wavePhase * 1.1));
        CEq2.Height = 5 + 10 * p * (0.55 + 0.45 * Math.Sin(_wavePhase * 1.4 + 1.1));
        CEq3.Height = 4 + 9 * p * (0.55 + 0.45 * Math.Sin(_wavePhase * 1.2 + 2.3));
        CEq4.Height = 3 + 8 * p * (0.55 + 0.45 * Math.Sin(_wavePhase * 1.6 + 3.4));

        EEq1.Height = 5 + 11 * p * (0.5 + 0.5 * Math.Sin(_wavePhase * 1.1 + 0.4));
        EEq2.Height = 6 + 13 * p * (0.5 + 0.5 * Math.Sin(_wavePhase * 1.3 + 1.5));
        EEq3.Height = 7 + 13 * p * (0.5 + 0.5 * Math.Sin(_wavePhase * 1.0 + 2.6));
        EEq4.Height = 5 + 12 * p * (0.5 + 0.5 * Math.Sin(_wavePhase * 1.5 + 3.8));
        EEq5.Height = 4 + 10 * p * (0.5 + 0.5 * Math.Sin(_wavePhase * 1.2 + 5.0));
    }

    private double EvaluateBottomWaveOffset(double u)
    {
        if (u <= 0.001 || u >= 0.999) return 0;

        double env = Math.Sin(Math.PI * u);
        env *= env;

        double total = 0;
        if (_settings.LiquidEdge)
        {
            double scale = _isExpanded ? 0.4 : 1.0;
            double musicWave = (_smoothedPeak * 5.0 * scale) *
                               (0.6 * Math.Sin(u * Math.PI * 4.0 - _wavePhase) +
                                0.4 * Math.Cos(u * Math.PI * 6.0 + _wavePhase * 1.3));
            double idleBreath = (!_isExpanded && _smoothedPeak < 0.03)
                ? 0.85 * Math.Sin(u * Math.PI * 2.0 + _wavePhase * 0.25)
                : 0;
            total += env * (musicWave + idleBreath);
        }

        if (_dropletBulge > 0.05)
        {
            double bulge = _dropletBulge * Math.Cos(_dropletOscPhase) * Math.Exp(-Math.Pow((u - 0.5) / 0.17, 2));
            total += env * bulge;
        }

        return Math.Clamp(total, -2.5, 7.5);
    }

    private void IslandBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateIslandGeometry(e.NewSize.Width, e.NewSize.Height);
    }

    private void UpdateIslandGeometry(double totalW, double totalH)
    {
        if (totalW <= 0 || totalH <= 0) return;

        double t = Math.Clamp((totalH - CompactHeight) / (ExpandedHeight - CompactHeight), 0, 1);

        // Gently tint bottom border with track accent color during audio playback
        if (!_isDraggingWindow)
        {
            double glowMix = (_mediaService.CurrentState.IsPlaying ? 0.25 + _smoothedPeak * 0.65 : 0.0);
            byte rCol = (byte)(255 * (1 - glowMix) + _currentAccentColor.R * glowMix);
            byte gCol = (byte)(255 * (1 - glowMix) + _currentAccentColor.G * glowMix);
            byte bCol = (byte)(255 * (1 - glowMix) + _currentAccentColor.B * glowMix);
            byte alpha = (byte)(44 + glowMix * 80);
            IslandStrokeBottomStop.Color = Color.FromArgb(alpha, rCol, gCol, bCol);
        }

        if (IsNotchActive())
        {
            double ear = CompactEar + t * (ExpandedEar - CompactEar);
            double r = 17.0 + t * 11.0; // 17 -> 28
            r = Math.Min(r, Math.Max(4, totalH - ear - 2));

            IslandContentGrid.Margin = new Thickness(ear, 0, ear, 0);

            var fillGeo = BuildNotchFillGeometry(totalW, totalH, ear, r);
            var strokeGeo = BuildNotchStrokeGeometry(totalW, totalH, ear, r);

            IslandFillPath.Data = fillGeo;
            IslandClipHost.Clip = fillGeo;
            IslandStrokePath.Data = strokeGeo;
        }
        else
        {
            double r = 19.0 + t * 9.0; // 19 -> 28
            IslandContentGrid.Margin = new Thickness(0);

            var fillGeo = BuildPillGeometry(totalW, totalH, r, inset: 0);
            var strokeGeo = BuildPillGeometry(totalW, totalH, r, inset: 0.5);

            IslandFillPath.Data = fillGeo;
            IslandClipHost.Clip = fillGeo;
            IslandStrokePath.Data = strokeGeo;
        }
    }

    private void AddWavyBottomSegments(PathFigure fig, double xStart, double xEnd, double yBase)
    {
        bool hasWave = _settings.LiquidEdge || _dropletBulge > 0.05;
        if (!hasWave || Math.Abs(xEnd - xStart) < 20)
        {
            fig.Segments.Add(new LineSegment(new Point(xEnd, yBase), true));
            return;
        }

        const int segments = 8;
        double span = xEnd - xStart; // may be negative (right-to-left) or positive (left-to-right)
        double step = span / segments;

        double prevX = xStart;
        double prevY = yBase;

        for (int k = 1; k <= segments; k++)
        {
            double u = k / (double)segments;
            double x = xStart + step * k;
            double y = yBase + EvaluateBottomWaveOffset(u);

            fig.Segments.Add(new BezierSegment(
                new Point(prevX + step * 0.5, prevY),
                new Point(x - step * 0.5, y),
                new Point(x, y),
                true));

            prevX = x;
            prevY = y;
        }
    }

    private Geometry BuildPillGeometry(double totalW, double h, double r, double inset)
    {
        double left = inset;
        double top = inset;
        double right = Math.Max(left + r * 2, totalW - inset);
        double bottom = Math.Max(top + r * 2, h - inset);
        double rad = Math.Max(2, r - inset);

        var fig = new PathFigure { StartPoint = new Point(left + rad, top), IsClosed = true };
        fig.Segments.Add(new LineSegment(new Point(right - rad, top), true));
        fig.Segments.Add(new ArcSegment(new Point(right, top + rad), new Size(rad, rad), 0, false, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(new Point(right, bottom - rad), true));
        fig.Segments.Add(new ArcSegment(new Point(right - rad, bottom), new Size(rad, rad), 0, false, SweepDirection.Clockwise, true));

        AddWavyBottomSegments(fig, right - rad, left + rad, bottom);

        fig.Segments.Add(new ArcSegment(new Point(left, bottom - rad), new Size(rad, rad), 0, false, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(new Point(left, top + rad), true));
        fig.Segments.Add(new ArcSegment(new Point(left + rad, top), new Size(rad, rad), 0, false, SweepDirection.Clockwise, true));

        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        geo.Freeze();
        return geo;
    }

    private Geometry BuildNotchFillGeometry(double totalW, double h, double ear, double r)
    {
        var fig = new PathFigure { StartPoint = new Point(0, 0), IsClosed = true };
        fig.Segments.Add(new LineSegment(new Point(totalW, 0), true));
        fig.Segments.Add(new BezierSegment(
            new Point(totalW - ear * 0.62, 0),
            new Point(totalW - ear, ear * 0.38),
            new Point(totalW - ear, ear),
            true));
        fig.Segments.Add(new LineSegment(new Point(totalW - ear, h - r), true));
        fig.Segments.Add(new ArcSegment(new Point(totalW - ear - r, h), new Size(r, r), 0, false, SweepDirection.Clockwise, true));

        AddWavyBottomSegments(fig, totalW - ear - r, ear + r, h);

        fig.Segments.Add(new ArcSegment(new Point(ear, h - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(new Point(ear, ear), true));
        fig.Segments.Add(new BezierSegment(
            new Point(ear, ear * 0.38),
            new Point(ear * 0.62, 0),
            new Point(0, 0),
            true));

        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        geo.Freeze();
        return geo;
    }

    private Geometry BuildNotchStrokeGeometry(double totalW, double h, double ear, double r)
    {
        var fig = new PathFigure { StartPoint = new Point(0, 0.5), IsClosed = false };
        fig.Segments.Add(new BezierSegment(
            new Point(ear * 0.62, 0.5),
            new Point(ear, ear * 0.38),
            new Point(ear, ear),
            true));
        fig.Segments.Add(new LineSegment(new Point(ear, h - r), true));
        fig.Segments.Add(new ArcSegment(new Point(ear + r, h - 0.5), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true));

        AddWavyBottomSegments(fig, ear + r, totalW - ear - r, h - 0.5);

        fig.Segments.Add(new ArcSegment(new Point(totalW - ear, h - r), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true));
        fig.Segments.Add(new LineSegment(new Point(totalW - ear, ear), true));
        fig.Segments.Add(new BezierSegment(
            new Point(totalW - ear, ear * 0.38),
            new Point(totalW - ear * 0.62, 0.5),
            new Point(totalW, 0.5),
            true));

        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        geo.Freeze();
        return geo;
    }

    // --- CURSOR-FOLLOWING REVEAL GLOW ---

    private void Island_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isExpanded || IslandContentGrid.ActualWidth <= 0 || IslandContentGrid.ActualHeight <= 0)
            return;

        Point p = e.GetPosition(IslandContentGrid);
        double nx = Math.Clamp(p.X / IslandContentGrid.ActualWidth, 0, 1);
        double ny = Math.Clamp(p.Y / IslandContentGrid.ActualHeight, 0, 1);
        RevealBrush.Center = new Point(nx, ny);
        RevealBrush.GradientOrigin = new Point(nx, ny);

        // Make cat glance at cursor when mouse hovers near the bottom bar
        if (p.Y > ExpandedHeight - 80 && DateTime.UtcNow >= _catSleepUntil && DateTime.UtcNow >= _catHappyUntil)
        {
            double catCenter = _catX + 19;
            if (Math.Abs(p.X - catCenter) < 75 && Math.Abs(p.X - catCenter) > 10)
            {
                _catDir = p.X > catCenter ? 1 : -1;
                CatFlipTransform.ScaleX = _catDir;
            }
        }
    }

    // --- LIVE SYSTEM ACTIVITIES (CAPS LOCK & POWER) ---

    private static bool IsCapsLockOn() => (GetKeyState(0x14) & 0x0001) != 0;

    private void CheckCapsLockActivity()
    {
        bool current = IsCapsLockOn();
        if (current != _lastCapsState)
        {
            _lastCapsState = current;
            if (!_isExpanded)
                ShowCompactToast(current ? "Caps Lock Вкл" : "Caps Lock Выкл");
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.StatusChange) return;
        if (!GetSystemPowerStatus(out var pwr)) return;
        if (pwr.ACLineStatus == _lastAcStatus) return;

        _lastAcStatus = pwr.ACLineStatus;
        string msg = pwr.ACLineStatus == 1 ? "Зарядка подключена" : "Работа от батареи";
        Dispatcher.BeginInvoke(() =>
        {
            if (!_isExpanded) ShowCompactToast(msg);
        });
    }

    // --- PIXEL CAT PET 2.0 ---

    private static string GetClockText() => DateTime.Now.ToString("HH:mm · ddd d");

    private double GetCompactSleepX()
    {
        return CompactWidth - 44;
    }

    private void AnimateCatTransition(double targetX, double targetY, int durationMs)
    {
        _catTransitionUntil = DateTime.UtcNow.AddMilliseconds(durationMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(durationMs);

        var animX = new DoubleAnimation(targetX, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd };
        var animY = new DoubleAnimation(targetY, dur) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd };

        animX.Completed += (_, _) =>
        {
            CatWalkTransform.BeginAnimation(TranslateTransform.XProperty, null);
            CatWalkTransform.X = targetX;
        };
        animY.Completed += (_, _) =>
        {
            CatWalkTransform.BeginAnimation(TranslateTransform.YProperty, null);
            CatWalkTransform.Y = targetY;
        };

        CatWalkTransform.BeginAnimation(TranslateTransform.XProperty, animX);
        CatWalkTransform.BeginAnimation(TranslateTransform.YProperty, animY);
    }

    private void AnimatePixelCat()
    {
        if (!_settings.ShowCat) return;
        var now = DateTime.UtcNow;
        _catWalkTick++;

        if (now < _catHappyUntil)
        {
            RoamingCatImage.Source = PixelCat.Happy;
            return;
        }

        if (now < _catTransitionUntil)
        {
            RoamingCatImage.Source = _isExpanded ? PixelCat.Stretch : PixelCat.Sleep1;
            return;
        }

        if (!_isExpanded)
        {
            double sleepX = GetCompactSleepX();
            if (Math.Abs(_catX - sleepX) > 2)
            {
                _catX = sleepX;
                CatWalkTransform.X = sleepX;
            }
            CatFlipTransform.ScaleX = 1;
            RoamingCatImage.Source = (_catWalkTick / 12) % 2 == 0 ? PixelCat.Sleep1 : PixelCat.Sleep2;
            MaybeSpawnZzz(now);
            return;
        }

        if (now < _catSleepUntil)
        {
            RoamingCatImage.Source = (_catWalkTick / 12) % 2 == 0 ? PixelCat.Sleep1 : PixelCat.Sleep2;
            MaybeSpawnZzz(now);
            return;
        }

        if (now < _catStretchUntil)
        {
            RoamingCatImage.Source = PixelCat.Stretch;
            return;
        }

        if (now < _catSitUntil)
        {
            if (_lastCpuPercent >= 80)
            {
                RoamingCatImage.Source = PixelCat.Alert;
                return;
            }
            bool blink = (_catWalkTick / 3) % 14 == 0;
            RoamingCatImage.Source = blink ? PixelCat.SitBlink : PixelCat.Sit;
            return;
        }

        if (now >= _catNextPause)
        {
            _catSleepRestCount++;
            if (_catSleepRestCount % 3 == 0 && _lastCpuPercent < 80)
            {
                _catSleepUntil = now.AddSeconds(3.2 + _rng.NextDouble() * 2.2);
                _catStretchUntil = _catSleepUntil.AddMilliseconds(450);
                _catNextPause = _catSleepUntil.AddSeconds(4.0 + _rng.NextDouble() * 4.0);
                RoamingCatImage.Source = PixelCat.Sleep1;
            }
            else
            {
                _catSitUntil = now.AddSeconds(1.8 + _rng.NextDouble() * 2.0);
                _catNextPause = _catSitUntil.AddSeconds(3.5 + _rng.NextDouble() * 4.5);
                if (_rng.NextDouble() < 0.4)
                    _catDir = -_catDir;
                CatFlipTransform.ScaleX = _catDir;
                RoamingCatImage.Source = _lastCpuPercent >= 80 ? PixelCat.Alert : PixelCat.Sit;
            }
            return;
        }

        const double minX = 24;
        const double maxX = ExpandedWidth - 64;
        double speed = _lastCpuPercent >= 80 ? 2.25 : 1.45;

        _catX += _catDir * speed;
        if (_catX >= maxX)
        {
            _catX = maxX;
            _catDir = -1;
        }
        else if (_catX <= minX)
        {
            _catX = minX;
            _catDir = 1;
        }

        CatFlipTransform.ScaleX = _catDir;
        CatWalkTransform.X = _catX;
        CatWalkTransform.Y = ExpandedBarY;

        int walkDiv = _lastCpuPercent >= 80 ? 2 : 3;
        int walkPhase = (_catWalkTick / walkDiv) % 4;
        RoamingCatImage.Source = walkPhase switch
        {
            0 => PixelCat.Walk1,
            1 => PixelCat.Walk2,
            2 => PixelCat.Walk3,
            _ => PixelCat.Walk2
        };
    }

    private void MaybeSpawnZzz(DateTime now)
    {
        if ((now - _lastZzzAt).TotalSeconds < 2.2) return;
        _lastZzzAt = now;
        CatZzzText.Text = _rng.NextDouble() < 0.5 ? "z" : "Z";

        var op = new DoubleAnimationUsingKeyFrames();
        op.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        op.KeyFrames.Add(new LinearDoubleKeyFrame(0.85, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300))));
        op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1500))));
        CatZzzText.BeginAnimation(OpacityProperty, op);

        var rise = new DoubleAnimation(0, -11, TimeSpan.FromMilliseconds(1500))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        CatZzzTransform.BeginAnimation(TranslateTransform.YProperty, rise);
    }

    private void CatPet_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var now = DateTime.UtcNow;
        _catSleepUntil = DateTime.MinValue;
        _catSitUntil = DateTime.MinValue;
        _catHappyUntil = now.AddSeconds(1.8);
        RoamingCatImage.Source = PixelCat.Happy;

        bool isBackflip = e.ClickCount >= 2;
        var jump = new DoubleAnimationUsingKeyFrames();
        jump.KeyFrames.Add(new EasingDoubleKeyFrame(isBackflip ? -14 : -7, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        jump.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320)), new BounceEase { EasingMode = EasingMode.EaseOut, Bounces = 1 }));
        CatJumpTransform.BeginAnimation(TranslateTransform.YProperty, jump);

        if (isBackflip)
        {
            var spin = new DoubleAnimation(0, 360 * _catDir, TimeSpan.FromMilliseconds(360))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            CatRotateTransform.BeginAnimation(RotateTransform.AngleProperty, spin);
        }

        var heart = new DoubleAnimationUsingKeyFrames();
        heart.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(0))));
        heart.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1100))));
        CatHeartText.BeginAnimation(OpacityProperty, heart);
    }

    // --- SMOOTH MORPHING ANIMATIONS ---

    private void SetExpanded(bool expand)
    {
        if (_isExpanded == expand) return;
        _isExpanded = expand;

        if (expand)
        {
            _toastTimer.Stop();
            _isToastActive = false;

            AnimateIslandSize(ExpandedWidth, ExpandedHeight, spring: true);
            RevealGlowLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0.65, TimeSpan.FromMilliseconds(220)));

            _catSleepUntil = DateTime.MinValue;
            _catSitUntil = DateTime.MinValue;
            _catStretchUntil = DateTime.UtcNow.AddMilliseconds(450);
            _catNextPause = DateTime.UtcNow.AddSeconds(4.5);
            _catX = Math.Clamp(_catX, 32, ExpandedWidth - 72);
            AnimateCatTransition(_catX, ExpandedBarY, 320);

            CompactView.IsHitTestVisible = false;
            CompactView.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)));

            ExpandedView.IsHitTestVisible = true;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            ExpandedView.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
            ExpandedScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });
            ExpandedScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });
            ExpandedTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });

            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => UpdateTabIndicator(GetActiveTab(), animate: false));
        }
        else
        {
            if (_isSettingsOpen)
                SetSettingsOpen(false);
            AnimateIslandSize(CompactWidth, CompactHeight, spring: false);
            RevealGlowLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)));

            _catX = GetCompactSleepX();
            CatFlipTransform.ScaleX = 1;
            AnimateCatTransition(_catX, CompactSleepY, 240);

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            ExpandedView.IsHitTestVisible = false;
            ExpandedView.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
            ExpandedScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            ExpandedScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            ExpandedTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });

            CompactView.IsHitTestVisible = true;
            CompactView.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(60), EasingFunction = ease });
            UpdateCompactMedia(_mediaService.CurrentState);
        }
    }

    private void AnimateIslandSize(double contentW, double targetH, bool spring = false)
    {
        double ear = IsNotchActive() ? (targetH > CompactHeight + 20 ? ExpandedEar : CompactEar) : 0;
        double targetW = contentW + ear * 2;
        var duration = TimeSpan.FromMilliseconds(spring ? 340 : 240);
        IEasingFunction ease = spring
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 }
            : new QuinticEase { EasingMode = EasingMode.EaseOut };

        IslandBorder.BeginAnimation(WidthProperty, new DoubleAnimation(targetW, duration) { EasingFunction = ease });
        IslandBorder.BeginAnimation(HeightProperty, new DoubleAnimation(targetH, duration) { EasingFunction = ease });
    }

    private void AnimateAccentColor(Color targetColor)
    {
        _currentAccentColor = targetColor;
        var dur = TimeSpan.FromMilliseconds(500);
        GlowColorStop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(targetColor, dur));

        var brush = new SolidColorBrush(targetColor);
        brush.Freeze();
        SeekFillBar.Background = brush;
        EEq1.Background = brush;
        EEq2.Background = brush;
        EEq3.Background = brush;
        EEq4.Background = brush;
        EEq5.Background = brush;
        CEq1.Background = brush;
        CEq2.Background = brush;
        CEq3.Background = brush;
        CEq4.Background = brush;
    }

    private void ShowCompactToast(string text)
    {
        if (_isExpanded) return;
        _isToastActive = true;
        CompactTitleText.Text = text;
        CompactEqualizer.Visibility = Visibility.Collapsed;
        AnimateIslandSize(324, CompactHeight, spring: true);
        TriggerGooeyDroplet();

        // Squash & Stretch bounce
        var sx = new DoubleAnimationUsingKeyFrames();
        sx.KeyFrames.Add(new EasingDoubleKeyFrame(1.04, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90))));
        sx.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260)), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 }));
        var sy = new DoubleAnimationUsingKeyFrames();
        sy.KeyFrames.Add(new EasingDoubleKeyFrame(0.92, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90))));
        sy.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260)), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 }));
        CompactScale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
        CompactScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);

        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void TriggerGooeyDroplet()
    {
        if (!_settings.LiquidEdge || _isExpanded) return;

        double topMargin = (IsNotchActive() ? 0 : 16) + CompactHeight + 16;
        GooeyDroplet.Margin = new Thickness(0, topMargin, 0, 0);
        GooeyDroplet.Visibility = Visibility.Visible;

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var moveY = new DoubleAnimation(8, -22, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
        var scaleY = new DoubleAnimation(1.25, 0.7, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
        moveY.Completed += (_, _) =>
        {
            GooeyDroplet.Visibility = Visibility.Collapsed;
            _dropletBulge = 5.5;
            _dropletOscPhase = 0;
        };

        DropletTranslate.BeginAnimation(TranslateTransform.YProperty, moveY);
        DropletScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
    }

    // --- HOVER, PIN & SCROLL NAVIGATION ---

    private void Island_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop();
        SetExpanded(true);
    }

    private void Island_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_isPinned && !_isDraggingWindow && !NoteTextBox.IsKeyboardFocusWithin)
            _collapseTimer.Start();
    }

    private void Island_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_isExpanded)
        {
            AdjustVolumeByWheel(e.Delta);
            e.Handled = true;
            return;
        }

        if (ShelfScroll.IsMouseOver || ClipboardScroll.IsMouseOver || SettingsScroll.IsMouseOver || NoteTextBox.IsMouseOver) return;

        int next = _activeTabIndex + (e.Delta < 0 ? 1 : -1);
        next = Math.Clamp(next, 0, 4);
        if (next != _activeTabIndex)
        {
            RadioButton[] tabs = [TabMedia, TabShelf, TabClipboard, TabNote, TabSystem];
            tabs[next].IsChecked = true;
        }
        e.Handled = true;
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        _isPinned = !_isPinned;
        PinMenuItem.IsChecked = _isPinned;
        PinIconPath.Fill = new SolidColorBrush(_isPinned ? Color.FromRgb(10, 132, 255) : Color.FromRgb(174, 174, 178));
    }

    private void PinMenuItem_Click(object sender, RoutedEventArgs e)
    {
        _isPinned = PinMenuItem.IsChecked;
        PinIconPath.Fill = new SolidColorBrush(_isPinned ? Color.FromRgb(10, 132, 255) : Color.FromRgb(174, 174, 178));
        if (!_isPinned && !IslandBorder.IsMouseOver)
            SetExpanded(false);
    }

    private void CollapseButton_Click(object sender, RoutedEventArgs e)
    {
        Keyboard.ClearFocus();
        _isPinned = false;
        PinMenuItem.IsChecked = false;
        PinIconPath.Fill = new SolidColorBrush(Color.FromRgb(174, 174, 178));
        SetExpanded(false);
    }

    private void ExitMenuItem_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    // --- SLIDING TABS + DIRECTIONAL PANEL SLIDE + LIST STAGGER ---

    private RadioButton GetActiveTab()
    {
        if (TabShelf.IsChecked == true) return TabShelf;
        if (TabClipboard.IsChecked == true) return TabClipboard;
        if (TabNote.IsChecked == true) return TabNote;
        if (TabSystem.IsChecked == true) return TabSystem;
        return TabMedia;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton active) return;

        if (active != TabNote && NoteTextBox.IsKeyboardFocusWithin)
            Keyboard.ClearFocus();

        if (_isSettingsOpen)
        {
            _isSettingsOpen = false;
            SettingsButton.Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
            SettingsIconPath.Stroke = new SolidColorBrush(Color.FromRgb(174, 174, 178));
            TabIndicatorPill.Opacity = 1.0;
            SwitchPanel(SettingsPanel, false, -1);
        }

        int newIndex = active == TabMedia ? 0
            : active == TabShelf ? 1
            : active == TabClipboard ? 2
            : active == TabNote ? 3 : 4;
        int direction = newIndex >= _activeTabIndex ? 1 : -1;
        _activeTabIndex = newIndex;

        UpdateTabIndicator(active, animate: true);

        SwitchPanel(MediaPanel, active == TabMedia, direction);
        SwitchPanel(ShelfPanel, active == TabShelf, direction);
        SwitchPanel(ClipboardPanel, active == TabClipboard, direction);
        SwitchPanel(NotePanel, active == TabNote, direction);
        SwitchPanel(SystemPanel, active == TabSystem, direction);

        if (active == TabShelf)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => AnimateItemsStagger(ShelfItemsControl));
        else if (active == TabClipboard)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => AnimateItemsStagger(ClipboardItemsControl));
    }

    private static void AnimateItemsStagger(ItemsControl control)
    {
        int count = Math.Min(control.Items.Count, 8);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        for (int i = 0; i < count; i++)
        {
            if (control.ItemContainerGenerator.ContainerFromIndex(i) is not UIElement container) continue;

            var delay = TimeSpan.FromMilliseconds(i * 30);
            container.Opacity = 0;
            container.RenderTransform = new TranslateTransform(0, 10);

            container.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200))
            {
                BeginTime = delay,
                EasingFunction = ease
            });
            ((TranslateTransform)container.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220))
                {
                    BeginTime = delay,
                    EasingFunction = ease
                });
        }
    }

    private void UpdateTabIndicator(RadioButton target, bool animate)
    {
        if (target.ActualWidth <= 0) return;

        Point pos = target.TranslatePoint(new Point(0, 0), TabsContainer);
        if (animate)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(220);
            TabIndicatorTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(pos.X, dur) { EasingFunction = ease });
            TabIndicatorPill.BeginAnimation(WidthProperty, new DoubleAnimation(target.ActualWidth, dur) { EasingFunction = ease });
        }
        else
        {
            TabIndicatorTransform.BeginAnimation(TranslateTransform.XProperty, null);
            TabIndicatorPill.BeginAnimation(WidthProperty, null);
            TabIndicatorTransform.X = pos.X;
            TabIndicatorPill.Width = target.ActualWidth;
        }
    }

    private static void SwitchPanel(Grid panel, bool show, int direction)
    {
        if (show)
        {
            panel.Visibility = Visibility.Visible;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            if (panel.RenderTransform is TranslateTransform tt)
            {
                tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(direction * 18, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            }
        }
        else
        {
            panel.Visibility = Visibility.Collapsed;
            panel.Opacity = 0;
        }
    }

    // --- MEDIA + TIMELINE + VOLUME ---

    private void UpdateCompactMedia(MediaState state)
    {
        if (_isToastActive) return;

        if (state.HasMedia)
        {
            CompactTitleText.Text = string.IsNullOrEmpty(state.Title) ? state.Artist : state.Title;
            if (state.Artwork != null)
            {
                CompactArtworkBrush.ImageSource = state.Artwork;
                CompactArtworkEllipse.Visibility = Visibility.Visible;
                CompactIdleDot.Visibility = Visibility.Collapsed;
            }
            else
            {
                CompactArtworkEllipse.Visibility = Visibility.Collapsed;
                CompactIdleDot.Visibility = Visibility.Visible;
                CompactIdleDot.Fill = new SolidColorBrush(state.IsPlaying ? state.AccentColor : Colors.Gray);
            }

            CompactEqualizer.Visibility = state.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
            ExpandedEqualizer.Visibility = state.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
            _eqTimer.Stop();

            var ai = _antigravityWatcher.CurrentState;
            CompactAiDot.Visibility = ai.Kind != AgentActivityKind.Idle ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            var ai = _antigravityWatcher.CurrentState;
            if (ai.Kind != AgentActivityKind.Idle)
            {
                CompactTitleText.Text = ai.Label;
                CompactAiDot.Visibility = Visibility.Collapsed;
                CompactIdleDot.Fill = new SolidColorBrush(ai.Kind == AgentActivityKind.Working
                    ? Color.FromRgb(191, 90, 242)
                    : Color.FromRgb(48, 209, 88));
            }
            else
            {
                CompactTitleText.Text = GetClockText();
                CompactIdleDot.Fill = new SolidColorBrush(Color.FromRgb(10, 132, 255));
            }
            CompactArtworkEllipse.Visibility = Visibility.Collapsed;
            CompactIdleDot.Visibility = Visibility.Visible;
            CompactEqualizer.Visibility = Visibility.Collapsed;
            ExpandedEqualizer.Visibility = Visibility.Collapsed;
            _eqTimer.Stop();
        }
    }

    private void UpdateExpandedMedia(MediaState state)
    {
        if (state.HasMedia)
        {
            MediaTitleText.Text = string.IsNullOrEmpty(state.Title) ? "Без названия" : state.Title;
            MediaArtistText.Text = string.IsNullOrEmpty(state.Artist) ? "Неизвестный исполнитель" : state.Artist;
            if (state.Artwork != null)
            {
                ExpandedArtworkBrush.ImageSource = state.Artwork;
                ExpandedArtworkBlurBrush.ImageSource = state.Artwork;
                ExpandedArtworkRect.Visibility = Visibility.Visible;
                AlbumArtBlurGlow.Visibility = Visibility.Visible;
            }
            else
            {
                ExpandedArtworkBrush.ImageSource = null;
                ExpandedArtworkBlurBrush.ImageSource = null;
                ExpandedArtworkRect.Visibility = Visibility.Collapsed;
                AlbumArtBlurGlow.Visibility = Visibility.Collapsed;
            }
            PlayIconPath.Visibility = state.IsPlaying ? Visibility.Collapsed : Visibility.Visible;
            PauseIconPath.Visibility = state.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            MediaTitleText.Text = "Ничего не играет";
            MediaArtistText.Text = "Включите музыку в браузере или плеере";
            ExpandedArtworkBrush.ImageSource = null;
            ExpandedArtworkBlurBrush.ImageSource = null;
            ExpandedArtworkRect.Visibility = Visibility.Collapsed;
            AlbumArtBlurGlow.Visibility = Visibility.Collapsed;
            PlayIconPath.Visibility = Visibility.Visible;
            PauseIconPath.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateTimelineUI()
    {
        if (_isSeeking) return;

        var state = _mediaService.CurrentState;
        if (!state.HasMedia || state.Duration <= TimeSpan.Zero)
        {
            MediaPosText.Text = "0:00";
            MediaDurText.Text = "0:00";
            SeekFillBar.Width = 0;
            SeekThumbTransform.X = 0;
            return;
        }

        var pos = _mediaService.GetCurrentPosition();
        MediaPosText.Text = FormatDuration(pos);
        MediaDurText.Text = FormatDuration(state.Duration);

        double hostW = SeekBarHost.ActualWidth;
        if (hostW > 0)
        {
            double ratio = Math.Clamp(pos.TotalSeconds / state.Duration.TotalSeconds, 0, 1);
            double x = hostW * ratio;
            SeekFillBar.Width = x;
            SeekThumbTransform.X = Math.Clamp(x - 5, 0, Math.Max(0, hostW - 10));
        }
    }

    private static string FormatDuration(TimeSpan ts)
    {
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
            : $"{(int)ts.TotalMinutes}:{ts.Seconds:00}";
    }

    private void SeekBar_MouseEnter(object sender, MouseEventArgs e)
    {
        SeekTrackBg.Height = 5.5;
        SeekFillBar.Height = 5.5;
        SeekThumb.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
    }

    private void SeekBar_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_isSeeking) return;
        SeekTrackBg.Height = 4;
        SeekFillBar.Height = 4;
        SeekThumb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)));
    }

    private void SeekBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var state = _mediaService.CurrentState;
        if (!state.HasMedia || state.Duration <= TimeSpan.Zero || SeekBarHost.ActualWidth <= 0) return;

        _isSeeking = true;
        SeekBarHost.CaptureMouse();
        PreviewSeekAt(e.GetPosition(SeekBarHost).X);
    }

    private void SeekBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isSeeking || e.LeftButton != MouseButtonState.Pressed) return;
        PreviewSeekAt(e.GetPosition(SeekBarHost).X);
    }

    private async void SeekBar_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isSeeking) return;
        _isSeeking = false;
        if (SeekBarHost.IsMouseCaptured) SeekBarHost.ReleaseMouseCapture();
        if (!SeekBarHost.IsMouseOver)
        {
            SeekTrackBg.Height = 4;
            SeekFillBar.Height = 4;
            SeekThumb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)));
        }

        var state = _mediaService.CurrentState;
        if (!state.HasMedia || state.Duration <= TimeSpan.Zero || SeekBarHost.ActualWidth <= 0) return;
        double x = Math.Clamp(e.GetPosition(SeekBarHost).X, 0, SeekBarHost.ActualWidth);
        double ratio = x / SeekBarHost.ActualWidth;
        var target = TimeSpan.FromTicks((long)(state.Duration.Ticks * ratio));
        await _mediaService.SeekAsync(target);
    }

    private void PreviewSeekAt(double rawX)
    {
        var state = _mediaService.CurrentState;
        if (!state.HasMedia || state.Duration <= TimeSpan.Zero || SeekBarHost.ActualWidth <= 0) return;
        double hostW = SeekBarHost.ActualWidth;
        double x = Math.Clamp(rawX, 0, hostW);
        SeekFillBar.Width = x;
        SeekThumbTransform.X = Math.Clamp(x - 5, 0, Math.Max(0, hostW - 10));
        MediaPosText.Text = FormatDuration(TimeSpan.FromTicks((long)(state.Duration.Ticks * (x / hostW))));
    }

    private void UpdateVolumeUI()
    {
        if (_isDraggingVolume) return;
        var (vol, muted) = AudioVolumeService.GetVolume();
        double w = 58.0 * (muted ? 0 : vol / 100.0);
        VolumeFillBar.Width = w;
        VolumeThumbTransform.X = Math.Clamp(w - 4.5, 0, 58.0 - 9.0);
        VolumeFillBar.Background = new SolidColorBrush(muted ? Color.FromRgb(255, 69, 58) : Color.FromRgb(242, 242, 247));
        VolumeIconPath.Stroke = new SolidColorBrush(muted ? Color.FromRgb(255, 69, 58) : Color.FromRgb(174, 174, 178));
    }

    private void MuteToggle_Click(object sender, RoutedEventArgs e)
    {
        AudioVolumeService.ToggleMute();
        UpdateVolumeUI();
    }

    private void VolumeBar_MouseEnter(object sender, MouseEventArgs e)
    {
        VolumeTrackBg.Height = 5.5;
        VolumeFillBar.Height = 5.5;
        VolumeThumb.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
    }

    private void VolumeBar_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_isDraggingVolume) return;
        VolumeTrackBg.Height = 4;
        VolumeFillBar.Height = 4;
        VolumeThumb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)));
    }

    private void VolumeBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingVolume = true;
        VolumeBarHost.CaptureMouse();
        ApplyVolumeAt(e.GetPosition(VolumeBarHost).X);
    }

    private void VolumeBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingVolume || e.LeftButton != MouseButtonState.Pressed) return;
        ApplyVolumeAt(e.GetPosition(VolumeBarHost).X);
    }

    private void VolumeBar_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingVolume) return;
        _isDraggingVolume = false;
        if (VolumeBarHost.IsMouseCaptured) VolumeBarHost.ReleaseMouseCapture();
        if (!VolumeBarHost.IsMouseOver)
        {
            VolumeTrackBg.Height = 4;
            VolumeFillBar.Height = 4;
            VolumeThumb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)));
        }
        UpdateVolumeUI();
    }

    private void ApplyVolumeAt(double rawX)
    {
        double hostW = VolumeBarHost.ActualWidth;
        if (hostW <= 0) return;
        double x = Math.Clamp(rawX, 0, hostW);
        int pct = (int)Math.Round(x / hostW * 100);
        AudioVolumeService.SetVolume(pct);
        VolumeFillBar.Width = x;
        VolumeThumbTransform.X = Math.Clamp(x - 4.5, 0, Math.Max(0, hostW - 9.0));
        VolumeFillBar.Background = new SolidColorBrush(Color.FromRgb(242, 242, 247));
        VolumeIconPath.Stroke = new SolidColorBrush(Color.FromRgb(174, 174, 178));
    }

    private void Volume_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        AdjustVolumeByWheel(e.Delta);
        e.Handled = true;
    }

    private void AdjustVolumeByWheel(int delta)
    {
        var (vol, _) = AudioVolumeService.GetVolume();
        int next = Math.Clamp(vol + (delta > 0 ? 4 : -4), 0, 100);
        AudioVolumeService.SetVolume(next);
        UpdateVolumeUI();
        if (!_isExpanded)
            ShowCompactToast($"Громкость {next}%");
    }

    private void AnimateEqualizerBars()
    {
        AnimateBarHeight(CEq1, _rng.Next(4, 13));
        AnimateBarHeight(CEq2, _rng.Next(6, 15));
        AnimateBarHeight(CEq3, _rng.Next(5, 14));
        AnimateBarHeight(CEq4, _rng.Next(3, 11));

        AnimateBarHeight(EEq1, _rng.Next(5, 16));
        AnimateBarHeight(EEq2, _rng.Next(8, 20));
        AnimateBarHeight(EEq3, _rng.Next(6, 20));
        AnimateBarHeight(EEq4, _rng.Next(7, 17));
        AnimateBarHeight(EEq5, _rng.Next(4, 14));
    }

    private static void AnimateBarHeight(FrameworkElement bar, double target)
    {
        var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
        };
        bar.BeginAnimation(HeightProperty, anim);
    }

    private async void PrevMedia_Click(object sender, RoutedEventArgs e) => await _mediaService.PreviousAsync();
    private async void PlayPauseMedia_Click(object sender, RoutedEventArgs e) => await _mediaService.TogglePlayPauseAsync();
    private async void NextMedia_Click(object sender, RoutedEventArgs e) => await _mediaService.NextAsync();

    // --- PRIVACY INDICATOR (MIC / CAM) ---

    private void UpdatePrivacyIndicator()
    {
        var (mic, cam, app) = PrivacyMonitorService.CheckUsage();
        bool active = mic || cam;
        PrivacyDot.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        ExpandedPrivacyDot.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

        if (active)
        {
            Color c = cam ? Color.FromRgb(48, 209, 88) : Color.FromRgb(255, 159, 10);
            var brush = new SolidColorBrush(c);
            PrivacyDot.Fill = brush;
            ExpandedPrivacyDot.Fill = brush;
            string tip = string.IsNullOrEmpty(app)
                ? (cam ? "Камера активна" : "Микрофон активен")
                : $"{(cam ? "Камера" : "Микрофон")}: {app}";
            PrivacyDot.ToolTip = tip;
            ExpandedPrivacyDot.ToolTip = tip;
        }

        if (!_isExpanded)
        {
            _catX = GetCompactSleepX();
            CatWalkTransform.X = _catX;
        }
    }

    // --- SYSTEM MONITOR & SMOOTH ANIMATED CIRCULAR RINGS ---

    private static void OnCpuRingPercentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MainWindow win)
            win.CpuRingPath.Data = BuildArcGeometry(54, 54, 4.5, (double)e.NewValue);
    }

    private static void OnRamRingPercentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MainWindow win)
            win.RamRingPath.Data = BuildArcGeometry(54, 54, 4.5, (double)e.NewValue);
    }

    private void UpdateSystemStats()
    {
        var stats = _systemMonitor.Sample();
        _lastCpuPercent = stats.CpuPercent;
        int cpuInt = (int)Math.Round(stats.CpuPercent);
        int ramInt = (int)Math.Round(stats.RamPercent);

        Color cpuColor = cpuInt switch
        {
            >= 80 => Color.FromRgb(255, 69, 58),
            >= 50 => Color.FromRgb(255, 159, 10),
            _ => Color.FromRgb(48, 209, 88)
        };
        var cpuBrush = new SolidColorBrush(cpuColor);
        cpuBrush.Freeze();

        if (!_isToastActive && !_mediaService.CurrentState.HasMedia && _antigravityWatcher.CurrentState.Kind == AgentActivityKind.Idle)
            CompactTitleText.Text = GetClockText();

        MediaFooterCpu.Text = $"CPU {cpuInt}%";
        MediaFooterRam.Text = $"RAM {stats.RamUsedGb:0.0} / {stats.RamTotalGb:0.0} ГБ";

        SysCpuValueText.Text = $"{cpuInt}%";
        SysCpuSubText.Text = cpuInt >= 80 ? "Высокая" : cpuInt >= 50 ? "Средняя" : "В норме";
        SysCpuSubText.Foreground = cpuBrush;
        CpuRingPath.Stroke = cpuBrush;

        // Update smooth CPU Area Graph
        _cpuHistory.RemoveAt(0);
        _cpuHistory.Add(stats.CpuPercent);
        UpdateCpuAreaGraph(cpuColor);

        SysRamPercentText.Text = $"{ramInt}%";
        SysRamValueText.Text = $"{stats.RamUsedGb:0.0} / {stats.RamTotalGb:0.0} ГБ";
        double ramFreeGb = Math.Max(0, stats.RamTotalGb - stats.RamUsedGb);
        SysRamUsedOnlyText.Text = $"{stats.RamUsedGb:0.0} ГБ";
        SysRamFreeText.Text = $"{ramFreeGb:0.0} ГБ";
        SysRamMiniBar.Width = 110.0 * Math.Clamp(stats.RamPercent / 100.0, 0, 1);

        SysDiskBar.Width = 188.0 * Math.Clamp(stats.DiskUsedPercent / 100.0, 0, 1);
        SysDiskFreeText.Text = $"{stats.DiskFreeGb:0} ГБ свободно";
        SysPowerText.Text = stats.PowerText;

        var ringEase = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(CpuRingPercentProperty, new DoubleAnimation(stats.CpuPercent, TimeSpan.FromMilliseconds(650)) { EasingFunction = ringEase });
        BeginAnimation(RamRingPercentProperty, new DoubleAnimation(stats.RamPercent, TimeSpan.FromMilliseconds(650)) { EasingFunction = ringEase });

        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        SysUptimeText.Text = $"Uptime: {(int)uptime.TotalHours}ч {uptime.Minutes}м";
    }

    private void UpdateCpuAreaGraph(Color accentColor)
    {
        const double graphW = 118;
        const double graphH = 42;
        int n = _cpuHistory.Count;
        if (n < 2) return;

        var lineFig = new PathFigure { IsClosed = false };
        var areaFig = new PathFigure { IsClosed = true };

        for (int i = 0; i < n; i++)
        {
            double x = i / (double)(n - 1) * graphW;
            double val = Math.Clamp(_cpuHistory[i], 2, 100);
            double y = graphH - (val / 100.0) * (graphH - 4) - 2;
            var pt = new Point(x, y);

            if (i == 0)
            {
                lineFig.StartPoint = pt;
                areaFig.StartPoint = new Point(0, graphH);
                areaFig.Segments.Add(new LineSegment(pt, true));
            }
            else
            {
                lineFig.Segments.Add(new LineSegment(pt, true));
                areaFig.Segments.Add(new LineSegment(pt, true));
            }
        }
        areaFig.Segments.Add(new LineSegment(new Point(graphW, graphH), true));

        var lineGeo = new PathGeometry();
        lineGeo.Figures.Add(lineFig);
        lineGeo.Freeze();

        var areaGeo = new PathGeometry();
        areaGeo.Figures.Add(areaFig);
        areaGeo.Freeze();

        CpuLinePath.Data = lineGeo;
        CpuLinePath.Stroke = new SolidColorBrush(accentColor);
        CpuAreaPath.Data = areaGeo;
        CpuAreaTopColor.Color = Color.FromArgb(72, accentColor.R, accentColor.G, accentColor.B);
    }

    private static Geometry BuildArcGeometry(double width, double height, double stroke, double percent)
    {
        double p = Math.Clamp(percent, 0.5, 99.9);
        double radius = (Math.Min(width, height) - stroke) / 2.0;
        double cx = width / 2.0;
        double cy = height / 2.0;

        double angleRad = (p / 100.0) * 2.0 * Math.PI;
        double startX = cx;
        double startY = cy - radius;
        double endX = cx + radius * Math.Sin(angleRad);
        double endY = cy - radius * Math.Cos(angleRad);

        bool isLargeArc = p > 50.0;
        var figure = new PathFigure { StartPoint = new Point(startX, startY), IsClosed = false };
        figure.Segments.Add(new ArcSegment(
            new Point(endX, endY),
            new Size(radius, radius),
            0,
            isLargeArc,
            SweepDirection.Clockwise,
            true));

        var geo = new PathGeometry();
        geo.Figures.Add(figure);
        geo.Freeze();
        return geo;
    }

    // --- FILE SHELF (PULSING PORTAL DRAG IN & DRAG OUT) ---

    private void Window_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            StartDropPortalPulse();
            SetExpanded(true);
            TabShelf.IsChecked = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e)
    {
        StopDropPortalPulse();
        RestoreGlassBorder();
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        StopDropPortalPulse();
        RestoreGlassBorder();
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            foreach (string p in paths)
            {
                if (!File.Exists(p) && !Directory.Exists(p)) continue;
                if (_shelfItems.Any(x => string.Equals(x.FullPath, p, StringComparison.OrdinalIgnoreCase))) continue;
                _shelfItems.Add(new FileShelfItem(p));
            }
            UpdateShelfVisibility();

            // Cat gets excited when a file lands on the shelf
            _catSleepUntil = DateTime.MinValue;
            _catHappyUntil = DateTime.UtcNow.AddSeconds(1.5);
            RoamingCatImage.Source = PixelCat.Happy;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => AnimateItemsStagger(ShelfItemsControl));
        }
    }

    private void StartDropPortalPulse()
    {
        var blue = Color.FromRgb(10, 132, 255);
        IslandStrokeTopStop.Color = blue;
        IslandStrokeBottomStop.Color = blue;
        IslandShadow.Color = blue;
        var pulse = new DoubleAnimation(22, 36, TimeSpan.FromMilliseconds(420))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        IslandShadow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty, pulse);
    }

    private void StopDropPortalPulse()
    {
        IslandShadow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty, null);
        IslandShadow.BlurRadius = 22;
        IslandShadow.Color = Colors.Black;
    }

    private void RestoreGlassBorder()
    {
        IslandStrokeTopStop.Color = Color.FromArgb(28, 255, 255, 255);
        IslandStrokeBottomStop.Color = Color.FromArgb(44, 255, 255, 255);
    }

    private void UpdateShelfVisibility()
    {
        bool hasItems = _shelfItems.Count > 0;
        ShelfDropHint.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
        ShelfScroll.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
        ZipShelfButton.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;

        int selectedCount = _shelfItems.Count(x => x.IsSelected);
        bool showBatch = selectedCount > 0 || _shelfItems.Count >= 2;
        ShelfDragAllBadge.Visibility = showBatch ? Visibility.Visible : Visibility.Collapsed;
        ShelfDragAllText.Text = selectedCount > 0 ? $"Выбранные ({selectedCount})" : $"Перетянуть все ({_shelfItems.Count})";
        ShelfFooterText.Text = hasItems ? (selectedCount > 0 ? $"Выбрано: {selectedCount}" : $"Файлов: {_shelfItems.Count}") : "Тяните файл в любое окно";

        CompactShelfBadge.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
        CompactShelfCountText.Text = _shelfItems.Count.ToString();

        if (!_isExpanded)
        {
            _catX = GetCompactSleepX();
            CatWalkTransform.X = _catX;
        }
    }

    private void ShelfSelect_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is FileShelfItem item)
        {
            item.IsSelected = !item.IsSelected;
            UpdateShelfVisibility();
        }
    }

    private void ShelfDragAll_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _batchDragStartPoint = e.GetPosition(null);
        _batchDragReady = _shelfItems.Count > 0;
    }

    private void ShelfDragAll_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || !_batchDragReady) return;

        Vector diff = _batchDragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            _batchDragReady = false;
            var targets = _shelfItems.Any(x => x.IsSelected)
                ? _shelfItems.Where(x => x.IsSelected).ToList()
                : _shelfItems.ToList();

            if (targets.Count == 0) return;

            foreach (var item in targets) item.IsDragging = true;
            try
            {
                var data = new DataObject(DataFormats.FileDrop, targets.Select(x => x.FullPath).ToArray());
                DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy);
            }
            finally
            {
                foreach (var item in targets) item.IsDragging = false;
            }
        }
    }

    private void BrowseShelfFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Title = "Добавить файлы на полку"
        };
        if (dlg.ShowDialog() == true)
        {
            foreach (string p in dlg.FileNames)
            {
                if (_shelfItems.Any(x => string.Equals(x.FullPath, p, StringComparison.OrdinalIgnoreCase))) continue;
                _shelfItems.Add(new FileShelfItem(p));
            }
            UpdateShelfVisibility();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => AnimateItemsStagger(ShelfItemsControl));
        }
    }

    private void OpenShelfItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is FileShelfItem item)
        {
            try
            {
                Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true });
            }
            catch { }
        }
    }

    private void ZipShelf_Click(object sender, RoutedEventArgs e)
    {
        if (_shelfItems.Count == 0) return;
        try
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            string zipPath = Path.Combine(desktop, $"Shelf_{DateTime.Now:HHmmss}.zip");
            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (var item in _shelfItems)
                {
                    if (File.Exists(item.FullPath))
                    {
                        archive.CreateEntryFromFile(item.FullPath, Path.GetFileName(item.FullPath));
                    }
                    else if (Directory.Exists(item.FullPath))
                    {
                        string rootName = Path.GetFileName(item.FullPath);
                        foreach (string file in Directory.GetFiles(item.FullPath, "*", SearchOption.AllDirectories))
                        {
                            string rel = Path.GetRelativePath(item.FullPath, file);
                            archive.CreateEntryFromFile(file, Path.Combine(rootName, rel));
                        }
                    }
                }
            }
            ShelfFooterText.Text = $"Архив сохранён: {Path.GetFileName(zipPath)}";
        }
        catch { }
    }

    private void ShelfItem_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsCheckSelector(e.OriginalSource as DependencyObject) || IsDirectButton(e.OriginalSource as DependencyObject))
            return;
        _dragStartPoint = e.GetPosition(null);
        _dragCandidate = (sender as FrameworkElement)?.DataContext as FileShelfItem;
    }

    private void ShelfItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate == null) return;

        Point pos = e.GetPosition(null);
        Vector diff = _dragStartPoint - pos;
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            var item = _dragCandidate;
            _dragCandidate = null;
            var targets = item.IsSelected
                ? _shelfItems.Where(x => x.IsSelected).ToList()
                : new List<FileShelfItem> { item };

            foreach (var t in targets) t.IsDragging = true;
            try
            {
                var data = new DataObject(DataFormats.FileDrop, targets.Select(x => x.FullPath).ToArray());
                DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy);
            }
            finally
            {
                foreach (var t in targets) t.IsDragging = false;
            }
        }
    }

    private void RemoveShelfItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is FileShelfItem item)
        {
            _shelfItems.Remove(item);
            UpdateShelfVisibility();
        }
    }

    private void ClearShelf_Click(object sender, RoutedEventArgs e)
    {
        _shelfItems.Clear();
        UpdateShelfVisibility();
    }

    // --- CLIPBOARD (TEXT, SCREENSHOTS & FILES WITH DRAG-OUT) ---

    private static bool IsCheckSelector(DependencyObject? source)
    {
        DependencyObject? cur = source;
        while (cur != null)
        {
            if (cur is Border b && b.ToolTip is string s && s.Contains("пакетного"))
                return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private static bool IsDirectButton(DependencyObject? source)
    {
        DependencyObject? cur = source;
        while (cur != null)
        {
            if (cur is ButtonBase) return true;
            if (cur is ItemsControl) return false;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void UpdateClipboardVisibility()
    {
        bool has = _clipboardService.Items.Count > 0;
        ClipboardEmptyCard.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        ClipboardScroll.Visibility = has ? Visibility.Visible : Visibility.Collapsed;

        int selectedCount = _clipboardService.Items.Count(x => x.IsDraggableFile && x.IsSelected);
        string[] draggableFiles = _clipboardService.GetDraggableFiles(selectedOnlyIfAny: true);
        ClipDragAllBadge.Visibility = draggableFiles.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ClipDragAllText.Text = selectedCount > 0
            ? $"Выбранные ({draggableFiles.Length})"
            : (draggableFiles.Length == 1 ? "Тянуть скрин" : $"Пачка ({draggableFiles.Length})");
    }

    private void ClipSelect_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is ClipboardEntry entry && entry.IsDraggableFile)
        {
            entry.IsSelected = !entry.IsSelected;
            UpdateClipboardVisibility();
        }
    }

    private void ClipboardCard_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsCheckSelector(e.OriginalSource as DependencyObject) || IsDirectButton(e.OriginalSource as DependencyObject))
            return;
        _clipDragStartPoint = e.GetPosition(null);
        _clipDragCandidate = (sender as FrameworkElement)?.DataContext as ClipboardEntry;
    }

    private void ClipboardCard_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _clipDragCandidate == null) return;

        Vector diff = _clipDragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            var entry = _clipDragCandidate;
            _clipDragCandidate = null;

            if (entry.IsDraggableFile && entry.IsSelected)
            {
                var targets = _clipboardService.Items.Where(x => x.IsDraggableFile && x.IsSelected).ToList();
                string[] files = _clipboardService.GetDraggableFiles(selectedOnlyIfAny: true);
                if (files.Length > 0)
                {
                    foreach (var t in targets) t.IsDragging = true;
                    try
                    {
                        var batchData = new DataObject(DataFormats.FileDrop, files);
                        DragDrop.DoDragDrop((DependencyObject)sender, batchData, DragDropEffects.Copy);
                    }
                    finally
                    {
                        foreach (var t in targets) t.IsDragging = false;
                    }
                }
                return;
            }

            DataObject? data = null;
            if (entry.IsImage && !string.IsNullOrEmpty(entry.ImagePath) && File.Exists(entry.ImagePath))
                data = new DataObject(DataFormats.FileDrop, new[] { entry.ImagePath });
            else if (entry.IsFiles && entry.FilePaths is { Length: > 0 })
                data = new DataObject(DataFormats.FileDrop, entry.FilePaths);
            else if (entry.IsText && !string.IsNullOrEmpty(entry.FullText))
                data = new DataObject(DataFormats.UnicodeText, entry.FullText);

            if (data != null)
            {
                entry.IsDragging = true;
                try { DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy); }
                finally { entry.IsDragging = false; }
            }
        }
    }

    private void ClipDragAll_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _batchDragStartPoint = e.GetPosition(null);
        _batchDragReady = _clipboardService.GetDraggableFiles(selectedOnlyIfAny: true).Length > 0;
    }

    private void ClipDragAll_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || !_batchDragReady) return;

        Vector diff = _batchDragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            _batchDragReady = false;
            bool hasSelected = _clipboardService.Items.Any(x => x.IsDraggableFile && x.IsSelected);
            var targets = _clipboardService.Items.Where(x => x.IsDraggableFile && (!hasSelected || x.IsSelected)).ToList();
            string[] files = _clipboardService.GetDraggableFiles(selectedOnlyIfAny: true);
            if (files.Length > 0)
            {
                foreach (var t in targets) t.IsDragging = true;
                try
                {
                    var data = new DataObject(DataFormats.FileDrop, files);
                    DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy);
                }
                finally
                {
                    foreach (var t in targets) t.IsDragging = false;
                }
            }
        }
    }

    private void ClipboardItem_Click(object sender, MouseButtonEventArgs e)
    {
        _clipDragCandidate = null;
        if (IsCheckSelector(e.OriginalSource as DependencyObject) || IsDirectButton(e.OriginalSource as DependencyObject))
            return;
        if (sender is Border card && card.DataContext is ClipboardEntry entry)
        {
            _clipboardService.CopyToClipboard(entry);
            ClipboardStatusText.Text = entry.IsImage ? "Скриншот скопирован" : entry.IsFiles ? "Файлы скопированы" : "Скопировано в буфер";
            ClipboardStatusText.Foreground = new SolidColorBrush(Color.FromRgb(48, 209, 88));

            entry.IsDragging = true;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            t.Tick += (_, _) => { t.Stop(); entry.IsDragging = false; };
            t.Start();
        }
    }

    private void SendClipToNote_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as Button)?.Tag is ClipboardEntry entry && !entry.IsImage)
        {
            AppendTextToNote(entry.FullText);
            TabNote.IsChecked = true;
        }
    }

    private void RemoveClipboardItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as Button)?.Tag is ClipboardEntry entry)
        {
            _clipboardService.Remove(entry);
            UpdateClipboardVisibility();
        }
    }

    private void ClearClipboard_Click(object sender, RoutedEventArgs e)
    {
        _clipboardService.Clear();
        UpdateClipboardVisibility();
    }

    // --- QUICK NOTE (SCRATCHPAD) ---

    private void LoadNote()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_noteFilePath)!);
            if (File.Exists(_noteFilePath))
                NoteTextBox.Text = File.ReadAllText(_noteFilePath);
        }
        catch { }
        UpdateNoteUI();
    }

    private void AppendTextToNote(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        string trimmed = text.Trim();
        NoteTextBox.Text = string.IsNullOrWhiteSpace(NoteTextBox.Text)
            ? trimmed
            : NoteTextBox.Text.TrimEnd() + Environment.NewLine + trimmed;
        NoteTextBox.CaretIndex = NoteTextBox.Text.Length;
    }

    private void NoteTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Keyboard.ClearFocus();
            if (!_isPinned && !IslandBorder.IsMouseOver)
                SetExpanded(false);
            e.Handled = true;
        }
    }

    private void NoteTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateNoteUI();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_noteFilePath)!);
            File.WriteAllText(_noteFilePath, NoteTextBox.Text);
        }
        catch { }
    }

    private void UpdateNoteUI()
    {
        int len = NoteTextBox.Text.Length;
        NotePlaceholder.Visibility = len == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoteStatusText.Text = len == 0 ? "Автосохранение" : $"Сохранено · {len} симв.";
        NoteStatusText.Foreground = new SolidColorBrush(Color.FromRgb(110, 110, 115));
    }

    private void PasteToNote_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                AppendTextToNote(Clipboard.GetText());
                NoteStatusText.Text = "Вставлено из буфера";
                NoteStatusText.Foreground = new SolidColorBrush(Color.FromRgb(48, 209, 88));
            }
        }
        catch { }
    }

    private void CopyNote_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(NoteTextBox.Text)) return;
        _clipboardService.CopyRawTextWithoutRecording(NoteTextBox.Text);
        Keyboard.ClearFocus();
        NoteStatusText.Text = "Заметка скопирована";
        NoteStatusText.Foreground = new SolidColorBrush(Color.FromRgb(48, 209, 88));
    }

    private void ClearNote_Click(object sender, RoutedEventArgs e)
    {
        NoteTextBox.Clear();
    }
}
