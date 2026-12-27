using System.Text;

namespace ClassSidePocket.Services.Ai;

/// <summary>
/// 流式增量累积器（0.12.0.2，修复 PockAi 思考过程乱码）。
/// </summary>
/// <remarks>
/// 约定：**桥接层与气泡层之间，sink 永远收到「全量文本」**，气泡只做覆盖式显示。
/// <para>
/// 背景（BUGS-2026-12-26 Bug3）：PR #2 把桥接改成「快照优先 + 每个 answering 清空缓冲」，
/// 气泡改成覆盖式显示——两处各自自洽，但 AIIsland alpha.34 的 <c>Reasoning</c> 属性
/// 并不是完整快照（与 <c>Content</c> 语义不一致），于是思考缓冲被反复归零，
/// 气泡永远只显示最新一两个字（表现为「原地重复显示第一个、第二个、第三个字」）。
/// </para>
/// <para>
/// 本类把两路语义分开处理：
/// 正文——快照优先（<c>Content</c> 在 alpha.34 上是真全量，PR #2 靠它修掉了正文重复）；
/// 思考——一律累积（增量单调不回退，哪怕来源语义不明也不会「越显示越短」）。
/// <c>answering</c> 状态只在**首次进入**时清一次正文，不再每个 update 都清。
/// </para>
/// </remarks>
public sealed class AiStreamAccumulator
{
    private readonly StringBuilder _text = new();
    private readonly StringBuilder _thought = new();
    private bool _answering;

    /// <summary>当前正文全量。</summary>
    public string Text => _text.ToString();

    /// <summary>当前思考全量。</summary>
    public string Thought => _thought.ToString();

    /// <summary>是否已进入正文阶段（首次 answering 之后为 true）。</summary>
    public bool AnsweringStarted => _answering;

    /// <summary>状态推送：<c>answering</c> 只在首次进入时清一次正文，思考缓冲不动。</summary>
    public void PushStatus(string? status)
    {
        if (status != "answering" || _answering)
        {
            return;
        }

        _answering = true;
        _text.Clear();
    }

    /// <summary>正文增量：快照（非空）优先覆盖，否则把 delta 追加到已累积文本后。</summary>
    public void PushContent(string? snapshot, string? delta)
    {
        if (!string.IsNullOrEmpty(snapshot))
        {
            _text.Clear();
            _text.Append(snapshot);
        }
        else if (!string.IsNullOrEmpty(delta))
        {
            _text.Append(delta);
        }
    }

    /// <summary>思考增量：一律追加（delta 优先，缺失时把 thinking 当增量），绝不回退。</summary>
    public void PushReasoning(string? thinking, string? delta)
    {
        var piece = !string.IsNullOrEmpty(delta) ? delta : thinking;
        if (!string.IsNullOrEmpty(piece))
        {
            _thought.Append(piece);
        }
    }
}
