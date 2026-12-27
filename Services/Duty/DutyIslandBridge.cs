using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ClassIsland.Core;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;

namespace ClassSidePocket.Services.Duty;

/// <summary>
/// DutyIsland 的可用性等级。
/// </summary>
public enum DutyStatusLevel
{
    /// <summary>还没有检测过。</summary>
    Unknown = 0,

    /// <summary>没有安装（或插件目录里找不到）。</summary>
    NotInstalled = 1,

    /// <summary>已安装（接口可用）。启用与否由 <see cref="DutyStatus.Enabled"/> 区分。</summary>
    Ready = 2
}

/// <summary>
/// 一次 DutyIsland 检测的结果。纯数据，可安全地在 UI 与测试之间传递。
/// </summary>
public sealed record DutyStatus(
    DutyStatusLevel Level,
    string VersionText,
    bool Installed,
    bool Enabled)
{
    public static readonly DutyStatus Unknown = new(DutyStatusLevel.Unknown, "", false, false);

    /// <summary>设置页状态行上显示的一句话。</summary>
    public string Summary => Level switch
    {
        DutyStatusLevel.Unknown => "尚未检测",
        DutyStatusLevel.NotInstalled => "未检测到 DutyIsland（未安装）",
        DutyStatusLevel.Ready when !Enabled => $"已安装 · v{VersionText}（未启用，需启用后重启）",
        DutyStatusLevel.Ready => $"已安装 · v{VersionText}",
        _ => "未知"
    };
}

/// <summary>
/// 一个值日岗位及其值日生。
/// </summary>
public sealed record DutyJob(string Name, IReadOnlyList<string> Workers, int WorkerCount)
{
    public bool HasWorkers => Workers.Count > 0;

    /// <summary>未排满标准人数时用于「未排班」提示（完整档）。</summary>
    public bool Understaffed => WorkerCount > 0 && Workers.Count < WorkerCount;
}

/// <summary>
/// 某一天的值日安排。
/// </summary>
public sealed record DutyDay(string Label, IReadOnlyList<DutyJob> Jobs);

/// <summary>
/// 一次值日名单读取结果。
/// </summary>
/// <param name="Available">是否读到了有效数据。</param>
/// <param name="PlanName">值日表名称（可用时）。</param>
/// <param name="Days">各天的安排，首项恒为今天；完整档可带明天。</param>
/// <param name="Hint">不可用时的可读原因 / 提示。</param>
public sealed record DutySnapshot(
    bool Available,
    string PlanName,
    IReadOnlyList<DutyDay> Days,
    string Hint)
{
    public static readonly DutySnapshot Empty = new(false, "", Array.Empty<DutyDay>(), "未检测到 DutyIsland 值日表");
}

/// <summary>
/// 与 DutyIsland（lrsgzs/DutyIsland）的只读桥接（0.12.0.6 起）。
/// </summary>
/// <remarks>
/// 设计约束与 <c>AiIslandBridge</c> / <c>WeatherReader</c> 一致：
/// <list type="bullet">
/// <item><b>零编译依赖</b>：不引用 DutyIsland 的任何程序集，全部反射调用——DutyIsland
/// 未安装 / 未启用 / 版本变化时 CSP 照常运行，不会因类型加载失败而崩。</item>
/// <item><b>只读</b>：只读 <c>CurrentDutyPlan</c> / <c>Profile</c> 与轮换配置，绝不调用
/// <c>UpdateRollingIndex</c>（那是带副作用的推进，会污染 DutyIsland 状态）。</item>
/// <item><b>明天预览用纯函数推演</b>：<see cref="ComputeRollIndex"/> 只复刻轮换算法算偏移，
/// 不改任何状态；读不到 / 非轮换模式就安静降级为「不显示明天」。</item>
/// </list>
/// </remarks>
public static class DutyIslandBridge
{
    /// <summary>DutyIsland 的插件 ID（manifest.yml 的 id 字段）。</summary>
    public const string PluginId = "lrs2187.duty";

    /// <summary>DutyIsland 主设置页的 URI。</summary>
    public const string SettingsUri = "classisland://app/settings/duty.settings.main";

    /// <summary>公开数据入口：静态方法 GetService() 所在的接口完整类型名。</summary>
    private const string ServiceTypeName = "DutyIsland.Interface.Services.IDutyPlanService";

    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(30);

    private static DutyStatus _status = DutyStatus.Unknown;
    private static DateTime _lastProbeUtc = DateTime.MinValue;
    private static object? _service;
    private static bool _serviceResolved;

    /// <summary>最近一次检测结果。未检测过时是 <see cref="DutyStatus.Unknown"/>。</summary>
    public static DutyStatus Current => _status;

    /// <summary>重新检测 DutyIsland（只读）并缓存结果。</summary>
    public static DutyStatus Refresh()
    {
        _lastProbeUtc = DateTime.UtcNow;
        _status = Probe();
        return _status;
    }

