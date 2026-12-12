using System.ComponentModel;
using System.Numerics;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Composition;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using UntamedMusicPlayer.Contracts.Services;
using UntamedMusicPlayer.Helpers;
using UntamedMusicPlayer.Messages;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.Playback;
using UntamedMusicPlayer.Services;
using UntamedMusicPlayer.ViewModels;
using UntamedMusicPlayer.Views;
using Windows.Foundation;
using Windows.Media.Playback;
using Windows.System;
using WinRT.Interop;
using WinUIEx;
using ZLogger;

namespace UntamedMusicPlayer;

public sealed partial class MainWindow : WindowEx, IRecipient<LogMessage>
{
    private readonly ILogger _logger = LoggingService.CreateLogger<MainWindow>();
    private readonly InfoBarManager? _infoBarManager;
    private bool _isClosingWorkDone;
    private bool _isExitRequested;
    private TrayIcon? _trayIcon;
    private nint _trayIconHandle;
    private Timer? _playBarHideTimer;
    private bool _playBarTimerEnabled = false;
    private bool _isPlayBarHidden = false;
    private Timer? _cursorHideTimer;
    private bool _cursorTimerEnabled = false;
    private bool _isCursorHidden = false;
    private readonly Visual _rootPlayBarVisual;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _shellFrameMarginAnimationTimer;
    private DateTimeOffset _shellFrameMarginAnimationStart;
    private double _shellFrameMarginFrom;
    private double _shellFrameMarginTo;
    private double _shellFrameMarginAnimationDuration;
    private Point? _lastPointerPosition;
    private const double MOUSE_MOVE_THRESHOLD = 15.0;
    private const double PLAY_BAR_HEIGHT = 98.0;
    private string _appTitle = string.Empty;

    // 热键 ID
    private const int HOTKEY_ID_VOLUME_UP = 1;
    private const int HOTKEY_ID_VOLUME_DOWN = 2;

    private nint _windowHandle;
    private nint _oldWndProc;

    // 必须保持委托引用防止 GC 回收
    private readonly WndProcDelegate _wndProcDelegate;

