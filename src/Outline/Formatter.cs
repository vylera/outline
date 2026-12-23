namespace Outline;

public static class Formatter
{
    public const int DefaultLineLimit = 200;

    public static List<string> FormatOutline(IReadOnlyList<FileScanResult> results)
    {
        var lines = new List<string>();

        foreach (var result in results)
        {
            if (result.ErrorLine is not null)
            {
                lines.Add(result.ErrorLine);
                continue;
            }

            foreach (var type in result.Types)
            {
                if (type.Members.Count > 0)
                {
                    var membersText = string.Join(", ", type.Members.Select(m => $"{m.Display}:{m.Line}"));
                    lines.Add($"{result.RelativePath}:{type.Line} {type.DisplayName}: {membersText}");
                }
                else
                {
                    lines.Add($"{result.RelativePath}:{type.Line} {type.DisplayName}");
                }
            }
        }

        return lines;
    }

    public static List<string> FormatFind(IReadOnlyList<FileScanResult> results, string nameQuery)
    {
        var lines = new List<string>();

        foreach (var result in results)
        {
            if (result.ErrorLine is not null)
            {
                lines.Add(result.ErrorLine);
                continue;
            }

            foreach (var type in result.Types)
            {
                if ((nameQuery.Contains('.') ? type.Name : type.Name[(type.Name.LastIndexOf('.') + 1)..]).Contains(nameQuery, StringComparison.OrdinalIgnoreCase))
                    lines.Add($"{FromHere(result.FullPath)}:{type.Line}");

                foreach (var member in type.Members)
                {
                    if (member.Name.Contains(nameQuery, StringComparison.OrdinalIgnoreCase))
                        lines.Add($"{FromHere(result.FullPath)}:{member.Line}");
                }
            }
        }

        return lines;
    }

    // --find paths are opened directly, so they start at the current folder, not the searched one
    private static string FromHere(string fullPath) =>
        Path.GetRelativePath(Environment.CurrentDirectory, fullPath).Replace('\\', '/');

    public static List<string> FormatRefs(IReadOnlyList<FileRefGroup> groups)
    {
        var lines = new List<string>();

        foreach (var group in groups)
        {
            if (group.ErrorLine is not null)
            {
                lines.Add(group.ErrorLine);
                continue;
            }

            var displayPath = FromHere(group.FullPath);
            lines.Add(displayPath);
            foreach (var hit in group.Hits)
                lines.Add($"  {displayPath}:{hit.Line} {hit.Text}");
        }

        return lines;
    }

    public static List<BodyMatch> FindBodyMatches(IReadOnlyList<FileScanResult> results, string targetName)
    {
        var matches = new List<(string RelativePath, string FullPath, string Name, int StartLine, int EndLine)>();

        // 1. Exact member match (Name or Type.Name)
        foreach (var result in results)
        {
            if (result.ErrorLine is not null)
                continue;

            foreach (var type in result.Types)
            {
                foreach (var member in type.Members)
                {
                    var qualified = $"{type.Name}.{member.Name}";
                    // A bare type name means the type, not its constructor
                    if ((member.Kind != "ctor" && string.Equals(member.Name, targetName, StringComparison.Ordinal)) ||
                        string.Equals(qualified, targetName, StringComparison.Ordinal))
                    {
                        matches.Add((result.RelativePath, result.FullPath, qualified, member.StartLine, member.EndLine));
                    }
                }
            }
        }

        // 2. If no exact member match, check exact type/TS-export match
        if (matches.Count == 0)
        {
            foreach (var result in results)
            {
                if (result.ErrorLine is not null)
                    continue;

                foreach (var type in result.Types)
                {
                    if (string.Equals(type.Name, targetName, StringComparison.Ordinal))
                        matches.Add((result.RelativePath, result.FullPath, type.Name, type.StartLine, type.EndLine));
                }
            }
        }

        // 3. Case-insensitive exact fallback
        if (matches.Count == 0)
        {
            foreach (var result in results)
            {
                if (result.ErrorLine is not null)
                    continue;

                foreach (var type in result.Types)
                {
                    foreach (var member in type.Members)
                    {
                        var qualified = $"{type.Name}.{member.Name}";
                        if ((member.Kind != "ctor" && string.Equals(member.Name, targetName, StringComparison.OrdinalIgnoreCase)) ||
                            string.Equals(qualified, targetName, StringComparison.OrdinalIgnoreCase))
                        {
                            matches.Add((result.RelativePath, result.FullPath, qualified, member.StartLine, member.EndLine));
                        }
                    }

                    if (string.Equals(type.Name, targetName, StringComparison.OrdinalIgnoreCase))
                        matches.Add((result.RelativePath, result.FullPath, type.Name, type.StartLine, type.EndLine));
                }
            }
        }

        var output = new List<BodyMatch>(matches.Count);
        var fileLineCache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        foreach (var (relPath, fullPath, name, startLine, endLine) in matches)
        {
            if (!fileLineCache.TryGetValue(fullPath, out var fileLines))
            {
                fileLines = File.ReadAllLines(fullPath);
                fileLineCache[fullPath] = fileLines;
            }

            var s = Math.Max(0, startLine - 1);
            var e = Math.Min(fileLines.Length - 1, endLine - 1);
            var slice = e >= s ? string.Join(Environment.NewLine, fileLines[s..(e + 1)]) : "";
            output.Add(new BodyMatch(relPath, fullPath, name, startLine, endLine, slice));
        }

        return output;
    }

    public static List<string> FormatBody(IReadOnlyList<FileScanResult> results, string targetName)
    {
        var matches = FindBodyMatches(results, targetName);
        var output = new List<string>();
        for (var i = 0; i < matches.Count; i++)
        {
            if (i > 0)
                output.Add("");
            output.AddRange(matches[i].Source.Split(Environment.NewLine));
        }
        return output;
    }

    public static List<string> FormatBodyWithCalls(
        IReadOnlyList<BodyMatch> matches,
        IReadOnlyList<CallSignature> calls)
    {
        var output = new List<string>();
        for (var i = 0; i < matches.Count; i++)
        {
            if (i > 0)
                output.Add("");
            output.AddRange(matches[i].Source.Split(Environment.NewLine));
        }

        if (calls.Count > 0)
        {
            output.Add("");
            output.Add("// Calls in repo:");
            foreach (var call in calls)
                output.Add($"{FromHere(call.FullPath)}:{call.Line} {call.Signature}");
        }

        return output;
    }

    public static void WriteWithLimit(TextWriter writer, IReadOnlyList<string> lines, bool showAll)
    {
        if (showAll || lines.Count <= DefaultLineLimit)
        {
            foreach (var line in lines)
                writer.WriteLine(line);
            return;
        }

        for (var i = 0; i < DefaultLineLimit; i++)
            writer.WriteLine(lines[i]);

        var omitted = lines.Count - DefaultLineLimit;
        writer.WriteLine($"... ({omitted} more lines omitted; use --all to show all)");
    }
}
