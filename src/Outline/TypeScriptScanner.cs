using System.Text.RegularExpressions;

namespace Outline;

/// <summary>
/// Simple line-based scanner for TypeScript / TSX exports.
/// This is intentionally approximate (does not run a full TS parser).
/// </summary>
public static partial class TypeScriptScanner
{
    [GeneratedRegex(@"^\s*export\s+(?:default\s+)?(?:async\s+)?function\s*\*?\s*([A-Za-z_$][\w$]*)\s*(?:<[^>{]*>)?\s*\(([^)]*)\)")]
    private static partial Regex ExportFunctionRegex();

    [GeneratedRegex(@"^\s*export\s+(?:default\s+)?(?:abstract\s+)?(class)\s+([A-Za-z_$][\w$]*)")]
    private static partial Regex ExportClassRegex();

    [GeneratedRegex(@"^\s*export\s+(?:default\s+)?(interface|type|enum)\s+([A-Za-z_$][\w$]*)")]
    private static partial Regex ExportTypeLikeRegex();

    [GeneratedRegex(@"^\s*export\s+(?:declare\s+)?(const|let|var)\s+([A-Za-z_$][\w$]*)")]
    private static partial Regex ExportConstRegex();

    public static FileScanResult Scan(string fullPath, string relativePath, string source)
    {
        var lines = source.Split('\n');
        var types = new List<TypeInfo>();

        for (var i = 0; i < lines.Length; i++)
        {
            var rawLine = lines[i].TrimEnd('\r');
            if (!rawLine.TrimStart().StartsWith("export", StringComparison.Ordinal))
                continue;

            var lineNum = i + 1;

            var fnMatch = ExportFunctionRegex().Match(rawLine);
            if (fnMatch.Success)
            {
                var name = fnMatch.Groups[1].Value;
                var paramNames = ExtractParamNames(fnMatch.Groups[2].Value);
                var endLine = FindEndLine(lines, i);
                types.Add(new TypeInfo(name, $"{name}({paramNames})", lineNum, lineNum, endLine, "function", []));
                continue;
            }

            var classMatch = ExportClassRegex().Match(rawLine);
            if (classMatch.Success)
            {
                var name = classMatch.Groups[2].Value;
                var endLine = FindEndLine(lines, i);
                types.Add(new TypeInfo(name, name, lineNum, lineNum, endLine, "class", []));
                continue;
            }

            var typeMatch = ExportTypeLikeRegex().Match(rawLine);
            if (typeMatch.Success)
            {
                var kind = typeMatch.Groups[1].Value;
                var name = typeMatch.Groups[2].Value;
                var endLine = FindEndLine(lines, i);
                types.Add(new TypeInfo(name, name, lineNum, lineNum, endLine, kind, []));
                continue;
            }

            var constMatch = ExportConstRegex().Match(rawLine);
            if (constMatch.Success)
            {
                var kind = constMatch.Groups[1].Value;
                var name = constMatch.Groups[2].Value;
                var endLine = FindEndLine(lines, i);
                types.Add(new TypeInfo(name, name, lineNum, lineNum, endLine, kind, []));
            }
        }

        return new FileScanResult(relativePath, fullPath, types, ErrorLine: null);
    }

    private static string ExtractParamNames(string rawParams)
    {
        if (string.IsNullOrWhiteSpace(rawParams))
            return "";

        var result = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < rawParams.Length; i++)
        {
            var ch = rawParams[i];
            if (ch is '(' or '{' or '[' or '<') depth++;
            else if (ch is ')' or '}' or ']' or '>') depth--;
            else if (ch == ',' && depth == 0)
            {
                AddParamName(rawParams.AsSpan(start, i - start), result);
                start = i + 1;
            }
        }
        AddParamName(rawParams.AsSpan(start), result);
        return string.Join(", ", result);
    }

    private static void AddParamName(ReadOnlySpan<char> segment, List<string> result)
    {
        var s = segment.Trim();
        if (s.IsEmpty) return;

        // Strip leading rest operator
        if (s.StartsWith("..."))
            s = s[3..].TrimStart();

        // Take identifier before ':', '=', '?' or whitespace
        var end = 0;
        while (end < s.Length && (char.IsLetterOrDigit(s[end]) || s[end] is '_' or '$'))
            end++;

        if (end > 0)
            result.Add(s[..end].ToString());
    }

    private static int FindEndLine(string[] lines, int startIndex)
    {
        var braceDepth = 0;
        var sawBrace = false;

        for (var i = startIndex; i < lines.Length; i++)
        {
            var line = lines[i];
            foreach (var ch in line)
            {
                if (ch == '{')
                {
                    braceDepth++;
                    sawBrace = true;
                }
                else if (ch == '}')
                {
                    braceDepth--;
                    if (sawBrace && braceDepth <= 0)
                        return i + 1;
                }
            }

            if (!sawBrace && line.TrimEnd().EndsWith(';'))
                return i + 1;
        }

        return startIndex + 1;
    }
}
