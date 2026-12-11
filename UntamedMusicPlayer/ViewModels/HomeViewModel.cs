using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using UntamedMusicPlayer.Contracts.Models;
using UntamedMusicPlayer.Helpers;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.Services;
using UntamedMusicPlayer.Views;
using ZLogger;

namespace UntamedMusicPlayer.ViewModels;

/// <summary>
/// 首页. 一句话, 一片留白, 然后是最近听过和常用入口.
/// </summary>
public sealed partial class HomeViewModel : ObservableObject
{
    private static readonly ILogger _logger = LoggingService.CreateLogger<HomeViewModel>();

    /// <summary>
    /// 最近听过
    /// </summary>
    public ObservableCollection<IBriefSongInfoBase> RecentSongs { get; } = [];

    [ObservableProperty]
    public partial Visibility RecentEmptyVisibility { get; set; } = Visibility.Visible;

    [ObservableProperty]
    public partial Visibility RecentListVisibility { get; set; } = Visibility.Collapsed;

    public HomeViewModel()
    {
        Initialize();
    }

    private async void Initialize()
    {
        var service = App.GetService<RecentPlayService>();
        await service.EnsureLoadedAsync();
        RecentSongs.Clear();
        foreach (var song in service.Songs)
        {
            RecentSongs.Add(song);
        }
        service.Songs.CollectionChanged += RecentSongs_CollectionChanged;
        RefreshRecentVisibility();
    }

    private void RecentSongs_CollectionChanged(object? _, NotifyCollectionChangedEventArgs e)
    {
        var service = App.GetService<RecentPlayService>();
        RecentSongs.Clear();
        foreach (var song in service.Songs)
        {
            RecentSongs.Add(song);
        }
        RefreshRecentVisibility();
    }

    private void RefreshRecentVisibility()
    {
        RecentEmptyVisibility = RecentSongs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentListVisibility = RecentSongs.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// 点一首最近听过的, 就拿这批歌当播放队列, 从这首开始
    /// </summary>
    public void PlayRecentSong(IBriefSongInfoBase song)
    {
        try
        {
            var queue = RecentSongs.Reverse().ToList();
            Data.PlayQueueManager.SetNormalPlayQueue("HomeRecent", queue);
            Data.MusicPlayer.PlaySongByInfo(song);
        }
        catch (Exception ex)
        {
            _logger.ZLogInformation(ex, $"播放最近听过的歌曲时发生错误");
        }
    }

    public void GoSearch() => Data.ShellPage?.Navigate(nameof(SearchPage), "");

    public void GoMusicLibrary() => Data.ShellPage?.Navigate(nameof(MusicLibraryPage), "");

    public void GoPlayQueue() => Data.ShellPage?.Navigate(nameof(PlayQueuePage), "");

    public void GoPlayLists() => Data.ShellPage?.Navigate(nameof(PlayListsPage), "");
}
