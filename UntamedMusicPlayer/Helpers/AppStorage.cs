using System;
using System.IO;
using UntamedMusicPlayer.Helpers;
using Windows.Storage;

namespace UntamedMusicPlayer.Helpers;

/// <summary>
/// 应用数据目录的统一入口. 打包运行时用 ms-appdata, 直接跑 exe 时退回到 %LOCALAPPDATA%,
/// 避免 unpackaged 场景下 ApplicationData.Current 抛 0x80073D54.
/// </summary>
public static class AppStorage
{
    private const string _rootFolder = "UntamedMusicPlayer";

    public static bool IsPackaged => RuntimeHelper.IsMSIX;

    public static string RootPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            _rootFolder
        );

    public static string ApplicationDataPath => Path.Combine(RootPath, "ApplicationData");

    public static string Combine(params string[] parts)
    {
        var segments = new string[parts.Length + 1];
        segments[0] = RootPath;
        Array.Copy(parts, 0, segments, 1, parts.Length);
        return Path.Combine(segments);
    }

    /// <summary>
    /// 取根目录下的一个子文件夹, 不存在就建
    /// </summary>
    public static async Task<StorageFolder> GetOrCreateFolderAsync(string name)
    {
        var path = Path.Combine(RootPath, name);
        Directory.CreateDirectory(path);
        return await StorageFolder.GetFolderFromPathAsync(path);
    }

    /// <summary>
    /// 取根目录下的一个已有子文件夹, 不存在返回 null
    /// </summary>
    public static async Task<StorageFolder?> TryGetFolderAsync(string name)
    {
        var path = Path.Combine(RootPath, name);
        if (!Directory.Exists(path))
        {
            return null;
        }
        return await StorageFolder.GetFolderFromPathAsync(path);
    }

    public static string GetFolderPath(string name) => Path.Combine(RootPath, name);

    /// <summary>
    /// 清空根目录内容, 但保留目录本身
    /// </summary>
    public static void Clear()
    {
        if (!Directory.Exists(RootPath))
        {
            return;
        }
        foreach (var item in Directory.GetFileSystemEntries(RootPath))
        {
            try
            {
                if (Directory.Exists(item))
                {
                    Directory.Delete(item, true);
                }
                else
                {
                    File.Delete(item);
                }
            }
            catch (Exception)
            {
                // 单个文件被占用不应中断清理
            }
        }
    }
}
