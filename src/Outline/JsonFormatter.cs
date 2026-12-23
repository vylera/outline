using System.Text.Json;
using System.Text.Json.Serialization;

namespace Outline;

public static class JsonFormatter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    public static string SerializeOutline(IReadOnlyList<FileScanResult> results, bool showAll)
    {
        var errors = results.Select(r => r.ErrorLine).OfType<string>().ToList();
        var allEntries = new List<object>();

        foreach (var r in results)
        {
            if (r.ErrorLine is not null || r.Types.Count == 0)
                continue;

            foreach (var t in r.Types)
            {
                allEntries.Add(new
                {
                    path = r.RelativePath,
                    name = t.Name,
                    display = t.DisplayName,
                    kind = t.Kind,
                    line = t.Line,
                    endLine = t.EndLine,
                    members = t.Members.Select(m => new
                    {
                        name = m.Name,
                        display = m.Display,
                        kind = m.Kind,
                        line = m.Line,
                        endLine = m.EndLine
                    }).ToList()
                });
            }
        }

        var (kept, truncated, omitted) = Cap(allEntries, showAll);
        return JsonSerializer.Serialize(new
        {
            mode = "outline",
            total = allEntries.Count,
            truncated,
            omitted,
            errors,
            types = kept
        }, Options);
    }

    public static string SerializeFind(IReadOnlyList<FileScanResult> results, string query, bool showAll)
    {
        var errors = results.Select(r => r.ErrorLine).OfType<string>().ToList();
        var matches = new List<object>();

        foreach (var result in results)
        {
            if (result.ErrorLine is not null)
                continue;

            foreach (var type in result.Types)
            {
                if ((query.Contains('.') ? type.Name : type.Name[(type.Name.LastIndexOf('.') + 1)..])
                    .Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(new
                    {
                        path = FromHere(result.FullPath),
                        line = type.Line,
                        name = type.Name,
                        kind = type.Kind
                    });
                }

                foreach (var member in type.Members)
                {
                    if (member.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        matches.Add(new
                        {
                            path = FromHere(result.FullPath),
                            line = member.Line,
                            name = member.Name,
                            kind = member.Kind
                        });
                    }
                }
            }
        }

        var (kept, truncated, omitted) = Cap(matches, showAll);
        return JsonSerializer.Serialize(new
        {
            mode = "find",
            query,
            total = matches.Count,
            truncated,
            omitted,
            errors,
            matches = kept
        }, Options);
    }

    public static string SerializeRefs(IReadOnlyList<FileRefGroup> groups, string query, bool showAll)
    {
        var errors = groups.Select(g => g.ErrorLine).OfType<string>().ToList();
        var validGroups = groups.Where(g => g.ErrorLine is null).ToList();
        var totalHits = validGroups.Sum(g => g.Hits.Count);

        var outGroups = new List<object>();
        var emittedLines = 0;
        var omitted = 0;
        var truncated = false;

        foreach (var g in validGroups)
        {
            if (!showAll && emittedLines >= Formatter.DefaultLineLimit)
            {
                truncated = true;
                omitted += g.Hits.Count;
                continue;
            }

            var remaining = showAll ? g.Hits.Count : Math.Max(0, Formatter.DefaultLineLimit - emittedLines);
            var keptHits = g.Hits.Take(remaining).Select(h => new { line = h.Line, text = h.Text }).ToList();
            if (keptHits.Count < g.Hits.Count)
            {
                truncated = true;
                omitted += g.Hits.Count - keptHits.Count;
            }

            emittedLines += keptHits.Count;
            if (keptHits.Count > 0)
            {
                outGroups.Add(new
                {
                    path = FromHere(g.FullPath),
                    refs = keptHits
                });
            }
        }

        return JsonSerializer.Serialize(new
        {
            mode = "refs",
            query,
            total = totalHits,
            truncated,
            omitted,
            errors,
            files = outGroups
        }, Options);
    }

    public static string SerializeMap(RepoMap map, int limit)
    {
        var bodyBudget = Math.Max(0, limit - 2 - (map.Errors.Count > 0 && limit >= 2 ? 1 : 0));
        var folderBudget = map.Folders.Count;
        var typeBudget = map.Types.Count;

        if (map.Folders.Count + map.Types.Count > bodyBudget)
        {
            folderBudget = Math.Min(map.Folders.Count, Math.Max(1, (int)Math.Floor(bodyBudget * 0.4)));
            typeBudget = Math.Min(map.Types.Count, Math.Max(0, bodyBudget - folderBudget));
        }

        var folders = map.Folders.Take(folderBudget).Select(f => new
        {
            folder = f.Folder,
            files = f.Files,
            types = f.Types,
            lines = f.Lines
        }).ToList();

        var types = map.Types.Take(typeBudget).Select(t => new
        {
            name = t.Name,
            location = t.Location,
            refs = t.Refs,
            files = t.Files
        }).ToList();

        var truncated = folders.Count < map.Folders.Count || types.Count < map.Types.Count;

        return JsonSerializer.Serialize(new
        {
            mode = "map",
            limit,
            totalFolders = map.Folders.Count,
            totalTypes = map.Types.Count,
            truncated,
            errors = map.Errors,
            folders,
            types
        }, Options);
    }

    public static string SerializeChanged(ChangedResult changed, bool showAll)
    {
        var errors = changed.Files.Select(r => r.ErrorLine).OfType<string>().ToList();
        var entries = new List<object>();

        foreach (var r in changed.Files)
        {
            if (r.ErrorLine is not null)
                continue;

            foreach (var t in r.Types)
            {
                entries.Add(new
                {
                    path = r.RelativePath,
                    name = t.Name,
                    display = t.DisplayName,
                    kind = t.Kind,
                    line = t.Line,
                    endLine = t.EndLine,
                    members = t.Members.Select(m => new
                    {
                        name = m.Name,
                        display = m.Display,
                        kind = m.Kind,
                        line = m.Line,
                        endLine = m.EndLine
                    }).ToList()
                });
            }
        }

        var (kept, truncated, omitted) = Cap(entries, showAll);
        return JsonSerializer.Serialize(new
        {
            mode = "changed",
            gitRef = changed.GitRef,
            total = entries.Count,
            truncated,
            omitted,
            errors,
            types = kept
        }, Options);
    }

    public static string SerializeBody(
        IReadOnlyList<FileScanResult> results,
        string query,
        IReadOnlyList<BodyMatch> matches,
        IReadOnlyList<CallSignature>? calls)
    {
        var errors = results.Select(r => r.ErrorLine).OfType<string>().ToList();
        return JsonSerializer.Serialize(new
        {
            mode = "body",
            query,
            errors,
            matches = matches.Select(m => new
            {
                path = FromHere(m.FullPath),
                name = m.Name,
                startLine = m.StartLine,
                endLine = m.EndLine,
                source = m.Source
            }).ToList(),
            calls = calls?.Select(c => new
            {
                path = FromHere(c.FullPath),
                line = c.Line,
                name = c.Name,
                signature = c.Signature
            }).ToList()
        }, Options);
    }

    private static (List<object> Kept, bool Truncated, int Omitted) Cap(List<object> items, bool showAll)
    {
        if (showAll || items.Count <= Formatter.DefaultLineLimit)
            return (items, false, 0);

        return (items.Take(Formatter.DefaultLineLimit).ToList(), true, items.Count - Formatter.DefaultLineLimit);
    }

    private static string FromHere(string fullPath) =>
        Path.GetRelativePath(Environment.CurrentDirectory, fullPath).Replace('\\', '/');
}
