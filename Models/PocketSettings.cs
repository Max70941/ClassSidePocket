using System.Collections.Generic;

namespace ClassSidePocket.Models;

public sealed record CardPlacement(int Left, int Top, double Width, double Height, bool Collapsed);

/// <summary>
/// ClassSidePocket 的持久化设置，保存在插件配置目录下的 Settings.json 中。
/// </summary>
/// <remarks>
/// 迁移注意（0.10-dev）：本类由 0.9.6 的 <c>SidebarSettings</c> 重命名而来，
/// <b>所有属性名必须与旧 JSON 键一致</b>——它们是反序列化契约，改名只能发生在
/// Migrations 里。新增字段只能追加（如 <see cref="PresentationModeKey"/>），
/// 并在 SettingsMigrator 里标注版本迁移逻辑。
/// </remarks>
public class PocketSettings
{
    /// <summary>
    /// 窗口左上角的屏幕 X 坐标（物理像素）。是否有效看 <see cref="HasSavedPosition"/>：
    /// 0.12.0.8 起负坐标是合法的（左侧 / 上方副屏），不再用 -1 当「未保存」哨兵。
    /// </summary>
    public int Left { get; set; } = -1;

    /// <summary>
    /// 窗口左上角的屏幕 Y 坐标（物理像素）。
    /// </summary>
    public int Top { get; set; } = -1;

    /// <summary>
    /// 是否已有有效的位置存档（0.12.0.8 新增，v12 迁移）。
    /// 旧版用 <c>Left &lt; 0 || Top &lt; 0</c> 判断未保存，把左侧 / 上方副屏的负坐标全判废了；
    /// 现在用独立标记，负坐标可正常恢复。
    /// </summary>
    public bool HasSavedPosition { get; set; }

    /// <summary>
    /// 窗口宽度（DIP）。
    /// </summary>
    public double Width { get; set; } = 320;

    /// <summary>
    /// 窗口高度（DIP）。
    /// </summary>
    public double Height { get; set; } = 460;

    /// <summary>
    /// 窗口层级：0 = 普通，1 = 置顶，2 = 置底（贴在桌面层，不遮挡其它窗口），
    /// 3 = 跟随主窗口（镜像 ClassIsland 的窗口层级设置）。
    /// 默认置底：班机大屏场景下压不住课件和主界面才是安全兜底。
    /// </summary>
    public int Layer { get; set; } = 2;

    /// <summary>
    /// 旧版的置顶开关，升级时迁移到 <see cref="Layer"/>。
    /// </summary>
    public bool IsTopmost { get; set; } = true;

    /// <summary>
    /// 收起后小方块 / 小图标的边长（DIP）。
    /// </summary>
    /// <summary>
    /// 收起态小方块边长（DIP）。<c>-1</c> = 跟随屏幕分辨率自动（62 DIP 基准按工作区高度等比缩放）。
    /// 0.12.0.2（BUGS-2026-12-12 #3）：固定 62 在 1080p 上合适，在 4K 一体机（100% 缩放）只占屏幕高度约 1/35。
    /// </summary>
    public double CollapsedSize { get; set; } = -1;

    /// <summary>
    /// 位置模式：0 = 自由（收起图标拖到哪，展开后窗口就锚在那附近），
    /// 1 = 磁吸右侧（窗口贴屏幕右缘，可用像素坐标微调）。
    /// </summary>
    public int PositionMode { get; set; }

    /// <summary>
    /// 磁吸右侧时距屏幕右边缘的距离（像素，正值往左移）。
    /// </summary>
    public int SnapOffsetX { get; set; }

    /// <summary>
    /// 磁吸右侧时窗口顶边的 Y 坐标（像素）。-1 表示沿用当前高度。
    /// </summary>
    public int SnapTop { get; set; } = -1;

