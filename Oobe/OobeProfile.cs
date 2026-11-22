using ClassSidePocket.Models;

namespace ClassSidePocket.Oobe;

/// <summary>
/// OOBE 选档结果。
/// </summary>
public enum OobeProfile
{
    /// <summary>轻量态：通知 / 时间 / 控制面板，置底不抢眼，上课自动隐藏。</summary>
    Light = 0,

    /// <summary>标准态：轻量态 + 课表卡，跟随主界面显隐。</summary>
    Standard = 1,

    /// <summary>完整态：全部卡片（含 AI），OOBE 里走 AI 设置引导。</summary>
    Full = 2
}

/// <summary>
/// OOBE 档位预设（0.10.5-dev 新增）：key 字符串与 <see cref="PocketSettings.ProfileKey"/>
/// 对应，<see cref="Apply"/> 只写「档位语义」字段（卡片开关 / 层级 / 显示策略 / 呈现模式），
/// 不动位置、尺寸、通知列表等用户数据——重选档不会抹掉用户的东西。
/// </summary>
public static class OobeProfiles
{
    public const string LightKey = "light";
    public const string StandardKey = "standard";
    public const string FullKey = "full";

    /// <summary>
    /// 兼容 key：极早期版本写入过 launcher，统一按完整态解析，
    /// 老配置里存了这个值不需要迁移。
    /// </summary>
    public const string ReservedLauncherKey = "launcher";

    public static string KeyOf(OobeProfile profile) => profile switch
    {
        OobeProfile.Light => LightKey,
        OobeProfile.Standard => StandardKey,
        _ => FullKey
    };

    /// <summary>
    /// 解析 key。非法值返回 false 且归到完整态（兜底）；兼容 launcher key 按完整态处理。
    /// </summary>
    public static bool TryParse(string? key, out OobeProfile profile)
    {
        switch (key)
        {
            case LightKey:
                profile = OobeProfile.Light;
                return true;
            case StandardKey:
                profile = OobeProfile.Standard;
                return true;
            case FullKey:
            case ReservedLauncherKey:
                profile = OobeProfile.Full;
                return true;
            default:
                profile = OobeProfile.Full;
                return false;
        }
    }

    /// <summary>
    /// 把档位预设套到设置上。幂等：同一档重复应用结果一致。
    /// </summary>
    public static void Apply(OobeProfile profile, PocketSettings s)
    {
        switch (profile)
        {
            case OobeProfile.Light:
                s.Features.Clock = true;
                s.Features.Notices = true;
                s.Features.Panel = true;
                s.Features.Shortcuts = false;
                s.Features.Ai = false;
                s.Features.Timetable = false;
                s.Layer = 2;         // 置底：贴桌面层，不抢焦点
                s.DisplayMode = 2;   // 上课时自动隐藏
                s.PresentationModeKey = "normal";
                s.CompactMode = true;
                break;

            case OobeProfile.Standard:
                s.Features.Clock = true;
                s.Features.Notices = true;
                s.Features.Panel = true;
                s.Features.Timetable = true;
                s.Features.Shortcuts = false;
                s.Features.Ai = false;
                s.Layer = 2;
                s.DisplayMode = 1;   // 跟随主界面显隐
                s.PresentationModeKey = "normal";
                s.CompactMode = true;
                break;

            default:
                // 完整态：全部卡开启。AI 的接口 / Key 在 OOBE 的 AI 设置步填写，
                // 没填也有未配置提示，不影响先逛逛。
                s.Features.Clock = true;
                s.Features.Notices = true;
                s.Features.Panel = true;
                s.Features.Timetable = true;
                s.Features.Shortcuts = true;
                s.Features.Ai = true;
                s.Layer = 1;         // 置顶（完整态玩家常用形态）
                s.DisplayMode = 0;   // 常显
                s.PresentationModeKey = "swipe"; // 0.10.5 最完整的呈现模式：翻页按钮 + 层级渐变
                s.SwipeLayeredGradient = true;
                s.CompactMode = true;
                break;
        }
    }
}
