using System.Text.Json.Serialization;

namespace ClassSidePocket.Models;

/// <summary>
/// AI 的数据来源（0.10.10.0 起的三轨接入）。
/// </summary>
public enum AiBackend
{
    /// <summary>自定义 API：直接请求下面填写的接口地址（OpenAI 兼容格式）。</summary>
    Custom = 0,

    /// <summary>跟随 AIIsland 配置：实时读取 AIIsland 的 aisettings.json，用它的地址 / Key / 模型。</summary>
    FollowConfig = 1,

    /// <summary>
    /// 直连 AIIsland 公开 API：通过 IAIIslandApi 走 AIIsland 自己的 AI 通道，
    /// 由 AIIsland 管理 Key、模型、搜索等能力（需要 AIIsland 1.9.0.0+ 且已启用）。
    /// </summary>
    AiIslandApi = 2
}

/// <summary>
/// AI 问答的解锁方式。
/// </summary>
public enum AiUnlockMode
{
    /// <summary>不锁，切到 AI 问答就能直接用。</summary>
    None = 0,

    /// <summary>用管理密码解锁（和插件设置的管理密码是同一个）。</summary>
    SameAsAdmin = 1,

    /// <summary>用一个单独设置的六位 PIN 解锁。</summary>
    CustomPin = 2
}

/// <summary>
/// 兼容 OpenAI Chat Completions 格式的 AI 连接配置。
/// </summary>
public class AiConfig
{
    /// <summary>完整的对话接口地址，例如 https://api.deepseek.com/chat/completions。</summary>
    public string Endpoint { get; set; } = "https://api.deepseek.com/chat/completions";

    public string ApiKey { get; set; } = "";

    public string Model { get; set; } = "deepseek-chat";

    /// <summary>系统提示词。</summary>
    public string SystemPrompt { get; set; } = "你是挂在 ClassIsland 桌面侧边栏里的学习助手，回答要简短、直接、口语化。";

    /// <summary>
    /// AI 回复的 Markdown 渲染开关（0.10.6-dev）：开启时按轻量 Markdown 显示
    /// （加粗 / 斜体 / 行内代码 / 标题 / 列表 / 代码块），关闭时回复保持普通文本原样。
    /// </summary>
    public bool RenderMarkdown { get; set; } = true;

    /// <summary>
    /// AI 卡字号缩放（0.12.0.2，BUGS-2026-12-12 #5）：两张 AI 卡的字号乘以该系数，
    /// 范围 0.85~1.35，默认 1.0（= 窗口级字号原值）。只影响 AI 卡——时间 / 通知 / 课表卡
    /// 走窗口级字号，不受牵连；PockAi 放大态会再 ×1.1。
    /// </summary>
    public double FontScale { get; set; } = 1.0;

    /// <summary>
    /// 是否跟随 AIIsland 插件（旧字段，0.10.10.0 起由 <see cref="Backend"/> 统一表达，
    /// 该字段继续同步维护，保证回滚旧版本时设置不丢）。
    /// </summary>
    public bool FollowAiIsland { get; set; }

    /// <summary>
    /// AI 数据来源（0.10.10.0 新增）：自定义 API / 跟随 AIIsland 配置 / 直连 AIIsland 公开 API。
    /// </summary>
    public AiBackend Backend { get; set; } = AiBackend.Custom;

    /// <summary>直连普通问答的联网偏好，空值沿用 AIIsland 设置。</summary>
    public bool? AllowWebSearch { get; set; }

    /// <summary>
    /// 启动时检测 AIIsland（只读版本号与安装状态，不做任何其它操作）。默认开启。
    /// </summary>
    public bool DetectAiIslandOnStartup { get; set; } = true;

    /// <summary>
    /// 生效的数据来源：兼容老配置——旧版勾了「跟随 AIIsland」但新字段还是默认值时，按跟随配置处理。
    /// </summary>
    [JsonIgnore]
    public AiBackend EffectiveBackend =>
        Backend == AiBackend.Custom && FollowAiIsland ? AiBackend.FollowConfig : Backend;

    /// <summary>单日 token 上限，0 表示不限制。</summary>
    public int DailyTokenLimit { get; set; } = 20000;

    /// <summary>每月 token 上限，0 表示不限制。</summary>
    public int MonthlyTokenLimit { get; set; } = 300000;

