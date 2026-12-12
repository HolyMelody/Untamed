using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using UntamedMusicPlayer.Contracts.Services;
using Microsoft.UI.Xaml.Shapes;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.Services;
using UntamedMusicPlayer.ViewModels;

namespace UntamedMusicPlayer.Views;

public sealed partial class SearchPage : Page
{
    private const string HistorySettingKey = "SearchHistory";
    private const int HistoryLimit = 8;
    private const int HistoryChipLimit = 6;

    private readonly List<(byte Index, TextBlock Label, Rectangle Line)> _sourceChips = [];
    private readonly List<string> _history = [];

    public SearchViewModel ViewModel { get; }

    public SearchPage()
    {
        ViewModel = App.GetService<SearchViewModel>();
        InitializeComponent();
        Data.SearchPage = this;
        Loaded += SearchPage_Loaded;
        Unloaded += SearchPage_Unloaded;
    }

    private async void SearchPage_Loaded(object sender, RoutedEventArgs e)
    {
        ApplySourceSlotsAsync();
        ApplyQualityLabel();
        Data.OnlineMusicLibrary.PropertyChanged += OnlineMusicLibrary_PropertyChanged;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        EnsureResultPage();
        await AudioQualityService.EnsureLoadedAsync();
        ApplyQualityLabel();
        await LoadHistoryAsync();
        UpdatePoeticHint();
        RefreshSourceChips();
    }

    private void SearchPage_Unloaded(object sender, RoutedEventArgs e)
    {
        Data.OnlineMusicLibrary.PropertyChanged -= OnlineMusicLibrary_PropertyChanged;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
    }

    public Frame GetFrame()
    {
        return SelectFrame;
    }

    /// <summary>
    /// 结果区固定是歌曲列表，分类标签已经收掉了
    /// </summary>
    private void EnsureResultPage()
    {
        if (SelectFrame.Content is null)
        {
            SelectFrame.Navigate(typeof(OnlineSongsPage));
        }
    }

