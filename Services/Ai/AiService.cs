using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClassSidePocket.Models;

namespace ClassSidePocket.Services.Ai;

/// <summary>
/// 一次对话的结果：回复文本 + 本次消耗的 token 数 + 思考过程（0.11.0.0-dev.1 起）。
/// </summary>
public sealed record AiReply(string Content, int Tokens, string Reasoning = "");

/// <summary>
/// 流式对话的一段增量（0.11.0.0-dev.1）。
/// </summary>
/// <param name="Content">累计正文。</param>
/// <param name="Reasoning">累计思考过程（厂商不返回时为空）。</param>
/// <param name="Status">阶段状态：searching / answering / 空。</param>
public sealed record AiStreamProgress(string Content, string Reasoning, string Status = "");

/// <summary>
/// 调用兼容 OpenAI Chat Completions 格式的接口，并尝试从 AIIsland 插件读取已配置好的连接信息。
/// </summary>
public static class AiService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(60)
    };

    /// <summary>
    /// 流式专用客户端：长回答可能超过 60 秒，超时交给 CancellationToken 控制
    /// （0.11.0.0-dev.1）。
    /// </summary>
    private static readonly HttpClient HttpStream = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    /// <summary>
    /// 把「system + 多轮历史 + 当前提问」折叠成单条自包含的 user 消息（0.12.0.2，BUGS-2026-12-26 Bug4）。
    /// </summary>
    /// <remarks>
    /// AIIsland 公开层 <c>ChatStreamAsync</c> / <c>ChatAsync</c> 只收 system + 单条 user、**不带历史**
    /// （HANDOFF §4.5），而 OpenAI 兼容轨道直接发送整个 messages。于是直连轨道必须自己把
    /// <c>_chatHistory</c> 折叠进 user 消息，否则每轮都是全新一问一答（表现为「没有上下文记忆」）。
    /// 纯函数：不读配置、不碰控件，便于逻辑回归覆盖。
    /// </remarks>
    public static string FoldHistoryForSingleTurn(IReadOnlyList<(string Role, string Content)> messages)
    {
        var lastUser = -1;
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (messages[i].Role == "user")
            {
                lastUser = i;
                break;
            }
        }

        if (lastUser < 0)
        {
            return "";
        }

        var question = messages[lastUser].Content;
        var history = new List<(string Role, string Content)>();
        for (var i = 0; i < messages.Count; i++)
        {
            if (i == lastUser || messages[i].Role == "system" || string.IsNullOrWhiteSpace(messages[i].Content))
            {
                continue;
            }

            history.Add(messages[i]);
        }

        if (history.Count == 0)
        {
            return question;
        }

        // 总长兜底：历史太长时从旧到新丢弃，避免单条请求撑爆上下文。
        const int maxHistoryChars = 6000;
        var budget = maxHistoryChars;
        var kept = new List<(string Role, string Content)>();
        for (var i = history.Count - 1; i >= 0; i--)
        {
            var cost = history[i].Content.Length;
            if (budget - cost < 0 && kept.Count > 0)
            {
                break;
            }

            budget -= cost;
            kept.Insert(0, history[i]);
        }

        var sb = new StringBuilder();
        sb.Append("以下是我们之前的对话记录（仅供你了解上下文，不要重复回答其中已经回答过的问题）：\n\n");
        foreach (var (role, content) in kept)
        {
            sb.Append(role == "user" ? "用户：" : "助手：").Append(content).Append('\n');
        }

        sb.Append("\n现在请回答这个新问题：\n").Append(question);
        return sb.ToString();
    }

    /// <summary>
    /// 发起一次对话请求。按 <see cref="AiConfig.EffectiveBackend"/> 分流：
    /// 直连 AIIsland 公开 API / 跟随 AIIsland 配置走 HTTP / 自定义 API 走 HTTP。
    /// </summary>
    public static async Task<AiReply> ChatAsync(
        AiConfig config,
        IReadOnlyList<(string Role, string Content)> messages,
        CancellationToken cancellationToken = default)
    {
        // 轨道 3：直连 AIIsland 公开 API（0.10.10.0）。不经过本地 HTTP 与 Key，
        // 由 AIIsland 自己管理模型、Key 与搜索能力。
        if (config.EffectiveBackend == AiBackend.AiIslandApi)
        {
            var system = messages.FirstOrDefault(m => m.Role == "system").Content;
            if (string.IsNullOrWhiteSpace(system))
            {
                system = config.SystemPrompt;
            }

            // 0.12.0.2（Bug4）：公开层不带历史，这里折叠成自包含消息
            var user = FoldHistoryForSingleTurn(messages);
            if (string.IsNullOrWhiteSpace(user))
            {
                throw new InvalidOperationException("没有可发送的提问内容。");
            }

            var answer = await AiIslandBridge.ChatAsync(system, user, cancellationToken, config.AllowWebSearch);
            var estimated = EstimateTokens(system) + EstimateTokens(user) + EstimateTokens(answer);
            return new AiReply(answer, estimated);
        }

        var effective = Resolve(config);

        if (string.IsNullOrWhiteSpace(effective.Endpoint))
        {
            throw new InvalidOperationException("还没有填写接口地址。");
        }

        if (string.IsNullOrWhiteSpace(effective.ApiKey))
        {
            throw new InvalidOperationException(
                config.EffectiveBackend == AiBackend.FollowConfig ? "跟随 AIIsland 失败：没读到它的 API Key。" : "还没有填写 API Key。");
        }

        // 防误配：http 会把 Bearer Key 明文发出去。只放行 https 与本机回环（调试用途）。
        if (!IsEndpointAllowed(effective.Endpoint))
        {
            throw new InvalidOperationException(
                "接口地址必须是 https://（本机调试可用 http://localhost 或 http://127.0.0.1）。");
        }

        var payload = new
        {
            model = effective.Model,
            temperature = 0.7,
            messages = messages.Select(m => new { role = m.Role, content = m.Content }).ToArray()
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, effective.Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", effective.ApiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var response = await Http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"接口返回 HTTP {(int)response.StatusCode}：{Truncate(body, 300)}");
        }

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"接口返回内容无法解析：{Truncate(body, 300)}");
        }

        var message = choices[0].GetProperty("message");
        var content = message.TryGetProperty("content", out var contentElement)
            ? contentElement.GetString() ?? ""
            : "";

        // 优先用接口返回的真实用量；有些服务不返回 usage，就按字符数估算。
        var tokens = 0;
        if (document.RootElement.TryGetProperty("usage", out var usage) &&
            usage.TryGetProperty("total_tokens", out var total) &&
            total.ValueKind == JsonValueKind.Number)
        {
            tokens = total.GetInt32();
        }

        if (tokens <= 0)
        {
            tokens = messages.Sum(m => EstimateTokens(m.Content)) + EstimateTokens(content);
        }

        return new AiReply(content, tokens);
    }

    /// <summary>
    /// 流式对话（0.11.0.0-dev.1）：边生成边回调累计正文与思考过程。
    /// 直连 AIIsland 轨优先走 <c>ChatStreamAsync</c>（2.1 alpha+ 才有）；
    /// 方法不存在（2.0.0.0 正式版）时降级为一次性问答，不打断使用。
    /// </summary>
    public static async Task<AiReply> ChatStreamAsync(
        AiConfig config,
        IReadOnlyList<(string Role, string Content)> messages,
        Action<AiStreamProgress> onProgress,
        CancellationToken cancellationToken = default)
    {
        // 轨道 3：直连 AIIsland——思考过程与阶段状态都来自它的流式接口
        if (config.EffectiveBackend == AiBackend.AiIslandApi)
        {
            var system = messages.FirstOrDefault(m => m.Role == "system").Content ?? config.SystemPrompt;
            // 0.12.0.2（Bug4）：公开层只收 system + 单条 user，历史在此折叠成自包含消息
            var user = FoldHistoryForSingleTurn(messages);
            if (string.IsNullOrWhiteSpace(user))
            {
                throw new InvalidOperationException("没有可发送的提问内容。");
            }

            var streamed = await AiIslandBridge.TryChatStreamAsync(
                system, user,
                (content, reasoning, status) => onProgress(new AiStreamProgress(content, reasoning, status)),
                cancellationToken, search: config.AllowWebSearch, effort: config.PockAi.ChatEffort);

            if (streamed is not null)
            {
                return streamed;
            }

            // 2.0.0.0 正式版没有 ChatStreamAsync：退回基础问答
            var answer = await AiIslandBridge.ChatAsync(system, user, cancellationToken, config.AllowWebSearch, config.PockAi.ChatEffort);
            onProgress(new AiStreamProgress(answer, ""));
            return new AiReply(answer,
                EstimateTokens(system) + EstimateTokens(user) + EstimateTokens(answer));
        }

        var effective = Resolve(config);
        ValidateHttpConfig(config, effective);

        var payload = new
        {
            model = effective.Model,
            temperature = 0.7,
            stream = true,
            messages = messages.Select(m => new { role = m.Role, content = m.Content }).ToArray()
        };

        // 流式专用客户端：Timeout 交给 CancellationToken（长回答可能超过普通 60s）
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(180));

        using var request = new HttpRequestMessage(HttpMethod.Post, effective.Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", effective.ApiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var response = await HttpStream.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);

        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(timeoutCts.Token);
            throw new InvalidOperationException($"接口返回 HTTP {(int)response.StatusCode}：{Truncate(errorBody, 300)}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var content = new StringBuilder();
        var reasoning = new StringBuilder();

        while (true)
        {
            var line = await reader.ReadLineAsync(timeoutCts.Token);
            if (line is null)
            {
                break;
            }

            // SSE：只关心 data: 行，空行与注释行跳过
            if (line.Length == 0 || line[0] == ':' || !line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var data = line[5..].Trim();
            if (data.Length == 0)
            {
                continue;
            }

            if (data == "[DONE]")
            {
                break;
            }

            AiStreamProgress? progress = null;
            try
            {
                using var document = JsonDocument.Parse(data);
                if (!document.RootElement.TryGetProperty("choices", out var choices) ||
                    choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
                {
                    continue;
                }

                var choice = choices[0];
                if (!choice.TryGetProperty("delta", out var delta))
                {
                    continue;
                }

                if (delta.TryGetProperty("content", out var contentDelta) &&
                    contentDelta.ValueKind == JsonValueKind.String)
                {
                    content.Append(contentDelta.GetString());
                }

                // 思考过程：DeepSeek 系叫 reasoning_content，部分厂商叫 reasoning
                if (delta.TryGetProperty("reasoning_content", out var reasoningDelta) &&
                    reasoningDelta.ValueKind == JsonValueKind.String)
                {
                    reasoning.Append(reasoningDelta.GetString());
                }
                else if (delta.TryGetProperty("reasoning", out var reasoningAlt) &&
                         reasoningAlt.ValueKind == JsonValueKind.String)
                {
                    reasoning.Append(reasoningAlt.GetString());
                }

                progress = new AiStreamProgress(content.ToString(), reasoning.ToString());
            }
            catch (JsonException)
            {
                // 个别服务会插入非 JSON 的心跳行：跳过，不中断整次生成
                continue;
            }

            if (progress is not null)
            {
                onProgress(progress);
            }
        }

        var finalContent = content.ToString();
        var finalReasoning = reasoning.ToString();
        onProgress(new AiStreamProgress(finalContent, finalReasoning));

        return new AiReply(finalContent,
            messages.Sum(m => EstimateTokens(m.Content)) + EstimateTokens(finalContent),
            finalReasoning);
    }

    /// <summary>
    /// 带图片的对话（0.11.0.0-dev.1）。直连 AIIsland 走它的 <c>ChatWithImageAsync</c>
    /// （2.1 alpha+）；自定义 / 跟随配置轨按 OpenAI vision 格式组装 content 数组。
    /// </summary>
    public static async Task<AiReply> ChatWithImageAsync(
        AiConfig config,
        string systemPrompt,
        string userMessage,
        byte[] imageData,
        string? imageMimeType,
        CancellationToken cancellationToken = default,
        Action<AiStreamProgress>? onProgress = null)
    {
        var mime = string.IsNullOrWhiteSpace(imageMimeType) ? "image/png" : imageMimeType;

        if (config.EffectiveBackend == AiBackend.AiIslandApi)
        {
            if (onProgress != null)
            {
                var live = await AiIslandBridge.TryChatStreamAsync(systemPrompt, userMessage,
                    (text, thought, status) => onProgress(new(text, thought, status)), cancellationToken, imageData, mime, config.AllowWebSearch, config.PockAi.ChatEffort);
                if (live != null) return live;
            }
            var streamed = await AiIslandBridge.TryChatWithImageAsync(
                systemPrompt, userMessage, imageData, mime, cancellationToken, config.AllowWebSearch, config.PockAi.ChatEffort);
            if (streamed is null)
            {
                throw new InvalidOperationException(
                    "当前 AIIsland 版本不支持图片问答（需要 2.1.0 及以上的试验版）。");
            }

            return streamed;
        }

        var effective = Resolve(config);
        ValidateHttpConfig(config, effective);

        var dataUri = $"data:{mime};base64,{Convert.ToBase64String(imageData)}";
        var payload = new
        {
            model = effective.Model,
            temperature = 0.7,
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = userMessage },
                        new { type = "image_url", image_url = new { url = dataUri } }
                    }
                }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, effective.Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", effective.ApiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var response = await Http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"接口返回 HTTP {(int)response.StatusCode}：{Truncate(body, 300)}");
        }

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"接口返回内容无法解析：{Truncate(body, 300)}");
        }

        var message = choices[0].GetProperty("message");
        var content = message.TryGetProperty("content", out var contentElement)
            ? contentElement.GetString() ?? ""
            : "";

        return new AiReply(content, EstimateTokens(systemPrompt) + EstimateTokens(userMessage) + EstimateTokens(content));
    }

    /// <summary>
    /// 直连 AIIsland 时读取「当前模型是否支持图片」。非该轨或接口不可用时返回 null（未知）。
    /// </summary>
    public static bool? SupportsVision(AiConfig config)
    {
        if (config.EffectiveBackend != AiBackend.AiIslandApi)
        {
            return null;
        }

        return AiIslandBridge.TryGetVisionSupport(out var supported) ? supported : null;
    }

    /// <summary>HTTP 轨的公共校验（地址 / Key / https 白名单）。</summary>
    private static void ValidateHttpConfig(AiConfig config, AiConfig effective)
    {
        if (string.IsNullOrWhiteSpace(effective.Endpoint))
        {
            throw new InvalidOperationException("还没有填写接口地址。");
        }

        if (string.IsNullOrWhiteSpace(effective.ApiKey))
        {
            throw new InvalidOperationException(
                config.EffectiveBackend == AiBackend.FollowConfig ? "跟随 AIIsland 失败：没读到它的 API Key。" : "还没有填写 API Key。");
        }

        if (!IsEndpointAllowed(effective.Endpoint))
        {
            throw new InvalidOperationException(
                "接口地址必须是 https://（本机调试可用 http://localhost 或 http://127.0.0.1）。");
        }
    }

    /// <summary>
    /// 把配置解析成真正要用的连接信息：跟随 AIIsland 配置时优先取它的配置。
    /// </summary>
    public static AiConfig Resolve(AiConfig config)
    {
        if (config.EffectiveBackend != AiBackend.FollowConfig)
        {
            return config;
        }

        var imported = TryImportFromAiIsland();
        if (imported is null)
        {
            return config;
        }

        return new AiConfig
        {
            Endpoint = string.IsNullOrWhiteSpace(imported.Endpoint) ? config.Endpoint : imported.Endpoint,
            ApiKey = string.IsNullOrWhiteSpace(imported.ApiKey) ? config.ApiKey : imported.ApiKey,
            Model = string.IsNullOrWhiteSpace(imported.Model) ? config.Model : imported.Model,
            SystemPrompt = config.SystemPrompt,
            FollowAiIsland = true,
            Backend = AiBackend.FollowConfig
        };
    }

    /// <summary>
    /// 粗略估算文本的 token 数：中日韩字符按 1 token/字，其余按 4 字符/token。
    /// 只在接口没有返回 usage 时使用。
    /// </summary>
    public static int EstimateTokens(string? text)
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
    /// 尝试从 AIIsland 插件的配置（aisettings.json）里读取 endpoint / apiKey / model。
    /// 找不到或解析失败时返回 null。
    /// </summary>
    public static AiConfig? TryImportFromAiIsland()
    {
        foreach (var root in GetCandidateRoots())
        {
            try
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }

                var file = Directory
                    .EnumerateFiles(root, "aisettings.json", SearchOption.AllDirectories)
                    .FirstOrDefault();

                if (file is null)
                {
                    continue;
                }

                using var document = JsonDocument.Parse(File.ReadAllText(file));
                var element = document.RootElement;

                var config = new AiConfig
                {
                    Endpoint = ReadString(element, "endpoint", "apiUrl", "baseUrl", "url") ?? "",
                    ApiKey = ReadString(element, "apiKey", "key", "token") ?? "",
                    Model = ReadString(element, "model", "modelName") ?? "deepseek-chat"
                };

                if (!string.IsNullOrWhiteSpace(config.ApiKey))
                {
                    return config;
                }
            }
            catch
            {
                // 配置损坏或没有权限时直接跳过，交给用户手动填写
            }
        }

        return null;
    }

    private static IEnumerable<string> GetCandidateRoots()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        yield return Path.Combine(appData, "ClassIsland");
        yield return Path.Combine(localAppData, "ClassIsland");
        yield return Path.Combine(appData, "ClassIsland", "Plugins");
    }

    private static string? ReadString(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }

        return null;
    }

    private static string Truncate(string text, int max)
    {
        return text.Length <= max ? text : text[..max] + "…";
    }

    /// <summary>
    /// 接口地址白名单：https 一律放行；http 仅限本机回环（localhost / 127.0.0.1 / ::1，
    /// 供本地网关调试）。其余明文 http 一律拒绝——Bearer Key 不能裸奔。
    /// </summary>
    private static bool IsEndpointAllowed(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        if (uri.Scheme == Uri.UriSchemeHttp)
        {
            return uri.Host is "localhost" or "127.0.0.1" or "::1";
        }

        return false;
    }
}
