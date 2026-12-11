using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.Services;

namespace UntamedMusicPlayer.ViewModels;

public sealed partial class SourceSettingsViewModel : ObservableObject
{
    private readonly SourceSlotService _service = App.GetService<SourceSlotService>();

    public ObservableCollection<SourceSlotConfig> Slots { get; } = [];

    public async void LoadAsync()
    {
        await _service.EnsureLoadedAsync();
        Reload();
    }

    /// <summary>
    /// 重新灌一遍列表, 让卡片上的状态与提示刷新
    /// </summary>
    public void Reload()
    {
        Slots.Clear();
        foreach (var slot in _service.Slots)
        {
            // 第 0 位是内置网易云, 只读, 不放出来给用户改
            if (slot.Index == 0)
            {
                continue;
            }
            Slots.Add(slot);
        }
    }

    public async Task TestAsync(byte index)
    {
        await _service.SaveAsync();
        await _service.TestAsync(index);
        Reload();
        Data.SearchPage?.ApplySourceSlotsAsync();
    }

    public async Task ClearAsync(byte index)
    {
        var slot = _service.Get(index);
        slot.Name = "";
        slot.BaseUrl = "";
        slot.Cookie = "";
        slot.UserName = "";
        slot.Token = "";
        slot.State = SourceSlotState.Unconfigured;
        await _service.SaveAsync();
        Reload();
        Data.SearchPage?.ApplySourceSlotsAsync();
    }

    public async Task SaveAsync()
    {
        await _service.SaveAsync();
        Reload();
        Data.SearchPage?.ApplySourceSlotsAsync();
    }
}
