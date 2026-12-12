using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UntamedMusicPlayer.Contracts.Models;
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
        Host.SizeChanged += (_, e) =>
            ContentRoot.Width = Math.Clamp(e.NewSize.Width, 0, 900);
    }

    private void RecentList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is IBriefSongInfoBase song)
        {
            ViewModel.PlayRecentSong(song);
        }
    }

    private void GoSearch_Click(object sender, RoutedEventArgs e) => ViewModel.GoSearch();

    private void GoMusicLibrary_Click(object sender, RoutedEventArgs e) =>
        ViewModel.GoMusicLibrary();

    private void GoPlayQueue_Click(object sender, RoutedEventArgs e) => ViewModel.GoPlayQueue();

    private void GoPlayLists_Click(object sender, RoutedEventArgs e) => ViewModel.GoPlayLists();
}
