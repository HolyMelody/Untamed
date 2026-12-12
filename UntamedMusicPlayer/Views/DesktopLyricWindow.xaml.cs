using System.ComponentModel;
using System.Numerics;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using UntamedMusicPlayer.Helpers;
using UntamedMusicPlayer.LyricRenderer;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.Services;
using Windows.Foundation;
using Windows.UI;

using WinRT.Interop;
using WinUIEx;
using ZLogger;

namespace UntamedMusicPlayer.Views;

/// <summary>
/// 桌面歌词：一条悬浮在桌面上的无底板歌词，鼠标穿透，靠近才可拖动。
/// </summary>
public sealed partial class DesktopLyricWindow : WindowEx, IDisposable
{
    private const double LyricFontSize = 40;

    private readonly ILogger _logger = LoggingService.CreateLogger<DesktopLyricWindow>();
    private readonly int _maxTextBlockWidth;
    private readonly TextBlock _measureTextBlock = new()
    {
        FontSize = LyricFontSize,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        FontFamily = Settings.FontFamily,
        MaxLines = 1,
    };
    private readonly Compositor? _compositor;
    private readonly Visual? _lyricVisual;
    private readonly DesktopLyricWindowHelper _windowHelper;

    public DesktopLyricWindow()
    {
        Title = "DesktopLyricWindowTitle".GetLocalized();
        ExtendsContentIntoTitleBar = true;
        InitializeComponent();
        SetTitleBar(AnimatedBorder);

        var hWnd = WindowNative.GetWindowHandle(this);
        var scaleFactor = this.GetDpiForWindow() / 96.0;

        _lyricVisual = ElementCompositionPreview.GetElementVisual(LyricContent);
        ElementCompositionPreview.SetIsTranslationEnabled(LyricContent, true);
        _compositor = _lyricVisual.Compositor;


        var workArea = DisplayArea
            .GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest)
            .WorkArea;
        var screenWidth = workArea.Width;
        var screenHeight = workArea.Height;
        _maxTextBlockWidth = (int)(screenWidth / scaleFactor) - 100;

        _windowHelper = new DesktopLyricWindowHelper(
            hWnd,
            scaleFactor,
            AnimatedBorder,
            DispatcherQueue,
            screenWidth,
            screenHeight,
            _logger
        );
        _windowHelper.Setup();

        // 单行歌词：高度 = 一行字 + 内边距
        _measureTextBlock.Text = "山河/测试";
        _measureTextBlock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var windowHeight = (int)((_measureTextBlock.DesiredSize.Height + 24) * scaleFactor);

        // 落在上次拖到的地方；第一次打开时落在屏幕下方约一成位置，保持大片留白
        var y = (int)(screenHeight * 0.86) - windowHeight / 2;
        this.SetWindowSize(screenWidth, windowHeight);
        this.CenterOnScreen(null, null);
        if (
            !double.IsNaN(Settings.DesktopLyricX)
            && !double.IsNaN(Settings.DesktopLyricY)
            && Settings.DesktopLyricY >= 0
            && Settings.DesktopLyricY <= screenHeight - windowHeight
        )
        {
            this.Move((int)Settings.DesktopLyricX, (int)Settings.DesktopLyricY);
        }
        else
        {
            this.Move(AppWindow.Position.X, y);
        }

        Data.LyricManager.PropertyChanged += OnLyricManagerChanged;

        Activate();
        StartAdaptiveColor();
    }

    private DispatcherQueueTimer? _adaptiveTimer;
    private bool _isDarkText;

    /// <summary>
    /// 每秒采样歌词窗外围一圈背景亮度，浅色壁纸换深字、深色壁纸换白字，避免白底白字看不见。
    /// 用中位数带滞回，不会随背景细节来回闪。
    /// </summary>
    private void StartAdaptiveColor()
    {
        _adaptiveTimer = DispatcherQueue.CreateTimer();
        _adaptiveTimer.Interval = TimeSpan.FromSeconds(1);
        _adaptiveTimer.Tick += (_, _) => UpdateAdaptiveColor();
        _adaptiveTimer.Start();
        UpdateAdaptiveColor();
    }

    private void UpdateAdaptiveColor()
    {
        var hWnd = WindowNative.GetWindowHandle(this);
        if (hWnd == IntPtr.Zero || !DesktopLyricAdaptiveColor.TrySampleBackgroundLuminance(hWnd, out var luminance))
        {
            return;
        }

        bool darkText;
        if (luminance > 150)
        {
            darkText = true;
        }
        else if (luminance < 110)
        {
            darkText = false;
        }
        else
        {
            return; // 灰区保持现状，避免闪烁
        }

        if (darkText == _isDarkText)
        {
            return;
        }

        _isDarkText = darkText;
        var textColor = darkText ? Color.FromArgb(255, 22, 24, 28) : Color.FromArgb(255, 250, 250, 250);
        var shadowColor = darkText ? Color.FromArgb(90, 255, 255, 255) : Color.FromArgb(140, 0, 0, 0);
        LyricContent.Foreground = new SolidColorBrush(textColor);
        LyricShadow.Foreground = new SolidColorBrush(shadowColor);
    }


    private double GetTextBlockWidth(string? currentLyricContent)
    {
        if (string.IsNullOrEmpty(currentLyricContent))
        {
            return 100;
        }
        _measureTextBlock.Text = currentLyricContent;
        _measureTextBlock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = _measureTextBlock.DesiredSize.Width + 5;
        return Math.Min(width, _maxTextBlockWidth);
    }

    private void OnLyricManagerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LyricManager.CurrentLyricContent))
        {
            return;
        }
        DispatcherQueue.TryEnqueue(AnimateLineIn);
    }

    /// <summary>
    /// 换行时轻微上浮淡入，不动布局，纯合成器动画。
    /// </summary>
    private void AnimateLineIn()
    {
        if (_compositor is null || _lyricVisual is null)
        {
            return;
        }

        var easing = _compositor.CreateCubicBezierEasingFunction(
            new Vector2(0f, 0f),
            new Vector2(0.2f, 1f)
        );

        var fade = _compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0.45f);
        fade.InsertKeyFrame(1f, 1f, easing);
        fade.Duration = TimeSpan.FromMilliseconds(280);

        var slide = _compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0f, new Vector3(0, 12, 0));
        slide.InsertKeyFrame(1f, Vector3.Zero, easing);
        slide.Duration = TimeSpan.FromMilliseconds(280);

        _lyricVisual.StopAnimation("Opacity");
        _lyricVisual.StopAnimation("Translation");
        _lyricVisual.StartAnimation("Opacity", fade);
        _lyricVisual.StartAnimation("Translation", slide);
    }

    private void Window_Closed(object sender, WindowEventArgs args)
    {
        _adaptiveTimer?.Stop();
        var pos = AppWindow.Position;
        Settings.DesktopLyricX = pos.X;
        Settings.DesktopLyricY = pos.Y;
        Data.RootPlayBarViewModel?.IsDesktopLyricWindowStarted = false;
        Data.LyricManager.PropertyChanged -= OnLyricManagerChanged;
        _windowHelper.Dispose();
    }

    public void Dispose()
    {
        Close();
        Data.DesktopLyricWindow = null;
    }
}
