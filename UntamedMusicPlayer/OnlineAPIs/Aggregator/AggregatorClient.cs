using System.Net;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.Services;
using ZLogger;

namespace UntamedMusicPlayer.OnlineAPIs.Aggregator;

/// <summary>
/// 从聚合站点搜到的一首歌
/// </summary>
public sealed class AggregatorSong
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string CoverUrl { get; set; } = "";
    public string Url { get; set; } = "";
    public TimeSpan Duration { get; set; } = TimeSpan.Zero;
}

/// <summary>
/// 通用聚合音源客户端. 对外只依赖"基地址 + 可选 Cookie", 具体路径与字段靠探测与别名匹配兜住.
/// </summary>
public sealed class AggregatorClient
{
    private static readonly ILogger _logger = LoggingService.CreateLogger<AggregatorClient>();

    private static readonly HttpClient _http = new(
        new HttpClientHandler
        {
            AutomaticDecompression =
                DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            AllowAutoRedirect = true,
        }
    )
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    private static readonly string[] _searchPaths =
    [
        "music/search?keyword={0}&page={1}&limit={2}",
        "music/search?keywords={0}&page={1}&limit={2}",
        "api/search?keyword={0}&page={1}&limit={2}",
        "search?keyword={0}&page={1}&limit={2}",
    ];

    private static readonly string[] _urlPaths =
    [
        "music/url?id={0}",
        "music/url?id={0}&source=netease",
        "song/url?id={0}",
        "api/url?id={0}",
    ];

    /// <summary>
    /// 搜索歌曲. 返回空列表代表这个站点不认这套路径或没有结果.
    /// </summary>
    public async Task<List<AggregatorSong>> SearchAsync(
        string baseUrl,
        string cookie,
        string keyWords,
        int limit = 30,
        int page = 1
    )
    {
        var result = new List<AggregatorSong>();
        var encoded = Uri.EscapeDataString(keyWords);
        foreach (var pattern in _searchPaths)
        {
            var relative = string.Format(pattern, encoded, page, limit);
            var json = await GetStringAsync(baseUrl, cookie, relative);
            if (string.IsNullOrWhiteSpace(json))
            {
                continue;
            }
            try
            {
                var songs = ParseSongArray(json);
                if (songs.Count == 0)
                {
                    continue;
                }
                result.AddRange(songs);
                break;
            }
            catch (Exception ex)
            {
                _logger.ZLogInformation(ex, $"解析聚合音源搜索结果失败: {relative}");
            }
        }
        return result;
    }

    /// <summary>
    /// 取播放链接
    /// </summary>
    public async Task<string?> GetPlayUrlAsync(string baseUrl, string cookie, string id)
    {
        var encoded = Uri.EscapeDataString(id);
        foreach (var pattern in _urlPaths)
        {
            var relative = string.Format(pattern, encoded);
            var json = await GetStringAsync(baseUrl, cookie, relative);
            if (string.IsNullOrWhiteSpace(json))
            {
                continue;
            }
            try
            {
                using var document = JsonDocument.Parse(json);
                var url = FindPlayUrl(document.RootElement);
                if (!string.IsNullOrWhiteSpace(url))
                {
                    return url;
                }
            }
            catch (Exception ex)
            {
                _logger.ZLogInformation(ex, $"解析聚合音源播放链接失败: {relative}");
            }
        }
        return null;
    }

