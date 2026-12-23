using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Outline;

public sealed record ChangedResult(
    string GitRef,
    IReadOnlyList<FileScanResult> Files,
    string? Error);

public static partial class GitDiffScanner
{
    [GeneratedRegex(@"^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@")]
    private static partial Regex HunkHeaderRegex();

    public static ChangedResult GetChanged(
        string targetPath,
        IReadOnlyList<FileScanResult> allResults,
        string? gitRef)
    {
        var effectiveRef = string.IsNullOrWhiteSpace(gitRef) ? "HEAD" : gitRef;
        var fullTarget = Path.GetFullPath(targetPath);
        var searchDir = File.Exists(fullTarget) ? Path.GetDirectoryName(fullTarget)! : fullTarget;
        var repoRoot = FindGitRoot(searchDir);
        if (repoRoot is null)
            return new ChangedResult(effectiveRef, [], $"Not a git repository: {targetPath}");

        var (exitCode, stdout, stderr) = RunGit(repoRoot, ["diff", effectiveRef, "--unified=0", "--no-color", "--no-ext-diff", "--src-prefix=a/", "--dst-prefix=b/"]);
        if (exitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(stderr) ? $"git diff {effectiveRef} failed (exit {exitCode})." : stderr.Trim().Replace('\r', ' ').Replace('\n', ' ');
            return new ChangedResult(effectiveRef, [], err);
        }

        var changedRanges = ParseDiff(repoRoot, stdout);

        // Include untracked files when checking uncommitted changes (default HEAD)
        if (gitRef is null)
        {
            var (uCode, uOut, _) = RunGit(repoRoot, ["ls-files", "--others", "--exclude-standard"]);
            if (uCode == 0 && !string.IsNullOrWhiteSpace(uOut))
            {
                foreach (var rel in uOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var full = Path.GetFullPath(Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!changedRanges.ContainsKey(full))
                        changedRanges[full] = [(1, int.MaxValue)];
                }
            }
        }

        var touchedFiles = new List<FileScanResult>();
        foreach (var result in allResults)
        {
            var full = Path.GetFullPath(result.FullPath);
            if (!changedRanges.TryGetValue(full, out var ranges) || ranges.Count == 0)
                continue;

            if (result.ErrorLine is not null)
            {
                touchedFiles.Add(result);
                continue;
            }

            var touchedTypes = new List<TypeInfo>();
            foreach (var type in result.Types)
            {
                var touchedMembers = type.Members
                    .Where(m => OverlapsAny(m.StartLine, m.EndLine, ranges))
                    .ToList();

                var typeTouched = touchedMembers.Count > 0 || OverlapsAny(type.StartLine, type.EndLine, ranges);
                if (!typeTouched)
                    continue;

                // For nested types, avoid reporting the outer type solely because an inner type line changed
                if (touchedMembers.Count == 0 && HasNestedTypeAt(result.Types, type, ranges))
                    continue;

                touchedTypes.Add(type with { Members = touchedMembers });
            }

            // A changed file is never left out: the change may be in code that is not listed
            // (a TypeScript helper that is not exported, top-level statements, usings).
            if (touchedTypes.Count == 0)
            {
                var (start, end) = ranges[0];
                const string name = "(changed outside listed declarations)";
                touchedTypes.Add(new TypeInfo(name, name, Math.Max(1, start), start, end, "other", []));
            }

            touchedFiles.Add(result with { Types = touchedTypes });
        }

        return new ChangedResult(effectiveRef, touchedFiles, Error: null);
    }

    private static bool HasNestedTypeAt(IReadOnlyList<TypeInfo> allTypes, TypeInfo outer, List<(int Start, int End)> ranges)
    {
        var prefix = outer.Name + ".";
        var nestedRanges = allTypes
            .Where(t => t.Name.StartsWith(prefix, StringComparison.Ordinal))
            .Select(t => (t.StartLine, t.EndLine))
            .ToList();

        if (nestedRanges.Count == 0)
            return false;

        // If every overlapping hunk line inside outer also lies inside a nested type, skip outer.
        foreach (var (s, e) in ranges)
        {
            var os = Math.Max(s, outer.StartLine);
            var oe = Math.Min(e, outer.EndLine);
            if (os > oe)
                continue;

            var covered = nestedRanges.Any(nr => os >= nr.StartLine && oe <= nr.EndLine);
            if (!covered)
                return false;
        }

        return true;
    }

    private static bool OverlapsAny(int start, int end, List<(int Start, int End)> ranges)
    {
        foreach (var (rs, re) in ranges)
        {
            if (start <= re && end >= rs)
                return true;
        }
        return false;
    }

    private static Dictionary<string, List<(int Start, int End)>> ParseDiff(string repoRoot, string diffOutput)
    {
        var map = new Dictionary<string, List<(int Start, int End)>>(StringComparer.OrdinalIgnoreCase);
        string? currentFile = null;

        foreach (var rawLine in diffOutput.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                var pathPart = line[4..].Trim();
                if (pathPart == "/dev/null")
                {
                    currentFile = null;
                    continue;
                }
                if (pathPart.StartsWith("b/", StringComparison.Ordinal))
                    pathPart = pathPart[2..];
                currentFile = Path.GetFullPath(Path.Combine(repoRoot, pathPart.Replace('/', Path.DirectorySeparatorChar)));
                if (!map.ContainsKey(currentFile))
                    map[currentFile] = [];
            }
            else if (currentFile is not null && line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                var match = HunkHeaderRegex().Match(line);
                if (!match.Success)
                    continue;

                var start = int.Parse(match.Groups[1].Value);
                var count = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 1;
                var end = count == 0 ? start : start + count - 1;
                map[currentFile].Add((start, end));
            }
        }

        return map;
    }

    private static string? FindGitRoot(string startDir)
    {
        for (var dir = new DirectoryInfo(startDir); dir is not null; dir = dir.Parent)
        {
            var git = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git))
                return dir.FullName;
        }
        return null;
    }

    private static (int ExitCode, string StdOut, string StdErr) RunGit(string workingDir, string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start git.");
        var stdOutTask = proc.StandardOutput.ReadToEndAsync();
        var stdErrTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit();
        return (proc.ExitCode, stdOutTask.Result, stdErrTask.Result);
    }
}
