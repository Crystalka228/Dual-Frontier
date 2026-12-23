using System;
using System.Collections.Generic;
using System.Linq;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Verdicts;
using ModelContextProtocol.Protocol;

namespace DualFrontier.DevBridge.Mcp;

/// <summary>What a tool answers: the text, whose first line is the verdict or the wrong use, and pictures.</summary>
internal static class ToolAnswer
{
    public static CallToolResult Wrong(string message) => Build($"WRONG USE: {message}", isError: true, null);

    /// <summary>The server itself failed before it had a run.</summary>
    public static CallToolResult OfTheTool(Exception exception)
        => Of(RunVerdict.Judge(
            [RunFailures.OfTheTool(exception, "before any run was known")], null, runEnded: false, "", "", null, []));

    /// <summary>The answer with what could not be written, below everything else.</summary>
    public static CallToolResult With(CallToolResult answer, IReadOnlyList<string> notes)
    {
        if (notes.Count > 0)
        {
            answer.Content.OfType<TextContentBlock>().First().Text +=
                string.Concat(notes.Select(note => $"\nNOT WRITTEN: {note}"));
        }

        return answer;
    }

    /// <summary>With <c>full</c>, where, why, the last picture and the log are said also when all went well.</summary>
    public static CallToolResult Of(RunVerdict verdict, string text = "", FrameImage? picture = null, bool full = false)
    {
        string head = full || verdict.Kind != VerdictKind.AsIntended
            ? verdict.Describe(full ? 20 : 30).TrimEnd('\n')
            : verdict.Line;
        return Build(
            text.Length == 0 ? head : head + "\n" + text.TrimEnd('\n'),
            verdict.Kind == VerdictKind.Breakage,
            picture);
    }

    private static CallToolResult Build(string text, bool isError, FrameImage? picture)
    {
        List<ContentBlock> content = [new TextContentBlock { Text = text }];
        if (picture is not null)
        {
            content.Add(ImageContentBlock.FromBytes(picture.ToPng(), "image/png"));
        }

        return new CallToolResult { Content = content, IsError = isError };
    }
}