    /// <summary>
    /// 读取当前值日名单。任何一步失败都安静降级为 <see cref="DutySnapshot.Empty"/> 语义的空态。
    /// </summary>
    /// <param name="includeTomorrow">是否附带「明天」安排（完整档用）。</param>
    public static DutySnapshot GetSnapshot(bool includeTomorrow)
    {
        try
        {
            var status = EnsureProbed();
            if (status.Level != DutyStatusLevel.Ready)
            {
                return new DutySnapshot(false, "", Array.Empty<DutyDay>(),
                    status.Level == DutyStatusLevel.NotInstalled
                        ? "未检测到 DutyIsland 值日表插件（可在插件市场安装「DutyIsland」）"
                        : "正在检测 DutyIsland…");
            }

            var service = EnsureService();
            if (service is null)
            {
                return new DutySnapshot(false, "", Array.Empty<DutyDay>(),
                    "DutyIsland 服务未就绪：请启用插件并重启 ClassIsland");
            }

            var plan = GetProp(service, "CurrentDutyPlan");
            if (plan is null)
            {
                return new DutySnapshot(false, "", Array.Empty<DutyDay>(), "今天没有值日安排");
            }

            var (planName, jobs) = ReadPlan(plan);
            var days = new List<DutyDay> { new("今天", jobs) };

            if (includeTomorrow)
            {
                var tomorrow = ReadTomorrow(service);
                if (tomorrow is not null)
                {
                    days.Add(tomorrow);
                }
            }

            return new DutySnapshot(true, planName, days, "");
        }
        catch
        {
            return new DutySnapshot(false, "", Array.Empty<DutyDay>(), "读取 DutyIsland 失败");
        }
    }

    /// <summary>
    /// 纯函数：复刻 DutyIsland 的轮换推进算法，算出 <paramref name="target"/> 那天该用
    /// 第几组值日表（只算索引偏移，不写回任何状态）。
    /// </summary>
    public static int ComputeRollIndex(
        DateOnly target,
        int rollIndex,
        DateOnly lastChangedDate,
        int rollItemsCount,
        int rollDays,
        bool rollOnUnopenDay,
        bool skipWeekend)
    {
        if (rollItemsCount <= 0)
        {
            return rollIndex;
        }

        var dayDelta = target.DayNumber - lastChangedDate.DayNumber;
        if (dayDelta <= 0)
        {
            return rollIndex;
        }

        var changes = 0;
        if (rollOnUnopenDay)
        {
            // 逐日推进：跳过周末（可选），每累计 rollDays 天换一组
            var curGroup = 0;
            var curDay = lastChangedDate;
            for (var i = 0; i < dayDelta; i++)
            {
                curDay = curDay.AddDays(1);
                if (skipWeekend && curDay.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                {
                    continue;
                }

                curGroup++;
                if (curGroup >= rollDays)
                {
                    changes++;
                    curGroup = 0;
                }
            }
        }
        else if (dayDelta > rollDays &&
                 (!skipWeekend || target.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)))
        {
            changes = 1;
        }

        if (changes == 0)
        {
            return rollIndex;
        }

        return (rollIndex + changes) % rollItemsCount;
    }

