namespace UntamedMusicPlayer.Models;

/// <summary>
/// 槽位卡片上的小圆点与状态色
/// </summary>
public static class SourceSlotVisuals
{
    public static Microsoft.UI.Xaml.Media.SolidColorBrush BrushFor(SourceSlotState state) =>
        new(
            state switch
            {
                SourceSlotState.Ok => Windows.UI.Color.FromArgb(255, 76, 194, 130),
                SourceSlotState.SearchOnly => Windows.UI.Color.FromArgb(255, 208, 168, 74),
                SourceSlotState.Failed => Windows.UI.Color.FromArgb(255, 216, 96, 96),
                _ => Windows.UI.Color.FromArgb(255, 138, 138, 148),
            }
        );
}

/// <summary>
/// 音源槽位状态
/// </summary>
public enum SourceSlotState
{
    /// <summary>
    /// 未配置
    /// </summary>
    Unconfigured = 0,

    /// <summary>
    /// 已配置但未测试
    /// </summary>
    Unprobed = 1,

    /// <summary>
    /// 可用
    /// </summary>
    Ok = 2,

    /// <summary>
    /// 连不上
    /// </summary>
    Failed = 3,

    /// <summary>
    /// 只能搜索, 取不到播放链接
    /// </summary>
    SearchOnly = 4,
}

/// <summary>
/// 一个音源槽位的配置. 第 0 号槽位固定为内置网易云, 不参与编辑.
/// </summary>
public sealed class SourceSlotConfig
{
    /// <summary>
    /// 槽位序号, 0-5. 0 为内置网易云
    /// </summary>
    public byte Index { get; set; }

    /// <summary>
    /// 显示名称
    /// </summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// 服务地址
    /// </summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>
    /// 该音源专用的 Cookie, 可为空
    /// </summary>
    public string Cookie { get; set; } = "";

    /// <summary>
    /// OpenSubsonic 用户名, 与 Token 一起填时走 Subsonic 接口
    /// </summary>
    public string UserName { get; set; } = "";

    /// <summary>
    /// OpenSubsonic 专属 Token, 就是站点给的 sub_ 开头那串
    /// </summary>
    public string Token { get; set; } = "";

    /// <summary>
    /// 是否按 Subsonic 协议访问
    /// </summary>
    public bool IsSubsonic =>
        !string.IsNullOrWhiteSpace(UserName) && !string.IsNullOrWhiteSpace(Token);

    /// <summary>
    /// 是否启用
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// 最近一次测试结果
    /// </summary>
    public SourceSlotState State { get; set; } = SourceSlotState.Unconfigured;

    /// <summary>
    /// 是否已经填了地址
    /// </summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(BaseUrl);

    /// <summary>
    /// 状态文案
    /// </summary>
    public string StateText =>
        State switch
        {
            SourceSlotState.Ok => "可用",
            SourceSlotState.Failed => "连不上",
            SourceSlotState.SearchOnly => "仅可搜索",
            SourceSlotState.Unprobed => "未测试",
            _ => "未配置",
        };

    /// <summary>
    /// 卡片标题
    /// </summary>
    public string SlotTitle => Index == 0 ? "内置 · 网易云" : $"位置 {Index + 1}";

    /// <summary>
    /// 卡片副标题: 没填地址时给个提示
    /// </summary>
    public string HintText =>
        !IsConfigured
            ? "没填地址就是空位，首页不会显示"
            : State == SourceSlotState.Ok
                ? (IsSubsonic ? "已连通，走 Subsonic 协议" : "已连通")
                : State == SourceSlotState.SearchOnly
                    ? "能搜到，但取不到播放链接"
                    : State == SourceSlotState.Failed
                        ? "连不上，检查地址或需要 Cookie"
                        : "填好地址后点一下测试";

    public SourceSlotConfig Clone() => new()
    {
        Index = Index,
        Name = Name,
        BaseUrl = BaseUrl,
        Cookie = Cookie,
        UserName = UserName,
        Token = Token,
        IsEnabled = IsEnabled,
        State = State,
    };
}