    /// <summary>
    /// 最简大小模式：切到「时间 / 通知」时自动缩到 <see cref="CompactWidth"/> × <see cref="CompactHeight"/>，
    /// AI 问答和控制面板始终使用 <see cref="Width"/> × <see cref="Height"/>。
    /// </summary>
    public bool CompactMode { get; set; }

    /// <summary>
    /// 最简大小模式的窗口宽度（DIP）。
    /// </summary>
    public double CompactWidth { get; set; } = 240;

    /// <summary>
    /// 最简大小模式的窗口高度（DIP）。
    /// </summary>
    public double CompactHeight { get; set; } = 200;

    /// <summary>
    /// 配置文件版本，用来在升级时迁移旧字段。
    /// 新安装即为当前最新版（12），跳过全部历史迁移；从旧版导入的配置
    /// 由 SettingsMigrator 逐级升到 12。
    /// </summary>
    public int ConfigVersion { get; set; } = 12;

    /// <summary>
    /// 当前卡片：0 = 时间，1 = 快捷方式，2 = 控制面板，3 = AI 问答，4 = 通知事项。
    /// 与 0.9.6 的 Mode 编号完全一致，普通选择模式按它恢复上次选中的卡片。
    /// </summary>
    public int Mode { get; set; } = -1;

    /// <summary>
    /// 当前卡片 id（0.10-dev v8 新增）：普通选择模式按它恢复上次选中的卡片，
    /// 新卡片（如课表）没有旧 Mode 编号，只写这里。空 = 按 <see cref="Mode"/> 回退。
    /// </summary>
    public string CurrentCardKey { get; set; } = "";

    /// <summary>
    /// 课表卡片的显示设置（0.10-dev v8 新增）。
    /// </summary>
    public TimetableSettings Timetable { get; set; } = new();

    /// <summary>
    /// 值日生名单卡片的显示设置（0.12.0.6 新增）。
    /// </summary>
    public DutySettings Duty { get; set; } = new();

    /// <summary>
    /// 呈现模式 key：normal = 普通卡片选择（下拉框切换），swipe = 滑动切换卡片，
    /// multi = 独立窗口，sidebar = 右侧自动收起。
    /// </summary>
    public string PresentationModeKey { get; set; } = "normal";

    /// <summary>设置界面偏好，旧配置缺少此项时使用新版布局。</summary>
    public bool UseClassicSettings { get; set; }

    public Dictionary<string, CardPlacement> CardWindows { get; set; } = new();
    public double SidebarWidth { get; set; } = 340;

    /// <summary>
    /// 侧边栏（独立盒子）的专属设置（0.12.0.4）：上课行为、收回延迟、层级、卡片布局。
    /// 侧边栏不再读 <see cref="DisplayMode"/> / <see cref="ClassBehavior"/>。
    /// </summary>
    public SidebarSettings Sidebar { get; set; } = new();

    /// <summary>
    /// 滑动模式的层级渐变（0.10.4-dev 新增）：翻页时新卡带缩放（0.94 → 1.0）与
    /// 透明度（0.55 → 1.0）渐入，有"卡片从层级里浮出来"的层次感；关掉 = 只保留平移。
    /// </summary>
    public bool SwipeLayeredGradient { get; set; } = true;

    /// <summary>
    /// 显示策略：0 = 常显（不受主程序影响），1 = 跟随主界面显隐，2 = 自定义（上课行为见 <see cref="ClassBehavior"/>）。
    /// </summary>
    public int DisplayMode { get; set; } = 1;

    /// <summary>
    /// 「自定义」显示策略下的上课行为（0.10.9-dev 新增）：0 = 保持显示，
    /// 1 = 上课自动隐藏（0.10.8 及以前 DisplayMode=2 的原语义，默认值兼容老存档），
    /// 2 = 上课收到屏幕右缘（整窗滑出只留一条把手，悬停拉回）。
    /// </summary>
    public int ClassBehavior { get; set; } = 1;

    /// <summary>
    /// 锁定位置：开启后收起的小图标不可拖动，位置只由设置里的坐标决定。
    /// </summary>
    public bool LockPosition { get; set; }

