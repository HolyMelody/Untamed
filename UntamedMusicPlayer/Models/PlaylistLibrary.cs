using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using UntamedMusicPlayer.Contracts.Models;
using UntamedMusicPlayer.Helpers;
using UntamedMusicPlayer.Messages;
using ZLinq;

namespace UntamedMusicPlayer.Models;

public sealed partial class PlaylistLibrary : ObservableRecipient
{
    public bool HasLoaded { get; private set; } = false;

    public List<PlaylistInfo> Playlists { get; set; } = [];

    public PlaylistLibrary()
        : base(StrongReferenceMessenger.Default)
    {
        _ = LoadLibraryAsync();
    }

    public async Task LoadLibraryAsync()
    {
        Playlists = await Task.Run(() => FileManager.LoadPlaylistDataAsync());
        HasLoaded = true;
        EnsureFavorites();
        CoverManager.ForceAllPlaylistCoversRefresh();
        Messenger.Send(new HavePlaylistMessage(Playlists.Count > 0));
    }

    #region 我喜欢的音乐

    public const string FavoritesName = "我喜欢的音乐";

    private PlaylistInfo? _favorites;

    /// <summary>
    /// "我喜欢的音乐"。第一次用之前先确保它存在并排在第一位
    /// </summary>
    public PlaylistInfo Favorites => _favorites ??= EnsureFavorites();

    private PlaylistInfo EnsureFavorites()
    {
        var existing =
            Playlists.AsValueEnumerable().FirstOrDefault(p => p.IsFavorites)
            ?? Playlists.AsValueEnumerable().FirstOrDefault(p => p.Name == FavoritesName);
        if (existing is not null)
        {
            existing.IsFavorites = true;
            existing.Name = FavoritesName;
            MoveToTop(existing);
            _favorites = existing;
            return existing;
        }

        var info = new PlaylistInfo(FavoritesName) { IsFavorites = true };
        Playlists.Insert(0, info);
        _favorites = info;
        _ = FileManager.SavePlaylistDataAsync(Playlists);
        return info;
    }

    private void MoveToTop(PlaylistInfo info)
    {
        if (Playlists.IndexOf(info) > 0)
        {
            Playlists.Remove(info);
            Playlists.Insert(0, info);
        }
    }

    /// <summary>
    /// 两首歌算不算同一首：先看路径，路径没有或者对不上再看"标题 + 歌手"
    /// </summary>
    public static bool IsSameSong(IBriefSongInfoBase a, IBriefSongInfoBase b)
    {
        if (
            !string.IsNullOrWhiteSpace(a.Path)
            && string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }
        return string.Equals(a.Title?.Trim(), b.Title?.Trim(), StringComparison.Ordinal)
            && string.Equals(
                a.ArtistsStr?.Trim(),
                b.ArtistsStr?.Trim(),
                StringComparison.OrdinalIgnoreCase
            );
    }

    public bool IsFavorite(IBriefSongInfoBase? song)
    {
        if (song is null)
        {
            return false;
        }
        return Favorites.SongList.AsValueEnumerable().Any(t => IsSameSong(t.Song, song));
    }

    /// <summary>
    /// 收藏状态变化，播放条据此刷新红心
    /// </summary>
    public event Action? FavoriteChanged;

    /// <summary>
    /// 一键收藏 / 取消收藏，返回操作后是否已在"我喜欢"
    /// </summary>
    public async Task<bool> ToggleFavoriteAsync(IBriefSongInfoBase song)
    {
        var favorites = Favorites;
        var existing = favorites
            .SongList.AsValueEnumerable()
            .FirstOrDefault(t => IsSameSong(t.Song, song));
        if (existing is not null)
        {
            await favorites.Delete(existing);
            Messenger.Send(new PlaylistChangeMessage(favorites));
            _ = FileManager.SavePlaylistDataAsync(Playlists);
            FavoriteChanged?.Invoke();
            return false;
        }
        await favorites.Add(song);
        Messenger.Send(new HavePlaylistMessage(Playlists.Count > 0));
        Messenger.Send(new PlaylistChangeMessage(favorites));
        _ = FileManager.SavePlaylistDataAsync(Playlists);
        FavoriteChanged?.Invoke();
        return true;
    }

    #endregion

