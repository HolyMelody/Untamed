using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.Services;
using UntamedMusicPlayer.ViewModels;

namespace UntamedMusicPlayer.Views;

public sealed partial class SearchPage : Page
{
    public SearchViewModel ViewModel { get; }

    public SearchPage()
    {
        ViewModel = App.GetService<SearchViewModel>();
        InitializeComponent();
        Data.SearchPage = this;
        Loaded += SearchPage_Loaded;
    }

    private async void SearchPage_Loaded(object sender, RoutedEventArgs e)
    {
        ApplySourceSlotsAsync();
        ApplyQualityLabel();
        Data.OnlineMusicLibrary.PropertyChanged += OnlineMusicLibrary_PropertyChanged;
        await AudioQualityService.EnsureLoadedAsync();
        ApplyQualityLabel();
        UpdatePoeticHint();
    }

    public Frame GetFrame()
    {
        return SelectFrame;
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

    /// <summary>
    /// 没搜过、也没在搜的时候才露出那句留白
    /// </summary>
    private void UpdatePoeticHint()
    {
        if (PoeticHint is null)
        {
            return;
        }
        var searching =
            Data.OnlineMusicLibrary.KeyWordsTextBlockVisibility == Visibility.Visible
            || Data.OnlineMusicLibrary.IsSearchProgressRingActive;
        PoeticHint.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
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
    /// 按已配置的音源槽位刷新这排按钮: 改了名字, 没填的收起来
    /// </summary>
    public async void ApplySourceSlotsAsync()
    {
        var service = App.GetService<SourceSlotService>();
        await service.EnsureLoadedAsync();
        for (byte i = 0; i < SourceSlotService.SlotCount; i++)
        {
            if (i >= SourceSlotButtons.Items.Count)
            {
                break;
            }
            if (SourceSlotButtons.Items[(int)i] is not RadioButton button)
            {
                continue;
            }
            var (name, visible) = service.GetButtonState(i);
            button.Content = name;
            button.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        // 最后一个位置是"综合"：内置网易云 + 所有配好的音源合成一张表
        if (
            SourceSlotButtons.Items.Count > (int)SourceSlotService.SlotCount
            && SourceSlotButtons.Items[(int)SourceSlotService.SlotCount] is RadioButton mergedButton
        )
        {
            mergedButton.Content = "综合";
            mergedButton.Visibility = Visibility.Visible;
        }
    }
}
