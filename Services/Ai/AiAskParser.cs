using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace ClassSidePocket.Services.Ai;

/// <summary>
/// AI 在正文里提出的一次澄清请求（0.11.0.3-dev1）。
/// </summary>
/// <param name="Question">要问用户的话（人话，直接显示）。</param>
/// <param name="Options">选项，2~4 项，每项已被裁剪到 40 字以内。</param>
/// <param name="Action">用户选完后 AI 会做什么（一句话，可空；仅作说明，不是执行凭证）。</param>
public sealed record AiAskRequest(string Question, IReadOnlyList<string> Options, string? Action = null);

/// <summary>
/// 一次解析的结果。<see cref="Visible"/> 是去掉 &lt;ask&gt; 块后可以显示给用户的正文；
/// <see cref="Ask"/> 只在块已闭合且内容合法时非空。
/// </summary>
public readonly record struct AiAskParseResult(string Visible, AiAskRequest? Ask);

/// <summary>
/// 「AI 提问」的文本协议（0.11.0.3-dev1）。
/// </summary>
/// <remarks>
/// 背景：AIIsland 公开 API 没有 tools 参数，增强层的 Agent 也没有 AskUser 事件，
/// 所以客户端只能自己约定一段文本协议：模型在回答末尾输出 &lt;ask&gt;{json}&lt;/ask&gt;，
/// 这里剥离并解析，卡片渲染成选项按钮。
///
/// 设计约束：
/// ① 只解析 Content，不解析 Reasoning——深度思考时推理里也会出现「A/B/C」，误判会在模型还在思考时就弹选项；
/// ② 流式期间块未闭合时，先扣住标签后的内容，避免用户看到半截 JSON；
/// ③ 解析失败一律降级为普通正文，绝不因为格式问题卡住对话；
/// ④ 这里只做「澄清型」提问，不承担审批语义：Action 只是说明，不能当作执行凭证。
/// </remarks>
public static class AiAskParser
{
    public const string OpenTag = "<ask>";
    public const string CloseTag = "</ask>";

    /// <summary>最多渲染几个选项：超过就截断，覆盖层放不下更多。</summary>
    public const int MaxOptions = 4;

    /// <summary>选项文本上限，避免一个长句把按钮撑成多行。</summary>
    private const int MaxOptionLength = 40;

    /// <summary>
    /// 追加到 system prompt 末尾的协议段。只在用户开启 AskUser 时注入，
    /// 且明确「能直接答就不要问」，避免模型把每轮都变成问卷。
    /// </summary>
    public const string Protocol = """

【澄清协议】当且仅当缺少关键信息、无法继续时，在回答的最后追加一个块（不要用代码块包裹）：
<ask>{"question":"要问用户的话","action":"用户选完后你会做什么，一句话，可省略","options":["选项1","选项2"]}</ask>
要求：options 为 2~4 项，每项不超过 20 字；能直接回答就不要提问；块外不要重复问题；除这个块外不要输出 JSON。
""";

    /// <summary>把协议段接到用户自己的 system prompt 后面（不改动原文）。</summary>
    public static string AppendProtocol(string? systemPrompt)
        => string.IsNullOrWhiteSpace(systemPrompt) ? Protocol.TrimStart() : systemPrompt.TrimEnd() + Protocol;