    /// <summary>
    /// 连接测试: 能搜到东西且能拿到链接才算可用.
    /// </summary>
    public async Task<SourceSlotState> ProbeAsync(string baseUrl, string cookie)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return SourceSlotState.Unconfigured;
        }
        var songs = await SearchAsync(baseUrl, cookie, "test", 5, 1);
        if (songs.Count == 0)
        {
            return SourceSlotState.Failed;
        }
        var candidate = songs.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.Url)) ?? songs[0];
        if (!string.IsNullOrWhiteSpace(candidate.Url))
        {
            return SourceSlotState.Ok;
        }
        var url = await GetPlayUrlAsync(baseUrl, cookie, candidate.Id);
        return string.IsNullOrWhiteSpace(url) ? SourceSlotState.SearchOnly : SourceSlotState.Ok;
    }

    private static async Task<string?> GetStringAsync(
        string baseUrl,
        string cookie,
        string relative
    )
    {
        try
        {
            var baseUri = Normalize(baseUrl);
            var uri = new Uri(baseUri, relative);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"
            );
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            if (!string.IsNullOrWhiteSpace(cookie))
            {
                request.Headers.TryAddWithoutValidation("Cookie", cookie.Trim());
            }
            using var response = await _http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            return await response.Content.ReadAsStringAsync();
        }
        catch (Exception ex)
        {
            _logger.ZLogInformation(ex, $"请求聚合音源失败: {relative}");
            return null;
        }
    }

    private static Uri Normalize(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (
            !trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        )
        {
            trimmed = "https://" + trimmed;
        }
        return new Uri(trimmed + "/");
    }

    /// <summary>
    /// 在一段任意结构的 JSON 里找到第一组"像歌曲列表"的数组
    /// </summary>
    private static List<AggregatorSong> ParseSongArray(string json)
    {
        using var document = JsonDocument.Parse(json);
        var array = FindSongArray(document.RootElement);
        if (array is null)
        {
            return [];
        }
        var songs = new List<AggregatorSong>();
        foreach (var element in array.Value.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var song = ParseSong(element);
            if (song is not null)
            {
                songs.Add(song);
            }
        }
        return songs;
    }

    private static JsonElement? FindSongArray(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Array:
                if (element.GetArrayLength() > 0)
                {
                    var first = element[0];
                    if (
                        first.ValueKind == JsonValueKind.Object
                        && (GetString(first, "id", "songid", "song_id", "rid") is not null)
                        && (GetString(first, "name", "title", "songname") is not null)
                    )
                    {
                        return element;
                    }
                }
                foreach (var child in element.EnumerateArray())
                {
                    var found = FindSongArray(child);
                    if (found is not null)
                    {
                        return found;
                    }
                }
                break;
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var found = FindSongArray(property.Value);
                    if (found is not null)
                    {
                        return found;
                    }
                }
                break;
        }
        return null;
    }

    private static AggregatorSong? ParseSong(JsonElement element)
    {
        var id = GetString(element, "id", "songid", "song_id", "songId", "rid");
        var title = GetString(element, "name", "title", "songname", "songName", "song");
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }
        return new AggregatorSong
        {
            Id = id ?? "",
            Title = title,
            Artist = GetArtist(element) ?? "",
            Album = GetString(element, "album", "albumname", "albumName", "al") ?? "",
            CoverUrl = GetString(element, "pic", "cover", "img", "albumPic", "picUrl") ?? "",
            Url = GetString(element, "url", "play_url", "playUrl", "src") ?? "",
            Duration = GetDuration(element),
        };
    }

    private static string? GetArtist(JsonElement element)
    {
        foreach (var name in new[] { "singer", "artist", "artists", "author" })
        {
            if (!element.TryGetProperty(name, out var value))
            {
                continue;
            }
            if (value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
            if (value.ValueKind == JsonValueKind.Array)
            {
                var names = new List<string>();
                foreach (var item in value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        names.Add(item.GetString() ?? "");
                    }
                    else if (item.ValueKind == JsonValueKind.Object)
                    {
                        var inner = GetString(item, "name", "artist", "title");
                        if (!string.IsNullOrWhiteSpace(inner))
                        {
                            names.Add(inner!);
                        }
                    }
                }
                if (names.Count > 0)
                {
                    return string.Join(", ", names.Distinct());
                }
            }
            if (value.ValueKind == JsonValueKind.Object)
            {
                var inner = GetString(value, "name", "title");
                if (!string.IsNullOrWhiteSpace(inner))
                {
                    return inner;
                }
            }
        }
        return null;
    }

    private static TimeSpan GetDuration(JsonElement element)
    {
        var raw = GetString(element, "duration", "interval", "dt", "time");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return TimeSpan.Zero;
        }
        if (TimeSpan.TryParse(raw, out var parsed))
        {
            return parsed;
        }
        if (double.TryParse(raw, out var number) && number > 0)
        {
            return number > 1000
                ? TimeSpan.FromMilliseconds(number)
                : TimeSpan.FromSeconds(number);
        }
        return TimeSpan.Zero;
    }

    private static string? FindPlayUrl(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var name in new[] { "url", "play_url", "playUrl", "src" })
                {
                    if (
                        element.TryGetProperty(name, out var value)
                        && value.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(value.GetString())
                    )
                    {
                        return value.GetString();
                    }
                }
                foreach (var property in element.EnumerateObject())
                {
                    var found = FindPlayUrl(property.Value);
                    if (found is not null)
                    {
                        return found;
                    }
                }
                break;
            case JsonValueKind.Array:
                foreach (var child in element.EnumerateArray())
                {
                    var found = FindPlayUrl(child);
                    if (found is not null)
                    {
                        return found;
                    }
                }
                break;
        }
        return null;
    }

    /// <summary>
    /// 忽略大小写的取字段
    /// </summary>
    private static string? GetString(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        foreach (var name in names)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                switch (property.Value.ValueKind)
                {
                    case JsonValueKind.String:
                        var text = property.Value.GetString();
                        return string.IsNullOrWhiteSpace(text) ? null : text;
                    case JsonValueKind.Number:
                        return property.Value.GetRawText();
                }
            }
        }
        return null;
    }
}
