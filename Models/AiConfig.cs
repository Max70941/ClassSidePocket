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
    /// 是否跟随 AIIsland 插件（旧字段，0.10.10.0 起由 <see cref="Backend"/> 统一表达，
    /// 该字段继续同步维护，保证回滚旧版本时设置不丢）。
    /// </summary>
    public bool FollowAiIsland { get; set; }

    /// <summary>
    /// AI 数据来源（0.10.10.0 新增）：自定义 API / 跟随 AIIsland 配置 / 直连 AIIsland 公开 API。
    /// </summary>
    public AiBackend Backend { get; set; } = AiBackend.Custom;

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
