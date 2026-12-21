using System.Collections;
using System.Runtime.CompilerServices;

namespace ClassSidePocket.Services.Ai;

internal sealed record IslandTurn(string Prompt, string Answer, string Status, string? Level, string[] Files);
internal sealed record IslandSession(Guid Id, string Title, string? Workspace, IslandTurn[] Turns);
internal sealed record IslandContext(int Used, int Limit, bool Compacting);
internal sealed record IslandHistory(Guid? CurrentId, string? DefaultLevel, IslandContext? Context, IslandSession[] Sessions)
{
    public IslandSession? Current => Sessions.FirstOrDefault(s => s.Id == CurrentId);
}

public static partial class AiIslandBridge
{
    public static string? ModelName
    {
        get
        {
            try
            {
                return TryGetApiService(out var service) ? FindApiType()?.GetProperty("ModelName")?.GetValue(service) as string : null;
            }
            catch { return null; }
        }
    }

    private static (Type Api, object Service) Enhanced()
    {
        var type = FindType(EnhancedApiTypeName);
        if (type == null || !TryGetService(type, out var service) || service == null)
            throw new InvalidOperationException("请启用 AIIsland 增强接口");
        return (type, service);
    }

    private static object? Field(object? value, string key) => value?.GetType().GetProperty(key)?.GetValue(value);
    private static IEnumerable<object> Items(object value, string key) =>
        (Field(value, key) as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>();

    private static void CheckResult(object value)
    {
        var status = Field(value, "Status")?.ToString();
        if (status != "Completed")
            throw new InvalidOperationException(Field(value, "Error") as string ?? ExplainAgentStatus(status ?? "Unavailable", null));
    }

    private static IslandHistory ReadHistory(object value)
    {
        CheckResult(value);
        var context = Field(value, "CurrentContext");
        var usage = context == null ? null : new IslandContext(
            Field(context, "UsedTokens") as int? ?? 0, Field(context, "LimitTokens") as int? ?? 0,
            Field(context, "IsCompacting") is true);
        var sessions = Items(value, "Sessions").Select(s => new IslandSession(
            (Guid)Field(s, "Id")!, Field(s, "Title") as string ?? "", Field(s, "WorkspacePath") as string,
            Items(s, "Turns").Select(t => new IslandTurn(
                Field(t, "Prompt") as string ?? "", Field(t, "Answer") as string ?? "",
                Field(t, "Status")?.ToString() ?? "", Field(t, "ReasoningLevel")?.ToString(),
                Items(t, "Attachments").Select(f => Field(f, "Name") as string ?? "附件").ToArray())).ToArray())).ToArray();
        return new(Field(value, "CurrentSessionId") as Guid?, Field(value, "DefaultReasoningLevel")?.ToString(), usage, sessions);
    }

    // IAsyncEnumerable<T> 是协变接口，可直接消费增强 API 的内部记录类型。
    internal static async IAsyncEnumerable<IslandHistory> WatchHistory([EnumeratorCancellation] CancellationToken token)
    {
        var (api, service) = Enhanced();
        var watch = api.GetMethod("WatchAgentHistoryAsync", new[] { typeof(CancellationToken) });
        if (watch?.Invoke(service, new object[] { token }) is IAsyncEnumerable<object> stream)
        {
            await foreach (var item in stream.WithCancellation(token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                yield return ReadHistory(item);
            }
            yield break;
        }
        throw new InvalidOperationException("请更新 AIIsland 以同步会话");
    }

    internal static string? ChatDefault
    {
        get
        {
            try
            {
                var (api, service) = Enhanced();
                return api.GetProperty("ChatReasoningLevel")?.GetValue(service)?.ToString();
            }
            catch { return null; }
        }
    }

    internal static bool HasSessionManagement =>
        FindType(EnhancedApiTypeName)?.GetMethod("DeleteAgentSessionAsync") != null;

    internal static async Task ChangeSession(Guid? id, bool delete, CancellationToken token)
    {
        var (api, service) = Enhanced();
        var name = delete ? "DeleteAgentSessionAsync" : id.HasValue ? "SelectAgentSessionAsync" : "CreateAgentSessionAsync";
        var args = id.HasValue ? new object[] { id.Value, token } : new object[] { token };
        if (api.GetMethod(name)?.Invoke(service, args) is not Task task)
            throw new InvalidOperationException("请更新 AIIsland 后再管理会话");
        await task.ConfigureAwait(false);
        CheckResult(Field(task, "Result") ?? throw new InvalidOperationException("未收到会话操作结果"));
    }

    internal static async Task<string?> ChangeWorkspace(string? path, CancellationToken token)
    {
        var (api, service) = Enhanced();
        var method = api.GetMethod("SetAgentWorkspaceAsync");
        if (method?.Invoke(service, new object?[] { path, null, token }) is not Task task)
            throw new InvalidOperationException("当前 AIIsland 不支持工作区管理");
        await task.ConfigureAwait(false);
        var result = Field(task, "Result") ?? throw new InvalidOperationException("未收到工作区结果");
        CheckResult(result);
        return Field(result, "WorkspacePath") as string;
    }
}
