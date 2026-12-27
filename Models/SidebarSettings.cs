using System.Collections.Generic;

namespace ClassSidePocket.Models;

/// <summary>
/// 侧边栏（独立盒子）的专属设置。
/// </summary>
/// <remarks>
/// 0.12.0.4：侧边栏从「普通模式的变体」升级成独立板块——它有自己的窗口、自己的层级、
/// 自己的上课行为，不再读主窗口的 <see cref="PocketSettings.DisplayMode"/> /
/// <see cref="PocketSettings.ClassBehavior"/>。宽度仍沿用 <see cref="PocketSettings.SidebarWidth"/>
/// （设置页滑条是唯一入口，避免两套宽度口径）。
/// </remarks>
public sealed class SidebarSettings
{
    /// <summary>上课行为：保持把手（默认）。</summary>
    public const int ClassKeepHandle = 0;

    /// <summary>上课行为：完全隐藏。</summary>
    public const int ClassHide = 1;

    /// <summary>上课行为：不受上课影响，照常展开。</summary>
    public const int ClassIgnore = 2;

    /// <summary>
    /// 上课时侧边栏的默认行为：0 = 保持把手（默认），1 = 完全隐藏，2 = 不受上课影响。
    /// 与主窗口的上课行为互不影响。
    /// </summary>
    public int ClassBehavior { get; set; } = ClassKeepHandle;

    /// <summary>指针离开后多久自动收回（毫秒）。</summary>
    public int AutoCloseDelayMs { get; set; } = 850;

    /// <summary>被其它窗口盖住时，鼠标碰到屏幕右缘是否临时浮到最上层。</summary>
    public bool RaiseOnEdgeHover { get; set; } = true;

    /// <summary>
    /// 层级：0 = A 桌面层（默认），1 = B 真壁纸层（预留，运行时按 A 处理），
    /// 2 = 普通层（不贴桌面、不置顶），3 = 始终置顶。
    /// </summary>
    public int LayerMode { get; set; }

    // ===== 0.12.0.5：专属设置（尺寸 / 层级 / 外观 / 启动台） =====

    /// <summary>侧边栏总开关。可与普通 / 卡包模式同时开启；窗口模式（多窗口）独占，开它就关侧边栏。</summary>
    public bool Enabled { get; set; }

    /// <summary>宽度（DIP，240~720）。</summary>
    public double Width { get; set; } = 340;

    /// <summary>是否撑满工作区高度（false = 用 <see cref="Height"/> 自定义高度）。</summary>
    public bool FillHeight { get; set; } = true;

    /// <summary>自定义高度（DIP，FillHeight = false 时生效）。</summary>
    public double Height { get; set; } = 720;

    /// <summary>上方留白（DIP）。</summary>
    public double TopMargin { get; set; } = 8;

    /// <summary>下方留白（DIP）。</summary>
    public double BottomMargin { get; set; } = 8;

    /// <summary>盒子圆角（DIP）。</summary>
    public double CornerRadius { get; set; } = 8;

    /// <summary>整体不透明度（20~100）。</summary>
    public double Opacity { get; set; } = 100;

    /// <summary>主题：-1 = 跟随主设置，0 = 浅色，1 = 深色，2 = 跟随系统。</summary>
    public int Theme { get; set; } = -1;

    /// <summary>字号缩放（0.8~1.4）。</summary>
    public double FontScale { get; set; } = 1.0;

    /// <summary>
    /// 是否启用磨砂玻璃（窗口亚克力背景）。与主窗口 / 卡片的设置互不影响。
    /// 关闭后盒子背景完全由颜色或自定义背景图决定。
    /// </summary>
    public bool UseAcrylic { get; set; } = true;

    /// <summary>背景图片模糊程度（0~100）。只作用于侧边栏自己的背景图。</summary>
    public double BlurAmount { get; set; } = 60;

    /// <summary>侧边栏自定义背景图路径，留空 = 不用背景图（与卡片的背景图各自一份）。</summary>
    public string BackgroundImagePath { get; set; } = "";

    /// <summary>底部视图：0 = 控制台（小按钮），1 = 启动台（简约模式，只启动程序）。</summary>
    public int BottomView { get; set; }

    /// <summary>启动项排列：0 = 大行列表（每行一个），1 = 图标网格，2 = 胶囊小按钮。</summary>
    public int LaunchLayout { get; set; }

    /// <summary>启动台底部是否显示工具条（时钟 / 分享 / 设置）。</summary>
    public bool ShowBottomBar { get; set; } = true;

    /// <summary>侧边栏里的卡片顺序（卡片 id）。空 = 用默认顺序。</summary>
    public List<string> CardOrder { get; set; } = new();

    /// <summary>展开显示的卡片（其余只留表头）。空 = 默认展开前两张。</summary>
    public List<string> ExpandedCards { get; set; } = new();

    /// <summary>
    /// 被表头「删除」拿掉并记住的卡片。其它呈现模式不受影响，
    /// 控制台可随时加回，「恢复默认布局」清空。
    /// </summary>
    public List<string> RemovedCards { get; set; } = new();
}
