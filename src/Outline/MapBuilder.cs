namespace Outline;

public sealed record FolderStat(string Folder, int Files, int Types, int Lines);

public sealed record TypeUsageStat(string Name, string Location, int Refs, int Files);

public sealed record RepoMap(
    IReadOnlyList<FolderStat> Folders,
    IReadOnlyList<TypeUsageStat> Types,
    IReadOnlyList<string> Errors);

public static class MapBuilder
{
    public const int DefaultLimit = 80;

    public static RepoMap Build(IReadOnlyList<FileScanResult> results)
    {
        var errors = new List<string>();
        var folderMap = new Dictionary<string, (int Files, int Types, int Lines)>(StringComparer.OrdinalIgnoreCase);
        var typeLocations = new Dictionary<string, string>(StringComparer.Ordinal);
        var targetNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var result in results)
        {
            if (result.ErrorLine is not null)
            {
                errors.Add(result.ErrorLine);
                continue;
            }

            var slashIdx = result.RelativePath.LastIndexOf('/');
            var folder = slashIdx < 0 ? "." : result.RelativePath[..slashIdx];
            var lineCount = result.LineCount > 0 ? result.LineCount : CountFileLines(result.FullPath);

            folderMap.TryGetValue(folder, out var fcur);
            folderMap[folder] = (fcur.Files + 1, fcur.Types + result.Types.Count, fcur.Lines + lineCount);

            foreach (var type in result.Types)
            {
                var leaf = type.Name[(type.Name.LastIndexOf('.') + 1)..];
                if (leaf.Length == 0)
                    continue;

                targetNames.Add(leaf);
                if (!typeLocations.ContainsKey(leaf))
                    typeLocations[leaf] = $"{result.RelativePath}:{type.Line}";
            }
        }

        var usageCounts = RefScanner.CountIdentifiers(results, targetNames);

        var folders = folderMap
            .Select(kv => new FolderStat(kv.Key, kv.Value.Files, kv.Value.Types, kv.Value.Lines))
            .OrderByDescending(f => f.Types)
            .ThenByDescending(f => f.Files)
            .ThenBy(f => f.Folder, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var types = targetNames
            .Select(name =>
            {
                usageCounts.TryGetValue(name, out var c);
                return new TypeUsageStat(name, typeLocations[name], c.Refs, c.Files);
            })
            .OrderByDescending(t => t.Files)
            .ThenByDescending(t => t.Refs)
            .ThenBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

        return new RepoMap(folders, types, errors);
    }

    public static List<string> Format(RepoMap map, int limit)
    {
        if (limit < 1)
            return [];

        var lines = new List<string>(limit);
        var hasErrors = map.Errors.Count > 0;
        var reserveErrorLine = hasErrors && limit >= 2 ? 1 : 0;
        var available = limit - reserveErrorLine;

        if (available == 1)
        {
            lines.Add($"Map: {map.Folders.Count} folders, {map.Types.Count} types" +
                      (hasErrors ? $", {map.Errors.Count} error(s)" : ""));
            return lines;
        }

        // We need at least 2 lines per section (header + 1 item) to show both sections.
        if (available < 4)
        {
            lines.Add($"Folders ({map.Folders.Count}):");
            var take = Math.Min(map.Folders.Count, available - 1);
            for (var i = 0; i < take; i++)
                lines.Add(FormatFolder(map.Folders[i]));
            if (reserveErrorLine == 1 && lines.Count < limit)
                lines.Add($"Errors: {map.Errors.Count} file(s) failed to parse/read");
            return lines;
        }

        // Allocate up to ~40% of remaining budget to folders, rest to most-used types,
        // passing any unused budget from one section to the other.
        var bodyBudget = available - 2; // 2 section headers
        var folderBudget = Math.Max(1, (int)Math.Floor(bodyBudget * 0.4));
        var typeBudget = bodyBudget - folderBudget;

        var neededFolders = map.Folders.Count;
        var neededTypes = map.Types.Count;

        if (neededFolders < folderBudget)
        {
            typeBudget += folderBudget - neededFolders;
            folderBudget = neededFolders;
        }
        else if (neededTypes < typeBudget)
        {
            folderBudget += typeBudget - neededTypes;
            typeBudget = neededTypes;
        }

        lines.Add($"Folders ({map.Folders.Count}):");
        AppendWithBudget(lines, map.Folders, folderBudget, FormatFolder, omitted => $"  ... (+{omitted} more folders)");

        lines.Add($"Most used types ({map.Types.Count}):");
        AppendWithBudget(lines, map.Types, typeBudget, FormatType, omitted => $"  ... (+{omitted} more types)");

        if (reserveErrorLine == 1 && lines.Count < limit)
            lines.Add($"Errors: {map.Errors.Count} file(s) failed to parse/read");

        return lines;
    }

    private static void AppendWithBudget<T>(
        List<string> lines,
        IReadOnlyList<T> items,
        int budget,
        Func<T, string> formatItem,
        Func<int, string> formatOmitted)
    {
        if (budget <= 0)
            return;

        if (items.Count <= budget)
        {
            for (var i = 0; i < items.Count; i++)
                lines.Add(formatItem(items[i]));
            return;
        }

        var show = budget - 1;
        for (var i = 0; i < show; i++)
            lines.Add(formatItem(items[i]));
        lines.Add(formatOmitted(items.Count - show));
    }

    private static string FormatFolder(FolderStat f) =>
        $"  {f.Folder} ({f.Files} files, {f.Types} types, {f.Lines} lines)";

    private static string FormatType(TypeUsageStat t) =>
        $"  {t.Name} ({t.Refs} refs, {t.Files} files) {t.Location}";

    private static int CountFileLines(string fullPath)
    {
        try
        {
            var count = 0;
            using var reader = new StreamReader(fullPath);
            while (reader.ReadLine() is not null)
                count++;
            return count;
        }
        catch
        {
            return 0;
        }
    }
}
