using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.OnlineAPIs.CloudMusicAPI;
using UntamedMusicPlayer.Services;

namespace UntamedMusicPlayer.OnlineAPIs.Aggregator;

/// <summary>
/// 把自定义音源的搜索结果装进现有的在线歌曲列表
/// </summary>
public static class AggregatorSongSearchHelper
{
    public const byte Limit = 30;

    public static async Task SearchSongsAsync(
        string keyWords,
        CloudOnlineSongInfoList list,
        byte sourceSlot
    )
    {
        var slots = App.GetService<SourceSlotService>();
        await slots.EnsureLoadedAsync();
        var config = slots.Get(sourceSlot);

        list.Page = 0;
        list.ListCount = 0;
        list.HasAllLoaded = false;
        list.Clear();
        list.SearchedSongIDs.Clear();
        list.KeyWords = keyWords;

        var client = App.GetService<AggregatorClient>();
        var songs = await client.SearchAsync(
            config.BaseUrl,
            config.Cookie,
            keyWords,
            Limit,
            1,
            config.UserName,
            config.Token
        );
        list.SongCount = songs.Count;

        foreach (var song in songs)
        {
            list.Add(
                new BriefCloudOnlineSongInfo(song, sourceSlot)
                {
                    IsPlayAvailable = !string.IsNullOrWhiteSpace(song.Title),
                }
            );
        }
        list.HasAllLoaded = true;
    }

    public static Task SearchMoreSongsAsync(CloudOnlineSongInfoList list)
    {
        // 聚合站点一次返回即够用, 暂不翻页
        list.HasAllLoaded = true;
        return Task.CompletedTask;
    }
}
