using UntamedMusicPlayer.Contracts.Services;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.OnlineAPIs.Aggregator;

namespace UntamedMusicPlayer.Services;

/// <summary>
/// 六个音源槽位的配置中心. 槽位 0 固定为内置网易云, 1-5 由用户填写.
/// </summary>
public sealed class SourceSlotService
{
    public const byte SlotCount = 6;
    private const string _settingKey = "OnlineSourceSlots";
    private const string _defaultNeteaseName = "网易云";

    /// <summary>
    /// 第二个位置默认就指向 dl.74520.xyz 的 OpenSubsonic 接口, 免得每次重装或重置后又得重新填地址和用户名
    /// </summary>
    private const string _seedName = "DL 无损";
    private const string _seedBaseUrl = "https://dl.74520.xyz/";
    private const string _seedUserName = "HolyMelody";

    private readonly ILocalSettingsService _settings;
    private readonly AggregatorClient _client;

    private bool _isLoaded;

    public List<SourceSlotConfig> Slots { get; private set; } = [];

    public event Action? Changed;

    public SourceSlotService(ILocalSettingsService settings, AggregatorClient client)
    {
        _settings = settings;
        _client = client;
    }

    public async Task EnsureLoadedAsync()
    {
        if (_isLoaded)
        {
            return;
        }
        _isLoaded = true;
        var stored = await _settings.ReadSettingAsync<List<SourceSlotConfig>>(_settingKey);
        Slots = Normalize(stored);
        // 启动时把"填了但没测过"的位置自己测一遍, 免得每次都要手动点
        _ = Task.Run(ProbeUnprobedAsync);
    }

    private async Task ProbeUnprobedAsync()
    {
        var changed = false;
        foreach (
            var slot in Slots.Where(t =>
                t.Index > 0 && t.IsConfigured && t.State == SourceSlotState.Unprobed
            )
        )
        {
            slot.State = await _client.ProbeAsync(
                slot.BaseUrl,
                slot.Cookie,
                slot.UserName,
                slot.Token
            );
            changed = true;
        }
        if (changed)
        {
            await _settings.SaveSettingAsync(_settingKey, Slots);
            Changed?.Invoke();
        }
    }

    private static List<SourceSlotConfig> Normalize(List<SourceSlotConfig>? stored)
    {
        var result = new List<SourceSlotConfig>();
        for (byte i = 0; i < SlotCount; i++)
        {
            var existing = stored?.FirstOrDefault(t => t.Index == i);
            if (i == 0)
            {
                result.Add(
                    new SourceSlotConfig
                    {
                        Index = 0,
                        Name = _defaultNeteaseName,
                        IsEnabled = true,
                        State = SourceSlotState.Ok,
                    }
                );
                continue;
            }
            if (existing is null)
            {
                result.Add(
                    i == 1
                        ? new SourceSlotConfig
                        {
                            Index = i,
                            Name = _seedName,
                            BaseUrl = _seedBaseUrl,
                            UserName = _seedUserName,
                            IsEnabled = true,
                            State = SourceSlotState.Unprobed,
                        }
                        : new SourceSlotConfig { Index = i }
                );
                continue;
            }
            existing.Index = i;
            existing.Name = string.IsNullOrWhiteSpace(existing.Name)
                ? $"音源{i}"
                : existing.Name.Trim();
            existing.BaseUrl = (existing.BaseUrl ?? "").Trim();
            existing.Cookie ??= "";
            existing.UserName = (existing.UserName ?? "").Trim();
            existing.Token = (existing.Token ?? "").Trim();
            existing.State = existing.IsConfigured
                ? SourceSlotState.Unprobed
                : SourceSlotState.Unconfigured;
            result.Add(existing);
        }
        return result;
    }

    public async Task SaveAsync()
    {
        await EnsureLoadedAsync();
        await _settings.SaveSettingAsync(_settingKey, Slots);
        Changed?.Invoke();
    }

    public SourceSlotConfig Get(byte index)
    {
        return Slots.FirstOrDefault(t => t.Index == index) ?? new SourceSlotConfig { Index = index };
    }

    /// <summary>
    /// 这个槽位是否可用作搜索来源
    /// </summary>
    public bool IsAvailable(byte index)
    {
        if (index == 0 || index == MergedSlotIndex)
        {
            // 综合位置里至少有内置网易云，永远可用
            return true;
        }
        var slot = Slots.FirstOrDefault(t => t.Index == index);
        return slot is { IsEnabled: true, IsConfigured: true };
    }

    /// <summary>
    /// "综合"这个位置：内置网易云 + 所有填了地址的音源合成一张结果表
    /// </summary>
    public const byte MergedSlotIndex = 6;

    /// <summary>
    /// 综合搜索时要问哪些槽位（0 为内置网易云，其余为配好的自定义音源）
    /// </summary>
    public List<SourceSlotConfig> GetSearchableSlots()
    {
        return [.. Slots.Where(t => t.Index == 0 || IsAvailable(t.Index))];
    }

    /// <summary>
    /// 首页那排按钮的文案与可见性
    /// </summary>
    public (string Name, bool Visible) GetButtonState(byte index)
    {
        var slot = Slots.FirstOrDefault(t => t.Index == index);
        if (slot is null)
        {
            return ("", false);
        }
        if (index == 0)
        {
            return (_defaultNeteaseName, true);
        }
        if (!slot.IsConfigured)
        {
            return ("", false);
        }
        var name = string.IsNullOrWhiteSpace(slot.Name) ? $"音源{index}" : slot.Name;
        return (name, true);
    }

    public async Task<SourceSlotState> TestAsync(byte index)
    {
        await EnsureLoadedAsync();
        var slot = Get(index);
        if (index == 0)
        {
            slot.State = SourceSlotState.Ok;
            Changed?.Invoke();
            return slot.State;
        }
        if (!slot.IsConfigured)
        {
            slot.State = SourceSlotState.Unconfigured;
            Changed?.Invoke();
            return slot.State;
        }
        slot.State = await _client.ProbeAsync(
            slot.BaseUrl,
            slot.Cookie,
            slot.UserName,
            slot.Token
        );
        await SaveAsync();
        return slot.State;
    }
}
