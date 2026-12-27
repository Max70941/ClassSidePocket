using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClassIsland.Core;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;

namespace ClassSidePocket.Services.Ai;

/// <summary>
/// AIIsland 的可用性等级（0.10.10.0）。
/// </summary>
public enum AiIslandLevel
{
    /// <summary>还没有检测过。</summary>
    Unknown = 0,

    /// <summary>没有安装（或插件目录里找不到）。</summary>
    NotInstalled = 1,

    /// <summary>装了，但版本低于第一个开放公开 API 的 1.9.0.0。</summary>
    TooOld = 2,

    /// <summary>1.9.0.0 ≤ v &lt; 2.0.0.0：走 1.9 基础接口。</summary>
    Basic = 3,

    /// <summary>≥ 2.0.0.0：可使用 PockAi，具体能力由接口探测决定。</summary>
    Deep = 4
}

/// <summary>
/// 一次 AIIsland 检测的结果。纯数据，可安全地在 UI 与测试之间传递。
/// </summary>
public sealed record AiIslandStatus(
    AiIslandLevel Level,
    string VersionText,
    bool Installed,
    bool Enabled,
    bool ServiceAvailable)
{
    public static readonly AiIslandStatus Unknown = new(AiIslandLevel.Unknown, "", false, false, false);

    /// <summary>版本是否满足接入要求（1.9.0.0+）。</summary>
    public bool Usable => Level is AiIslandLevel.Basic or AiIslandLevel.Deep;

    /// <summary>设置页 / 卡片状态行上显示的一句话。</summary>
    public string Summary => Level switch
    {
        AiIslandLevel.Unknown => "尚未检测",
        AiIslandLevel.NotInstalled => "未检测到 AIIsland（未安装）",
        AiIslandLevel.TooOld => $"版本过低 · {VersionText}（需 1.9.0.0+）",
        AiIslandLevel.Basic => $"已安装 · v{VersionText} · 基础接口（1.9）",
        AiIslandLevel.Deep => $"已安装 · v{VersionText} · 支持 PockAi",
        _ => "未知"
    };
}

/// <summary>
/// 一次语音识别的结果（0.11.0.1-dev.1）。成功时 <see cref="Text"/> 有值，失败时 <see cref="Error"/> 是可读原因。
/// </summary>
public sealed record AiSpeechResult(bool Success, string Text, string Error);

/// <summary>
/// 语音识别进度：模型准备 / 识别中 / 等待 AIIsland 授权。<see cref="Progress"/> 有值时为 0~1。
/// </summary>
public sealed record AiSpeechProgress(string Message, double? Progress, bool WaitingForAuthorization);

/// <summary>
/// 一次 Agent 进度事件（0.11.0.2-dev1）。<see cref="Kind"/> 与增强接口的
/// <c>AIIslandAgentUpdateKind</c> 同名：AnswerSnapshot / ToolStarted / RuntimeSetup /
/// WaitingForApproval / ApprovalResolved / ReasoningDelta / ToolFinished / ContextUpdate。
/// </summary>
public sealed record AiAgentUpdate(
    string Kind,
    string Text = "",
    string? ToolName = null,
    string? ToolCallId = null,
    string? ToolTarget = null,
    string? ToolOutcome = null,
    string? ApprovalSource = null,
    AiAgentQuestion? Question = null,
    string? CompactionStatus = null,
    int ContextCompactions = 0);

public sealed record AiAgentQuestion(Guid Id, string Text, string NextStep, IReadOnlyList<string> Options);

/// <summary>
/// 一次 Agent 任务的最终结果（0.11.0.2-dev1）。
/// <see cref="Status"/> 与增强接口的 <c>AIIslandAgentStatus</c> 同名。
/// </summary>
public sealed record AiAgentReply(
    bool Success,
    string Status,
    string Content,
    string Reasoning,
    string ToolLog,
    IReadOnlyList<string> SavedFiles,
    string Error);

/// <summary>
/// 与 AIIsland（qbw101/AIIsland）的只读探测与公开 API 调用桥（0.10.10.0）。
/// </summary>
/// <remarks>
/// 设计约束：
/// <list type="bullet">
/// <item><b>只读检测</b>：只读取插件清单与版本号，绝不修改 AIIsland 的任何配置或状态。</item>
/// <item><b>零编译依赖</b>：不引用 AIIsland 的程序集，全部通过反射调用——AIIsland 未安装 /
/// 未启用 / 版本变化时 CSP 照常运行，不会因为类型加载失败而崩。</item>
/// <item>按已安装版本探测流式问答和 Agent 交互接口，保留早期版本的单次问答。</item>
/// </list>
/// </remarks>
public static partial class AiIslandBridge
{
    /// <summary>AIIsland 的插件 ID（manifest.yml 的 id 字段）。</summary>
    public const string PluginId = "ClassIsland.AISmartClass";

    /// <summary>第一个开放公开 API 的版本。</summary>
    public static readonly Version MinimumVersion = new(1, 9, 0, 0);

    /// <summary>PockAi 的最低版本。</summary>
    public static readonly Version DeepVersion = new(2, 0, 0, 0);

    private const string ApiTypeName = "ClassIsland.AISmartClass.PublicApi.IAIIslandApi";
    private const string ChatOptionsTypeName = "ClassIsland.AISmartClass.PublicApi.AIIslandChatOptions";

    /// <summary>增强接口（internal，运行时反射可及）：2.1.0-alpha.10 起注册。</summary>
    private const string EnhancedApiTypeName = "ClassIsland.AISmartClass.EnhancedApi.IAIIslandEnhancedApi";

