using System.Reflection;
using ClassSidePocket.Services.Ai;

// 可选离线契约测试。只构造 DTO 和回调，不启动 AIIsland、录音或发起请求。
internal static class IslandContract
{
    public static void Check(string path)
    {
        var assembly = Assembly.LoadFrom(path);
        Type Contract(string name) => assembly.GetType("ClassIsland.AISmartClass." + name, true)!;
        Type Enhanced(string name) => Contract("EnhancedApi.AIIsland" + name);
        var api = Contract("PublicApi.IAIIslandApi");
        var enhanced = Contract("EnhancedApi.IAIIslandEnhancedApi");
        var bridge = typeof(AiIslandBridge);
        object? Call(string method, params object[] values) =>
            bridge.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, values);

        var stream = Contract("PublicApi.AIIslandStreamUpdate");
        var options = Call("ChatOptions", api, true, "High")!;
        if (!Equals(options.GetType().GetProperty("ThinkingEffort")!.GetValue(options),
                Contract("Models.ThinkingEffort").GetField("High")!.GetValue(null)) ||
            options.GetType().GetProperty("EnableWebSearch")!.GetValue(options) is not true ||
            api.GetMethod("ChatWithImageStreamAsync", new[] { typeof(string), typeof(string),
                typeof(Action<>).MakeGenericType(stream), typeof(byte[]), typeof(string), options.GetType(), typeof(CancellationToken) }) == null)
            throw new Exception("Image stream contract");

        string content = "";
        Action<string, string, string> sink = (text, _, _) => content = text;
        var callback = (Delegate)Call("CreateStreamCallback", stream, sink)!;
        void Send(string text, string status = "")
        {
            var data = Activator.CreateInstance(stream)!;
            stream.GetProperty("ContentDelta")!.SetValue(data, text);
            stream.GetProperty("Status")!.SetValue(data, status);
            callback.DynamicInvoke(data);
        }
        Send("查找中");
        Send("", "answering");
        Send("第");
        Send("一课");
        if (content != "第一课") throw new Exception("Stream reset or accumulation");

        var request = Activator.CreateInstance(Enhanced("AgentRequest"), "test")!;
        Call("SetReasoningLevel", request, "High");
        if (request.GetType().GetProperty("ReasoningLevel")!.GetValue(request)?.ToString() != "High" ||
            enhanced.GetMethod("TryAnswerAgentQuestion", new[] { typeof(Guid), typeof(string) })?.ReturnType != typeof(bool) ||
            enhanced.GetMethod("RecognizeSpeechAsync")?.GetParameters()[0].ParameterType != typeof(ReadOnlyMemory<byte>))
            throw new Exception("Enhanced API contract");
        var id = Guid.NewGuid();
        var question = Activator.CreateInstance(Enhanced("AgentQuestion"), id, Guid.NewGuid(), "科目", "复习", new[] { "语文", "数学" });
        var updateType = Enhanced("AgentUpdate");
        var update = Activator.CreateInstance(updateType, Enum.Parse(Enhanced("AgentUpdateKind"), "QuestionAsked"), "", null)!;
        updateType.GetProperty("Question")!.SetValue(update, question);
        updateType.GetProperty("CompactionStatus")!.SetValue(update, Enum.Parse(Enhanced("AgentCompactionStatus"), "Completed"));
        updateType.GetProperty("ContextCompactions")!.SetValue(update, 2);
        AiAgentUpdate? received = null;
        Action<AiAgentUpdate> receive = u => received = u;
        ((Delegate)Call("CreateAgentUpdateCallback", updateType, receive)!).DynamicInvoke(update);
        if (received?.Question?.Id != id || received.Question.Options.Count != 2 ||
            received.CompactionStatus != "Completed" || received.ContextCompactions != 2)
            throw new Exception("Agent event conversion");
        if (enhanced.GetMethod("SetAgentWorkspaceAsync") == null ||
            enhanced.GetMethod("WatchAgentHistoryAsync") == null ||
            enhanced.GetMethod("CreateAgentSessionAsync", new[] { typeof(CancellationToken) }) == null ||
            enhanced.GetMethod("SelectAgentSessionAsync", new[] { typeof(Guid), typeof(CancellationToken) }) == null ||
            enhanced.GetMethod("DeleteAgentSessionAsync", new[] { typeof(Guid), typeof(CancellationToken) }) == null ||
            enhanced.GetProperty("ChatReasoningLevel") == null) throw new Exception("Session API contract");
        var success = Enum.Parse(Enhanced("AgentStatus"), "Completed");
        var sessions = Array.CreateInstance(Enhanced("AgentSession"), 1);
        var turns = Array.CreateInstance(Enhanced("AgentTurn"), 1);
        turns.SetValue(Activator.CreateInstance(Enhanced("AgentTurn"), Guid.NewGuid(), "任务", "完成", DateTimeOffset.UtcNow, success, 0), 0);
        var session = Activator.CreateInstance(Enhanced("AgentSession"), id, "示例", DateTimeOffset.UtcNow, turns)!;
        session.GetType().GetProperty("WorkspacePath")!.SetValue(session, @"C:\example");
        sessions.SetValue(session, 0);
        var history = Activator.CreateInstance(Enhanced("AgentHistory"), success, id, sessions, false, null)!;
        history.GetType().GetProperty("CurrentContext")!.SetValue(history,
            Activator.CreateInstance(Enhanced("AgentContext"), 900, 3000, true, false, 0));
        var result = Call("ReadHistory", history)!;
        var current = result.GetType().GetProperty("Current")!.GetValue(result)!;
        var context = result.GetType().GetProperty("Context")!.GetValue(result)!;
        if (current.GetType().GetProperty("Workspace")!.GetValue(current) as string != @"C:\example" ||
            context.GetType().GetProperty("Used")!.GetValue(context) as int? != 900) throw new Exception("Session conversion");
        Console.WriteLine("API contract passed: " + assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
    }
}
