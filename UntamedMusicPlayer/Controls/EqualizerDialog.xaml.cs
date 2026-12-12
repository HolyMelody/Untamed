using System.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using UntamedMusicPlayer.Messages;
using UntamedMusicPlayer.Models;
using UntamedMusicPlayer.Services;

namespace UntamedMusicPlayer.Controls;

/// <summary>
/// 五段均衡器：开关 + 五个纵向滑杆 + 几组预设，改完立刻作用到引擎
/// </summary>
public sealed partial class EqualizerDialog
    : ContentDialog,
        INotifyPropertyChanged,
        IRecipient<ThemeChangeMessage>
{
    /// <summary>
    /// 预设顺序与名称，和 Settings.EqualizerPreset 对应；0 号是平直
    /// 多出来的"自定义"由用户自己拖动产生
    /// </summary>
    private static readonly (string Name, double[] Gains)[] _presets =
    [
        ("平直", [0, 0, 0, 0, 0]),
        ("流行", [2, 1, 0, 2, 1]),
        ("人声", [-1, 0, 3, 2, 0]),
        ("低音", [4, 3, 0, -1, 0]),
        ("古典", [1, 1, 2, 1, 1]),
    ];

    private bool _isLoading;
    private bool _isDirty;

    public bool IsEqualizerOn
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged(nameof(IsEqualizerOn));
            Settings.IsEqualizerOn = value;
            Apply();
        }
    } = Settings.IsEqualizerOn;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public EqualizerDialog()
    {
        StrongReferenceMessenger.Default.Register(this);
        RequestedTheme = ThemeSelectorService.IsDarkTheme ? ElementTheme.Dark : ElementTheme.Light;
        InitializeComponent();
        LoadFromSettings();
    }

    private void LoadFromSettings()
    {
        _isLoading = true;
        var bands = Settings.EqualizerBands;
        Band1.Value = bands[0];
        Band2.Value = bands[1];
        Band3.Value = bands[2];
        Band4.Value = bands[3];
        Band5.Value = bands[4];

        foreach (var (name, _) in _presets)
        {
            PresetBox.Items.Add(name);
        }
        PresetBox.Items.Add("自定义");
        UpdateValues();
        _isLoading = false;

        var index = Math.Clamp(Settings.EqualizerPreset, 0, _presets.Length);
        var current = CurrentBands();
        // 存的预设和实际增益对不上时，老老实实显示"自定义"
        if (index < _presets.Length && !Matches(current, _presets[index].Gains))
        {
            index = _presets.Length;
        }
        PresetBox.SelectedIndex = index;
    }

    private double[] CurrentBands() =>
        [Band1.Value, Band2.Value, Band3.Value, Band4.Value, Band5.Value];

    private static bool Matches(double[] a, double[] b)
    {
        for (var i = 0; i < a.Length; i++)
        {
            if (Math.Abs(a[i] - b[i]) > 0.01)
            {
                return false;
            }
        }
        return true;
    }

    private void UpdateValues()
    {
        Value1.Text = Format(Band1.Value);
        Value2.Text = Format(Band2.Value);
        Value3.Text = Format(Band3.Value);
        Value4.Text = Format(Band4.Value);
        Value5.Text = Format(Band5.Value);
    }

    private static string Format(double value) =>
        value > 0 ? $"+{value:0}" : $"{value:0}";

    private void Band_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }
        UpdateValues();
        _isDirty = true;
        // 拖了滑杆就不再认原预设，除非正好又对上
        var current = CurrentBands();
        var index = _presets.Length;
        for (var i = 0; i < _presets.Length; i++)
        {
            if (Matches(current, _presets[i].Gains))
            {
                index = i;
                break;
            }
        }
        _isLoading = true;
        PresetBox.SelectedIndex = index;
        _isLoading = false;
        Settings.EqualizerPreset = index;
        Apply();
    }

    private void Preset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }
        var index = PresetBox.SelectedIndex;
        if (index < 0 || index >= _presets.Length)
        {
            return;
        }
        _isLoading = true;
        var gains = _presets[index].Gains;
        Band1.Value = gains[0];
        Band2.Value = gains[1];
        Band3.Value = gains[2];
        Band4.Value = gains[3];
        Band5.Value = gains[4];
        UpdateValues();
        _isLoading = false;
        Settings.EqualizerPreset = index;
        Apply();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _isLoading = true;
        Band1.Value = 0;
        Band2.Value = 0;
        Band3.Value = 0;
        Band4.Value = 0;
        Band5.Value = 0;
        UpdateValues();
        PresetBox.SelectedIndex = 0;
        _isLoading = false;
        Settings.EqualizerPreset = 0;
        Apply();
    }

    /// <summary>
    /// 写回设置并推到引擎。原生那边挂了锁，UI 线程直接调也安全
    /// </summary>
    private void Apply()
    {
        Settings.EqualizerBands = CurrentBands();
        Data.MusicPlayer.RefreshEqualizer();
        _isDirty = false;
    }

    public void Receive(ThemeChangeMessage message)
    {
        RequestedTheme = message.IsDarkTheme ? ElementTheme.Dark : ElementTheme.Light;
    }

    private new void CloseButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        StrongReferenceMessenger.Default.Unregister<ThemeChangeMessage>(this);
        if (_isDirty)
        {
            Apply();
        }
    }
}