    /// <summary>AIIsland 设置页的 URI（ClassIsland 应用设置里的页面 ID）。</summary>
    public const string SettingsUri = "classisland://app/settings/aisettings.aisettingspage";

    /// <summary>最近一次检测结果。未检测过时是 <see cref="AiIslandStatus.Unknown"/>。</summary>
    public static AiIslandStatus Current { get; private set; } = AiIslandStatus.Unknown;

    /// <summary>检测结果更新后触发（UI 线程外也可能触发，订阅方自行切线程）。</summary>
    public static event Action? Changed;

    /// <summary>
    /// 重新检测 AIIsland（只读），并广播结果。
    /// </summary>
    public static AiIslandStatus Refresh()
    {
        Current = Probe();
        Changed?.Invoke();
        return Current;
    }

    /// <summary>
    /// 纯函数：把版本字符串分级。解析失败按「未知」处理（不误判为可用）。
    /// </summary>
    public static AiIslandLevel ClassifyVersion(string? versionText)
    {
        if (!TryParseVersion(versionText, out var version))
        {
            return AiIslandLevel.Unknown;
        }

        if (version >= DeepVersion)
        {
            return AiIslandLevel.Deep;
        }

        if (version >= MinimumVersion)
        {
            return AiIslandLevel.Basic;
        }

        return AiIslandLevel.TooOld;
    }

