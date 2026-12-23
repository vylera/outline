using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Outline;

public sealed record BodyMatch(
    string RelativePath,
    string FullPath,
    string Name,
    int StartLine,
    int EndLine,
    string Source);

public sealed record CallSignature(
    string RelativePath,
    string FullPath,
    int Line,
    string Name,
    string Signature);

public static partial class CallScanner
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    public static List<CallSignature> FindCalledSignatures(
        IReadOnlyList<FileScanResult> allResults,
        IReadOnlyList<BodyMatch> bodyMatches)
    {
        var calledNames = new HashSet<string>(StringComparer.Ordinal);
        var selfKeys = new HashSet<(string FullPath, int StartLine, int EndLine)>();

        var resultByPath = allResults.ToDictionary(r => Path.GetFullPath(r.FullPath), StringComparer.OrdinalIgnoreCase);

        foreach (var match in bodyMatches)
        {
            var full = Path.GetFullPath(match.FullPath);
            selfKeys.Add((full, match.StartLine, match.EndLine));

            if (!string.Equals(Path.GetExtension(full), ".cs", StringComparison.OrdinalIgnoreCase))
                continue;

            var tree = resultByPath.TryGetValue(full, out var scan) && scan.SyntaxTree is not null
                ? scan.SyntaxTree
                : CSharpSyntaxTree.ParseText(File.ReadAllText(full), ParseOptions, path: full);
            var root = tree.GetRoot();

            foreach (var inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var lineSpan = inv.GetLocation().GetLineSpan();
                var invStart = lineSpan.StartLinePosition.Line + 1;
                if (invStart < match.StartLine || invStart > match.EndLine)
                    continue;

                var name = ExtractInvokedName(inv.Expression);
                if (!string.IsNullOrEmpty(name))
                    calledNames.Add(name);
            }
        }

        if (calledNames.Count == 0)
            return [];

        var signatures = new List<CallSignature>();
        var fileLineCache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        foreach (var result in allResults)
        {
            if (result.ErrorLine is not null)
                continue;

            var full = Path.GetFullPath(result.FullPath);

            foreach (var type in result.Types)
            {
                if (type.Kind == "function" && calledNames.Contains(type.Name))
                {
                    if (!selfKeys.Contains((full, type.StartLine, type.EndLine)))
                    {
                        var sig = ExtractSignature(full, type.StartLine, type.EndLine, fileLineCache);
                        signatures.Add(new CallSignature(result.RelativePath, full, type.Line, type.Name, sig));
                    }
                }

                foreach (var member in type.Members)
                {
                    if (member.Kind != "method" || !calledNames.Contains(member.Name))
                        continue;

                    if (selfKeys.Contains((full, member.StartLine, member.EndLine)))
                        continue;

                    var sig = ExtractSignature(full, member.StartLine, member.EndLine, fileLineCache);
                    signatures.Add(new CallSignature(result.RelativePath, full, member.Line, member.Name, sig));
                }
            }
        }

        return signatures;
    }

    private static string? ExtractInvokedName(ExpressionSyntax expr) => expr switch
    {
        IdentifierNameSyntax id => id.Identifier.Text,
        GenericNameSyntax gen => gen.Identifier.Text,
        MemberAccessExpressionSyntax ma => ma.Name.Identifier.Text,
        MemberBindingExpressionSyntax mb => mb.Name.Identifier.Text,
        _ => null
    };

    private static string ExtractSignature(
        string fullPath,
        int startLine,
        int endLine,
        Dictionary<string, string[]> fileLineCache)
    {
        if (!fileLineCache.TryGetValue(fullPath, out var lines))
        {
            try
            {
                lines = File.ReadAllLines(fullPath);
            }
            catch
            {
                return "";
            }
            fileLineCache[fullPath] = lines;
        }

        var parts = new List<string>();
        var s = Math.Max(0, startLine - 1);
        var e = Math.Min(lines.Length - 1, endLine - 1);

        for (var i = s; i <= e; i++)
        {
            var trimmed = lines[i].Trim();
            // Skip attribute lines when building compact signature
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                continue;

            var cut = FindBodyDelimiter(trimmed);
            if (cut >= 0)
            {
                var before = trimmed[..cut].Trim();
                if (before.Length > 0)
                    parts.Add(before);
                break;
            }

            if (trimmed.Length > 0)
                parts.Add(trimmed);
        }

        return WhitespaceRegex().Replace(string.Join(' ', parts), " ").Trim();
    }

    private static int FindBodyDelimiter(string line)
    {
        var brace = line.IndexOf('{');
        var arrow = line.IndexOf("=>", StringComparison.Ordinal);
        var semi = line.IndexOf(';');

        var best = -1;
        if (brace >= 0) best = brace;
        if (arrow >= 0 && (best < 0 || arrow < best)) best = arrow;
        if (semi >= 0 && (best < 0 || semi < best)) best = semi;
        return best;
    }
}
