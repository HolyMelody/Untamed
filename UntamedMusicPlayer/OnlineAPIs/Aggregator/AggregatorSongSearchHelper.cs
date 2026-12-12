using UntamedMusicPlayer.Contracts.Models;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.OnlineAPIs.CloudMusicAPI;
using UntamedMusicPlayer.OnlineAPIs.CloudMusicAPI.Helpers;
using UntamedMusicPlayer.Services;

namespace UntamedMusicPlayer.OnlineAPIs.Aggregator;

/// <summary>
/// 把自定义音源的搜索结果装进现有的在线歌曲列表
/// </summary>
public static class AggregatorSongSearchHelper
{
    public const byte Limit = 30;

    /// <summary>
    /// "综合"这个位置的编号：排在六个具体音源后面
    /// </summary>
    public const byte MergedIndex = 6;

    public static async Task SearchSongsAsync(
        string keyWords,
        CloudOnlineSongInfoList list,
        byte sourceSlot
    )
    {
        var slots = App.GetService<SourceSlotService>();
        await slots.EnsureLoadedAsync();
        var config = slots.Get(sourceSlot);

        ResetList(list, keyWords);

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

    /// <summary>
    /// 综合搜索：内置网易云 + 所有填好地址的自定义音源一起问，合并成一张表
    /// 合并规则：歌名 + 歌手归一化后相同，且时长差不超过 2 秒，算同一首
    /// </summary>
    public static async Task SearchMergedSongsAsync(string keyWords, CloudOnlineSongInfoList list)
    {
        var slots = App.GetService<SourceSlotService>();
        await slots.EnsureLoadedAsync();
        var client = App.GetService<AggregatorClient>();

        ResetList(list, keyWords);

        var candidates = new List<IBriefOnlineSongInfo>();
        var sourceCount = 0;

        // 内置网易云
        try
        {
            var cloudList = new CloudOnlineSongInfoList();
            await CloudSongSearchHelper.SearchSongsAsync(keyWords, cloudList);
            if (cloudList.Count > 0)
            {
                sourceCount++;
                candidates.AddRange(cloudList);
            }
        }
        catch
        {
            // 网易云挂了不影响其它音源
        }

        // 自定义槽位并行问，能用的都问
        var tasks = new List<Task<(byte Slot, List<AggregatorSong> Songs)>>();
        foreach (var slot in slots.Slots)
        {
            if (slot.Index == 0 || !slots.IsAvailable(slot.Index))
            {
                continue;
            }
            tasks.Add(
                Task.Run(
                    async () =>
                        (
                            slot.Index,
                            await client.SearchAsync(
                                slot.BaseUrl,
                                slot.Cookie,
                                keyWords,
                                Limit,
                                1,
                                slot.UserName,
                                slot.Token
                            )
                        )
                )
            );
        }

        if (tasks.Count > 0)
        {
            var results = await Task.WhenAll(tasks);
            foreach (var (slot, songs) in results.OrderBy(t => t.Slot))
            {
                if (songs.Count == 0)
                {
                    continue;
                }
                sourceCount++;
                candidates.AddRange(
                    songs.Select(song => new BriefCloudOnlineSongInfo(song, slot)
                        {
                            IsPlayAvailable = !string.IsNullOrWhiteSpace(song.Title),
                        }
                    )
                );
            }
        }

        // 去重：歌名 + 歌手归一化，时长差 2 秒内视为同一首
        var merged = new List<IBriefOnlineSongInfo>();
        var mergedDurations = new List<TimeSpan>();
        var buckets = new Dictionary<string, List<int>>();
        var duplicateCount = 0;

        foreach (var candidate in candidates)
        {
            var key = NormalizeKey(candidate.Title, candidate.ArtistsStr);
            var bucket = buckets.TryGetValue(key, out var existing) ? existing : null;
            var hit = -1;
            if (bucket is not null)
            {
                foreach (var index in bucket)
                {
                    var other = mergedDurations[index];
                    if (
                        candidate.Duration == TimeSpan.Zero
                        || other == TimeSpan.Zero
                        || Math.Abs((candidate.Duration - other).TotalSeconds) <= 2
                    )
                    {
                        hit = index;
                        break;
                    }
                }
            }
            if (hit >= 0)
            {
                duplicateCount++;
                continue;
            }
            var newIndex = merged.Count;
            merged.Add(candidate);
            mergedDurations.Add(candidate.Duration);
            if (buckets.TryGetValue(key, out var bucketList))
            {
                bucketList.Add(newIndex);
            }
            else
            {
                buckets[key] = [newIndex];
            }
        }

        list.SongCount = merged.Count;
        foreach (var song in merged)
        {
            list.Add(song);
        }
        list.HasAllLoaded = true;

        Data.OnlineMusicLibrary.MergeSummary =
            sourceCount > 0
                ? $"综合 {sourceCount} 个音源 · 合并去重 {duplicateCount} 条"
                : "";
    }

    /// <summary>
    /// 歌名和歌手都去掉大小写、空格、常见修饰词后再比
    /// </summary>
    private static string NormalizeKey(string title, string artists)
    {
        static string Clean(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return "";
            }
            var builder = new System.Text.StringBuilder(text.Length);
            foreach (var ch in text)
            {
                if (char.IsWhiteSpace(ch) || ch is '·' or '-' or '—' or '(' or ')' or '（' or '）')
                {
                    continue;
                }
                builder.Append(char.ToLowerInvariant(ch));
            }
            return builder.ToString();
        }

        return $"{Clean(title)}|{Clean(artists)}";
    }

    private static void ResetList(CloudOnlineSongInfoList list, string keyWords)
    {
        list.Page = 0;
        list.ListCount = 0;
        list.HasAllLoaded = false;
        list.Clear();
        list.SearchedSongIDs.Clear();
        list.KeyWords = keyWords;
        Data.OnlineMusicLibrary.MergeSummary = "";
    }

    public static Task SearchMoreSongsAsync(CloudOnlineSongInfoList list)
    {
        // 聚合站点一次返回即够用, 暂不翻页
        list.HasAllLoaded = true;
        return Task.CompletedTask;
    }
}
