using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Outline;

public sealed record RefHit(int Line, string Text);

public sealed record FileRefGroup(
    string RelativePath,
    string FullPath,
    IReadOnlyList<RefHit> Hits,
    string? ErrorLine);

public static class RefScanner
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    public static List<FileRefGroup> FindRefs(IReadOnlyList<FileScanResult> results, string name)
    {
        var groups = new List<FileRefGroup>();
        var tsRegex = new Regex($@"\b{Regex.Escape(name)}\b", RegexOptions.Compiled);

        foreach (var result in results)
        {
            if (result.ErrorLine is not null)
            {
                groups.Add(new FileRefGroup(result.RelativePath, result.FullPath, [], result.ErrorLine));
                continue;
            }

            var source = result.Source;
            if (source is null)
            {
                try
                {
                    source = File.ReadAllText(result.FullPath);
                }
                catch (Exception ex)
                {
                    groups.Add(new FileRefGroup(result.RelativePath, result.FullPath, [], $"{result.RelativePath}: read error ({ex.Message})"));
                    continue;
                }
            }

            var lines = source.Split('\n');
            var seenLines = new HashSet<int>();
            var hits = new List<RefHit>();

            var ext = Path.GetExtension(result.FullPath);
            if (string.Equals(ext, ".cs", StringComparison.OrdinalIgnoreCase))
            {
                var tree = result.SyntaxTree ?? CSharpSyntaxTree.ParseText(source, ParseOptions, path: result.FullPath);
                var root = tree.GetRoot();
                foreach (var token in root.DescendantTokens())
                {
                    if (!token.IsKind(SyntaxKind.IdentifierToken) || token.Text != name)
                        continue;

                    var lineNum = token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    if (seenLines.Add(lineNum) && lineNum >= 1 && lineNum <= lines.Length)
                        hits.Add(new RefHit(lineNum, lines[lineNum - 1].TrimEnd('\r').Trim()));
                }
            }
            else
            {
                for (var i = 0; i < lines.Length; i++)
                {
                    var raw = lines[i].TrimEnd('\r');
                    var codeOnly = StripLineComment(raw);
                    if (tsRegex.IsMatch(codeOnly))
                        hits.Add(new RefHit(i + 1, raw.Trim()));
                }
            }

            if (hits.Count > 0)
            {
                hits.Sort((a, b) => a.Line.CompareTo(b.Line));
                groups.Add(new FileRefGroup(result.RelativePath, result.FullPath, hits, ErrorLine: null));
            }
        }

        return groups;
    }

    public static Dictionary<string, (int Refs, int Files)> CountIdentifiers(
        IReadOnlyList<FileScanResult> results,
        HashSet<string> targetNames)
    {
        var counts = new Dictionary<string, (int Refs, int Files)>(StringComparer.Ordinal);
        if (targetNames.Count == 0)
            return counts;

        var wordRegex = new Regex(@"\b[A-Za-z_][A-Za-z0-9_]*\b", RegexOptions.Compiled);

        foreach (var result in results)
        {
            if (result.ErrorLine is not null)
                continue;

            var source = result.Source;
            if (source is null)
            {
                try
                {
                    source = File.ReadAllText(result.FullPath);
                }
                catch
                {
                    continue;
                }
            }

            var fileSeen = new HashSet<string>(StringComparer.Ordinal);
            var ext = Path.GetExtension(result.FullPath);
            if (string.Equals(ext, ".cs", StringComparison.OrdinalIgnoreCase))
            {
                var tree = result.SyntaxTree ?? CSharpSyntaxTree.ParseText(source, ParseOptions, path: result.FullPath);
                var root = tree.GetRoot();
                foreach (var token in root.DescendantTokens())
                {
                    if (!token.IsKind(SyntaxKind.IdentifierToken))
                        continue;

                    var text = token.Text;
                    if (!targetNames.Contains(text))
                        continue;

                    counts.TryGetValue(text, out var cur);
                    var files = fileSeen.Add(text) ? cur.Files + 1 : cur.Files;
                    counts[text] = (cur.Refs + 1, files);
                }
            }
            else
            {
                foreach (var line in source.Split('\n'))
                {
                    var codeOnly = StripLineComment(line.TrimEnd('\r'));
                    foreach (Match m in wordRegex.Matches(codeOnly))
                    {
                        var text = m.Value;
                        if (!targetNames.Contains(text))
                            continue;

                        counts.TryGetValue(text, out var cur);
                        var files = fileSeen.Add(text) ? cur.Files + 1 : cur.Files;
                        counts[text] = (cur.Refs + 1, files);
                    }
                }
            }
        }

        return counts;
    }

    private static string StripLineComment(string line)
    {
        var idx = line.IndexOf("//", StringComparison.Ordinal);
        if (idx < 0)
            return line;
        // Avoid stripping URLs like http:// or strings containing //
        if (idx > 0 && line[idx - 1] == ':')
            return line;
        return line[..idx];
    }
}