    private void OnlineMusicLibrary_PropertyChanged(
        object? sender,
        System.ComponentModel.PropertyChangedEventArgs e
    )
    {
        if (e.PropertyName is nameof(OnlineMusicLibrary.KeyWordsTextBlockVisibility)
            or nameof(OnlineMusicLibrary.IsSearchProgressRingActive))
        {
            UpdatePoeticHint();
        }
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SearchViewModel.MusicLibraryIndex))
        {
            RefreshSourceChips();
        }
    }

    /// <summary>
    /// 没搜过、也没在搜的时候才露出那句诗和搜索历史
    /// </summary>
    private void UpdatePoeticHint()
    {
        if (IdleArea is null)
        {
            return;
        }
        var searching =
            Data.OnlineMusicLibrary.KeyWordsTextBlockVisibility == Visibility.Visible
            || Data.OnlineMusicLibrary.IsSearchProgressRingActive;
        IdleArea.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
    }

    public void ApplyQualityLabel()
    {
        if (QualityText is null)
        {
            return;
        }
        QualityText.Text = AudioQualityService.Label;
    }

    private async void QualityMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem item || item.Tag is not string tag)
        {
            return;
        }
        if (!int.TryParse(tag, out var level))
        {
            return;
        }
        await AudioQualityService.SetLevelAsync(level);
        ApplyQualityLabel();
        RootPlayBarViewModel.RootPlayBarView?.RefreshQualityLabel();
    }

    private void OpenSourceSettings_Click(object sender, RoutedEventArgs e)
    {
        Data.ShellPage?.Navigate(nameof(SourceSettingsPage), "");
    }

    /// <summary>
    /// 音源那排只放真的能用的：综合在前，后面是填好的槽位
    /// </summary>
    public async void ApplySourceSlotsAsync()
    {
        if (SourceChips is null)
        {
            return;
        }
        var service = App.GetService<SourceSlotService>();
        await service.EnsureLoadedAsync();

        SourceChips.Children.Clear();
        _sourceChips.Clear();

        var accent = GetBrush("AccentFillColorDefaultBrush");
        foreach (var (index, name) in service.GetVisibleSources())
        {
            var label = new TextBlock
            {
                Text = name,
                FontSize = 13,
                CharacterSpacing = 60,
                Foreground = GetBrush("TextFillColorTertiaryBrush"),
            };
            var line = new Rectangle
            {
                Height = 2,
                Margin = new Thickness(0, 4, 0, 0),
                RadiusX = 1,
                RadiusY = 1,
                Fill = accent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Visibility = Visibility.Collapsed,
            };
            var panel = new StackPanel { Orientation = Orientation.Vertical };
            panel.Children.Add(label);
            panel.Children.Add(line);

            var button = new Button
            {
                Content = panel,
                Style = (Style)Resources["SourceChipButtonStyle"],
                Tag = index,
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            button.Click += SourceChip_Click;
            SourceChips.Children.Add(button);
            _sourceChips.Add((index, label, line));
        }

        RefreshSourceChips();
    }

    private static Brush GetBrush(string key)
    {
        return Application.Current.Resources[key] as Brush ?? new SolidColorBrush();
    }

    private void SourceChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not byte index)
        {
            return;
        }
        ViewModel.MusicLibraryIndex = index;
    }

    /// <summary>
    /// 选中的那个：亮色字 + 一条下划线；没选中的全部压到三级灰
    /// </summary>
    private void RefreshSourceChips()
    {
        var selected = ViewModel.MusicLibraryIndex;
        foreach (var (index, label, line) in _sourceChips)
        {
            var isSelected = index == selected;
            label.Foreground = GetBrush(
                isSelected ? "TextFillColorPrimaryBrush" : "TextFillColorTertiaryBrush"
            );
            label.FontWeight = isSelected
                ? Microsoft.UI.Text.FontWeights.SemiBold
                : Microsoft.UI.Text.FontWeights.Normal;
            line.Visibility = isSelected ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public async Task LoadHistoryAsync()
    {
        var settings = App.GetService<ILocalSettingsService>();
        var stored = await settings.ReadSettingAsync<List<string>>(HistorySettingKey);
        _history.Clear();
        if (stored is not null)
        {
            foreach (var item in stored.Where(t => !string.IsNullOrWhiteSpace(t)).Take(HistoryLimit))
            {
                if (!_history.Contains(item))
                {
                    _history.Add(item);
                }
            }
        }
        RenderHistory();
    }

    /// <summary>
    /// 搜过的词记到最前面，重复的提到头
    /// </summary>
    public async Task PushSearchHistoryAsync(string keyWords)
    {
        var keyword = keyWords.Trim();
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return;
        }
        _history.RemoveAll(t => string.Equals(t, keyword, StringComparison.OrdinalIgnoreCase));
        _history.Insert(0, keyword);
        while (_history.Count > HistoryLimit)
        {
            _history.RemoveAt(_history.Count - 1);
        }
        RenderHistory();
        var settings = App.GetService<ILocalSettingsService>();
        await settings.SaveSettingAsync(HistorySettingKey, _history);
    }

    private async void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        _history.Clear();
        RenderHistory();
        var settings = App.GetService<ILocalSettingsService>();
        await settings.SaveSettingAsync(HistorySettingKey, _history);
    }

    private async void HistoryChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Content is not string keyword)
        {
            return;
        }
        AutoSuggestBox.Text = keyword;
        Data.OnlineMusicLibrary.SearchKeyWords = keyword;
        Data.OnlineMusicLibrary.ClearSuggestResult();
        await Data.OnlineMusicLibrary.ForceSearch();
        await PushSearchHistoryAsync(keyword);
    }

    private void RenderHistory()
    {
        if (HistoryChips is null)
        {
            return;
        }
        HistoryChips.Children.Clear();
        var hasHistory = _history.Count > 0;
        HistoryEmptyHint.Visibility = hasHistory ? Visibility.Collapsed : Visibility.Visible;
        HistoryTitle.Visibility = hasHistory ? Visibility.Visible : Visibility.Collapsed;

        foreach (var keyword in _history.Take(HistoryChipLimit))
        {
            var chip = new Button
            {
                Content = keyword,
                Style = (Style)Resources["HistoryChipButtonStyle"],
            };
            chip.Click += HistoryChip_Click;
            HistoryChips.Children.Add(chip);
        }

        if (_history.Count > HistoryChipLimit)
        {
            var more = new TextBlock
            {
                Text = $"+{_history.Count - HistoryChipLimit}",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = GetBrush("TextFillColorTertiaryBrush"),
                Opacity = 0.6,
            };
            HistoryChips.Children.Add(more);
        }

        if (hasHistory)
        {
            var clear = new Button
            {
                Content = "清空",
                Style = (Style)Resources["HistoryChipButtonStyle"],
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Foreground = GetBrush("TextFillColorTertiaryBrush"),
            };
            clear.Click += ClearHistory_Click;
            HistoryChips.Children.Add(clear);
        }
    }
}
