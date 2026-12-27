namespace ClassSidePocket.Models;

/// <summary>
/// 侧边栏里哪些功能对用户开放。关掉的功能在模式下拉框里仍然可见，
/// 但会被锁住、无法选中，提示到插件设置里开启。
/// </summary>
public class FeatureSettings
{
    /// <summary>时间面板。</summary>
    public bool Clock { get; set; } = true;

    /// <summary>快捷方式。</summary>
    public bool Shortcuts { get; set; } = true;

    /// <summary>控制面板（ClassIsland 功能入口）。</summary>
    public bool Panel { get; set; } = true;

    /// <summary>AI 问答（尝鲜 demo），默认关闭。</summary>
    public bool Ai { get; set; }

    /// <summary>通知事项，默认关闭。</summary>
    public bool Notices { get; set; }

    /// <summary>课表（0.10-dev 新增），默认关闭。</summary>
    public bool Timetable { get; set; }

    /// <summary>值日生名单（DutyIsland 数据源，0.12.0.6 新增），默认关闭。</summary>
    public bool Duty { get; set; }
}
