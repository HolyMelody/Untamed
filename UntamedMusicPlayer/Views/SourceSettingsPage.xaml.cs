using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UntamedMusicPlayer.ViewModels;

namespace UntamedMusicPlayer.Views;

public sealed partial class SourceSettingsPage : Page
{
    public SourceSettingsViewModel ViewModel { get; }

    public SourceSettingsPage()
    {
        ViewModel = App.GetService<SourceSettingsViewModel>();
        InitializeComponent();
        Loaded += SourceSettingsPage_Loaded;
    }

    private void SourceSettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        ViewModel.LoadAsync();
    }

    private async void TestButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: byte index })
        {
            await ViewModel.TestAsync(index);
        }
    }

    private async void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: byte index })
        {
            await ViewModel.ClearAsync(index);
        }
    }

    private async void SaveAllButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SaveAsync();
    }
}
