using System.Collections.Generic;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace ClassSidePocket.Services.Ai;

/// <summary>
/// AI 回复的轻量 Markdown 渲染（0.11.0.0-dev.1 从 AiCard 抽到公共层，
/// 传统 AI 卡与 PockAi 卡共用）。
/// </summary>
/// <remarks>
/// 不引第三方 Markdown 库：教室场景高频的语法就这几样，正则一次扫描按组分发，
/// 其余文本原样显示。解析失败不可能抛异常——正则全程只读。
/// </remarks>
public static class AiMarkdown
{
    private static readonly Regex InlinePattern =
        new(@"\*\*(?<bold>[^*]+)\*\*|\*(?<italic>[^*\s][^*]*?)\*|`(?<code>[^`]+)`",
            RegexOptions.Compiled);

    /// <summary>
    /// 把 Markdown 文本渲染进目标 TextBlock 的 Inlines。
    /// </summary>
    public static void Build(TextBlock target, string text, IBrush foreground, double codeFontSize = 11)
    {
        // Avalonia 的 TextBlock.Inlines 标注可空：统一取局部变量并按需创建，消除 CS8602
        var inlines = target.Inlines ??= new InlineCollection();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var inCodeBlock = false;
        var codeBuffer = new List<string>();

        foreach (var raw in lines)
        {
            if (inCodeBlock)
            {
                if (raw.TrimStart().StartsWith("```"))
                {
                    FlushCodeBlock(target, codeBuffer, codeFontSize);
                    inCodeBlock = false;
                }
                else
                {
                    codeBuffer.Add(raw);
                }

                continue;
            }

            var trimmed = raw.TrimStart();
            if (trimmed.StartsWith("```"))
            {
                inCodeBlock = true;
                continue;
            }

            if (inlines.Count > 0)
            {
                inlines.Add(new LineBreak());
            }

            // 标题：# ~ ####，加粗并按级别放大字号
            var headerLevel = 0;
            while (headerLevel < trimmed.Length && trimmed[headerLevel] == '#')
            {
                headerLevel++;
            }

            if (headerLevel is >= 1 and <= 4 && headerLevel < trimmed.Length && trimmed[headerLevel] == ' ')
            {
                AppendStyledRuns(target, trimmed[(headerLevel + 1)..], foreground,
                    bold: true, fontSize: headerLevel switch { 1 => 15, 2 => 14, _ => 13 });
                continue;
            }

            // 无序列表
            if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ") || trimmed.StartsWith("• "))
            {
                inlines.Add(new Run("•  ") { Foreground = foreground });
                AppendStyledRuns(target, trimmed[2..], foreground);
                continue;
            }

            // 有序列表：1. / 1、 / 1)
            var ordered = Regex.Match(trimmed, @"^(\d{1,2})[.、)]\s*");
            if (ordered.Success)
            {
                inlines.Add(new Run(ordered.Groups[1].Value + ". ") { Foreground = foreground });
                AppendStyledRuns(target, trimmed[ordered.Length..], foreground);
                continue;
            }

            AppendStyledRuns(target, raw, foreground);
        }

        // 未闭合的 ``` 代码块兜底：有多少渲染多少
        if (inCodeBlock)
        {
            FlushCodeBlock(target, codeBuffer, codeFontSize);
        }
    }

    private static void FlushCodeBlock(TextBlock target, List<string> buffer, double codeFontSize = 11)
    {
        if (buffer.Count == 0)
        {
            return;
        }

        var inlines = target.Inlines ??= new InlineCollection();
        if (inlines.Count > 0)
        {
            inlines.Add(new LineBreak());
        }

        inlines.Add(new Run(string.Join('\n', buffer))
        {
            FontFamily = new FontFamily("Consolas, Courier New"),
            FontSize = codeFontSize,
            Foreground = new SolidColorBrush(Color.Parse("#FF9CD3F5"))
        });
    }

    private static void AppendStyledRuns(TextBlock target, string text, IBrush foreground,
        bool bold = false, double? fontSize = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var inlines = target.Inlines ??= new InlineCollection();
        var last = 0;
        // Matches 返回非泛型集合，直接 foreach 会得到 object?，显式 Cast 消除可空告警
        foreach (Match match in InlinePattern.Matches(text).Cast<Match>())
        {
            if (match.Index > last)
            {
                inlines.Add(MakeRun(text[last..match.Index], foreground, bold, fontSize));
            }

            if (match.Groups["bold"].Success)
            {
                inlines.Add(MakeRun(match.Groups["bold"].Value, foreground, true, fontSize));
            }
            else if (match.Groups["italic"].Success)
            {
                var run = MakeRun(match.Groups["italic"].Value, foreground, bold, fontSize);
                run.FontStyle = FontStyle.Italic;
                inlines.Add(run);
            }
            else if (match.Groups["code"].Success)
            {
                var codeRun = new Run(match.Groups["code"].Value)
                {
                    FontFamily = new FontFamily("Consolas, Courier New"),
                    Foreground = new SolidColorBrush(Color.Parse("#FF9CD3F5"))
                };
                if (fontSize is { } size)
                {
                    codeRun.FontSize = size; // 标题段里的行内代码跟随标题字号
                }

                inlines.Add(codeRun);
            }

            last = match.Index + match.Length;
        }

        if (last < text.Length)
        {
            inlines.Add(MakeRun(text[last..], foreground, bold, fontSize));
        }
    }

    private static Run MakeRun(string value, IBrush foreground, bool bold, double? fontSize)
    {
        var run = new Run(value)
        {
            Foreground = foreground,
            FontWeight = bold ? FontWeight.Bold : FontWeight.Normal
        };
        if (fontSize is { } size)
        {
            run.FontSize = size;
        }

        return run;
    }
}
