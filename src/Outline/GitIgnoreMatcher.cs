using System.Text;
using System.Text.RegularExpressions;

namespace Outline;

public sealed class GitIgnoreRule
{
    public string BaseDirectory { get; }
    public bool IsNegated { get; }
    public bool DirectoryOnly { get; }
    private readonly Regex _regex;

    private GitIgnoreRule(string baseDirectory, bool isNegated, bool directoryOnly, Regex regex)
    {
        BaseDirectory = baseDirectory;
        IsNegated = isNegated;
        DirectoryOnly = directoryOnly;
        _regex = regex;
    }

    public static GitIgnoreRule? Parse(string baseDirectory, string rawLine)
    {
        var line = rawLine.TrimEnd('\r');
        // Strip trailing unescaped spaces
        while (line.EndsWith(' ') && !line.EndsWith("\\ "))
            line = line[..^1];

        if (string.IsNullOrEmpty(line))
            return null;

        if (line.StartsWith('#'))
            return null;

        var negated = false;
        if (line.StartsWith('!'))
        {
            negated = true;
            line = line[1..];
        }
        else if (line.StartsWith("\\#") || line.StartsWith("\\!"))
        {
            line = line[1..];
        }

        if (string.IsNullOrEmpty(line))
            return null;

        var directoryOnly = line.EndsWith('/');
        if (directoryOnly)
            line = line.TrimEnd('/');

        if (string.IsNullOrEmpty(line))
            return null;

        var anchored = line.Contains('/');
        if (line.StartsWith('/'))
            line = line[1..];

        var regex = CompileGlob(line, anchored);
        return new GitIgnoreRule(baseDirectory, negated, directoryOnly, regex);
    }

    public bool Matches(string fullPath, bool isDirectory)
    {
        if (DirectoryOnly && !isDirectory)
            return false;

        var rel = Path.GetRelativePath(BaseDirectory, fullPath).Replace('\\', '/');
        if (rel == "." || rel.StartsWith("../", StringComparison.Ordinal))
            return false;

        return _regex.IsMatch(rel);
    }

    private static Regex CompileGlob(string pattern, bool anchored)
    {
        var sb = new StringBuilder();
        sb.Append(anchored ? "^" : "(?:^|/)");

        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '\\' && i + 1 < pattern.Length)
            {
                sb.Append(Regex.Escape(pattern[++i].ToString()));
            }
            else if (c == '*')
            {
                if (i + 1 < pattern.Length && pattern[i + 1] == '*')
                {
                    if (i + 2 < pattern.Length && pattern[i + 2] == '/')
                    {
                        sb.Append("(?:.*/)?");
                        i += 2;
                    }
                    else
                    {
                        sb.Append(".*");
                        i += 1;
                    }
                }
                else
                {
                    sb.Append("[^/]*");
                }
            }
            else if (c == '?')
            {
                sb.Append("[^/]");
            }
            else if (c == '[')
            {
                var close = pattern.IndexOf(']', i + 1);
                if (close > i + 1)
                {
                    var content = pattern[(i + 1)..close];
                    if (content.StartsWith('!'))
                        content = "^" + content[1..];
                    sb.Append('[').Append(content).Append(']');
                    i = close;
                }
                else
                {
                    sb.Append("\\[");
                }
            }
            else
            {
                sb.Append(Regex.Escape(c.ToString()));
            }
        }

        sb.Append("(?:$|/)");
        return new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }
}

public sealed class GitIgnoreMatcher
{
    private readonly List<GitIgnoreRule> _rules = [];

    public void AddFile(string gitIgnorePath)
    {
        var baseDir = Path.GetDirectoryName(gitIgnorePath);
        if (baseDir is null || !File.Exists(gitIgnorePath))
            return;

        string[] lines;
        try
        {
            lines = File.ReadAllLines(gitIgnorePath);
        }
        catch
        {
            return;
        }

        foreach (var line in lines)
        {
            var rule = GitIgnoreRule.Parse(baseDir, line);
            if (rule is not null)
                _rules.Add(rule);
        }
    }

    public bool IsIgnored(string fullPath, bool isDirectory)
    {
        var ignored = false;
        foreach (var rule in _rules)
        {
            if (rule.Matches(fullPath, isDirectory))
                ignored = !rule.IsNegated;
        }
        return ignored;
    }

    public GitIgnoreMatcher Snapshot()
    {
        var copy = new GitIgnoreMatcher();
        copy._rules.AddRange(_rules);
        return copy;
    }
}