    public PlaylistInfo? NewPlaylist(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }
        var uniqueName = GetUniquePlaylistName(name);
        var info = new PlaylistInfo(uniqueName);
        Playlists.Add(info);
        SortPlaylists();
        Messenger.Send(new HavePlaylistMessage(true));
        Messenger.Send(
            new LogMessage(
                LogLevel.None,
                "PlaylistInfo_Create".GetLocalizedWithReplace("{title}", uniqueName)
            )
        );
        _ = FileManager.SavePlaylistDataAsync(Playlists);
        return info;
    }

    public void NewPlaylists(List<PlaylistInfo> list)
    {
        foreach (var info in list)
        {
            var name = GetUniquePlaylistName(info.Name);
            if (name == info.Name)
            {
                Playlists.Add(info);
            }
            else
            {
                var newInfo = new PlaylistInfo(name, info);
                Playlists.Add(newInfo);
            }
        }
        Playlists = [.. Playlists.AsValueEnumerable().OrderBy(p => p.IsFavorites ? 0 : 1).ThenBy(p => p.Name, new TitleComparer())];
        Messenger.Send(new HavePlaylistMessage(true));
        _ = FileManager.SavePlaylistDataAsync(Playlists);
    }

    /// <summary>
    /// 排序：我喜欢的音乐永远第一，其余按名字
    /// </summary>
    public void SortPlaylists()
    {
        Playlists =
        [
            .. Playlists
                .AsValueEnumerable()
                .OrderBy(p => p.IsFavorites ? 0 : 1)
                .ThenBy(p => p.Name, new TitleComparer()),
        ];
    }

    public void DeletePlaylist(PlaylistInfo info)
    {
        if (info.IsFavorites)
        {
            return;
        }
        CoverManager.ForcePlaylistCoverRefresh(info);
        info.PrepareForRemoval();
        Playlists.Remove(info);
        Messenger.Send(new HavePlaylistMessage(Playlists.Count > 0));
        Messenger.Send(
            new LogMessage(
                LogLevel.None,
                "PlaylistInfo_Delete".GetLocalizedWithReplace("{title}", info.Name)
            )
        );
        _ = FileManager.SavePlaylistDataAsync(Playlists);
    }

    public async Task AddToPlaylist(PlaylistInfo info, IBriefSongInfoBase song)
    {
        await info.Add(song);
        Messenger.Send(new HavePlaylistMessage(Playlists.Count > 0));
        Messenger.Send(new PlaylistChangeMessage(info));
        var replacements = new Dictionary<string, string>
        {
            { "{num}", "1" },
            { "{title}", info.Name },
        };
        Messenger.Send(
            new LogMessage(
                LogLevel.None,
                "PlaylistInfo_AddItem".GetLocalizedWithReplace(replacements)
            )
        );
        _ = FileManager.SavePlaylistDataAsync(Playlists);
    }

    public async Task AddToPlaylist(PlaylistInfo info, IEnumerable<IBriefSongInfoBase> songs)
    {
        if (!songs.AsValueEnumerable().Any())
        {
            return;
        }
        await info.AddRange(songs);
        Messenger.Send(new HavePlaylistMessage(Playlists.Count > 0));
        Messenger.Send(new PlaylistChangeMessage(info));
        var count = songs.AsValueEnumerable().Count();
        var replacements = new Dictionary<string, string>
        {
            { "{num}", $"{count}" },
            { "{title}", info.Name },
        };
        Messenger.Send(
            new LogMessage(
                LogLevel.None,
                count == 1
                    ? "PlaylistInfo_AddItem".GetLocalizedWithReplace(replacements)
                    : "PlaylistInfo_AddItems".GetLocalizedWithReplace(replacements)
            )
        );
        _ = FileManager.SavePlaylistDataAsync(Playlists);
    }

    public async Task DeleteFromPlaylist(PlaylistInfo info, IndexedPlaylistSong song)
    {
        await info.Delete(song);
        Messenger.Send(new HavePlaylistMessage(Playlists.Count > 0));
        Messenger.Send(new PlaylistChangeMessage(info));
        _ = FileManager.SavePlaylistDataAsync(Playlists);
    }

    public void MoveUpInPlaylist(PlaylistInfo info, IndexedPlaylistSong song)
    {
        info.MoveUp(song);
        _ = FileManager.SavePlaylistDataAsync(Playlists);
    }

    public void MoveDownInPlaylist(PlaylistInfo info, IndexedPlaylistSong song)
    {
        info.MoveDown(song);
        _ = FileManager.SavePlaylistDataAsync(Playlists);
    }

    public string GetUniquePlaylistName(string baseName)
    {
        var existingNames = Playlists.AsValueEnumerable().Select(p => p.Name).ToHashSet();
        if (!existingNames.Contains(baseName))
        {
            return baseName;
        }
        var counter = 2;
        string candidateName;
        do
        {
            candidateName = $"{baseName} ({counter})";
            counter++;
        } while (existingNames.Contains(candidateName));
        return candidateName;
    }

    public async Task SaveLibraryAsync()
    {
        await FileManager.SavePlaylistDataAsync(Playlists);
        await FileManager.SavePlaylistDataToM3u8Async();
    }
}
