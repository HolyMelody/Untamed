using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UntamedMusicPlayer.Contracts.Services;
using UntamedMusicPlayer.Helpers;
using UntamedMusicPlayer.Models;
using Windows.Storage;
using ZLogger;

namespace UntamedMusicPlayer.Services;

/// <summary>
/// 本地设置. 值统一按字符串存, 读写都不抛异常, 写盘串行化并原子替换,
/// 避免多个保存同时在写同一个文件导致的占用与崩溃.
/// </summary>
public sealed class LocalSettingsService : ILocalSettingsService
{
    private static readonly ILogger _logger = LoggingService.CreateLogger<LocalSettingsService>();

    private const string _defaultApplicationDataFolder = "UntamedMusicPlayer/ApplicationData";
    private const string _defaultLocalSettingsFile = "LocalSettings.json";

    private readonly LocalSettingsOptions _options;

    private readonly string _localApplicationData = Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData
    );
    private readonly string _applicationDataFolder;
    private readonly string _localsettingsFile;

    private Dictionary<string, string> _settings;

    /// <summary>
    /// 写盘串行锁, 避免并发写同一个文件
    /// </summary>
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private bool _isInitialized;

    public LocalSettingsService(IOptions<LocalSettingsOptions> options)
    {
        _options = options.Value;

        _applicationDataFolder = Path.Combine(
            _localApplicationData,
            _options.ApplicationDataFolder ?? _defaultApplicationDataFolder
        );
        _localsettingsFile = _options.LocalSettingsFile ?? _defaultLocalSettingsFile;

        _settings = [];
    }

    private async Task InitializeAsync()
    {
        if (_isInitialized)
        {
            return;
        }
        var path = Path.Combine(_applicationDataFolder, _localsettingsFile);
        if (File.Exists(path))
        {
            try
            {
                var json = File.ReadAllText(path);
                var loaded = await Json.ToObjectAsync<Dictionary<string, string>>(json);
                if (loaded is not null)
                {
                    _settings = loaded;
                }
            }
            catch (Exception ex)
            {
                // 文件坏了就当作空设置, 不让它把整个程序顶下来
                _logger.ZLogError(ex, $"读取本地设置失败, 已回落为空设置");
                _settings = [];
            }
        }

        _isInitialized = true;
    }

    public async Task<T?> ReadSettingAsync<T>(string key)
    {
        try
        {
            if (RuntimeHelper.IsMSIX)
            {
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out var obj))
                {
                    return await Json.ToObjectAsync<T>((string)obj);
                }
                return default;
            }

            await InitializeAsync();

            var text = _settings.GetValueOrDefault(key);
            if (string.IsNullOrEmpty(text))
            {
                return default;
            }
            return await Json.ToObjectAsync<T>(text);
        }
        catch (Exception ex)
        {
            _logger.ZLogError(ex, $"读取设置失败: {key}");
            return default;
        }
    }

    public async Task SaveSettingAsync<T>(string key, T? value)
    {
        if (value is null)
        {
            return;
        }
        try
        {
            var text = await Json.StringifyAsync(value);

            if (RuntimeHelper.IsMSIX)
            {
                ApplicationData.Current.LocalSettings.Values[key] = text;
                return;
            }

            await InitializeAsync();

            await _writeLock.WaitAsync();
            try
            {
                _settings[key] = text;
                var snapshot = await Json.StringifyAsync(_settings);
                await Task.Run(() => WriteSnapshot(snapshot));
            }
            finally
            {
                _writeLock.Release();
            }
        }
        catch (Exception ex)
        {
            _logger.ZLogError(ex, $"保存设置失败: {key}");
        }
    }

    /// <summary>
    /// 先写自己的临时文件再整体替换, 写到一半被杀也不会留下半个 JSON.
    /// 替换被占用时退避重试, 仍失败就记一笔, 不影响程序继续跑.
    /// </summary>
    private void WriteSnapshot(string content)
    {
        try
        {
            Directory.CreateDirectory(_applicationDataFolder);
            var path = Path.Combine(_applicationDataFolder, _localsettingsFile);
            var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, content, Encoding.UTF8);

            for (var attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    File.Move(tempPath, path, true);
                    return;
                }
                catch (IOException) when (attempt < 5)
                {
                    Thread.Sleep(60 * (attempt + 1));
                }
            }

            try
            {
                File.Delete(tempPath);
            }
            catch { }
            _logger.ZLogWarning($"替换本地设置文件失败, 本次改动未落盘");
        }
        catch (Exception ex)
        {
            _logger.ZLogError(ex, $"写入本地设置文件失败");
        }
    }
}
