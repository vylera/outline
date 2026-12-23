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

    public static List<string> FormatBody(IReadOnlyList<FileScanResult> results, string targetName)
    {
        var matches = new List<(string FullPath, int StartLine, int EndLine)>();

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
                        matches.Add((result.FullPath, member.StartLine, member.EndLine));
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
                        matches.Add((result.FullPath, type.StartLine, type.EndLine));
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
                            matches.Add((result.FullPath, member.StartLine, member.EndLine));
                        }
                    }

                    if (string.Equals(type.Name, targetName, StringComparison.OrdinalIgnoreCase))
                        matches.Add((result.FullPath, type.StartLine, type.EndLine));
                }
            }
        }

        var output = new List<string>();
        var fileLineCache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < matches.Count; i++)
        {
            var (fullPath, startLine, endLine) = matches[i];
            if (!fileLineCache.TryGetValue(fullPath, out var fileLines))
            {
                fileLines = File.ReadAllLines(fullPath);
                fileLineCache[fullPath] = fileLines;
            }

            if (i > 0)
                output.Add("");

            var s = Math.Max(0, startLine - 1);
            var e = Math.Min(fileLines.Length - 1, endLine - 1);
            for (var lineIdx = s; lineIdx <= e; lineIdx++)
                output.Add(fileLines[lineIdx]);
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