    /// <summary>打开 DutyIsland 的主设置页（走 ClassIsland 的 URI 导航）。</summary>
    public static bool OpenSettingsPage()
    {
        try
        {
            Shell.Bridge.HostBridge.Navigate(SettingsUri);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // ---------------------------------------------------------------- 读取

    /// <summary>读一张值日表：返回 (表名, 岗位列表)。岗位顺序跟随模板定义顺序。</summary>
    private static (string PlanName, IReadOnlyList<DutyJob> Jobs) ReadPlan(object plan)
    {
        var name = GetProp(plan, "Name") as string;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "值日表";
        }

        var jobs = new List<DutyJob>();

        var template = GetProp(plan, "Template");
        var workerDict = GetProp(plan, "WorkerDictionary");

        if (template is not null && GetProp(template, "WorkerTemplateDictionary") is IEnumerable templateEnum)
        {
            foreach (var kvp in templateEnum)
            {
                var jobGuid = GetKey(kvp);
                var templateItem = GetValue(kvp);
                var jobName = GetProp(templateItem, "Name") as string ?? "?";
                var workerCount = AsInt(GetProp(templateItem, "WorkerCount"), 1);

                var workers = new List<string>();
                var planItem = FindValueByKey(workerDict, jobGuid);
                if (planItem is not null && GetProp(planItem, "Workers") is IEnumerable workerEnum)
                {
                    foreach (var w in workerEnum)
                    {
                        if (GetProp(w, "Name") is string workerName && workerName.Length > 0)
                        {
                            workers.Add(workerName);
                        }
                    }
                }

                jobs.Add(new DutyJob(jobName, workers, workerCount));
            }
        }

        return (name, jobs);
    }

    /// <summary>推演「明天」的值日安排；读不到 / 非轮换模式时返回 null（调用方不显示）。</summary>
    private static DutyDay? ReadTomorrow(object service)
    {
        var profile = GetProp(service, "Profile");
        var rolling = GetProp(profile, "Rolling");
        if (rolling is null)
        {
            return null;
        }

        var rollItems = GetProp(rolling, "RollItems") as IEnumerable;
        var items = rollItems?.Cast<object>().ToList();
        if (items is null || items.Count == 0)
        {
            return null;
        }

        var rollIndex = AsInt(GetProp(rolling, "RollIndex"), 0);
        var lastChanged = AsDateOnly(GetProp(rolling, "LastChangedDate"));
        if (lastChanged is null)
        {
            return null;
        }

        var rollDays = AsInt(GetProp(rolling, "RollDays"), 1);
        var rollOnUnopen = AsBool(GetProp(rolling, "RollOnUnopenDay"));
        var skipWeekend = AsBool(GetProp(rolling, "SkipWeekend"));

        var tomorrow = DateOnly.FromDateTime(DateTime.Now.AddDays(1));
        var idx = ComputeRollIndex(tomorrow, rollIndex, lastChanged.Value, items.Count,
            rollDays, rollOnUnopen, skipWeekend);
        if (idx < 0 || idx >= items.Count)
        {
            return null;
        }

        var rollItem = items[idx];
        var hasPlan = AsBool(GetProp(rollItem, "HasDutyPlan"));
        if (!hasPlan)
        {
            return new DutyDay("明天", Array.Empty<DutyJob>());
        }

        var plan = GetProp(rollItem, "DutyPlan");
        if (plan is null)
        {
            return new DutyDay("明天", Array.Empty<DutyJob>());
        }

        var (_, jobs) = ReadPlan(plan);
        return new DutyDay("明天", jobs);
    }

    // ---------------------------------------------------------------- 反射辅助

    private static DutyStatus EnsureProbed()
    {
        var needsProbe = _status.Level == DutyStatusLevel.Unknown ||
                         (_status.Level == DutyStatusLevel.NotInstalled &&
                          DateTime.UtcNow - _lastProbeUtc > ProbeInterval);
        if (needsProbe)
        {
            Refresh();
        }

        return _status;
    }

    private static object? EnsureService()
    {
        if (_serviceResolved)
        {
            return _service;
        }

        _serviceResolved = true;
        _service = ReadService();
        return _service;
    }

    /// <summary>反射调用 <c>IDutyPlanService.GetService()</c> 静态方法拿公开服务实例。</summary>
    private static object? ReadService()
    {
        var type = FindType(ServiceTypeName);
        if (type is null)
        {
            return null;
        }

        var method = type.GetMethod("GetService", BindingFlags.Public | BindingFlags.Static);
        if (method is null)
        {
            return null;
        }

        try
        {
            return method.Invoke(null, null);
        }
        catch
        {
            return null;
        }
    }

    private static DutyStatus Probe()
    {
        var installed = false;
        var enabled = false;
        string? version = null;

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
                version = info.Manifest.Version;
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

                    var (id, ver) = ReadManifestBasics(manifest);
                    if (!string.Equals(id, PluginId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    installed = true;
                    version = ver;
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
            return new DutyStatus(DutyStatusLevel.NotInstalled, "", false, false);
        }

        return new DutyStatus(DutyStatusLevel.Ready, version ?? "?", true, enabled);
    }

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

    private static object? GetProp(object? target, string name)
    {
        if (target is null)
        {
            return null;
        }

        try
        {
            return target.GetType().GetProperty(name)?.GetValue(target);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>字典遍历元素（KeyValuePair&lt;TKey, TValue&gt;）的 Key。</summary>
    private static object? GetKey(object kvp)
        => kvp.GetType().GetProperty("Key")?.GetValue(kvp);

    /// <summary>字典遍历元素（KeyValuePair&lt;TKey, TValue&gt;）的 Value。</summary>
    private static object? GetValue(object kvp)
        => kvp.GetType().GetProperty("Value")?.GetValue(kvp);

    /// <summary>在字典里按 Key 找 Value（值日表数量少，线性遍历足够）。</summary>
    private static object? FindValueByKey(object? dict, object? key)
    {
        if (dict is not IEnumerable en)
        {
            return null;
        }

        foreach (var kvp in en)
        {
            if (Equals(GetKey(kvp), key))
            {
                return GetValue(kvp);
            }
        }

        return null;
    }

    private static int AsInt(object? value, int fallback)
        => value switch
        {
            int i => i,
            long l => (int)l,
            short s => s,
            _ => fallback
        };

    private static bool AsBool(object? value) => value is bool b && b;

    private static DateOnly? AsDateOnly(object? value) => value is DateOnly d ? d : null;

    // ---------------------------------------------------------------- 插件目录 / manifest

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

    /// <summary>极简 YAML 读法：只取 manifest.yml 顶层的 id / version。</summary>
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
}