    /// <summary>
    /// 旧版的「AI 设置密码」，升级后迁移到 <see cref="PocketSettings.AdminPasswordHash"/>。
    /// 仅为兼容旧配置保留，新代码不再写入。
    /// </summary>
    public string PasswordHash { get; set; } = "";

    /// <summary>
    /// AI 问答的解锁方式。
    /// </summary>
    public AiUnlockMode UnlockMode { get; set; } = AiUnlockMode.None;

    /// <summary>
    /// <see cref="AiUnlockMode.CustomPin"/> 时使用的六位 PIN 哈希。
    /// </summary>
    public string QuestionPinHash { get; set; } = "";

    /// <summary>
    /// 解锁后多少分钟内有效，到点自动重新上锁。0 表示本次运行内一直有效。
    /// </summary>
    public int UnlockMinutes { get; set; } = 10;

    /// <summary>
    /// PockAi 问答的设置（0.11.0.0-dev.1）：隐藏卡的开关、放大比例、输入区按钮开关。
    /// </summary>
    public PockAiSettings PockAi { get; set; } = new();
}

/// <summary>
/// PockAi 问答（0.11.0.0-dev.1）：AIIsland 2.0+ 深度联动的第二种 AI 卡片形态。
/// </summary>
/// <remarks>
/// 设计约束：这是「隐藏卡」——默认不存在于卡片菜单。三个条件同时满足才会替换传统
/// AI 问答卡：① AIIsland ≥ 2.0.0.0；② 下面的 <see cref="Enabled"/> 打开；
/// ③ AI 数据源 = 直连 AIIsland 公开 API。仅满足 ①② 时菜单里可见但锁住（提示切数据源）。
/// </remarks>
public class PockAiSettings
{
    /// <summary>只影响当前插件发起的 Agent 任务，空值跟随助手。</summary>
    public string? ReasoningLevel { get; set; }
    public string? ChatEffort { get; set; }

    /// <summary>
    /// 是否启用 PockAi 问答（设置里的切换开关）。默认关闭 = 菜单里只有传统 AI 问答卡。
    /// AIIsland 版本低于 2.0.0.0 时该开关不可用。
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// 放大比例：点卡片上的放大按钮时，窗口宽高各乘这个倍数。默认 1.5，允许 1.2 ~ 2.5。
    /// </summary>
    public double ExpandScale { get; set; } = 1.5;

    /// <summary>
    /// 输入框左侧显示「截屏识别」按钮（默认开）。
    /// </summary>
    public bool ShowScreenshotButton { get; set; } = true;

    /// <summary>
    /// 输入框左侧显示麦克风按钮（默认关：教室麦克风敏感，按需开启；0.11.0.1 起可用，需 AIIsland 2.1.0-alpha.10+）。
    /// </summary>
    public bool ShowVoiceButton { get; set; }

    /// <summary>
    /// 输入框左侧显示 Agent 按钮（0.11.0.2-dev1，默认开）：点按切换「任务交给岛上助手执行」模式。
    /// 增强接口不可用（AIIsland &lt; 2.1.0-alpha.10）时点击会给出提示，不会被静默隐藏。
    /// </summary>
    public bool ShowAgentButton { get; set; } = true;

    /// <summary>
    /// 允许把文件拖进对话区上传（默认开）。
    /// </summary>
    public bool EnableDropFiles { get; set; } = true;

    /// <summary>
    /// 允许 PockAi 在信息不足时用选项追问（0.11.0.3-dev1，默认开）。
    /// 只作用于普通问答：模型按约定输出 &lt;ask&gt; 块，卡片渲染成选项；
    /// Agent 审批不受这个开关影响（它本来就只能去岛上确认）。
    /// </summary>
    public bool EnableAskUser { get; set; } = true;
}

/// <summary>
/// AI 的 token 用量。"日"和"月"跨期后会自动归零。
/// </summary>
public class AiUsage
{
    /// <summary>记录所属日期，格式 yyyy-MM-dd。</summary>
    public string Day { get; set; } = "";

    public int DayTokens { get; set; }

    /// <summary>记录所属月份，格式 yyyy-MM。</summary>
    public string Month { get; set; } = "";

    public int MonthTokens { get; set; }
}
