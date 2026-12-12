using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using UntamedMusicPlayer.Contracts.Models;

namespace UntamedMusicPlayer.Services;

/// <summary>
/// 歌词兜底: 本地读同名 .lrc, 在线按歌名+歌手去网易云拿 LRC.
/// 拿到就写回 CurrentSong.Lyric, 让现有歌词页与桌面歌词都能直接复用.
/// </summary>
public static class LyricFetcher
{
    private static readonly HttpClient _http = CreateClient();
    private static readonly ConcurrentDictionary<string, string> _cache = new();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36"
        );
        client.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://music.163.com/");
        return client;
    }

    /// <summary>
    /// 统一的取词入口: 先看本地同名 .lrc, 再按在线歌曲去搜
    /// </summary>
    public static async Task<string> FetchAsync(IDetailedSongInfoBase song)
    {
        var lyric = await FetchForSongAsync(
            song.Title ?? "",
            song.ArtistsStr ?? "",
            song.Duration,
            song.Path ?? ""
        );
        return lyric;
    }

    public static async Task<string> FetchForSongAsync(
        string title,
        string artist,
        TimeSpan duration,
        string localPath
    )
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return "";
        }
        var key = $"{title}|{artist}|{(int)duration.TotalSeconds}";
        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }
        var text = ReadLocalLrc(localPath);
        if (string.IsNullOrWhiteSpace(text))
        {
            text = await FetchFromNeteaseAsync(title, artist, duration);
        }
        _cache[key] = text;
        return text;
    }

    /// <summary>
    /// 本地音乐旁的同名 .lrc
    /// </summary>
    public static string ReadLocalLrc(string musicPath)
    {
        if (string.IsNullOrWhiteSpace(musicPath))
        {
            return "";
        }
        try
        {
            var candidate = Path.ChangeExtension(musicPath, ".lrc");
            if (!File.Exists(candidate))
            {
                return "";
            }
            return File.ReadAllText(candidate);
        }
        catch
        {
            return "";
        }
    }

    private static async Task<string> FetchFromNeteaseAsync(
        string title,
        string artist,
        TimeSpan duration
    )
    {
        try
        {
            var query = Uri.EscapeDataString($"{title} {artist}".Trim());
            var searchUrl =
                $"https://music.163.com/api/search/get/web?s={query}&type=1&limit=8&offset=0";
            using var searchDoc = JsonDocument.Parse(await _http.GetStringAsync(searchUrl));
            var songs = searchDoc.RootElement
                .GetProperty("result")
                .GetProperty("songs");

            long bestId = 0;
            var bestScore = double.MaxValue;
            foreach (var item in songs.EnumerateArray())
            {
                var id = item.GetProperty("id").GetInt64();
                var name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var ms = item.TryGetProperty("duration", out var d) ? d.GetInt64() : 0;
                var diff = Math.Abs(ms / 1000.0 - duration.TotalSeconds);
                var score = diff + (name.Contains(title, StringComparison.Ordinal) ? 0 : 30);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestId = id;
                }
            }
            if (bestId == 0)
            {
                return "";
            }

            var lyricUrl =
                $"https://music.163.com/api/song/lyric?id={bestId}&lv=1&kv=1&tv=-1";
            using var lyricDoc = JsonDocument.Parse(await _http.GetStringAsync(lyricUrl));
            var text = lyricDoc.RootElement.TryGetProperty("lrc", out var lrc)
                ? (lrc.TryGetProperty("lyric", out var value) ? value.GetString() ?? "" : "")
                : "";
            return text;
        }
        catch (Exception ex)
        {
            return "";
        }
    }
}
