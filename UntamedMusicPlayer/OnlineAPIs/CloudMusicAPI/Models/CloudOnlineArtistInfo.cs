using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using UntamedMusicPlayer.Contracts.Models;
using UntamedMusicPlayer.Helpers;

namespace UntamedMusicPlayer.OnlineAPIs.CloudMusicAPI.Models;

public class BriefCloudOnlineArtistInfo : IBriefOnlineArtistInfo
{
    public long ID { get; set; }
    public string Name { get; set; } = null!;
    public BitmapImage? Cover { get; set; }
    public string? CoverPath { get; set; }

    public static async Task<BriefCloudOnlineArtistInfo> CreateAsync(JsonElement jInfo)
    {
        var info = new BriefCloudOnlineArtistInfo();
        try
        {
            Task? coverTask = null;
            info.CoverPath = jInfo.GetProperty("picUrl").GetString();
            if (!string.IsNullOrEmpty(info.CoverPath))
            {
                coverTask = LoadCoverAsync(info);
            }
            info.ID = jInfo.GetProperty("id").GetInt64();
            info.Name = jInfo.GetProperty("name").GetString()!;
            if (coverTask is not null)
            {
                await coverTask;
            }
        }
        catch { }
        return info;
    }

    public static async Task<BriefCloudOnlineArtistInfo> CreateFromSongInfoAsync(
        BriefCloudOnlineSongInfo briefInfo
    )
    {
        return await CreateFromIDAsync(briefInfo.ArtistID);
    }

    public static async Task<BriefCloudOnlineArtistInfo> CreateFromAlbumInfoAsync(
        BriefCloudOnlineAlbumInfo briefInfo
    )
    {
        return await CreateFromIDAsync(briefInfo.ArtistID);
    }

    public static async Task<BriefCloudOnlineArtistInfo?> CreateFromIDAsync(long artistID)
    {
        var api = App.GetService<CloudMusicApiService>();
        var (_, result) = await api.RequestAsync(
            CloudMusicApiProviders.ArtistAlbum,
            new Dictionary<string, string>
            {
                { "id", $"{artistID}" },
                { "limit", "0" },
                { "offset", "0" },
            }
        );
        // 歌手接口偶尔返回空体, 没有 artist 节点就直接放弃, 别让上层拿到空引用
        if (result is null || result["artist"] is not JsonObject artistNode)
        {
            return null;
        }
        var info = new BriefCloudOnlineArtistInfo
        {
            ID = artistID,
            Name = artistNode["name"]?.ToString() ?? "",
            CoverPath = artistNode["picUrl"]?.ToString() ?? "",
        };
        if (!string.IsNullOrEmpty(info.CoverPath))
        {
            await LoadCoverAsync(info);
        }
        return info;
    }

    private static async Task<bool> LoadCoverAsync(BriefCloudOnlineArtistInfo info)
    {
        try
        {
            var tcs = new TaskCompletionSource<bool>();
            App.MainWindow?.DispatcherQueue.TryEnqueue(
                DispatcherQueuePriority.Low,
                () =>
                {
                    try
                    {
                        var bitmap = new BitmapImage(new Uri(info.CoverPath!));
                        info.Cover = bitmap;
                        tcs.SetResult(true);
                    }
                    catch (Exception ex)
                    {
                        tcs.SetException(ex);
                    }
                }
            );

            return await tcs.Task;
        }
        catch
        {
            return false;
        }
    }
}

public sealed class DetailedCloudOnlineArtistInfo
    : BriefCloudOnlineArtistInfo,
        IDetailedOnlineArtistInfo
{
    private readonly HashSet<long> ArtistAlbumIDs = [];
    public const byte Limit = 20;
    public ushort Page { get; set; } = 0;
    public int CurrentAlbumNum { get; set; } = 0;
    public bool HasAllLoaded { get; set; } = false;
    public int TotalAlbumNum { get; set; }
    public int TotalSongNum { get; set; }
    public TimeSpan TotalDuration { get; set; }
    public string CountStr { get; set; } = null!;
    public string DescriptionStr { get; set; } = $"{"ArtistInfo_Artist".GetLocalized()} ";
    public string? Introduction { get; set; }
    public ObservableCollection<IOnlineArtistAlbumInfo> AlbumList { get; set; } = [];

    public void Add(IOnlineArtistAlbumInfo? info)
    {
        CurrentAlbumNum++;
        if (info is not null && info.IsAvailable && ArtistAlbumIDs.Add(info.ID))
        {
            AlbumList.Add(info);
        }
        if (TotalAlbumNum == CurrentAlbumNum)
        {
            HasAllLoaded = true;
        }
    }
}