    /// <summary>
    /// 解析一段（可能是流式中的）正文。
    /// </summary>
    /// <param name="content">累计正文（AIIsland 的 Content 是完整快照）。</param>
    /// <param name="final">true = 本轮已结束：未闭合的块按普通正文处理，不吞内容。</param>
    public static AiAskParseResult Parse(string? content, bool final = false)
    {
        if (string.IsNullOrEmpty(content))
        {
            return new("", null);
        }

        var visible = new StringBuilder(content.Length);
        AiAskRequest? first = null;
        var cursor = 0;

        while (true)
        {
            var open = content.IndexOf(OpenTag, cursor, StringComparison.OrdinalIgnoreCase);
            if (open < 0)
            {
                visible.Append(content, cursor, content.Length - cursor);
                break;
            }

            visible.Append(content, cursor, open - cursor);

            var bodyStart = open + OpenTag.Length;
            var close = content.IndexOf(CloseTag, bodyStart, StringComparison.OrdinalIgnoreCase);
            if (close < 0)
            {
                if (final)
                {
                    // 结束时仍未闭合：剥掉标签本身，把内容当正文，宁可显示也不要吞掉半段回答。
                    visible.Append(content, bodyStart, content.Length - bodyStart);
                }

                // 流式中途：标签后的内容先扣住，等下一次快照。
                break;
            }

            if (first is null)
            {
                first = TryParseBody(content[bodyStart..close]);
                if (first is null)
                {
                    // 块完整但内容不合法：把块里的文字还给用户，
                    // 宁可显示一段格式坏掉的内容，也不要留一个空白气泡。
                    var raw = StripFence(content[bodyStart..close]).Trim();
                    if (raw.Length > 0)
                    {
                        if (visible.Length > 0 && !char.IsWhiteSpace(visible[^1]))
                        {
                            visible.Append('\n');
                        }

                        visible.Append(raw);
                    }
                }
            }

            cursor = close + CloseTag.Length;
        }

        var text = visible.ToString().Trim();
        if (text.Length == 0 && first is null && final)
        {
            // 整段只有坏块：把原始文本还回去，让用户至少看到模型说了什么。
            text = content.Replace(OpenTag, "", StringComparison.OrdinalIgnoreCase)
                .Replace(CloseTag, "", StringComparison.OrdinalIgnoreCase).Trim();
        }

        return new(text, first);
    }

    /// <summary>
    /// 用户点选后发回的内容：自包含（原请求 + 问题 + 选择），
    /// 因为 AIIsland 的 ChatStreamAsync 只收 system + 单条 user，不携带历史。
    /// </summary>
    public static string BuildFollowUp(string? originalPrompt, AiAskRequest ask, string option)
    {
        var text = new StringBuilder();
        text.AppendLine("（接续上一轮提问）");
        if (!string.IsNullOrWhiteSpace(originalPrompt))
        {
            text.AppendLine($"原始请求：{originalPrompt.Trim()}");
        }

        text.AppendLine($"你的提问：{ask.Question}");
        if (!string.IsNullOrWhiteSpace(ask.Action))
        {
            text.AppendLine($"你计划的处理：{ask.Action.Trim()}");
        }

        text.AppendLine($"用户选择：{option}");
        text.Append("以上信息已确认，请直接继续完成原始请求，不要重复提问。");
        return text.ToString();
    }

    /// <summary>解析 &lt;ask&gt; 里的 JSON；兼容 markdown 代码块包裹和中文引号等常见脏数据。</summary>
    private static AiAskRequest? TryParseBody(string body)
    {
        var json = StripFence(body);
        var start = json.IndexOf('{');
        var end = json.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json[start..(end + 1)]);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var question = ReadString(root, "question") ?? ReadString(root, "q") ?? "";
            question = question.Trim();
            if (question.Length == 0)
            {
                return null;
            }

            var action = ReadString(root, "action")?.Trim();
            var options = new List<string>();
            if (root.TryGetProperty("options", out var array) && array.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in array.EnumerateArray())
                {
                    var label = item.ValueKind switch
                    {
                        JsonValueKind.String => item.GetString(),
                        JsonValueKind.Object => ReadString(item, "label") ?? ReadString(item, "text"),
                        _ => null
                    };
                    AddOption(options, label);
                }
            }

            // 没有选项就不弹覆盖层：这叫「提问」，用户在输入框里回答即可，不该假装成选择题。
            if (options.Count == 0)
            {
                return null;
            }

            return new AiAskRequest(question,
                options.Take(MaxOptions).ToArray(),
                string.IsNullOrWhiteSpace(action) ? null : action);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void AddOption(List<string> options, string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        var text = string.Join(' ', label.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0)
        {
            return;
        }

        if (text.Length > MaxOptionLength)
        {
            text = text[..MaxOptionLength] + "…";
        }

        if (!options.Contains(text, StringComparer.Ordinal))
        {
            options.Add(text);
        }
    }

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>去掉 ```json / ``` 包裹；模型偶尔会把 JSON 放进代码块。</summary>
    private static string StripFence(string body)
    {
        var text = body.Trim();
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var firstLine = text.IndexOf('\n');
        if (firstLine < 0)
        {
            return text;
        }

        text = text[(firstLine + 1)..];
        var end = text.LastIndexOf("```", StringComparison.Ordinal);
        return end >= 0 ? text[..end].Trim() : text.Trim();
    }
}
