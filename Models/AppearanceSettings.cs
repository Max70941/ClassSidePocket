namespace ClassSidePocket.Models;

/// <summary>
/// 侧边栏主题。
/// </summary>
public enum SidebarTheme
{
    /// <summary>黑色（深色）。</summary>
    Black,

    /// <summary>白色（浅色）。</summary>
    White,

    /// <summary>跟随系统。</summary>
    FollowSystem,

    /// <summary>跟随 ClassIsland 当前主题。</summary>
    FollowClassIsland,

    /// <summary>ClassIsland 深色：配色画刷直接取宿主 Fluent 主题，观感与主程序一致。</summary>
    IslandDark,

    /// <summary>ClassIsland 浅色：配色画刷直接取宿主 Fluent 主题，观感与主程序一致。</summary>
    IslandLight
}

/// <summary>
/// 界面外观设置：主题、磨砂玻璃、透明度、自定义背景、高分辨率适配。
/// </summary>
public class AppearanceSettings
{
    /// <summary>主题。</summary>
    public SidebarTheme Theme { get; set; } = SidebarTheme.FollowClassIsland;

    /// <summary>
    /// 是否启用磨砂玻璃（窗口亚克力背景）。
    /// 关闭后窗口背景完全由下方的颜色/背景图决定。
    /// </summary>
    public bool UseAcrylic { get; set; } = true;

    /// <summary>
    /// 背景磨砂程度，0-100。数值越大，自定义背景图越模糊，玻璃感越强。
    /// </summary>
    public double BlurAmount { get; set; } = 60;

    /// <summary>
    /// 窗口透明程度，0-100。0 = 完全不透明，100 = 只有文字和控件。
    /// </summary>
    public double Opacity { get; set; } = 75;

    /// <summary>
    /// 自定义背景图的路径，留空表示不使用背景图。
    /// </summary>
    public string BackgroundImagePath { get; set; } = "";

    /// <summary>
    /// 高分辨率适配：在 3840×2160 / 200% 这类屏幕上把界面整体放大 1.5 倍，
    /// 避免系统缩放没生效时界面元素过小。
    /// </summary>
    public bool HighDpiProfile { get; set; }
}
