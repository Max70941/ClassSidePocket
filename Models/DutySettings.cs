namespace ClassSidePocket.Models;

/// <summary>
/// 值日生名单卡片（DutyIsland 数据源）的显示设置。
/// </summary>
public class DutySettings
{
    /// <summary>
    /// 显示模式：0 = 标准（岗位列表，一行岗位 + 值日生），
    /// 1 = 极简（紧凑单列，最简大小模式一并收窄），
    /// 2 = 完整（标准 + 明天预览 + 未排班岗位灰显）。
    /// </summary>
    public int DisplayMode { get; set; }
}
