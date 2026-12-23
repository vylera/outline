using System.Text.RegularExpressions;

namespace Outline;

/// <summary>
/// Simple line-based scanner for TypeScript / TSX exports.
/// This is intentionally approximate (does not run a full TS parser).
/// </summary>
public static partial class TypeScriptScanner
{
    [GeneratedRegex(@"^\s*export\s+(?:default\s+)?(?:async\s+)?function\s*\*?\s*([A-Za-z_$][\w$]*)\s*(?:<.*?>)?\s*\(")]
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
                var paramNames = ExtractParamNames(ReadParameters(lines, i, fnMatch.Length));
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

        var lineCount = source.Length == 0 ? 0 : (source[^1] == '\n' ? lines.Length - 1 : lines.Length);
        return new FileScanResult(relativePath, fullPath, types, ErrorLine: null, source, lineCount);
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

        // A destructured object: list the names taken out of it
        if (s[0] == '{')
        {
            var depth = 0;
            for (var i = 0; i < s.Length; i++)
            {
                if (s[i] == '{') depth++;
                else if (s[i] == '}' && --depth == 0)
                {
                    result.Add($"{{{ExtractParamNames(s[1..i].ToString())}}}");
                    return;
                }
            }
            return;
        }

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

    /// <summary>The text between a function's parentheses, which may span lines.</summary>
    private static string ReadParameters(string[] lines, int startIndex, int column)
    {
        var text = new System.Text.StringBuilder();
        var depth = 1;
        for (var i = startIndex; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            var comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0) line = line[..comment];
            for (var c = i == startIndex ? column : 0; c < line.Length; c++)
            {
                if (line[c] == '(') depth++;
                else if (line[c] == ')' && --depth == 0) return text.ToString();
                text.Append(line[c]);
            }
            text.Append(' ');
        }
        return text.ToString();
    }

    /// <summary>
    /// The last line of the declaration: brackets are closed, the line does not end
    /// mid-expression, and the next line of code starts at the left margin.
    /// </summary>
    private static int FindEndLine(string[] lines, int startIndex)
    {
        var depth = 0;
        var inComment = false;
        var inTemplate = false;

        for (var i = startIndex; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            var last = ' '; // last code character, to tell a regex from a division
            for (var c = 0; c < line.Length; c++)
            {
                var ch = line[c];
                var next = c + 1 < line.Length ? line[c + 1] : ' ';
                if (inComment)
                {
                    if (ch == '*' && next == '/') { inComment = false; c++; }
                    continue;
                }
                if (inTemplate)
                {
                    if (ch == '\\') c++;
                    else if (ch == '`') inTemplate = false;
                    continue;
                }
                if (ch == '/' && next == '/') break;
                if (ch == '/' && next == '*') { inComment = true; c++; continue; }
                if (ch == '`') inTemplate = true;
                else if (ch is '\'' or '"' || (ch == '/' && last is ' ' or '(' or '=' or ',' or ':' or '[' or '!' or '&' or '|' or '?' or '{' or ';' && next != '>'))
                    c = SkipQuoted(line, c);
                else if (ch is '{' or '(' or '[') depth++;
                else if (ch is '}' or ')' or ']') depth--;
                if (!char.IsWhiteSpace(ch)) last = ch;
            }

            if (depth > 0 || inComment || inTemplate)
                continue;
            if (line.EndsWith(';'))
                return i + 1;
            if (line.Length == 0 || line[^1] is '=' or '|' or '&' or ',' or '?' or ':' or '+' || line.EndsWith("=>", StringComparison.Ordinal))
                continue;

            var following = i + 1;
            while (following < lines.Length && string.IsNullOrWhiteSpace(lines[following]))
                following++;
            if (following == lines.Length || !(char.IsWhiteSpace(lines[following][0]) || lines[following][0] is '{' or '|' or '&' or '.' or '?' or ':'))
                return i + 1;
        }

        return lines.Length;
    }

    /// <summary>The index of the closing quote on this line, or the opening one if there is none.</summary>
    private static int SkipQuoted(string line, int open)
    {
        for (var c = open + 1; c < line.Length; c++)
        {
            if (line[c] == '\\') c++;
            else if (line[c] == line[open]) return c;
        }
        return open;
    }
}