    /// <summary>
    /// 托盘菜单入口（0.10.4-dev 新增；0.10.6-dev 改为注册进 ClassIsland 主托盘「更多选项」，
    /// 不再自建独立托盘图标）：显示 / 隐藏 / 退出（退出只关本次会话，ClassIsland 重启后恢复）。
    /// </summary>
    public bool TrayIconEnabled { get; set; } = true;

    /// <summary>
    /// OOBE 是否已经走过（0.10.5-dev 新增）。新装为 false：AppStarted 时先弹 OOBE
    /// 引导再开主窗；升级 / 导入的老用户在加载时置 true（不打扰，设置页可重走）。
    /// </summary>
    public bool OobeCompleted { get; set; }

    /// <summary>
    /// OOBE 选的档位 key（0.10.5-dev）：light / standard / full（launcher 为兼容 key，
    /// 当前解析为完整态近似）。空 = 未选档（走 OOBE 前的默认配置）。
    /// </summary>
    public string ProfileKey { get; set; } = "";

    /// <summary>
    /// 主窗显示时的渐显动画（0.10.5-dev 新增）：打开 / 隐藏后再显示时透明度 0 → 1。
    /// </summary>
    public bool EnableShowAnimation { get; set; } = true;

    /// <summary>
    /// 旧版「跟随主界面」开关（0.9.5 及以前）。仅在迁移到 <see cref="DisplayMode"/> 时读取，
    /// 迁移完成后的新值会写到 DisplayMode，这个字段不再被任何逻辑使用。
    /// </summary>
    public bool FollowMainWindow { get; set; } = true;

    /// <summary>
    /// 是否处于“收起成小按钮”的状态。
    /// </summary>
    public bool IsCollapsed { get; set; }

    /// <summary>
    /// 收起前记住的窗口尺寸，展开时还原。
    /// </summary>
    public double ExpandedWidth { get; set; } = 320;

    /// <summary>
    /// 收起前记住的窗口高度，展开时还原。
    /// </summary>
    public double ExpandedHeight { get; set; } = 460;

    /// <summary>
    /// 界面外观设置。
    /// </summary>
    public AppearanceSettings Appearance { get; set; } = new();

    /// <summary>
    /// 字体字号设置。
    /// </summary>
    public TypographySettings Typography { get; set; } = new();

    /// <summary>
    /// 时钟设置。
    /// </summary>
    public ClockSettings Clock { get; set; } = new();

    /// <summary>
    /// 快捷方式卡片里的条目列表。
    /// </summary>
    public List<ShortcutItem> Shortcuts { get; set; } = new();

    /// <summary>
    /// 控制面板卡片里的入口列表。为空时使用内置默认项。
    /// </summary>
    public List<PanelActionItem> PanelActions { get; set; } = new();

    /// <summary>
    /// 「通知事项」列表。
    /// </summary>
    public List<NoticeItem> Notices { get; set; } = new();

    /// <summary>
    /// 通知事项的显示设置。
    /// </summary>
    public NoticeSettings Notice { get; set; } = new();

    /// <summary>
    /// 下课提示设置。
    /// </summary>
    public ReminderSettings Reminder { get; set; } = new();

    /// <summary>
    /// AI 管理密码的加盐哈希，只保护 AI 问答设置（接口、Key、模型、提示词、限额、PIN）。
    /// 为空表示没有设密码；其它任何功能都不受这个字段影响。
    /// </summary>
    public string AdminPasswordHash { get; set; } = "";

    /// <summary>
    /// 侧边栏里开放哪些功能（卡片开关）。
    /// </summary>
    public FeatureSettings Features { get; set; } = new();

    /// <summary>
    /// AI 助手的连接配置。
    /// </summary>
    public AiConfig Ai { get; set; } = new();

    /// <summary>
    /// AI 助手的 token 用量记录。
    /// </summary>
    public AiUsage AiUsage { get; set; } = new();
}
