using System.ComponentModel;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using UntamedMusicPlayer.LyricRenderer;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.Playback;
using Windows.Graphics;
using Windows.Media.Playback;
using WinUIEx;

namespace UntamedMusicPlayer.Views;

/// <summary>
/// 桌面灵动岛：深色胶囊。左上角选播放列表，黑胶即播放 / 暂停，右侧上一曲下一曲。
/// 桌面歌词已并入这里，不再单独开窗。
/// </summary>
public sealed partial class MiniPlayerWindow : WinUIEx.WindowEx
{
    private const int CapsuleWidthDip = 318;
    private const int CapsuleHeightDip = 48;

    private bool _dragging;
    private PointInt32 _dragOrigin;
    private int _dragCursorX;
    private int _dragCursorY;
    private bool _spinStarted;
    private bool _hooked;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    public MiniPlayerWindow()
    {
        Title = "灵动岛";
        ExtendsContentIntoTitleBar = false;
        InitializeComponent();

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        AppWindow.IsShownInSwitchers = false;
        // 窗体本身全透明, 圆角与底色全部由 XAML 画, 这样四角是抗锯齿的
        SystemBackdrop = new TransparentTintBackdrop();

        // 窗口尺寸必须等窗口落到显示器上、拿到真实 DPI 之后再算, 否则 150% 缩放下会算小
        RootGrid.Loaded += OnRootLoaded;

        HookState();
        UpdateText();
        ApplySpin();
        UpdateProgress();
    }

