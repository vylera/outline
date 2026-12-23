namespace Outline;

public static class FileWalker
{
    private static readonly HashSet<string> SkippedDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        "node_modules",
        ".git"
    };

    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs",
        ".ts",
        ".tsx"
    };

    public static List<(string FullPath, string RelativePath)> EnumerateFiles(string targetPath)
    {
        var fullTarget = Path.GetFullPath(targetPath);

        if (File.Exists(fullTarget))
        {
            var rel = Path.GetFileName(fullTarget);
            return [(fullTarget, rel)];
        }

        if (!Directory.Exists(fullTarget))
            throw new DirectoryNotFoundException($"Path not found: {targetPath}");

        var results = new List<(string, string)>();
        var rootMatcher = new GitIgnoreMatcher();
        AddParentIgnoreFiles(fullTarget, rootMatcher);
        WalkDirectory(fullTarget, fullTarget, rootMatcher, results);
        results.Sort((a, b) => string.CompareOrdinal(a.Item2, b.Item2));
        return results;
    }

    // Searching a subfolder still obeys the .gitignore files above it, up to the repository root
    private static void AddParentIgnoreFiles(string directory, GitIgnoreMatcher matcher)
    {
        var parents = new Stack<string>();
        for (var dir = new DirectoryInfo(directory); dir is not null; dir = dir.Parent)
        {
            if (dir.FullName != directory)
                parents.Push(dir.FullName);
            var git = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git))
            {
                foreach (var parent in parents)
                    matcher.AddFile(Path.Combine(parent, ".gitignore"));
                return;
            }
        }
    }

    private static void WalkDirectory(
        string rootDir,
        string currentDir,
        GitIgnoreMatcher parentMatcher,
        List<(string FullPath, string RelativePath)> results)
    {
        var matcher = parentMatcher;
        var gitIgnorePath = Path.Combine(currentDir, ".gitignore");
        if (File.Exists(gitIgnorePath))
        {
            matcher = parentMatcher.Snapshot();
            matcher.AddFile(gitIgnorePath);
        }

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(currentDir);
        }
        catch
        {
            return;
        }

        foreach (var file in files)
        {
            var ext = Path.GetExtension(file);
            if (!SupportedExtensions.Contains(ext))
                continue;

            if (matcher.IsIgnored(file, isDirectory: false))
                continue;

            var rel = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
            results.Add((file, rel));
        }

        IEnumerable<string> dirs;
        try
        {
            dirs = Directory.EnumerateDirectories(currentDir);
        }
        catch
        {
            return;
        }

        foreach (var dir in dirs)
        {
            var name = Path.GetFileName(dir);
            if (SkippedDirs.Contains(name))
                continue;

            if (matcher.IsIgnored(dir, isDirectory: true))
                continue;

            WalkDirectory(rootDir, dir, matcher, results);
        }
    }

    public static FileScanResult ScanFile(string fullPath, string relativePath)
    {
        string source;
        try
        {
            source = File.ReadAllText(fullPath);
        }
        catch (Exception ex)
        {
            return new FileScanResult(relativePath, fullPath, [], $"{relativePath}: read error ({ex.Message})");
        }

        var ext = Path.GetExtension(fullPath);
        return ext.ToLowerInvariant() switch
        {
            ".cs" => CSharpScanner.Scan(fullPath, relativePath, source),
            ".ts" or ".tsx" => TypeScriptScanner.Scan(fullPath, relativePath, source),
            _ => new FileScanResult(relativePath, fullPath, [], null)
        };
    }
}