    public MainWindow()
    {
        InitializeComponent();
        Data.MainWindow = this;

        AppWindow.SetTaskbarIcon(Path.Combine(AppContext.BaseDirectory, "Assets/AppIcon/Icon.ico"));
        AppWindow.SetTitleBarIcon(
            Path.Combine(AppContext.BaseDirectory, "Assets/AppIcon/Icon.ico")
        );
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets/AppIcon/Icon.ico"));
        Title = "AppDisplayName".GetLocalized();
        _appTitle = Title;
        if (Data.PlayState is not null)
        {
            Data.PlayState.PropertyChanged += PlayState_PropertyChanged;
        }
        ExtendsContentIntoTitleBar = true;

        ShellFrame.Navigate(typeof(ShellPage));

        // 初始化InfoBar管理器
        _infoBarManager = new InfoBarManager(
            ErrorInfoBar,
            SendFeedbackButton,
            ShowInfoBarStoryboard,
            HideInfoBarStoryboard
        );

        // 注册日志消息接收
        StrongReferenceMessenger.Default.Register(this);

        ErrorInfoBar.Translation += new Vector3(0, 0, 40);

        _rootPlayBarVisual = ElementCompositionPreview.GetElementVisual(RootPlayBar);
        ElementCompositionPreview.SetIsTranslationEnabled(RootPlayBar, true);
        RootPlayBar.Translation = Vector3.Zero;
        RootPlayBar.Opacity = 1;

        // 注册AppWindow.Closing事件来处理窗口关闭
        AppWindow.Closing += AppWindow_Closing;

        // 托盘图标：关闭按钮只收进托盘，退出走托盘菜单
        InitTrayIcon();

        // 注册全局键盘和指针事件（用于ESC键和鼠标侧键导航）
        RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnGlobalKeyDown), true);
        RootGrid.AddHandler(
            UIElement.PointerPressedEvent,
            new PointerEventHandler(OnGlobalPointerPressed),
            true
        );

        // 创建委托并保持引用（防止被 GC 回收）
        _wndProcDelegate = NewWindowProc;

        // 注册系统级全局热键
        Activated += MainWindow_Activated;

        Data.RootPlayBarViewModel?.PropertyChanged += OnRootPlayBarChanged;
    }

    /// <summary>
    /// 标题栏跟着正在播放的歌走：曲名 · Sampan Music
    /// </summary>
    private void PlayState_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SharedPlaybackState.CurrentSong))
        {
            DispatcherQueue.TryEnqueue(UpdateWindowTitle);
        }
    }

    private void UpdateWindowTitle()
    {
        var songTitle = Data.PlayState?.CurrentSong?.Title;
        Title = string.IsNullOrWhiteSpace(songTitle) ? _appTitle : $"{songTitle} · {_appTitle}";
    }

    private void OnRootPlayBarChanged(object? sender, PropertyChangedEventArgs e)    {
        if (
            Settings.IsAutoHidePlaybackControlBar
            && e.PropertyName
                is nameof(RootPlayBarViewModel.IsDetail)
                    or nameof(RootPlayBarViewModel.IsFullScreen)
        )
        {
            if (Data.RootPlayBarViewModel!.IsDetail && Data.RootPlayBarViewModel.IsFullScreen)
            {
                RootGrid.PointerMoved += RootGrid_PointerMoved;
            }
            else
            {
                RootGrid.PointerMoved -= RootGrid_PointerMoved;
                if (_isPlayBarHidden)
                {
                    AnimateShellFrameBottomMargin(PLAY_BAR_HEIGHT, 300);
                    AnimatePlayBarVisibility(true, 300);
                    _isPlayBarHidden = false;
                    StopPlayBarTimer();
                }

                if (_isCursorHidden)
                {
                    RootGrid.SetCursorVisibility(true);
                    _isCursorHidden = false;
                }
                StopCursorTimer();
            }
        }
    }

    private void RootGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var pointerPoint = e.GetCurrentPoint(RootGrid);
        var position = pointerPoint.Position;

        if (_lastPointerPosition.HasValue)
        {
            var deltaX = position.X - _lastPointerPosition.Value.X;
            var deltaY = position.Y - _lastPointerPosition.Value.Y;
            var distance = Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));

            if (distance < MOUSE_MOVE_THRESHOLD)
            {
                return;
            }
        }

        _lastPointerPosition = position;

        // 移动后显示鼠标
        if (_isCursorHidden)
        {
            RootGrid.SetCursorVisibility(true);
            _isCursorHidden = false;
        }
        StopCursorTimer();

        var height = RootGrid.ActualHeight;

        if (position.Y > height - PLAY_BAR_HEIGHT)
        {
            if (_isPlayBarHidden)
            {
                AnimateShellFrameBottomMargin(PLAY_BAR_HEIGHT, 300);
                AnimatePlayBarVisibility(true, 300);
                _isPlayBarHidden = false;
            }
            StopPlayBarTimer();
        }
        else if (!_isPlayBarHidden) // 鼠标离开了底部，开始定时器
        {
            StartPlayBarTimer();
        }

        // 鼠标自动隐藏逻辑：position.Y >= 33 && position.Y <= height - PLAY_BAR_HEIGHT
        if (position.Y >= 33 && position.Y <= height - PLAY_BAR_HEIGHT)
        {
            StartCursorTimer();
        }
    }

    private void PlayBarHideTimerTick(object? state)
    {
        StopPlayBarTimer();
        DispatcherQueue.TryEnqueue(
            Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () =>
            {
                if (
                    Data.RootPlayBarViewModel!.IsDetail
                    && Data.RootPlayBarViewModel.IsFullScreen
                    && !_isPlayBarHidden
                )
                {
                    AnimateShellFrameBottomMargin(0, 600);
                    AnimatePlayBarVisibility(false, 600);
                    _isPlayBarHidden = true;
                }
            }
        );
    }

    private void StartPlayBarTimer()
    {
        if (!_playBarTimerEnabled)
        {
            _playBarHideTimer ??= new Timer(
                PlayBarHideTimerTick,
                null,
                Timeout.Infinite,
                Timeout.Infinite
            );
            _playBarHideTimer.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
            _playBarTimerEnabled = true;
        }
    }

    private void StopPlayBarTimer()
    {
        if (_playBarTimerEnabled)
        {
            _playBarHideTimer?.Dispose();
            _playBarHideTimer = null;
            _playBarTimerEnabled = false;
        }
    }

    private void CursorHideTimerTick(object? state)
    {
        StopCursorTimer();
        if (
            Data.RootPlayBarViewModel!.IsDetail
            && Data.RootPlayBarViewModel.IsFullScreen
            && !_isCursorHidden
        )
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                RootGrid.SetCursorVisibility(false);
                _isCursorHidden = true;
            });
        }
    }

    private void StartCursorTimer()
    {
        if (!_cursorTimerEnabled)
        {
            _cursorHideTimer ??= new Timer(
                CursorHideTimerTick,
                null,
                Timeout.Infinite,
                Timeout.Infinite
            );
            _cursorHideTimer.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
            _cursorTimerEnabled = true;
        }
    }

    private void StopCursorTimer()
    {
        if (_cursorTimerEnabled)
        {
            _cursorHideTimer?.Dispose();
            _cursorHideTimer = null;
            _cursorTimerEnabled = false;
        }
    }

    private void AnimateShellFrameBottomMargin(double targetBottom, double durationMs)
    {
        var currentBottom = ShellFrame.Margin.Bottom;
        if (Math.Abs(currentBottom - targetBottom) < 0.1)
        {
            ShellFrame.Margin = new Thickness(0, 0, 0, targetBottom);
            return;
        }

        _shellFrameMarginAnimationTimer ??= DispatcherQueue.CreateTimer();
        _shellFrameMarginAnimationTimer.Stop();
        _shellFrameMarginAnimationTimer.Interval = TimeSpan.FromMilliseconds(16);
        _shellFrameMarginAnimationTimer.Tick -= ShellFrameMarginAnimationTick;
        _shellFrameMarginAnimationTimer.Tick += ShellFrameMarginAnimationTick;

        _shellFrameMarginFrom = currentBottom;
        _shellFrameMarginTo = targetBottom;
        _shellFrameMarginAnimationDuration = durationMs;
        _shellFrameMarginAnimationStart = DateTimeOffset.Now;

        _shellFrameMarginAnimationTimer.Start();
    }

    private void ShellFrameMarginAnimationTick(
        Microsoft.UI.Dispatching.DispatcherQueueTimer sender,
        object args
    )
    {
        var elapsedMs = (DateTimeOffset.Now - _shellFrameMarginAnimationStart).TotalMilliseconds;
        var progress = Math.Clamp(elapsedMs / _shellFrameMarginAnimationDuration, 0d, 1d);

        // 显示 (To > From): EaseOut (1 - (1-x)^3)
        // 隐藏 (To < From): EaseIn (x^3)
        var easedProgress =
            _shellFrameMarginTo > _shellFrameMarginFrom
                ? 1 - Math.Pow(1 - progress, 3)
                : Math.Pow(progress, 3);

        var currentBottom =
            _shellFrameMarginFrom + ((_shellFrameMarginTo - _shellFrameMarginFrom) * easedProgress);
        ShellFrame.Margin = new Thickness(0, 0, 0, currentBottom);

        if (progress >= 1)
        {
            sender.Stop();
            sender.Tick -= ShellFrameMarginAnimationTick;
            ShellFrame.Margin = new Thickness(0, 0, 0, _shellFrameMarginTo);
        }
    }

    private void AnimatePlayBarVisibility(bool isVisible, double durationMs)
    {
        var targetY = isVisible ? 0f : (float)PLAY_BAR_HEIGHT;
        var targetOpacity = isVisible ? 1f : 0f;

        _rootPlayBarVisual.StopAnimation("Translation.Y");
        _rootPlayBarVisual.StopAnimation("Opacity");

        var compositor = _rootPlayBarVisual.Compositor;
        var easing = isVisible
            ? compositor.CreateCubicBezierEasingFunction(new Vector2(0f, 0f), new Vector2(0.2f, 1f))
            : compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.4f, 0f),
                new Vector2(1f, 1f)
            );

        var slideAnimation = compositor.CreateScalarKeyFrameAnimation();
        slideAnimation.InsertKeyFrame(1f, targetY, easing);
        slideAnimation.Duration = TimeSpan.FromMilliseconds(durationMs);

        var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();
        opacityAnimation.InsertKeyFrame(1f, targetOpacity, easing);
        opacityAnimation.Duration = TimeSpan.FromMilliseconds(durationMs);

        _rootPlayBarVisual.StartAnimation("Translation.Y", slideAnimation);
        _rootPlayBarVisual.StartAnimation("Opacity", opacityAnimation);
    }

    /// <summary>
    /// 窗口激活时注册全局热键
    /// </summary>
    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= MainWindow_Activated; // 只在第一次激活时注册
        _windowHandle = WindowNative.GetWindowHandle(this); // 获取窗口句柄
        SubclassWindow(); // 子类化窗口以接收 WM_HOTKEY 消息
        RegisterGlobalHotKeys(); // 注册全局热键
    }

    // 窗口过程委托
    private delegate nint WndProcDelegate(nint hWnd, uint msg, nint wParam, nint lParam);

    /// <summary>
    /// 子类化窗口以拦截消息
    /// </summary>
    private void SubclassWindow()
    {
        const int GWL_WNDPROC = -4;
        var newWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate); // 使用保存的委托引用
        _oldWndProc = ExternFunction.SetWindowLong(_windowHandle, GWL_WNDPROC, newWndProc); // 替换窗口过程
    }

    /// <summary>
    /// 新的窗口过程，用于拦截 WM_HOTKEY 消息
    /// </summary>
    private nint NewWindowProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == ExternFunction.WM_HOTKEY)
        {
            var hotkeyId = wParam.ToInt32();
            DispatcherQueue.TryEnqueue(() => // 在 UI 线程上处理热键
            {
                switch (hotkeyId)
                {
                    case HOTKEY_ID_VOLUME_UP: // Alt + Up: 增加音量
                        var currentVolumeUp = Data.PlayState.Volume;
                        Data.PlayState.Volume = Math.Min(100, currentVolumeUp + 5);
                        break;
                    case HOTKEY_ID_VOLUME_DOWN: // Alt + Down: 减少音量
                        var currentVolumeDown = Data.PlayState.Volume;
                        Data.PlayState.Volume = Math.Max(0, currentVolumeDown - 5);
                        break;
                }
            });
            return nint.Zero;
        }
        return ExternFunction.CallWindowProc(_oldWndProc, hWnd, msg, wParam, lParam); // 调用原始窗口过程
    }

    /// <summary>
    /// 注册系统级全局热键
    /// </summary>
    private void RegisterGlobalHotKeys()
    {
        try
        {
            // 注册 Alt + Up (增加音量)
            var success1 = ExternFunction.RegisterHotKey(
                _windowHandle,
                HOTKEY_ID_VOLUME_UP,
                ExternFunction.MOD_ALT,
                ExternFunction.VK_UP
            );

            // 注册 Alt + Down (减少音量)
            var success2 = ExternFunction.RegisterHotKey(
                _windowHandle,
                HOTKEY_ID_VOLUME_DOWN,
                ExternFunction.MOD_ALT,
                ExternFunction.VK_DOWN
            );

            if (!success1 || !success2)
            {
                _logger.ZLogWarning($"注册全局热键失败。上: {success1}, 下: {success2}");
            }
        }
        catch (Exception ex)
        {
            _logger.ZLogWarning(ex, $"注册全局热键时出错");
        }
    }

    /// <summary>
    /// 注销系统级全局热键
    /// </summary>
    private void UnregisterGlobalHotKeys()
    {
        if (_windowHandle != nint.Zero)
        {
            ExternFunction.UnregisterHotKey(_windowHandle, HOTKEY_ID_VOLUME_UP);
            ExternFunction.UnregisterHotKey(_windowHandle, HOTKEY_ID_VOLUME_DOWN);
        }
    }

    /// <summary>
    /// 处理全局键盘按键事件（ESC键返回，Alt+上/下键调音量）
    /// </summary>
    private void OnGlobalKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape) // ESC 键返回
        {
            if (Data.RootPlayBarViewModel?.IsDetail == true)
            {
                Data.RootPlayBarViewModel.DetailModeUpdate();
            }
            else
            {
                Data.ShellPage?.GoBack();
            }
            e.Handled = true;
            return;
        }

        // 正在输入框里打字时, 空格/方向键要留给输入
        if (IsTextInputFocused())
        {
            return;
        }

        switch (e.Key)
        {
            case VirtualKey.Space: // 空格: 播放/暂停
                Data.MusicPlayer.PlayPauseUpdate();
                e.Handled = true;
                break;
            case VirtualKey.Left: // 左: 后退 5 秒
                Data.MusicPlayer.SeekBySeconds(-5);
                e.Handled = true;
                break;
            case VirtualKey.Right: // 右: 前进 5 秒
                Data.MusicPlayer.SeekBySeconds(5);
                e.Handled = true;
                break;
            case VirtualKey.Up: // 上: 音量 +5
                Data.PlayState.Volume = Math.Min(100, Data.PlayState.Volume + 5);
                e.Handled = true;
                break;
            case VirtualKey.Down: // 下: 音量 -5
                Data.PlayState.Volume = Math.Max(0, Data.PlayState.Volume - 5);
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// 当前焦点是否落在文本输入控件里
    /// </summary>
    private bool IsTextInputFocused()
    {
        var focused = FocusManager.GetFocusedElement(RootGrid.XamlRoot);
        while (focused is DependencyObject dep)
        {
            if (dep is TextBox or RichEditBox or PasswordBox)
            {
                return true;
            }
            focused = VisualTreeHelper.GetParent(dep);
        }
        return false;
    }

    /// <summary>
    /// 处理全局鼠标按键事件（侧键返回）
    /// </summary>
    private void OnGlobalPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var properties = e.GetCurrentPoint(RootGrid).Properties;
        if (properties.IsXButton1Pressed)
        {
            if (Data.RootPlayBarViewModel?.IsDetail == true)
            {
                Data.RootPlayBarViewModel.DetailModeUpdate();
            }
            else
            {
                Data.ShellPage?.GoBack();
            }
            e.Handled = true;
        }
    }

    /// <summary>
    /// 接收日志消息并在InfoBar中显示
    /// </summary>
    /// <param name="message">日志消息</param>
    public void Receive(LogMessage message)
    {
        // 只处理Error和Critical级别的日志
        if (message.Level >= LogLevel.Error)
        {
            // 确保在UI线程上执行
            DispatcherQueue.TryEnqueue(() =>
            {
                _infoBarManager?.ShowMessage(message);
            });
        }
    }

    /// <summary>
    /// 获取导航页(ShellFrame)
    /// </summary>
    /// <returns></returns>
    public Frame GetShellFrame()
    {
        return ShellFrame;
    }

    public Grid GetBackgroundGrid()
    {
        return BackgroundGrid;
    }

    /// <summary>
    /// 托盘图标与右键菜单。关闭按钮只隐藏窗口，音乐继续放；退出必须走菜单。
    /// </summary>
    private void InitTrayIcon()
    {
        try
        {
            var exePath =
                Environment.ProcessPath
                ?? Path.Combine(AppContext.BaseDirectory, "UntamedMusicPlayer.exe");
            _ = TrayIconNative.ExtractIconEx(exePath, 0, out var largeIcon, out var smallIcon, 1);
            var iconHandle = smallIcon != nint.Zero ? smallIcon : largeIcon;
            if (iconHandle == nint.Zero)
            {
                // exe 资源里没取到，就借 Shell 的图标缓存（桌面看到的那个图标）
                var fileInfo = new TrayIconNative.SHFILEINFO();
                _ = TrayIconNative.SHGetFileInfo(
                    exePath,
                    0,
                    ref fileInfo,
                    (uint)Marshal.SizeOf<TrayIconNative.SHFILEINFO>(),
                    TrayIconNative.SHGFI_ICON | TrayIconNative.SHGFI_SMALLICON
                );
                iconHandle = fileInfo.hIcon;
            }
            if (iconHandle == nint.Zero)
            {
                _logger.ZLogWarning($"托盘图标: 无法从程序自身提取图标");
                return;
            }
            _trayIconHandle = iconHandle;
            _trayIcon = new TrayIcon(1, new IconId((ulong)iconHandle), Data.AppDisplayName);
            _trayIcon.Selected += (_, _) => ShowWindowFromTray();
            _trayIcon.LeftDoubleClick += (_, _) => ShowWindowFromTray();
            _trayIcon.ContextMenu += (_, args) => args.Flyout = BuildTrayMenu();
            _trayIcon.IsVisible = true;
        }
        catch (Exception ex)
        {
            _logger.ZLogInformation(ex, $"初始化托盘图标失败");
        }
    }

    private MenuFlyout BuildTrayMenu()
    {
        var menu = new MenuFlyout();

        var showItem = new MenuFlyoutItem { Text = "显示主窗口", Icon = new FontIcon { Glyph = "\uE7B7" } };
        showItem.Click += (_, _) => ShowWindowFromTray();

        var playItem = new MenuFlyoutItem
        {
            Text = Data.PlayState.PlayState == MediaPlaybackState.Playing ? "暂停" : "播放",
            Icon = new FontIcon
            {
                Glyph = Data.PlayState.PlayState == MediaPlaybackState.Playing ? "\uE769" : "\uE768",
            },
        };
        playItem.Click += (_, _) => Data.MusicPlayer.PlayPauseUpdate();

        var prevItem = new MenuFlyoutItem { Text = "上一曲", Icon = new FontIcon { Glyph = "\uE892" } };
        prevItem.Click += (_, _) => Data.MusicPlayer.PlayPreviousSong();

        var nextItem = new MenuFlyoutItem { Text = "下一曲", Icon = new FontIcon { Glyph = "\uE893" } };
        nextItem.Click += (_, _) => Data.MusicPlayer.PlayNextSong();

        var exitItem = new MenuFlyoutItem { Text = "退出飞舟", Icon = new FontIcon { Glyph = "\uE89F" } };
        exitItem.Click += (_, _) => ExitFromTray();

        menu.Items.Add(showItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(prevItem);
        menu.Items.Add(playItem);
        menu.Items.Add(nextItem);
        menu.Items.Add(new MenuFlyoutSeparator());

        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(exitItem);
        return menu;
    }

    private void ShowWindowFromTray()
    {
        this.Show();
        this.Activate();
    }

    private void ExitFromTray()
    {
        _isExitRequested = true;
        Close();
    }

    /// <summary>
    /// 处理AppWindow关闭请求 - 在窗口实际关闭前处理数据保存
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="args"></param>
    private async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_isClosingWorkDone)
        {
            return;
        }

        // 关闭按钮 = 收进托盘，播放不中断
        if (!_isExitRequested)
        {
            args.Cancel = true;
            sender.Hide();
            return;
        }

        try
        {
            args.Cancel = true;
            sender.Hide(); // 立即隐藏窗口，提升视觉响应
            await Data.MusicPlayer.Pause(); // 立即停止音乐播放
            Data.MiniPlayerWindow?.Close(); // 立即关闭灵动岛
            if (Data.ImageViewerWindows is not null) // 立即关闭图片查看器
            {
                foreach (var window in Data.ImageViewerWindows.Values)
                {
                    window.Dispose();
                }
            }

            Settings.NotFirstUsed = true;
            // 并行执行保存以缩短退出后的存活时间
            await Task.WhenAll(
                Data.MusicPlayer.SaveStateAsync(),
                Data.PlaylistLibrary.SaveLibraryAsync()
            );
        }
        catch (Exception ex)
        {
            _logger.ZLogInformation(ex, $"保存应用程序数据失败");
        }
        finally
        {
            PerformFinalCleanup();
            _isClosingWorkDone = true;
            Close(); // 此时真正触发关闭
        }
    }

    /// <summary>
    /// 空格 = 播放 / 暂停；输入框里还按空格就照常打空格
    /// </summary>
    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Space)
        {
            return;
        }
        if (
            e.OriginalSource
            is Microsoft.UI.Xaml.Controls.TextBox
                or Microsoft.UI.Xaml.Controls.AutoSuggestBox
                or Microsoft.UI.Xaml.Controls.RichEditBox
                or Microsoft.UI.Xaml.Controls.PasswordBox
        )
        {
            return;
        }
        e.Handled = true;
        Data.MusicPlayer.PlayPauseUpdate();
    }

    /// <summary>
    /// 窗口关闭时的工作
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="args"></param>
    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        LoggingService.Shutdown();
    }

    private void PerformFinalCleanup()
    {
        try
        {
            Data.MusicPlayer.Dispose();
            UnregisterGlobalHotKeys();

            _trayIcon?.Dispose();
            _trayIcon = null;
            if (_trayIconHandle != nint.Zero)
            {
                _ = TrayIconNative.DestroyIcon(_trayIconHandle);
                _trayIconHandle = nint.Zero;
            }

            RootGrid.RemoveHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnGlobalKeyDown));
            RootGrid.RemoveHandler(
                UIElement.PointerPressedEvent,
                new PointerEventHandler(OnGlobalPointerPressed)
            );

            StrongReferenceMessenger.Default.Unregister<LogMessage>(this);
            _infoBarManager?.Dispose();

            App.GetService<IMaterialSelectorService>().Dispose();
            App.GetService<IDynamicBackgroundService>().Dispose();
            _playBarHideTimer?.Dispose();
            _cursorHideTimer?.Dispose();
            if (_isCursorHidden)
            {
                RootGrid.SetCursorVisibility(true);
            }
            _shellFrameMarginAnimationTimer?.Stop();
            _shellFrameMarginAnimationTimer?.Tick -= ShellFrameMarginAnimationTick;
            _shellFrameMarginAnimationTimer = null;
            Data.RootPlayBarViewModel?.PropertyChanged -= OnRootPlayBarChanged;
            if (Data.PlayState is not null)
            {
                Data.PlayState.PropertyChanged -= PlayState_PropertyChanged;
            }
        }
        catch (Exception ex)
        {
            _logger.ZLogInformation(ex, $"后期清理资源失败");
        }
    }
}