    private bool _sized;

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= OnRootLoaded;
        ApplySizeAndPlace();
    }

    private void ApplySizeAndPlace()
    {
        if (_sized)
        {
            return;
        }
        _sized = true;

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        if (scale <= 0)
        {
            scale = 1.0;
        }
        var w = (int)Math.Round(CapsuleWidthDip * scale);
        var h = (int)Math.Round(CapsuleHeightDip * scale);
        AppWindow.Resize(new SizeInt32(w, h));

        RestorePosition(scale, w, h);
    }

    private void RestorePosition(double scale, int w, int h)
    {
        var nx = Settings.IslandX;
        var ny = Settings.IslandY;
        var area = DisplayArea.Primary.WorkArea;

        if (double.IsNaN(nx) || double.IsNaN(ny))
        {
            AppWindow.Move(new PointInt32(area.X + (area.Width - w) / 2, area.Y + 8));
            return;
        }

        // 上次可能在别的分辨率/别的显示器上拖的, 钳到当前屏内, 免得跑到屏幕外看不见
        var x = (int)Math.Clamp(nx, area.X, area.X + Math.Max(0, area.Width - w));
        var y = (int)Math.Clamp(ny, area.Y, area.Y + Math.Max(0, area.Height - h));
        AppWindow.Move(new PointInt32(x, y));
    }

    private void HookState()
    {
        if (_hooked)
        {
            return;
        }
        _hooked = true;
        Data.PlayState.PropertyChanged += State_PropertyChanged;
        Data.LyricManager.PropertyChanged += Lyric_PropertyChanged;
    }

    private void UnhookState()
    {
        if (!_hooked)
        {
            return;
        }
        _hooked = false;
        Data.PlayState.PropertyChanged -= State_PropertyChanged;
        Data.LyricManager.PropertyChanged -= Lyric_PropertyChanged;
    }

    private void State_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SharedPlaybackState.PlayState):
                ApplySpin();
                break;
            case nameof(SharedPlaybackState.CurrentSong):
                UpdateText();
                Breath();
                break;
            case nameof(SharedPlaybackState.CurrentPlayingTime):
            case nameof(SharedPlaybackState.TotalPlayingTime):
                UpdateProgress();
                break;
        }
    }

    private void Lyric_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LyricManager.CurrentLyricContent))
        {
            UpdateText();
        }
    }

    private void UpdateText()
    {
        var song = Data.PlayState.CurrentSong;
        TitleText.Text = song?.Title ?? "Sampan Music 飞舟";

        var lyric = Data.LyricManager?.CurrentLyricContent?.Trim();
        SubText.Text = !string.IsNullOrWhiteSpace(lyric)
            ? lyric
            : song?.ArtistAndAlbumStr ?? "载着我到山河间穿行";
    }

    private void UpdateProgress()
    {
        var total = Data.PlayState.TotalPlayingTime.TotalSeconds;
        var played = Data.PlayState.CurrentPlayingTime.TotalSeconds;
        var ratio = total <= 0 ? 0.0 : Math.Clamp(played / total, 0.0, 1.0);
        ProgressCol.Width = new GridLength(ratio, GridUnitType.Star);
        RestCol.Width = new GridLength(1 - ratio, GridUnitType.Star);
    }

    private void ApplySpin()
    {
        var playing = Data.PlayState.PlayState is MediaPlaybackState.Playing;
        PlayGlyphIcon.Glyph = playing ? "\uE769" : "\uE768";

        if (playing)
        {
            if (!_spinStarted)
            {
                VinylSpin.Begin();
                _spinStarted = true;
            }
            else
            {
                VinylSpin.Resume();
            }
        }
        else if (_spinStarted)
        {
            VinylSpin.Pause();
        }
    }

    private void Breath()
    {
        BreathStory.Stop();
        BreathStory.Begin();
    }

    private void Vinyl_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        Data.MusicPlayer.PlayPauseUpdate();
    }

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        Data.MusicPlayer.PlayPreviousSong();
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        Data.MusicPlayer.PlayNextSong();
    }

    /// <summary>
    /// 左上角按钮：就地列出所有播放列表，选中即换成该列表的队列并从第一首开始。
    /// </summary>
    private async void Playlist_Click(object sender, RoutedEventArgs e)
    {
        if (!Data.PlaylistLibrary.HasLoaded)
        {
            try
            {
                await Data.PlaylistLibrary.LoadLibraryAsync();
            }
            catch
            {
                // 播放列表读不出来时什么都不做, 不要弹错误打断正在放的歌
                return;
            }
        }

        var flyout = new MenuFlyout();
        var playlists = Data.PlaylistLibrary.Playlists;

        if (playlists.Count == 0)
        {
            var empty = new MenuFlyoutItem { Text = "还没有播放列表", IsEnabled = false };
            flyout.Items.Add(empty);
        }
        else
        {
            foreach (var info in playlists)
            {
                var item = new MenuFlyoutItem
                {
                    Text = $"{info.Name}　{info.SongList.Count} 首",
                    Icon = new FontIcon
                    {
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        Glyph = info.IsFavorites ? "\uE735" : "\uE8FD",
                    },
                };
                var captured = info;
                item.Click += (_, _) => PlayPlaylist(captured);
                flyout.Items.Add(item);
            }
        }

        flyout.ShowAt(PlaylistButton);
    }

    private void PlayPlaylist(PlaylistInfo info)
    {
        var songs = info.SongList.Select(s => s.Song).ToList();
        if (songs.Count == 0)
        {
            return;
        }
        try
        {
            Data.PlayQueueManager.SetNormalPlayQueue($"Playlist:{info.Name}", songs);
            Data.MusicPlayer.PlaySongByIndexedInfo(Data.PlayQueueManager.CurrentQueue[0]);
        }
        catch
        {
            // 换队列失败时保持原来的播放不动
        }
    }

    private void Capsule_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement src && IsInsideButton(src))
        {
            return;
        }
        GetCursorPos(out var p);
        _dragCursorX = p.X;
        _dragCursorY = p.Y;
        _dragOrigin = AppWindow.Position;
        _dragging = Capsule.CapturePointer(e.Pointer);
    }

    private static bool IsInsideButton(DependencyObject? node)
    {
        while (node is not null)
        {
            if (node is ButtonBase)
            {
                return true;
            }
            node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private void Capsule_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }
        GetCursorPos(out var p);
        AppWindow.Move(
            new PointInt32(
                _dragOrigin.X + (p.X - _dragCursorX),
                _dragOrigin.Y + (p.Y - _dragCursorY)
            )
        );
    }

    private void Capsule_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _dragging = false;
        Capsule.ReleasePointerCapture(e.Pointer);
        PersistPosition();
    }

    private void PersistPosition()
    {
        var pos = AppWindow.Position;
        Settings.IslandX = pos.X;
        Settings.IslandY = pos.Y;
    }

    private void RestoreMain_Click(object sender, RoutedEventArgs e)
    {
        Data.MainWindow?.AppWindow.Show();
        Data.MainWindow?.Activate();
        Close();
    }

    private void CloseIsland_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Capsule_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        CloseButton.Opacity = 0.85;
        PlayGlyph.Opacity = 0.9;
    }

    private void Capsule_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        CloseButton.Opacity = 0;
        PlayGlyph.Opacity = 0;
    }

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void Window_Closed(object sender, WindowEventArgs args)
    {
        UnhookState();
        VinylSpin.Stop();
        PersistPosition();
        Data.MiniPlayerWindow = null;
    }
}
