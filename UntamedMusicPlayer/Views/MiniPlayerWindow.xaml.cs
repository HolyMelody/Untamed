using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using UntamedMusicPlayer.Models;
using Windows.Media.Playback;

namespace UntamedMusicPlayer.Views;

/// <summary>
/// 迷你播放窗：封面满铺，只有歌名与三个键，适合一直搁在桌面一角。
/// </summary>
public sealed partial class MiniPlayerWindow : WinUIEx.WindowEx
{
    public MiniPlayerWindow()
    {
        Title = "迷你播放";
        ExtendsContentIntoTitleBar = false;
        InitializeComponent();

        // 无标题栏，靠封面区域拖动
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(true, false);
        }

        AppWindow.Resize(new Windows.Graphics.SizeInt32(320, 420));

        // 窗口按钮与深色封面融为一体
        var bar = AppWindow.TitleBar;
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonForegroundColor = Colors.White;
        bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(40, 255, 255, 255);
        bar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(60, 255, 255, 255);
        bar.ButtonHoverForegroundColor = Colors.White;
    }


    private bool _dragging;
    private Windows.Graphics.PointInt32 _dragWinOrigin;
    private int _dragCursorX;
    private int _dragCursorY;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    private void DragArea_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _dragCursorX = 0;
        _dragCursorY = 0;
        GetCursorPos(out var p);
        _dragCursorX = p.X;
        _dragCursorY = p.Y;
        _dragWinOrigin = AppWindow.Position;
        _dragging = (sender as UIElement)?.CapturePointer(e.Pointer) ?? false;
    }

    private void DragArea_PointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }
        GetCursorPos(out var p);
        AppWindow.Move(
            new Windows.Graphics.PointInt32(
                _dragWinOrigin.X + (p.X - _dragCursorX),
                _dragWinOrigin.Y + (p.Y - _dragCursorY)
            )
        );
    }

    private void DragArea_PointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _dragging = false;
        (sender as UIElement)?.ReleasePointerCapture(e.Pointer);
    }
    public string GetPlayPauseIcon(MediaPlaybackState state) =>
        state is MediaPlaybackState.Playing ? "\uE769" : "\uE768";

    public string GetPlayPauseTooltip(MediaPlaybackState state) =>
        state is MediaPlaybackState.Playing ? "暂停" : "播放";

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        Data.MusicPlayer.PlayPreviousSong();
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        Data.MusicPlayer.PlayPauseUpdate();
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        Data.MusicPlayer.PlayNextSong();
    }

    private void Cover_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        RestoreMain_Click(sender, e);
    }

    private void RestoreMain_Click(object sender, RoutedEventArgs e)
    {
        Data.MainWindow?.AppWindow.Show();
        Data.MainWindow?.Activate();
        Close();
    }

    private void Window_Closed(object sender, WindowEventArgs args)
    {
        Data.MiniPlayerWindow = null;
    }
}


