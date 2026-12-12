using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using UntamedMusicPlayer.Contracts.Services;
using UntamedMusicPlayer.Controls;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.Services;
using UntamedMusicPlayer.Views;

namespace UntamedMusicPlayer.ViewModels;

/// <summary>
/// 在线搜索页. 只管搜索这一件事.
/// </summary>
public sealed partial class SearchViewModel : ObservableObject
{
    private readonly ILocalSettingsService _localSettingsService =
        App.GetService<ILocalSettingsService>();

    /// <summary>
    /// 页面索引, 0为歌曲, 1为专辑, 2为艺术家, 3为歌单
    /// </summary>
    public byte PageIndex
    {
        get;
        set
        {
            field = value;
            Data.OnlineMusicLibrary.PageIndex = value;
            SavePageIndex();
        }
    }

    [ObservableProperty]
    public partial byte MusicLibraryIndex { get; set; } = 0;

    partial void OnMusicLibraryIndexChanged(byte value)
    {
        Data.OnlineMusicLibrary.MusicLibraryIndex = value;
        RefreshLibraryVisibility();
        SaveMusicLibraryIndex();
        // 音源位置改变时强制重新搜索
        if (!string.IsNullOrWhiteSpace(Data.OnlineMusicLibrary.SearchKeyWords))
        {
            _ = Data.OnlineMusicLibrary.ForceSearch();
        }
    }

    /// <summary>
    /// 音源未配置提示可见性
    /// </summary>
    [ObservableProperty]
    public partial Visibility LibraryNotOpenVisibility { get; set; } = Visibility.Collapsed;

    /// <summary>
    /// 结果区可见性
    /// </summary>
    [ObservableProperty]
    public partial Visibility MainGridVisibility { get; set; } = Visibility.Collapsed;

    public SearchViewModel()
    {
        Initialize();
    }

    private async void Initialize()
    {
        PageIndex = await LoadPageIndex();
        var slots = App.GetService<SourceSlotService>();
        await slots.EnsureLoadedAsync();
        var storedIndex = await LoadMusicLibraryIndex();
        var visible = slots.GetVisibleSources();
        MusicLibraryIndex =
            visible.Count > 0 && slots.IsAvailable(storedIndex)
                ? storedIndex
                : visible.Count > 0
                    ? visible[0].Index
                    : storedIndex;
        RefreshLibraryVisibility();
        Data.SearchPage?.ApplySourceSlotsAsync();
    }

    /// <summary>
    /// 当前音源没配置时, 显示"该音源未开放", 而不是空列表
    /// </summary>
    private void RefreshLibraryVisibility()
    {
        var available = App.GetService<SourceSlotService>().IsAvailable(MusicLibraryIndex);
        LibraryNotOpenVisibility = available ? Visibility.Collapsed : Visibility.Visible;
        MainGridVisibility = available ? Visibility.Visible : Visibility.Collapsed;
    }

    public async void SuggestBox_TextChanged(
        AutoSuggestBox sender,
        AutoSuggestBoxTextChangedEventArgs args
    )
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            Data.OnlineMusicLibrary.SuggestKeyWords = sender.Text;
            await Data.OnlineMusicLibrary.UpdateSuggestResult();
        }
    }

    public async void SuggestBox_QuerySubmitted(
        AutoSuggestBox _,
        AutoSuggestBoxQuerySubmittedEventArgs args
    )
    {
        if (args.ChosenSuggestion is SuggestResult result)
        {
            var keyWords = result.Label;
            Data.OnlineMusicLibrary.ClearSuggestResult();
            Data.OnlineMusicLibrary.SearchKeyWords = keyWords;
            Navigate(0);
            // 搜索关键词改变时强制重新搜索
            await Data.OnlineMusicLibrary.ForceSearch();
            await PushHistoryAsync(keyWords);
        }
        else
        {
            Data.OnlineMusicLibrary.SearchKeyWords = args.QueryText;
            Data.OnlineMusicLibrary.ClearSuggestResult();
            // 搜索关键词改变时强制重新搜索
            await Data.OnlineMusicLibrary.ForceSearch();
            await PushHistoryAsync(args.QueryText);
        }
    }

    private static async Task PushHistoryAsync(string? keyWords)
    {
        if (string.IsNullOrWhiteSpace(keyWords))
        {
            return;
        }
        await (Data.SearchPage?.PushSearchHistoryAsync(keyWords) ?? Task.CompletedTask);
    }

    public void MusicLibraryIndex_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is UXRadioButtons buttons)
        {
            var currentSelectedIndex = buttons.SelectedIndex;
            if (currentSelectedIndex < 0)
            {
                return;
            }
            MusicLibraryIndex = (byte)currentSelectedIndex;
        }
    }

    public void Navigate(int currentSelectedIndex)
    {
        // 只剩歌曲一栏，自定义音源也从来只有歌曲
        currentSelectedIndex = 0;
        var page = typeof(OnlineSongsPage);
        PageIndex = 0;

        _ = Data.OnlineMusicLibrary.Search();
        var frame = Data.SearchPage?.GetFrame();
        if (frame is null)
        {
            return;
        }
        // 已经在歌曲列表上就别重开页面，每次搜都重建会漏事件
        if (frame.Content?.GetType() == page)
        {
            return;
        }
        frame.Navigate(page);
    }

    public async Task<byte> LoadPageIndex()
    {
        return await _localSettingsService.ReadSettingAsync<byte>("HomePageIndex");
    }

    public async Task<byte> LoadMusicLibraryIndex()
    {
        return await _localSettingsService.ReadSettingAsync<byte>("HomeMusicLibraryIndex");
    }

    public async void SavePageIndex()
    {
        await _localSettingsService.SaveSettingAsync("HomePageIndex", PageIndex);
    }

    public async void SaveMusicLibraryIndex()
    {
        await _localSettingsService.SaveSettingAsync("HomeMusicLibraryIndex", MusicLibraryIndex);
    }
}