    /// <summary>
    /// 执行一次检测：先看已加载插件（启用中），再扫插件目录（已安装但未启用）。
    /// </summary>
    public static AiIslandStatus Probe()
    {
        var installed = false;
        var enabled = false;
        string? versionText = null;

        // 1) 已加载 = 已启用。Manifest 是 ClassIsland 解析好的，版本最可信。
        try
        {
            foreach (var info in IPluginService.LoadedPlugins)
            {
                if (!string.Equals(info.Manifest.Id, PluginId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                installed = true;
                enabled = true;
                versionText = info.Manifest.Version;
                break;
            }
        }
        catch
        {
            // 不在 ClassIsland 里（例如无头测试）时跳过
        }

        // 2) 已安装但没启用：LoadedPlugins 里不会出现，去插件目录读 manifest.yml。
        if (!installed)
        {
            foreach (var dir in EnumeratePluginDirectories())
            {
                try
                {
                    var manifest = Path.Combine(dir, "manifest.yml");
                    if (!File.Exists(manifest))
                    {
                        continue;
                    }

                    var (id, version) = ReadManifestBasics(manifest);
                    if (!string.Equals(id, PluginId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    installed = true;
                    versionText = version;
                    break;
                }
                catch
                {
                    // 单个目录读失败不影响其它目录
                }
            }
        }

        if (!installed)
        {
            return new AiIslandStatus(AiIslandLevel.NotInstalled, "", false, false, false);
        }

        var level = ClassifyVersion(versionText);
        var serviceAvailable = level is AiIslandLevel.Basic or AiIslandLevel.Deep && TryGetApiService(out _);
        return new AiIslandStatus(level, versionText ?? "?", true, enabled, serviceAvailable);
    }

    /// <summary>按当前版本构造单次问答选项，保留未指定的 AIIsland 默认设置。</summary>
    private static object? ChatOptions(Type api, bool? search, string? effort)
    {
        var type = api.Assembly.GetType(ChatOptionsTypeName);
        if (type?.GetConstructor(Type.EmptyTypes) == null) return null;
        var options = Activator.CreateInstance(type);
        type.GetProperty("Description")?.SetValue(options, "ClassSidePocket 桌面卡片问答");
        if (search.HasValue) type.GetProperty("EnableWebSearch")?.SetValue(options, search.Value);
        if (effort is "Off" or "Auto" or "Low" or "Medium" or "High")
        {
            type.GetProperty("EnableDeepThinking")?.SetValue(options, effort != "Off");
            var prop = type.GetProperty("ThinkingEffort");
            if (prop != null && effort != "Off")
            {
                var target = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
                if (target.IsEnum && target.GetField(effort)?.GetValue(null) is { } level) prop.SetValue(options, level);
            }
        }
        return options;
    }

    public static async Task<string> ChatAsync(
        string systemPrompt,
        string userMessage,
        CancellationToken cancellationToken = default, bool? search = null, string? effort = null)
    {
        var apiType = FindApiType()
            ?? throw new InvalidOperationException(
                "AIIsland 的公开接口未找到：请确认 AIIsland 已安装并启用（需要 1.9.0.0 及以上）。");

        if (!TryGetApiService(out var service) || service is null)
        {
            throw new InvalidOperationException(
                "AIIsland 公开接口不可用：插件已安装但没有注册 AI 服务，请重启 ClassIsland 后再试。");
        }

        var optionsType = apiType.Assembly.GetType(ChatOptionsTypeName, throwOnError: false);
        var method = optionsType is null
            ? apiType.GetMethods().FirstOrDefault(m => m.Name == "ChatAsync" && m.GetParameters().Length == 4)
            : apiType.GetMethod("ChatAsync", new[] { typeof(string), typeof(string), optionsType, typeof(CancellationToken) });

        if (method is null)
        {
            throw new InvalidOperationException("AIIsland 的问答接口版本不匹配（找不到 ChatAsync），请升级或反馈。");
        }

        object? taskObject;
        try
        {
            taskObject = method.Invoke(service, new object?[] { systemPrompt, userMessage, ChatOptions(apiType, search, effort), cancellationToken });
        }
        catch (TargetInvocationException ex)
        {
            var inner = ex.InnerException ?? ex;
            throw new InvalidOperationException($"调用 AIIsland 失败（{inner.GetType().Name}）：{inner.Message}", inner);
        }

        if (taskObject is not Task task)
        {
            throw new InvalidOperationException("AIIsland 的问答接口返回了意外的结果类型。");
        }

        await task.ConfigureAwait(true);

        var result = task.GetType().GetProperty("Result")?.GetValue(task);
        if (result is null)
        {
            throw new InvalidOperationException("AIIsland 没有返回问答结果。");
        }

        var resultType = result.GetType();
        var success = resultType.GetProperty("Success")?.GetValue(result) is bool b && b;
        var content = resultType.GetProperty("Content")?.GetValue(result) as string ?? "";
        var error = resultType.GetProperty("Error")?.GetValue(result) as string;

        if (!success)
        {
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(error) ? "AIIsland 返回失败（没有附带原因）。" : $"AIIsland 返回失败：{error}");
        }

        return content;
    }

    /// <summary>
    /// 通过 AIIsland 公开 API 完成一次流式问答（0.11.0.0-dev.1）。
    /// 方法不存在（2.0.0.0 正式版）时返回 null，由调用方降级为一次性问答。
    /// </summary>
    /// <param name="sink">(累计正文, 累计思考过程, 阶段状态)。在 AIIsland 的回调线程上执行，处理方自行切 UI 线程。</param>
    public static async Task<AiReply?> TryChatStreamAsync(
        string systemPrompt,
        string userMessage,
        Action<string, string, string> sink,
        CancellationToken cancellationToken = default,
        byte[]? image = null, string? mime = null, bool? search = null, string? effort = null)
    {
        var apiType = FindApiType();
        if (apiType is null || !TryGetApiService(out var service) || service is null)
        {
            return null;
        }

        var method = apiType.GetMethods().FirstOrDefault(m =>
            m.Name == (image is null ? "ChatStreamAsync" : "ChatWithImageStreamAsync") &&
            m.GetParameters().Length == (image is null ? 5 : 7) &&
            (image is null || m.GetParameters()[3].ParameterType == typeof(byte[])) &&
            m.GetParameters()[0].ParameterType == typeof(string) &&
            m.GetParameters()[1].ParameterType == typeof(string));

        if (method is null)
        {
            return null; // 2.0.0.0 正式版：没有流式接口
        }

        var updateParam = method.GetParameters()[2].ParameterType;
        if (!updateParam.IsGenericType || updateParam.GetGenericTypeDefinition() != typeof(Action<>))
        {
            return null;
        }

        var callback = CreateStreamCallback(updateParam.GetGenericArguments()[0], sink);
        if (callback is null)
        {
            return null;
        }

        object? taskObject;
        try
        {
            taskObject = method.Invoke(service, image is null
                ? new object?[] { systemPrompt, userMessage, callback, ChatOptions(apiType, search, effort), cancellationToken }
                : new object?[] { systemPrompt, userMessage, callback, image, mime, ChatOptions(apiType, search, effort), cancellationToken });
        }
        catch (TargetInvocationException ex)
        {
            var inner = ex.InnerException ?? ex;
            throw new InvalidOperationException($"调用 AIIsland 失败（{inner.GetType().Name}）：{inner.Message}", inner);
        }

        if (taskObject is not Task task)
        {
            return null;
        }

        await task.ConfigureAwait(true);

        var result = task.GetType().GetProperty("Result")?.GetValue(task);
        if (result is null)
        {
            throw new InvalidOperationException("AIIsland 没有返回问答结果。");
        }

        var resultType = result.GetType();
        var success = resultType.GetProperty("Success")?.GetValue(result) is bool b && b;
        var content = resultType.GetProperty("Content")?.GetValue(result) as string ?? "";
        var reasoning = resultType.GetProperty("Reasoning")?.GetValue(result) as string ?? "";
        var error = resultType.GetProperty("Error")?.GetValue(result) as string;

        if (!success)
        {
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(error) ? "AIIsland 返回失败（没有附带原因）。" : $"AIIsland 返回失败：{error}");
        }

        var estimated = EstimateTokensStatic(systemPrompt) + EstimateTokensStatic(userMessage)
                        + EstimateTokensStatic(content);
        return new AiReply(content, estimated, reasoning);
    }

    /// <summary>
    /// 通过 AIIsland 公开 API 做带图片的问答（0.11.0.0-dev.1）。
    /// 方法不存在（2.0.0.0 正式版 / 旧版本）时返回 null。
    /// </summary>
    public static async Task<AiReply?> TryChatWithImageAsync(
        string systemPrompt,
        string userMessage,
        byte[] imageData,
        string? imageMimeType,
        CancellationToken cancellationToken = default, bool? search = null, string? effort = null)
    {
        var apiType = FindApiType();
        if (apiType is null || !TryGetApiService(out var service) || service is null)
        {
            return null;
        }

        var method = apiType.GetMethods().FirstOrDefault(m =>
            m.Name == "ChatWithImageAsync" &&
            m.GetParameters().Length >= 4 &&
            m.GetParameters()[2].ParameterType == typeof(byte[]));

        if (method is null)
        {
            return null;
        }

        // 参数顺序：system, user, imageData, imageMimeType, options, ct（可选参数按声明逐个补 null）
        var parameters = method.GetParameters();
        var args = new object?[parameters.Length];
        args[0] = systemPrompt;
        args[1] = userMessage;
        args[2] = imageData;

        if (parameters.Length > 3 && parameters[3].ParameterType == typeof(string))
        {
            args[3] = imageMimeType;
        }

        for (int i = 3; i < parameters.Length; i++)
        {
            if (parameters[i].ParameterType == typeof(CancellationToken)) args[i] = cancellationToken;
            else if (parameters[i].ParameterType.FullName == ChatOptionsTypeName) args[i] = ChatOptions(apiType, search, effort);
        }

        object? taskObject;
        try
        {
            taskObject = method.Invoke(service, args);
        }
        catch (TargetInvocationException ex)
        {
            var inner = ex.InnerException ?? ex;
            throw new InvalidOperationException($"调用 AIIsland 失败（{inner.GetType().Name}）：{inner.Message}", inner);
        }

        if (taskObject is not Task task)
        {
            return null;
        }

        await task.ConfigureAwait(true);

        var result = task.GetType().GetProperty("Result")?.GetValue(task);
        if (result is null)
        {
            throw new InvalidOperationException("AIIsland 没有返回图片问答结果。");
        }

        var resultType = result.GetType();
        var success = resultType.GetProperty("Success")?.GetValue(result) is bool b && b;
        var content = resultType.GetProperty("Content")?.GetValue(result) as string ?? "";
        var reasoning = resultType.GetProperty("Reasoning")?.GetValue(result) as string ?? "";
        var error = resultType.GetProperty("Error")?.GetValue(result) as string;

        if (!success)
        {
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(error) ? "AIIsland 返回失败（没有附带原因）。" : $"AIIsland 返回失败：{error}");
        }

        return new AiReply(content,
            EstimateTokensStatic(systemPrompt) + EstimateTokensStatic(userMessage) + EstimateTokensStatic(content),
            reasoning);
    }

    /// <summary>
    /// 读取 AIIsland 的「当前模型是否支持图片」。属性不存在或读取失败返回 false。
    /// </summary>
    public static bool TryGetVisionSupport(out bool supported)
    {
        supported = false;
        try
        {
            var apiType = FindApiType();
            if (apiType is null || !TryGetApiService(out var service) || service is null)
            {
                return false;
            }

            var property = apiType.GetProperty("SupportsVision");
            if (property?.GetValue(service) is not bool value)
            {
                return false;
            }

            supported = value;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// AIIsland 增强接口（EnhancedApi）是否可用（0.11.0.1-dev.1）。
    /// 它目前是 internal：编译期引用不到，但运行时反射拿类型 + 服务实例完全可行。
    /// </summary>
    public static bool EnhancedApiAvailable
    {
        get
        {
            try
            {
                var apiType = FindType(EnhancedApiTypeName);
                return apiType is not null && TryGetService(apiType, out _);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// 调 AIIsland 增强接口的本地语音转写（0.11.0.1-dev.1）。
    /// 输入必须是 16 kHz / 16 位 / 单声道 PCM WAV（<see cref="WavRecorder"/> 产出即合规）。
    /// </summary>
    /// <remarks>
    /// 走反射的原因：<c>IAIIslandEnhancedApi</c> 在 alpha.12 里是 internal，CSP 的 assembly
    /// 不在对方的 InternalsVisibleTo 列表里。反射路径与 demo 的取法一致：
    /// <c>assembly.GetType(...)</c> 拿契约类型 → <c>IServiceProvider.GetService(Type)</c> 拿实例
    /// → 反射调方法。进度回调是 <c>Action&lt;AIIslandSpeechProgress&gt;</c>（泛型参数同样是内部类型），
    /// 用泛型工厂在运行时构造。
    /// </remarks>
    public static async Task<AiSpeechResult> RecognizeSpeechAsync(
        byte[] wavAudio,
        Action<AiSpeechProgress>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        var apiType = FindType(EnhancedApiTypeName)
            ?? throw new InvalidOperationException(
                "AIIsland 增强接口未找到：需要安装 2.1.0-alpha.10 及以上（含 EnhancedApi）的 AIIsland。");

        if (!TryGetService(apiType, out var service) || service is null)
        {
            throw new InvalidOperationException(
                "AIIsland 增强接口服务未就绪：请确认 AIIsland 已启用，然后重启 ClassIsland 再试。");
        }

        var method = apiType.GetMethod("RecognizeSpeechAsync");
        if (method is null)
        {
            throw new InvalidOperationException("AIIsland 增强接口版本不匹配（找不到 RecognizeSpeechAsync）。");
        }

        var parameters = method.GetParameters();
        var args = new object?[parameters.Length];
        args[0] = new ReadOnlyMemory<byte>(wavAudio); // 装箱结构体，反射按值传

        if (parameters.Length > 1 && onProgress is not null)
        {
            var callbackType = parameters[1].ParameterType;
            if (callbackType.IsGenericType && callbackType.GetGenericTypeDefinition() == typeof(Action<>))
            {
                args[1] = CreateSpeechProgressCallback(callbackType.GetGenericArguments()[0], onProgress);
            }
        }

        if (parameters.Length > 2)
        {
            args[2] = cancellationToken;
        }

        object? taskObject;
        try
        {
            taskObject = method.Invoke(service, args);
        }
        catch (TargetInvocationException ex)
        {
            var inner = ex.InnerException ?? ex;
            throw new InvalidOperationException($"调用 AIIsland 语音识别失败（{inner.GetType().Name}）：{inner.Message}", inner);
        }

        if (taskObject is not Task task)
        {
            throw new InvalidOperationException("AIIsland 的语音识别接口返回了意外的结果类型。");
        }

        await task.ConfigureAwait(true);

        var result = task.GetType().GetProperty("Result")?.GetValue(task)
            ?? throw new InvalidOperationException("AIIsland 没有返回语音识别结果。");

        var resultType = result.GetType();
        // Status 是 internal enum：按名字比较，避免依赖枚举类型本身
        var status = resultType.GetProperty("Status")?.GetValue(result)?.ToString() ?? "";
        var text = resultType.GetProperty("Text")?.GetValue(result) as string ?? "";
        var error = resultType.GetProperty("Error")?.GetValue(result) as string;

        return string.Equals(status, "Completed", StringComparison.Ordinal)
            ? new AiSpeechResult(true, text, "")
            : new AiSpeechResult(false, "", string.IsNullOrWhiteSpace(error)
                ? $"语音识别未完成（{status}）"
                : error);
    }

    /// <summary>
    /// 向岛上助手的当前会话提交一个 Agent 任务（0.11.0.2-dev1）。
    /// 走增强接口 <c>RunAgentAsync(AIIslandAgentRequest, ...)</c>：可带本机文件绝对路径与 PNG 截图，
    /// 任务在 AIIsland 侧执行（工具调用 / 工作区 / MCP 全沿用助手的配置）。
    /// </summary>
    /// <remarks>
    /// 授权说明：Agent 执行敏感操作时要用户确认，但接口只提供 <c>WaitingForApproval</c> 通知
    /// 与 <c>ApprovalSource</c>（ApiDialog / Assistant），<b>没有代答口</b>——同意 / 拒绝只能在
    /// AIIsland 自己的弹框或岛上助手里完成，CSP 负责引导。
    /// </remarks>
    /// <exception cref="InvalidOperationException">增强接口不可用 / 调用失败。</exception>
    public static async Task<AiAgentReply> RunAgentAsync(
        string prompt,
        IReadOnlyList<string>? filePaths = null,
        byte[]? pngScreenshot = null,
        Action<AiAgentUpdate>? onUpdate = null,
        CancellationToken cancellationToken = default, string? reasoningLevel = null)
    {
        var apiType = FindType(EnhancedApiTypeName)
            ?? throw new InvalidOperationException(
                "AIIsland 增强接口未找到：需要安装 2.1.0-alpha.10 及以上（含 EnhancedApi）的 AIIsland。");

        if (!TryGetService(apiType, out var service) || service is null)
        {
            throw new InvalidOperationException(
                "AIIsland 增强接口服务未就绪：请确认 AIIsland 已启用，然后重启 ClassIsland 再试。");
        }

        // 选「带 request 的重载」：纯文本任务也能用它（Prompt 一个字段就够），少维护一条调用路径
        var method = apiType.GetMethods().FirstOrDefault(m =>
            m.Name == "RunAgentAsync" &&
            m.GetParameters().Length == 3 &&
            m.GetParameters()[0].ParameterType.Name == "AIIslandAgentRequest");

        if (method is null)
        {
            throw new InvalidOperationException("AIIsland 增强接口版本不匹配（找不到 RunAgentAsync）。");
        }

        var requestType = method.GetParameters()[0].ParameterType;
        var request = Activator.CreateInstance(requestType, prompt)
            ?? throw new InvalidOperationException("无法创建 AIIsland Agent 请求对象。");

        SetReasoningLevel(request, reasoningLevel);

        if (filePaths is { Count: > 0 })
        {
            // FilePaths 是 IReadOnlyList<string>，List<string> 满足赋值
            requestType.GetProperty("FilePaths")?.SetValue(request, filePaths.ToList());
        }

        if (pngScreenshot is not null)
        {
            // Screenshots 是 IReadOnlyList<ReadOnlyMemory<byte>>（元素类型是公共 BCL 类型，可直接构造）
            requestType.GetProperty("Screenshots")?.SetValue(
                request, new List<ReadOnlyMemory<byte>> { new(pngScreenshot) });
        }

        object? callback = null;
        if (onUpdate is not null)
        {
            var callbackType = method.GetParameters()[1].ParameterType;
            if (callbackType.IsGenericType && callbackType.GetGenericTypeDefinition() == typeof(Action<>))
            {
                callback = CreateAgentUpdateCallback(callbackType.GetGenericArguments()[0], onUpdate);
            }
        }

        object? taskObject;
        try
        {
            taskObject = method.Invoke(service, new[] { request, callback, cancellationToken });
        }
        catch (TargetInvocationException ex)
        {
            var inner = ex.InnerException ?? ex;
            throw new InvalidOperationException($"调用 AIIsland Agent 失败（{inner.GetType().Name}）：{inner.Message}", inner);
        }

        if (taskObject is not Task task)
        {
            throw new InvalidOperationException("AIIsland 的 Agent 接口返回了意外的结果类型。");
        }

        await task.ConfigureAwait(true);

        var result = task.GetType().GetProperty("Result")?.GetValue(task)
            ?? throw new InvalidOperationException("AIIsland 没有返回 Agent 任务结果。");

        var resultType = result.GetType();
        // Status 是 internal enum：按名字比较，避免依赖枚举类型本身
        var status = resultType.GetProperty("Status")?.GetValue(result)?.ToString() ?? "";
        var content = resultType.GetProperty("Content")?.GetValue(result) as string ?? "";
        var error = resultType.GetProperty("Error")?.GetValue(result) as string;
        var reasoning = resultType.GetProperty("Reasoning")?.GetValue(result) as string ?? "";
        var toolLog = resultType.GetProperty("ToolLog")?.GetValue(result) as string ?? "";
        var savedFiles = (resultType.GetProperty("SavedFiles")?.GetValue(result) as IEnumerable<string>)?.ToArray()
                         ?? Array.Empty<string>();

        return new AiAgentReply(
            string.Equals(status, "Completed", StringComparison.Ordinal),
            status,
            content,
            reasoning,
            toolLog,
            savedFiles,
            string.IsNullOrWhiteSpace(error) ? resultType.GetProperty("IncompleteReason")?.GetValue(result)?.ToString() ?? "" : error);
    }

    /// <summary>
    /// 把 Agent 的终态翻译成可读的一句话（0.11.0.2-dev1）。成功时返回空串。
    /// </summary>
    public static string ExplainAgentStatus(string status, string? error) => status switch
    {
        "Completed" => "",
        "Incomplete" => string.IsNullOrWhiteSpace(error) ? "任务没跑完（可能被停止或上下文超限）。" : $"任务没跑完：{error}",
        "InvalidPrompt" => "任务描述不合法（为空或超过 8 万字符）。",
        "NotConfigured" => "AIIsland 还没配置 API Key，先到 AIIsland 设置里配好再试。",
        "AuthorizationDenied" => "授权被拒绝，任务没有执行。",
        "Busy" => "岛上助手正在执行别的任务，等它跑完再试。",
        "Failed" => string.IsNullOrWhiteSpace(error) ? "执行失败（没有附带原因）。" : $"执行失败：{error}",
        "Unavailable" => "AIIsland 的 Agent 接口当前不可用（版本或配置不满足）。",
        _ => string.IsNullOrWhiteSpace(error) ? $"任务未完成（{status}）。" : $"任务未完成（{status}）：{error}"
    };

    /// <summary>
    /// 为 <c>Action&lt;AIIslandAgentUpdate&gt;</c> 创建适配委托（与流式 / 语音同一套泛型工厂手法）。
    /// </summary>
    private static Delegate? CreateAgentUpdateCallback(Type updateType, Action<AiAgentUpdate> handler)
    {
        var factory = typeof(AiIslandBridge).GetMethod(
            nameof(CreateAgentUpdateCallbackCore),
            BindingFlags.NonPublic | BindingFlags.Static);
        if (factory is null)
        {
            return null;
        }

        try
        {
            return factory.MakeGenericMethod(updateType).Invoke(null, new object[] { handler }) as Delegate;
        }
        catch
        {
            return null;
        }
    }

    private static Action<T> CreateAgentUpdateCallbackCore<T>(Action<AiAgentUpdate> handler) where T : class
    {
        var type = typeof(T);
        var kindProperty = type.GetProperty("Kind");
        var textProperty = type.GetProperty("Text");
        var toolNameProperty = type.GetProperty("ToolName");
        var approvalSourceProperty = type.GetProperty("ApprovalSource");
        var toolCallIdProperty = type.GetProperty("ToolCallId");
        var toolTargetProperty = type.GetProperty("ToolTarget");
        var toolOutcomeProperty = type.GetProperty("ToolOutcome");
        var question = type.GetProperty("Question");
        var compaction = type.GetProperty("CompactionStatus");
        var count = type.GetProperty("ContextCompactions");

        return update => handler(new AiAgentUpdate(
            kindProperty?.GetValue(update)?.ToString() ?? "",
            textProperty?.GetValue(update) as string ?? "",
            toolNameProperty?.GetValue(update) as string,
            toolCallIdProperty?.GetValue(update)?.ToString(),
            toolTargetProperty?.GetValue(update) as string,
            toolOutcomeProperty?.GetValue(update)?.ToString(),
            approvalSourceProperty?.GetValue(update)?.ToString(),
            ReadQuestion(question?.GetValue(update)),
            compaction?.GetValue(update)?.ToString(),
            count?.GetValue(update) as int? ?? 0));
    }

    private static void SetReasoningLevel(object request, string? level)
    {
        if (level is not ("Off" or "Auto" or "Low" or "Medium" or "High")) return;
        var property = request.GetType().GetProperty("ReasoningLevel");
        if (property?.CanWrite != true) return;
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (type.IsEnum && Enum.TryParse(type, level, out var parsed)) property.SetValue(request, parsed);
    }

    private static AiAgentQuestion? ReadQuestion(object? value)
    {
        if (value == null) return null;
        var type = value.GetType();
        if (type.GetProperty("QuestionId")?.GetValue(value) is not Guid id || id == Guid.Empty ||
            type.GetProperty("Question")?.GetValue(value) is not string text) return null;
        var options = type.GetProperty("Options")?.GetValue(value) as IEnumerable<string>;
        return new(id, text, type.GetProperty("NextStep")?.GetValue(value) as string ?? "",
            options?.Take(4).ToArray() ?? Array.Empty<string>());
    }

    // 仅答复当前调用的 ask_user。审批事件始终交给宿主处理。
    public static bool TryAnswerAgentQuestion(Guid id, string answer)
    {
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(answer) || answer.Length > 4000) return false;
        try
        {
            var type = FindType(EnhancedApiTypeName);
            return type != null && TryGetService(type, out var service) &&
                type.GetMethod("TryAnswerAgentQuestion", new[] { typeof(Guid), typeof(string) })
                    ?.Invoke(service, new object[] { id, answer }) is true;
        }
        catch (TargetInvocationException) { return false; }
    }

    /// <summary>
    /// 为 <c>Action&lt;AIIslandSpeechProgress&gt;</c> 创建适配委托（泛型参数在编译期不可见）。
    /// </summary>
    private static Delegate? CreateSpeechProgressCallback(Type progressType, Action<AiSpeechProgress> handler)
    {
        var factory = typeof(AiIslandBridge).GetMethod(
            nameof(CreateSpeechProgressCallbackCore),
            BindingFlags.NonPublic | BindingFlags.Static);
        if (factory is null)
        {
            return null;
        }

        try
        {
            return factory.MakeGenericMethod(progressType).Invoke(null, new object[] { handler }) as Delegate;
        }
        catch
        {
            return null;
        }
    }

    private static Action<T> CreateSpeechProgressCallbackCore<T>(Action<AiSpeechProgress> handler) where T : class
    {
        var type = typeof(T);
        var messageProperty = type.GetProperty("Message");
        var progressProperty = type.GetProperty("Progress");
        var waitingProperty = type.GetProperty("IsWaitingForAuthorization");

        return progress => handler(new AiSpeechProgress(
            messageProperty?.GetValue(progress) as string ?? "",
            progressProperty?.GetValue(progress) as double?,
            waitingProperty?.GetValue(progress) as bool? ?? false));
    }

    /// <summary>
    /// 为 <c>Action&lt;AIIslandStreamUpdate&gt;</c> 创建适配委托：类型在编译期不可见，
    /// 用泛型辅助类在运行时按反射读三个增量字段（0.11.0.0-dev.1）。
    /// </summary>
    private static Delegate? CreateStreamCallback(Type updateType, Action<string, string, string> sink)
    {
        var factory = typeof(AiIslandBridge).GetMethod(
            nameof(CreateStreamCallbackCore),
            BindingFlags.NonPublic | BindingFlags.Static);
        if (factory is null)
        {
            return null;
        }

        try
        {
            return factory.MakeGenericMethod(updateType).Invoke(null, new object[] { sink }) as Delegate;
        }
        catch
        {
            return null;
        }
    }

    private static Action<T> CreateStreamCallbackCore<T>(Action<string, string, string> sink) where T : class
    {
        var type = typeof(T);
        var contentProperty = type.GetProperty("ContentDelta");
        var reasoningProperty = type.GetProperty("ReasoningDelta");
        var statusProperty = type.GetProperty("Status");

        var content = type.GetProperty("Content");
        var reasoning = type.GetProperty("Reasoning");
        // 0.12.0.2（BUGS-2026-12-26 Bug3）：思考与正文分路累积，sink 永远输出全量。
        // 旧实现「每个 answering 都清空 text+thought」+「Reasoning 属性优先覆盖」在 alpha.34 上
        // 会让思考缓冲反复归零、每次只剩最新一两个字（气泡覆盖式显示 → 原地重复单字的乱码）。
        var accumulator = new AiStreamAccumulator();
        return update =>
        {
            var status = statusProperty?.GetValue(update) as string ?? "";
            accumulator.PushStatus(status);
            accumulator.PushContent(
                content?.GetValue(update) as string,
                contentProperty?.GetValue(update) as string);
            accumulator.PushReasoning(
                reasoning?.GetValue(update) as string,
                reasoningProperty?.GetValue(update) as string);
            sink(accumulator.Text, accumulator.Thought, status);
        };
    }

    /// <summary>
    /// token 粗估（与 <see cref="AiService.EstimateTokens"/> 同口径的本地副本，
    /// 避免桥接层反向依赖服务层）。
    /// </summary>
    private static int EstimateTokensStatic(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var wide = 0;
        var narrow = 0;
        foreach (var c in text)
        {
            if (c >= 0x2E80)
            {
                wide++;
            }
            else
            {
                narrow++;
            }
        }

        return (int)Math.Ceiling(wide + narrow / 4.0);
    }

    /// <summary>
    /// 打开 AIIsland 的设置页（走 ClassIsland 的 URI 导航，一定可用）。
    /// </summary>
    public static bool OpenSettingsPage()
    {
        try
        {
            ClassSidePocket.Shell.Bridge.HostBridge.Navigate(SettingsUri);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 打开 AIIsland 的独立助手窗口（也就是「岛上助手」的完整形态）。
    /// </summary>
    /// <remarks>
    /// 双通道（0.10.10.0，按 AIIsland 2.0 源码的调用方式实现）：
    /// <list type="number">
    /// <item><b>反射调用</b> <c>IslandAssistantWindow.Open()</c>——AIIsland 2.0 里它就是
    /// <c>public static void Open()</c>（快捷键处理器 <c>AssistantShortcutController</c> 也用同一入口），
    /// 单例、激活、聚焦都由它自己处理。</item>
    /// <item><b>兜底模拟全局快捷键</b>——反射失败（例如窗口类改名）时，读取 AIIsland 的
    /// <c>assistant-shortcuts.json</c>（没有就用默认 Ctrl+Alt+A），用 <c>keybd_event</c> 发送一次，
    /// 等于用户自己按了 AIIsland 的「打开助手」热键。</item>
    /// </list>
    /// </remarks>
    public static bool TryOpenAssistantWindow()
    {
        if (TryOpenAssistantViaReflection())
        {
            return true;
        }

        return TryOpenAssistantViaHotkey();
    }

    private static bool TryOpenAssistantViaReflection()
    {
        try
        {
            var type = FindType("ClassIsland.AISmartClass.Views.IslandAssistantWindow");
            var open = type?.GetMethod("Open", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (open is null)
            {
                return false;
            }

            open.Invoke(null, null);
            return true;
        }
        catch
        {
            // 窗口类内部依赖未初始化等情况：交给快捷键通道
            return false;
        }
    }

    private static bool TryOpenAssistantViaHotkey()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            var binding = ReadOpenHotkey() ?? (Key: 0x41, Modifiers: 0x2 | 0x1); // 默认 Ctrl+Alt+A
            SendHotkey(binding.Key, binding.Modifiers);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 读 AIIsland 的快捷键配置（assistant-shortcuts.json）里「打开助手」那一项。
    /// 读不到就返回 null，由调用方用默认值。
    /// </summary>
    private static (int Key, int Modifiers)? ReadOpenHotkey()
    {
        var path = Path.Combine(CommonDirectories.AppConfigPath, "Plugins", PluginId, "assistant-shortcuts.json");
        if (!File.Exists(path))
        {
            return null;
        }

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (!item.TryGetProperty("shortcut", out var shortcut))
            {
                continue;
            }

            var name = shortcut.ValueKind == JsonValueKind.String ? shortcut.GetString() : shortcut.ToString();
            if (!string.Equals(name, "Open", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!item.TryGetProperty("key", out var keyElement) || keyElement.ValueKind != JsonValueKind.Number)
            {
                continue;
            }

            var key = keyElement.GetInt32();
            var modifiers = ParseModifiers(item.TryGetProperty("modifiers", out var modElement) ? modElement : default);
            return (key, modifiers);
        }

        return null;
    }

    /// <summary>
    /// 解析修饰键：兼容字符串（"Ctrl, Alt"）和数字（Flags）两种写法。
    /// Alt = 1, Ctrl = 2, Shift = 4, Win = 8。
    /// </summary>
    private static int ParseModifiers(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return element.GetInt32();
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            return 0x2 | 0x1;
        }

        var text = element.GetString() ?? "";
        var flags = 0;
        if (text.Contains("Ctrl", StringComparison.OrdinalIgnoreCase)) flags |= 0x2;
        if (text.Contains("Alt", StringComparison.OrdinalIgnoreCase)) flags |= 0x1;
        if (text.Contains("Shift", StringComparison.OrdinalIgnoreCase)) flags |= 0x4;
        if (text.Contains("Win", StringComparison.OrdinalIgnoreCase)) flags |= 0x8;
        return flags;
    }

    private const uint KeyeventfKeyup = 0x0002;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    /// <summary>
    /// 模拟按一次组合键。全局热键（RegisterHotKey）无论前台是谁都能收到。
    /// </summary>
    private static void SendHotkey(int key, int modifiers)
    {
        var presses = new List<byte>(4);
        if ((modifiers & 0x2) != 0) presses.Add(0x11); // Ctrl
        if ((modifiers & 0x1) != 0) presses.Add(0x12); // Alt
        if ((modifiers & 0x4) != 0) presses.Add(0x10); // Shift
        if ((modifiers & 0x8) != 0) presses.Add(0x5B); // Win

        foreach (var vk in presses)
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
        }

        keybd_event((byte)key, 0, 0, UIntPtr.Zero);
        keybd_event((byte)key, 0, KeyeventfKeyup, UIntPtr.Zero);

        for (var i = presses.Count - 1; i >= 0; i--)
        {
            keybd_event(presses[i], 0, KeyeventfKeyup, UIntPtr.Zero);
        }
    }

    #region 反射辅助

    private static Type? FindApiType() => FindType(ApiTypeName);

    /// <summary>在所有已加载程序集里按完整类型名找类型（AIIsland 的程序集名不保证，按类型找最稳）。</summary>
    private static Type? FindType(string fullName)
    {
        try
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName, throwOnError: false);
                if (type is not null)
                {
                    return type;
                }
            }
        }
        catch
        {
            // 遍历过程中有程序集被卸载等情况，按找不到处理
        }

        return null;
    }

    private static bool TryGetApiService(out object? service)
    {
        service = null;
        var apiType = FindApiType();
        return apiType is not null && TryGetService(apiType, out service);
    }

    /// <summary>按服务类型从宿主容器取实例（非泛型 GetService 重载，internal 契约类型同样适用）。</summary>
    private static bool TryGetService(Type serviceType, out object? service)
    {
        service = null;
        try
        {
            service = IAppHost.Host?.Services.GetService(serviceType);
            return service is not null;
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<string> EnumeratePluginDirectories()
    {
        string root;
        try
        {
            root = Path.Combine(CommonDirectories.AppRootFolderPath, "Plugins");
        }
        catch
        {
            yield break;
        }

        string[] dirs;
        try
        {
            if (!Directory.Exists(root))
            {
                yield break;
            }

            dirs = Directory.GetDirectories(root);
        }
        catch
        {
            yield break;
        }

        foreach (var dir in dirs)
        {
            yield return dir;
        }
    }

    /// <summary>
    /// 极简 YAML 读法：只取 manifest.yml 顶层的 id / version，避免为一行字段引入完整解析器。
    /// </summary>
    private static (string? Id, string? Version) ReadManifestBasics(string path)
    {
        string? id = null;
        string? version = null;

        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim().Trim('"', '\'');

            // 去掉行尾注释（只在没有引号包裹时安全）
            var hash = value.IndexOf(" #", StringComparison.Ordinal);
            if (hash > 0)
            {
                value = value[..hash].Trim();
            }

            if (key.Equals("id", StringComparison.OrdinalIgnoreCase))
            {
                id = value;
            }
            else if (key.Equals("version", StringComparison.OrdinalIgnoreCase))
            {
                version = value;
            }

            if (id is not null && version is not null)
            {
                break;
            }
        }

        return (id, version);
    }

    /// <summary>
    /// 解析版本号：兼容 1.9.0.0 / 2.0.0.60000 / 带后缀（-dev）的写法。
    /// </summary>
    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var cleaned = text.Trim().TrimStart('v', 'V');

        // 去掉 -dev / +build 之类的后缀
        var cut = cleaned.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut > 0)
        {
            cleaned = cleaned[..cut];
        }

        return Version.TryParse(cleaned, out version!);
    }

    #endregion
}
