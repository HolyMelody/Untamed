using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.Services;
using UntamedMusicPlayer.ViewModels;

namespace UntamedMusicPlayer.Views;

public sealed partial class HomePage : Page
{
    public HomeViewModel ViewModel { get; }

    public HomePage()
    {
        ViewModel = App.GetService<HomeViewModel>();
        InitializeComponent();
        Data.HomePage = this;
        Loaded += HomePage_Loaded;
    }

    private void HomePage_Loaded(object sender, RoutedEventArgs e)
    {
        ApplySourceSlotsAsync();
    }

    public Frame GetFrame()
    {
        return SelectFrame;
    }

    private void OpenSourceSettings_Click(object sender, RoutedEventArgs e)
    {
        Data.ShellPage?.Navigate(nameof(SourceSettingsPage), "");
    }

    /// <summary>
    /// 按已配置的音源槽位刷新首页那排按钮: 改了名字, 没填的收起来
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
    }
}
