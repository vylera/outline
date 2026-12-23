using Outline;

return ProgramMain(args);

static int ProgramMain(string[] args)
{
    string? path = null;
    string? findName = null;
    string? bodyName = null;
    string? refsName = null;
    var mapMode = false;
    var mapLimit = MapBuilder.DefaultLimit;
    var changedMode = false;
    string? changedRef = null;
    var withCalls = false;
    var showAll = false;
    var jsonOutput = false;

    for (var i = 0; i < args.Length; i++)
    {
        var arg = args[i];
        switch (arg)
        {
            case "-h":
            case "--help":
                PrintUsage(Console.Out);
                return 0;

            case "--all":
                showAll = true;
                break;

            case "--find":
                if (i + 1 >= args.Length)
                {
                    Console.Error.WriteLine("Error: --find requires a NAME argument.");
                    return 1;
                }
                findName = args[++i];
                break;

            case "--body":
                if (i + 1 >= args.Length)
                {
                    Console.Error.WriteLine("Error: --body requires a NAME argument.");
                    return 1;
                }
                bodyName = args[++i];
                break;

            case "--refs":
                if (i + 1 >= args.Length)
                {
                    Console.Error.WriteLine("Error: --refs requires a NAME argument.");
                    return 1;
                }
                refsName = args[++i];
                break;

            case "--map":
                mapMode = true;
                break;

            case "--limit":
                if (i + 1 >= args.Length || !int.TryParse(args[++i], out mapLimit) || mapLimit < 1)
                {
                    Console.Error.WriteLine("Error: --limit requires a positive integer.");
                    return 1;
                }
                break;

            case "--changed":
                changedMode = true;
                if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                {
                    // Avoid swallowing the target path when user writes: outline --changed <path>
                    // Only treat as git ref if <path> is already provided.
                    if (path is not null)
                        changedRef = args[++i];
                }
                break;

            case "--with-calls":
                withCalls = true;
                break;

            case "--json":
                jsonOutput = true;
                break;

            default:
                if (arg.StartsWith('-'))
                {
                    Console.Error.WriteLine($"Error: unknown option '{arg}'.");
                    PrintUsage(Console.Error);
                    return 1;
                }
                if (path is not null)
                {
                    Console.Error.WriteLine($"Error: unexpected argument '{arg}'.");
                    PrintUsage(Console.Error);
                    return 1;
                }
                path = arg;
                break;
        }
    }

    if (path is null)
    {
        PrintUsage(Console.Error);
        return 1;
    }

    if (withCalls && bodyName is null)
    {
        Console.Error.WriteLine("Error: --with-calls can only be used with --body.");
        return 1;
    }

    var modeCount = (findName is not null ? 1 : 0) + (bodyName is not null ? 1 : 0) + (refsName is not null ? 1 : 0) + (mapMode ? 1 : 0) + (changedMode ? 1 : 0);
    if (modeCount > 1)
    {
        Console.Error.WriteLine("Error: use only one of --find, --refs, --body, --map, or --changed.");
        return 1;
    }

    List<(string FullPath, string RelativePath)> files;
    try
    {
        files = FileWalker.EnumerateFiles(path);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return 1;
    }

    var scanArray = new FileScanResult[files.Count];
    Parallel.For(0, files.Count, i =>
    {
        var (fullPath, relativePath) = files[i];
        scanArray[i] = FileWalker.ScanFile(fullPath, relativePath);
    });
    var results = scanArray;

    if (jsonOutput)
    {
        if (findName is not null)
        {
            var json = JsonFormatter.SerializeFind(results, findName, showAll);
            Console.Out.WriteLine(json);
            return 0;
        }
        if (refsName is not null)
        {
            var groups = RefScanner.FindRefs(results, refsName);
            Console.Out.WriteLine(JsonFormatter.SerializeRefs(groups, refsName, showAll));
            return 0;
        }
        if (mapMode)
        {
            Console.Out.WriteLine(JsonFormatter.SerializeMap(MapBuilder.Build(results), mapLimit));
            return 0;
        }
        if (changedMode)
        {
            var changed = GitDiffScanner.GetChanged(path, results, changedRef);
            if (changed.Error is not null)
            {
                Console.Error.WriteLine($"Error: {changed.Error}");
                return 1;
            }
            Console.Out.WriteLine(JsonFormatter.SerializeChanged(changed, showAll));
            return 0;
        }
        if (bodyName is not null)
        {
            var matches = Formatter.FindBodyMatches(results, bodyName);
            IReadOnlyList<CallSignature>? calls = withCalls && matches.Count > 0
                ? CallScanner.FindCalledSignatures(results, matches)
                : null;
            Console.Out.WriteLine(JsonFormatter.SerializeBody(results, bodyName, matches, calls));
            return matches.Count == 0 ? 1 : 0;
        }

        Console.Out.WriteLine(JsonFormatter.SerializeOutline(results, showAll));
        return 0;
    }

    List<string> outputLines;
    if (findName is not null)
        outputLines = Formatter.FormatFind(results, findName);
    else if (bodyName is not null)
    {
        var matches = Formatter.FindBodyMatches(results, bodyName);
        if (withCalls && matches.Count > 0)
            outputLines = Formatter.FormatBodyWithCalls(matches, CallScanner.FindCalledSignatures(results, matches));
        else
            outputLines = Formatter.FormatBody(results, bodyName);
    }
    else if (refsName is not null)
        outputLines = Formatter.FormatRefs(RefScanner.FindRefs(results, refsName));
    else if (mapMode)
        outputLines = MapBuilder.Format(MapBuilder.Build(results), mapLimit);
    else if (changedMode)
    {
        var changed = GitDiffScanner.GetChanged(path, results, changedRef);
        if (changed.Error is not null)
        {
            Console.Error.WriteLine($"Error: {changed.Error}");
            return 1;
        }
        outputLines = Formatter.FormatOutline(changed.Files);
    }
    else
        outputLines = Formatter.FormatOutline(results);

    if (outputLines.Count == 0 && (findName ?? bodyName ?? refsName) is { } wanted)
    {
        Console.Error.WriteLine($"No match for '{wanted}'.");
        foreach (var error in results.Select(r => r.ErrorLine).OfType<string>())
            Console.Error.WriteLine(error);
        return 1;
    }

    Formatter.WriteWithLimit(Console.Out, outputLines, showAll || bodyName is not null || mapMode); // a body or --map already respects its own limit
    return 0;
}

static void PrintUsage(TextWriter writer)
{
    writer.WriteLine("Usage:");
    writer.WriteLine("  outline <file or folder>             List types and members with line numbers");
    writer.WriteLine("  outline <path> --find NAME           Find types/members whose name contains NAME (path:line)");
    writer.WriteLine("  outline <path> --refs NAME           List places NAME is used, grouped by file (matches by name; may include other symbols with the same name)");
    writer.WriteLine("  outline <path> --body NAME [--with-calls]  Print member source (and signatures of repo methods it calls)");
    writer.WriteLine("  outline <path> --map [--limit N]     Overview: folders and most-used types in at most N lines (default 80)");
    writer.WriteLine("  outline <path> --changed [git ref]   Only types/members touched since git ref (default: uncommitted changes)");
    writer.WriteLine("Options:");
    writer.WriteLine("  --all                                Show all output lines (removes 200-line limit)");
    writer.WriteLine("  --json                               Emit JSON output for any command");
    writer.WriteLine("  -h, --help                           Show this help");
}
