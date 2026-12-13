using System.IO;
using System.Text;
using CSharpCodeAnalyst.CodeGraph.Graph;
using CSharpCodeAnalyst.Resources;

namespace CSharpCodeAnalyst.Features.CodePreview;

public sealed record SourceCodeLine(int LineNumber, string Text, bool IsTarget);

public sealed record SourceSnippetResult(
    IReadOnlyList<SourceCodeLine> Lines,
    int TargetLineIndex,
    string? ErrorMessage = null,
    string? NoticeMessage = null);

public interface ISourceCodeSnippetReader
{
    SourceSnippetResult Read(SourceLocation location);
}

/// <summary>
///     Reads source code lines for the preview window. Regular source files are loaded in full so the
///     user can scroll freely inside the virtualized viewer; very large files fall back to a bounded
///     window around the target line so gigantic generated files never stall the UI.
/// </summary>
public sealed class SourceCodeSnippetReader : ISourceCodeSnippetReader
{
    internal const long DefaultMaxFullFileBytes = 2 * 1024 * 1024; // 2 MB
    internal const int DefaultMaxFullFileLines = 20_000;
    internal const int DefaultWindowBefore = 100;
    internal const int DefaultWindowAfter = 300;
    private const string TabReplacement = "    ";

    private readonly long _maxFullFileBytes;
    private readonly int _maxFullFileLines;
    private readonly int _windowBefore;
    private readonly int _windowAfter;

    public SourceCodeSnippetReader(
        long maxFullFileBytes = DefaultMaxFullFileBytes,
        int maxFullFileLines = DefaultMaxFullFileLines,
        int windowBefore = DefaultWindowBefore,
        int windowAfter = DefaultWindowAfter)
    {
        _maxFullFileBytes = maxFullFileBytes;
        _maxFullFileLines = maxFullFileLines;
        _windowBefore = windowBefore;
        _windowAfter = windowAfter;
    }

    public SourceSnippetResult Read(SourceLocation location)
    {
        if (string.IsNullOrWhiteSpace(location.File) || !File.Exists(location.File))
        {
            var displayPath = string.IsNullOrWhiteSpace(location.File) ? "(unknown)" : location.File;
            return new SourceSnippetResult([], -1, string.Format(Strings.CodePreview_FileNotFound, displayPath));
        }

        var targetLine = Math.Max(1, location.Line);

        try
        {
            var fileInfo = new FileInfo(location.File);
            if (fileInfo.Length > _maxFullFileBytes)
            {
                return ReadWindow(location.File, targetLine);
            }

            return ReadFullOrFallbackToWindow(location.File, targetLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SourceSnippetResult([], -1, string.Format(Strings.CodePreview_ReadError, ex.Message));
        }
    }

    private SourceSnippetResult ReadFullOrFallbackToWindow(string filePath, int targetLine)
    {
        var lines = new List<SourceCodeLine>();
        var targetIndex = -1;
        var lineNumber = 0;

        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        while (reader.ReadLine() is { } rawLine)
        {
            lineNumber++;
            if (lineNumber > _maxFullFileLines)
            {
                return ReadWindow(filePath, targetLine);
            }

            var isTarget = lineNumber == targetLine;
            if (isTarget)
            {
                targetIndex = lines.Count;
            }

            lines.Add(new SourceCodeLine(lineNumber, ExpandTabs(rawLine), isTarget));
        }

        if (lines.Count == 0)
        {
            return new SourceSnippetResult([], -1);
        }

        if (targetIndex < 0)
        {
            // Target line exceeded EOF (e.g. file was edited since parse) — clamp cleanly to last line.
            targetIndex = lines.Count - 1;
            var last = lines[targetIndex];
            lines[targetIndex] = last with { IsTarget = true };
        }

        return new SourceSnippetResult(lines, targetIndex);
    }

    private SourceSnippetResult ReadWindow(string filePath, int targetLine)
    {
        var startLine = Math.Max(1, targetLine - _windowBefore);
        var endLine = targetLine + _windowAfter;
        var lines = new List<SourceCodeLine>();
        var targetIndex = -1;
        var lineNumber = 0;

        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        while (reader.ReadLine() is { } rawLine)
        {
            lineNumber++;
            if (lineNumber < startLine)
            {
                continue;
            }

            if (lineNumber > endLine)
            {
                break;
            }

            var isTarget = lineNumber == targetLine;
            if (isTarget)
            {
                targetIndex = lines.Count;
            }

            lines.Add(new SourceCodeLine(lineNumber, ExpandTabs(rawLine), isTarget));
        }

        if (lines.Count == 0)
        {
            return new SourceSnippetResult([], -1);
        }

        if (targetIndex < 0)
        {
            targetIndex = lines.Count - 1;
            var last = lines[targetIndex];
            lines[targetIndex] = last with { IsTarget = true };
        }

        var actualStart = lines[0].LineNumber;
        var actualEnd = lines[^1].LineNumber;
        var notice = string.Format(Strings.CodePreview_TruncatedNotice, actualStart, actualEnd, targetLine);
        return new SourceSnippetResult(lines, targetIndex, NoticeMessage: notice);
    }

    private static string ExpandTabs(string text)
    {
        return text.Contains('\t') ? text.Replace("\t", TabReplacement) : text;
    }
}
