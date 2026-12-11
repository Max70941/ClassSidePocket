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
/// 一次对话的结果：回复文本 + 本次消耗的 token 数。
/// </summary>
public sealed record AiReply(string Content, int Tokens);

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

            var user = messages.LastOrDefault(m => m.Role == "user").Content;
            if (string.IsNullOrWhiteSpace(user))
            {
                throw new InvalidOperationException("没有可发送的提问内容。");
            }

            var answer = await AiIslandBridge.ChatAsync(system, user, cancellationToken);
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
