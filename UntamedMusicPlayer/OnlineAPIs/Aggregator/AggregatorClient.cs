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
    public string Platform { get; set; } = "";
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

    /// <summary>
    /// 系统代理偶尔会在握手阶段断流, 留一条直连的路兜底
    /// </summary>
    private static readonly HttpClient _httpDirect = new(
        new HttpClientHandler
        {
            AutomaticDecompression =
                DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            AllowAutoRedirect = true,
            UseProxy = false,
        }
    )
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    private static readonly string[] _searchPaths =
    [
        "api/music/search?q={0}&limit={2}",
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
        int page = 1,
        string userName = "",
        string token = ""
    )
    {
        if (IsSubsonic(userName, token))
        {
            return await SearchSubsonicAsync(baseUrl, userName, token, keyWords, limit);
        }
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
    /// 取播放链接. id 可能带着 "平台|歌曲id" 的前缀, 有前缀时优先走解析接口.
    /// </summary>
    public async Task<string?> GetPlayUrlAsync(
        string baseUrl,
        string cookie,
        string id,
        string title = "",
        string artist = "",
        string album = "",
        string cover = "",
        string userName = "",
        string token = ""
    )
    {
        var platform = "";
        var songId = id;
        var separator = id.IndexOf('|');
        if (separator > 0)
        {
            platform = id[..separator];
            songId = id[(separator + 1)..];
        }
        if (
            !string.IsNullOrWhiteSpace(platform)
            && (platform == "subsonic" || IsSubsonic(userName, token))
        )
        {
            await AudioQualityService.EnsureLoadedAsync();
            return BuildSubsonicUrl(
                baseUrl,
                userName,
                token,
                "rest/stream.view",
                $"id={Uri.EscapeDataString(songId)}{AudioQualityService.StreamSuffix}"
            );
        }
        if (!string.IsNullOrWhiteSpace(platform))
        {
            var resolved = await ResolveViaApiAsync(
                baseUrl,
                cookie,
                platform,
                songId,
                title,
                artist,
                album,
                cover
            );
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                return resolved;
            }
        }

        var encoded = Uri.EscapeDataString(songId);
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
    /// 部分站点 (如自建聚合站) 用 POST /api/music/resolve 换取直链, 字段固定.
    /// </summary>
    private async Task<string?> ResolveViaApiAsync(
        string baseUrl,
        string cookie,
        string platform,
        string songId,
        string title,
        string artist,
        string album,
        string cover
    )
    {
        try
        {
            var uri = new Uri(Normalize(baseUrl), "api/music/resolve");
            var payload = new System.Text.Json.Nodes.JsonObject
            {
                ["platform"] = platform,
                ["song_id"] = songId,
                ["media_mid"] = "",
                ["quality"] = "exhigh",
                ["format"] = "mp3",
                ["title"] = string.IsNullOrWhiteSpace(title) ? "audio" : title,
                ["author"] = artist,
                ["album"] = album,
                ["cover"] = cover,
                ["lyrics"] = "",
                ["name_fmt"] = "",
                ["for_play"] = true,
                ["prefetch"] = false,
                ["force_refresh"] = false,
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = new StringContent(
                    payload.ToJsonString(),
                    System.Text.Encoding.UTF8,
                    "application/json"
                ),
            };
            request.Headers.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"
            );
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            if (!string.IsNullOrWhiteSpace(cookie))
            {
                request.Headers.TryAddWithoutValidation("Cookie", cookie.Trim());
            }
            using var response = await _http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                _logger.ZLogInformation($"解析接口返回 {response.StatusCode}: {songId}");
                return null;
            }
            var body = await response.Content.ReadAsStringAsync();
            using var document = JsonDocument.Parse(body);
            return FindPlayUrl(document.RootElement);
        }
        catch (Exception ex)
        {
            _logger.ZLogInformation(ex, $"调用解析接口失败: {songId}");
            return null;
        }
    }

    /// <summary>
    /// 连接测试: 能搜到东西且能拿到链接才算可用.
    /// </summary>
    public async Task<SourceSlotState> ProbeAsync(
        string baseUrl,
        string cookie,
        string userName = "",
        string token = ""
    )
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return SourceSlotState.Unconfigured;
        }
        var songs = await SearchAsync(baseUrl, cookie, "晴天", 5, 1, userName, token);
        if (songs.Count == 0)
        {
            songs = await SearchAsync(baseUrl, cookie, "test", 5, 1, userName, token);
        }
        if (songs.Count == 0)
        {
            return SourceSlotState.Failed;
        }
        var candidate = songs.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.Url)) ?? songs[0];
        if (!string.IsNullOrWhiteSpace(candidate.Url))
        {
            return SourceSlotState.Ok;
        }
        var url = await GetPlayUrlAsync(
            baseUrl,
            cookie,
            candidate.Id,
            candidate.Title,
            candidate.Artist,
            candidate.Album,
            candidate.CoverUrl,
            userName,
            token
        );
        return string.IsNullOrWhiteSpace(url) ? SourceSlotState.SearchOnly : SourceSlotState.Ok;
    }

    /// <summary>
    /// 用户名 + Token 都填了, 说明这是一台 OpenSubsonic 服务器.
    /// </summary>
    private static bool IsSubsonic(string userName, string token)
    {
        return !string.IsNullOrWhiteSpace(userName) && !string.IsNullOrWhiteSpace(token);
    }

    private static string BuildSubsonicUrl(
        string baseUrl,
        string userName,
        string token,
        string path,
        string extraQuery
    )
    {
        var query =
            $"u={Uri.EscapeDataString(userName.Trim())}"
            + $"&p={Uri.EscapeDataString(token.Trim())}"
            + "&v=1.16.1&c=Sampan&f=json";
        if (!string.IsNullOrWhiteSpace(extraQuery))
        {
            query += "&" + extraQuery;
        }
        return new Uri(Normalize(baseUrl), $"{path}?{query}").AbsoluteUri;
    }

    private async Task<List<AggregatorSong>> SearchSubsonicAsync(
        string baseUrl,
        string userName,
        string token,
        string keyWords,
        int limit
    )
    {
        var extra =
            $"query={Uri.EscapeDataString(keyWords)}&songCount={limit}&artistCount=0&albumCount=0";
        var url = BuildSubsonicUrl(baseUrl, userName, token, "rest/search3.view", extra);
        var json = await GetStringUriAsync(new Uri(url), "");
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }
        var songs = new List<AggregatorSong>();
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("subsonic-response", out var response))
            {
                return [];
            }
            if (
                response.TryGetProperty("status", out var status)
                && status.ValueKind == JsonValueKind.String
                && status.GetString() != "ok"
            )
            {
                return [];
            }
            if (!response.TryGetProperty("searchResult3", out var result))
            {
                return [];
            }
            if (!result.TryGetProperty("song", out var array) || array.ValueKind != JsonValueKind.Array)
            {
                return [];
            }
            foreach (var element in array.EnumerateArray())
            {
                var id = GetString(element, "id");
                var title = GetString(element, "title", "name");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
                {
                    continue;
                }
                var coverArt = GetString(element, "coverArt");
                songs.Add(
                    new AggregatorSong
                    {
                        Id = $"subsonic|{id}",
                        Platform = "subsonic",
                        Title = title,
                        Artist = GetString(element, "artist") ?? "",
                        Album = GetString(element, "album") ?? "",
                        CoverUrl = string.IsNullOrWhiteSpace(coverArt)
                            ? ""
                            : BuildSubsonicUrl(
                                baseUrl,
                                userName,
                                token,
                                "rest/getCoverArt.view",
                                $"id={Uri.EscapeDataString(coverArt)}&size=300"
                            ),
                        Duration = GetSubsonicDuration(element),
                    }
                );
            }
        }
        catch (Exception ex)
        {
            _logger.ZLogInformation(ex, $"解析 Subsonic 搜索结果失败: {baseUrl}");
        }
        return songs;
    }

    private static TimeSpan GetSubsonicDuration(JsonElement element)
    {
        if (!element.TryGetProperty("duration", out var value))
        {
            return TimeSpan.Zero;
        }
        return value.ValueKind switch
        {
            JsonValueKind.Number => TimeSpan.FromSeconds(value.GetDouble()),
            JsonValueKind.String when int.TryParse(value.GetString(), out var seconds) =>
                TimeSpan.FromSeconds(seconds),
            _ => TimeSpan.Zero,
        };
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
            return await GetStringUriAsync(uri, cookie);
        }
        catch (Exception ex)
        {
            _logger.ZLogInformation(ex, $"请求聚合音源失败: {relative}");
            return null;
        }
    }

    private static async Task<string?> GetStringUriAsync(Uri uri, string cookie)
    {
        // 先走系统代理, 握手失败就直连再试一次, 两个都失败才算真失败
        foreach (var client in new[] { _http, _httpDirect, _httpDirect })
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.TryAddWithoutValidation(
                    "User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"
                );
                request.Headers.TryAddWithoutValidation(
                    "Accept",
                    "application/json, text/plain, */*"
                );
                if (!string.IsNullOrWhiteSpace(cookie))
                {
                    request.Headers.TryAddWithoutValidation("Cookie", cookie.Trim());
                }
                using var response = await client.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }
                return await response.Content.ReadAsStringAsync();
            }
            catch (Exception ex)
            {
                _logger.ZLogInformation(ex, $"请求音源失败: {uri}");
                await Task.Delay(250);
            }
        }
        return null;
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
        // 各聚合站不同平台的解析成功率差异很大，把能出真音频的平台排到前面
        return songs.OrderBy(song => PlatformRank(song.Platform)).ToList();
    }

    private static int PlatformRank(string platform)
    {
        var name = platform.Trim().ToLowerInvariant();
        if (name is "neteasemusic" or "netease" or "163")
        {
            return 0;
        }
        if (name is "kugou" or "kg")
        {
            return 1;
        }
        if (name is "qqmusic" or "qq")
        {
            return 2;
        }
        return 3;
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
        var platform = GetString(element, "platform", "source", "site") ?? "";
        return new AggregatorSong
        {
            Id = string.IsNullOrWhiteSpace(platform)
                ? (id ?? "")
                : $"{platform}|{id}",
            Platform = platform,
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
