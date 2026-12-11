using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using UntamedMusicPlayer.Contracts.Models;
using UntamedMusicPlayer.Contracts.Services;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.OnlineAPIs.CloudMusicAPI;
using ZLinq;
using ZLogger;

namespace UntamedMusicPlayer.Services;

/// <summary>
/// 最近听过的歌. 只留在本地, 不上传.
/// </summary>
public sealed partial class RecentPlayService : ObservableObject
{
    private const string _settingKey = "RecentPlaySongs";
    private const int _maxCount = 12;

    private static readonly ILogger _logger = LoggingService.CreateLogger<RecentPlayService>();

    private readonly ILocalSettingsService _localSettingsService =
        App.GetService<ILocalSettingsService>();

    private bool _loaded;

    public ObservableCollection<IBriefSongInfoBase> Songs { get; } = [];

    /// <summary>
    /// 一条记录就是一首歌的最小信息, 够重建列表和再播一次
    /// </summary>
    public sealed class RecentPlayRecord
    {
        public bool IsOnline { get; set; }
        public string Path { get; set; } = "";
        public string Title { get; set; } = "";
        public string Album { get; set; } = "";
        public string ArtistsStr { get; set; } = "";
        public long DurationTicks { get; set; }
        public byte SourceSlot { get; set; }
        public string AggregatorSongId { get; set; } = "";
        public string CoverUrl { get; set; } = "";
    }

    public async Task EnsureLoadedAsync()
    {
        if (_loaded)
        {
            return;
        }
        _loaded = true;
        try
        {
            var records = await _localSettingsService.ReadSettingAsync<List<RecentPlayRecord>>(
                _settingKey
            );
            if (records is null)
            {
                return;
            }
            foreach (var record in records)
            {
                var song = Rebuild(record);
                if (song is not null)
                {
                    Songs.Add(song);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.ZLogError(ex, $"读取最近听过失败");
        }
    }

    /// <summary>
    /// 记一首. 同一首会被提到最前面, 不会堆两遍.
    /// </summary>
    public void Record(IBriefSongInfoBase song)
    {
        var record = ToRecord(song);
        if (record is null)
        {
            return;
        }
        var exist = Songs.FirstOrDefault(item => IsSame(item, record));
        if (exist is not null)
        {
            Songs.Remove(exist);
        }
        Songs.Insert(0, song);
        while (Songs.Count > _maxCount)
        {
            Songs.RemoveAt(Songs.Count - 1);
        }
        _ = SaveAsync();
    }

    private static bool IsSame(IBriefSongInfoBase song, RecentPlayRecord record)
    {
        return song switch
        {
            BriefCloudOnlineSongInfo cloud => cloud.SourceSlot == record.SourceSlot
                && cloud.Title == record.Title
                && cloud.ArtistsStr == record.ArtistsStr,
            _ => song.Path == record.Path,
        };
    }

    private static RecentPlayRecord? ToRecord(IBriefSongInfoBase song)
    {
        return song switch
        {
            BriefCloudOnlineSongInfo cloud => new RecentPlayRecord
            {
                IsOnline = true,
                Title = cloud.Title,
                Album = cloud.Album,
                ArtistsStr = cloud.ArtistsStr,
                DurationTicks = cloud.Duration.Ticks,
                SourceSlot = cloud.SourceSlot,
                AggregatorSongId = cloud.AggregatorSongId,
                CoverUrl = cloud.AggregatorCoverUrl,
            },
            BriefLocalSongInfo local => new RecentPlayRecord
            {
                IsOnline = false,
                Path = local.Path,
                Title = local.Title,
                Album = local.Album,
                ArtistsStr = local.ArtistsStr,
                DurationTicks = local.Duration.Ticks,
            },
            _ => null,
        };
    }

    private static IBriefSongInfoBase? Rebuild(RecentPlayRecord record)
    {
        if (record.IsOnline)
        {
            return new BriefCloudOnlineSongInfo
            {
                SourceSlot = record.SourceSlot,
                AggregatorSongId = record.AggregatorSongId,
                AggregatorCoverUrl = record.CoverUrl,
                Title = record.Title,
                Album = record.Album,
                ArtistsStr = record.ArtistsStr,
                Duration = TimeSpan.FromTicks(record.DurationTicks),
                DurationStr = IBriefSongInfoBase.GetDurationStr(
                    TimeSpan.FromTicks(record.DurationTicks)
                ),
                // 直链会自动过期, 这里留空, 播的时候重新解析
                Path = "",
                IsPlayAvailable = true,
                ID = BriefCloudOnlineSongInfo.ParseId(record.AggregatorSongId),
            };
        }
        try
        {
            if (string.IsNullOrEmpty(record.Path) || !File.Exists(record.Path))
            {
                return null;
            }
            return new BriefLocalSongInfo(
                record.Path,
                System.IO.Path.GetDirectoryName(record.Path) ?? ""
            );
        }
        catch
        {
            return null;
        }
    }

    private async Task SaveAsync()
    {
        try
        {
            var records = Songs
                .Select(ToRecord)
                .AsValueEnumerable()
                .Where(item => item is not null)
                .ToList();
            await _localSettingsService.SaveSettingAsync(_settingKey, records);
        }
        catch (Exception ex)
        {
            _logger.ZLogError(ex, $"保存最近听过失败");
        }
    }
}
