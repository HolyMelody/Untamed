using UntamedMusicPlayer.Contracts.Services;

namespace UntamedMusicPlayer.Services;

/// <summary>
/// 在线音质偏好: 0 = 优先无损(原始码流), 1 = 兼容 192kbps, 2 = 省流量 128kbps.
/// 只对走 OpenSubsonic stream.view 的音源生效, 服务端负责转码.
/// </summary>
public static class AudioQualityService
{
    private const string _settingKey = "PreferredQuality";

    private static bool _loaded;
    private static int _level;

    public static int Level => _level;

    public static string Label => _level switch
    {
        1 => "192k",
        2 => "128k",
        _ => "无损",
    };

    /// <summary>
    /// 拼在 stream.view 后面的查询片段, 无损时为空
    /// </summary>
    public static string StreamSuffix => _level switch
    {
        1 => "&format=mp3&maxBitRate=192",
        2 => "&format=mp3&maxBitRate=128",
        _ => "",
    };

    public static async Task EnsureLoadedAsync()
    {
        if (_loaded)
        {
            return;
        }
        _loaded = true;
        try
        {
            var settings = App.GetService<ILocalSettingsService>();
            var stored = await settings.ReadSettingAsync<string>(_settingKey);
            _level = int.TryParse(stored, out var value) && value is >= 0 and <= 2 ? value : 0;
        }
        catch
        {
            _level = 0;
        }
    }

    public static async Task SetLevelAsync(int level)
    {
        _level = level is >= 0 and <= 2 ? level : 0;
        _loaded = true;
        try
        {
            var settings = App.GetService<ILocalSettingsService>();
            await settings.SaveSettingAsync(_settingKey, _level.ToString());
        }
        catch
        {
            // 设置写盘失败不影响当前会话内的音质选择
        }
    }
}
