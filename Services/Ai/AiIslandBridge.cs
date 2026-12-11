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

    /// <summary>≥ 2.0.0.0：新接口，深层能力（思考过程 / Agent 交互）预留。</summary>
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
        AiIslandLevel.Deep => $"已安装 · v{VersionText} · 深层接口已预留（2.0+）",
        _ => "未知"
    };
}

/// <summary>
/// 与 AIIsland（qbw101/AIIsland）的只读探测与公开 API 调用桥（0.10.10.0）。
/// </summary>
/// <remarks>
/// 设计约束：
/// <list type="bullet">
/// <item><b>只读检测</b>：只读取插件清单与版本号，绝不修改 AIIsland 的任何配置或状态。</item>
/// <item><b>零编译依赖</b>：不引用 AIIsland 的程序集，全部通过反射调用——AIIsland 未安装 /
/// 未启用 / 版本变化时 CSP 照常运行，不会因为类型加载失败而崩。</item>
/// <item><b>版本分流</b>：1.9.0.0+ 走 <c>IAIIslandApi.ChatAsync</c>；2.0.0.0+ 的深层能力
/// （ChatStreamAsync 的 Reasoning、Agent 交互选项）在本版预留，等 AI 卡重做时接。</item>
/// </list>
/// </remarks>
public static class AiIslandBridge
{
    /// <summary>AIIsland 的插件 ID（manifest.yml 的 id 字段）。</summary>
    public const string PluginId = "ClassIsland.AISmartClass";

    /// <summary>第一个开放公开 API 的版本。</summary>
    public static readonly Version MinimumVersion = new(1, 9, 0, 0);

    /// <summary>新接口（深层能力预留）的起始版本。</summary>
    public static readonly Version DeepVersion = new(2, 0, 0, 0);

    private const string ApiTypeName = "ClassIsland.AISmartClass.PublicApi.IAIIslandApi";
    private const string ChatOptionsTypeName = "ClassIsland.AISmartClass.PublicApi.AIIslandChatOptions";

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

    /// <summary>
    /// 通过 AIIsland 公开 API 完成一次基础问答（ChatAsync，不带流式与思考过程）。
    /// </summary>
    /// <exception cref="InvalidOperationException">AIIsland 不可用 / 调用失败 / 返回失败。</exception>
    public static async Task<string> ChatAsync(
        string systemPrompt,
        string userMessage,
        CancellationToken cancellationToken = default)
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
            taskObject = method.Invoke(service, new object?[] { systemPrompt, userMessage, null, cancellationToken });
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
        try
        {
            var apiType = FindApiType();
            if (apiType is null)
            {
                return false;
            }

            service = IAppHost.Host?.Services.GetService(apiType);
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
