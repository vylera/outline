using Outline;
using Xunit;

namespace Outline.Tests;

public sealed class OutlineTests : IDisposable
{
    private readonly string _tempDir;

    public OutlineTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"outline-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Ignore cleanup errors on temp directories
        }
    }

    private string WriteFile(string relativePath, string content)
    {
        var full = Path.Combine(_tempDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    [Fact]
    public void NestedTypes_AreListedWithQualifiedNames()
    {
        var code = """
            namespace Demo;

            public class Outer
            {
                public void OuterMethod(int x) { }

                public class Inner
                {
                    public string InnerMethod(string name) => name;

                    public struct Deep
                    {
                        public int Value;
                    }
                }
            }
            """;

        var result = CSharpScanner.Scan("Outer.cs", "Outer.cs", code);
        Assert.Null(result.ErrorLine);

        var lines = Formatter.FormatOutline([result]);
        Assert.Equal(3, lines.Count);
        Assert.Equal("Outer.cs:3 Outer: OuterMethod(x):5", lines[0]);
        Assert.Equal("Outer.cs:7 Outer.Inner: InnerMethod(name):9", lines[1]);
        Assert.Equal("Outer.cs:11 Outer.Inner.Deep: Value:13", lines[2]);
    }

    [Fact]
    public void Records_PositionalAndWithMembers_AndRecordStruct()
    {
        var code = """
            namespace Demo;

            public record Person(string FirstName, string LastName)
            {
                public string FullName() => $"{FirstName} {LastName}";
            }

            public record struct Point(double X, double Y);
            """;

        var result = CSharpScanner.Scan("Records.cs", "Records.cs", code);
        Assert.Null(result.ErrorLine);

        var lines = Formatter.FormatOutline([result]);
        Assert.Equal(2, lines.Count);
        Assert.Equal("Records.cs:3 Person(FirstName, LastName): FullName():5", lines[0]);
        Assert.Equal("Records.cs:8 Point(X, Y)", lines[1]);
    }

    [Fact]
    public void PartialClasses_EachDeclarationIsReportedWithItsMembers()
    {
        var part1 = """
            namespace Demo;
            public partial class Service
            {
                public void Start(string host) { }
            }
            """;
        var part2 = """
            namespace Demo;
            public partial class Service
            {
                public void Stop(int timeoutMs) { }
            }
            """;

        var f1 = WriteFile("Service.Part1.cs", part1);
        var f2 = WriteFile("Service.Part2.cs", part2);

        var files = FileWalker.EnumerateFiles(_tempDir);
        var results = files.Select(f => FileWalker.ScanFile(f.FullPath, f.RelativePath)).ToList();

        var lines = Formatter.FormatOutline(results);
        Assert.Equal(2, lines.Count);
        Assert.Contains("Service.Part1.cs:2 Service: Start(host):4", lines);
        Assert.Contains("Service.Part2.cs:2 Service: Stop(timeoutMs):4", lines);

        var finds = Formatter.FormatFind(results, "Service");
        // --find paths start at the current folder, so they can be opened as printed
        Assert.Equal([f1, f2], finds.Select(x => Path.GetFullPath(x[..x.LastIndexOf(':')])));
        _ = f1;
        _ = f2;
    }

    [Fact]
    public void Overloads_ShowDistinctParameterNames_AndBodyReturnsAll()
    {
        var code = """
            namespace Demo;

            public class Calculator
            {
                public int Add(int a, int b) => a + b;
                public int Add(int a, int b, int c) => a + b + c;
            }
            """;

        var full = WriteFile("Calculator.cs", code);
        var result = FileWalker.ScanFile(full, "Calculator.cs");

        var outline = Formatter.FormatOutline([result]);
        Assert.Single(outline);
        Assert.Equal("Calculator.cs:3 Calculator: Add(a, b):5, Add(a, b, c):6", outline[0]);

        var body = Formatter.FormatBody([result], "Add");
        Assert.Equal(
            [
                "    public int Add(int a, int b) => a + b;",
                "",
                "    public int Add(int a, int b, int c) => a + b + c;"
            ],
            body);
    }

    [Fact]
    public void BrokenFile_ReportsOneLineAndDoesNotStopRun()
    {
        WriteFile("Broken.cs", "public class Broken { public void Oops( {");
        WriteFile("Good.cs", "public class Good { public void Ok(int value) { } }");

        var files = FileWalker.EnumerateFiles(_tempDir);
        var results = files.Select(f => FileWalker.ScanFile(f.FullPath, f.RelativePath)).ToList();

        var outline = Formatter.FormatOutline(results);
        Assert.Equal(2, outline.Count);
        Assert.StartsWith("Broken.cs: parse error (", outline[0]);
        Assert.DoesNotContain('\n', outline[0]);
        Assert.Equal("Good.cs:1 Good: Ok(value):1", outline[1]);
    }

    [Fact]
    public void GitIgnoreAndDefaultSkippedDirectories_AreExcluded()
    {
        WriteFile(".gitignore", "ignored/\n*.gen.cs\n");
        WriteFile("Kept.cs", "public class Kept { }");
        WriteFile("Skip.gen.cs", "public class SkipGen { }");
        WriteFile("ignored/Inside.cs", "public class Ignored { }");
        WriteFile("bin/Debug/BinFile.cs", "public class BinFile { }");
        WriteFile("obj/Debug/ObjFile.cs", "public class ObjFile { }");
        WriteFile("node_modules/pkg/Mod.ts", "export function nope() {}");
        WriteFile(".git/hooks/Hook.cs", "public class Hook { }");

        var files = FileWalker.EnumerateFiles(_tempDir);
        var relPaths = files.Select(f => f.RelativePath).ToList();
        Assert.Equal(["Kept.cs"], relPaths);
    }

    [Fact]
    public void TypeScriptScanner_FindsExportedDeclarations()
    {
        var ts = """
            export function greet(name: string, count?: number): string {
                return name.repeat(count ?? 1);
            }

            export async function fetchUser(id: string) {
                return { id };
            }

            export class Client {
                connect() {}
            }

            export interface Options {
                timeout: number;
            }

            export type UserId = string;

            export const DEFAULT_TIMEOUT = 30;
            """;

        var result = TypeScriptScanner.Scan("app.ts", "app.ts", ts);
        var outline = Formatter.FormatOutline([result]);

        Assert.Equal(6, outline.Count);
        Assert.Equal("app.ts:1 greet(name, count)", outline[0]);
        Assert.Equal("app.ts:5 fetchUser(id)", outline[1]);
        Assert.Equal("app.ts:9 Client", outline[2]);
        Assert.Equal("app.ts:13 Options", outline[3]);
        Assert.Equal("app.ts:17 UserId", outline[4]);
        Assert.Equal("app.ts:19 DEFAULT_TIMEOUT", outline[5]);
    }

    [Fact]
    public void TypeScriptScanner_HandlesDestructuredPropsAndBodiesWithoutSemicolons()
    {
        var ts = """
            export default function Card({ title, done }: { title: string; done: () => void }) {
              return <b>{title}</b>
            }

            export const size = (bytes: number) =>
              bytes / 1024

            export function Fold({ id }:
              { id: string }) {
              return id
            }
            """;

        var result = TypeScriptScanner.Scan("a.tsx", "a.tsx", ts);

        Assert.Equal(["a.tsx:1 Card({title, done})", "a.tsx:5 size", "a.tsx:8 Fold({id})"], Formatter.FormatOutline([result]));
        Assert.Equal([(1, 3), (5, 6), (8, 11)], result.Types.Select(t => (t.StartLine, t.EndLine)));
    }

    [Fact]
    public void Body_OfATypeName_IsTheTypeAndNotItsConstructor()
    {
        var code = "public class A\n{\n    public A() { }\n}\n";
        var file = WriteFile("A.cs", code);

        var body = Formatter.FormatBody([FileWalker.ScanFile(file, "A.cs")], "A");

        Assert.Equal(4, body.Count);
    }

    [Fact]
    public void Refs_FindsIdentifierUsagesGroupedByFile_AndSkipsCommentsAndStrings()
    {
        var a = WriteFile("A.cs", """
            public class Alpha
            {
                // Alpha in a comment should not match
                public string Name => "Alpha";
                public Alpha Self() => this;
            }
            """);
        var b = WriteFile("B.cs", """
            public class Beta
            {
                public Alpha Make() => new Alpha();
            }
            """);

        var files = FileWalker.EnumerateFiles(_tempDir);
        var results = files.Select(f => FileWalker.ScanFile(f.FullPath, f.RelativePath)).ToList();
        var groups = RefScanner.FindRefs(results, "Alpha");

        Assert.Equal(2, groups.Count);
        Assert.Equal([1, 5], groups[0].Hits.Select(h => h.Line));
        Assert.Equal([3], groups[1].Hits.Select(h => h.Line));

        var lines = Formatter.FormatRefs(groups);
        Assert.Equal(5, lines.Count); // 2 file headers + 3 hit lines
        Assert.Contains(a.Replace('\\', '/').Split('/')[^1], lines[0]);
        Assert.Contains(b.Replace('\\', '/').Split('/')[^1], lines[3]);
    }

    [Fact]
    public void Map_ReportsFoldersAndMostUsedTypes_AndAlwaysFitsLimit()
    {
        for (var i = 0; i < 10; i++)
        {
            WriteFile($"dir{i}/Type{i}.cs", $$"""
                public class Type{{i}}
                {
                    public Type0? Root { get; set; }
                }
                """);
        }

        var files = FileWalker.EnumerateFiles(_tempDir);
        var results = files.Select(f => FileWalker.ScanFile(f.FullPath, f.RelativePath)).ToList();
        var map = MapBuilder.Build(results);

        Assert.Equal("Type0", map.Types[0].Name);
        Assert.Equal(10, map.Types[0].Files);

        foreach (var limit in new[] { 1, 2, 3, 5, 8, 12, 80 })
        {
            var lines = MapBuilder.Format(map, limit);
            Assert.True(lines.Count <= limit, $"Expected <= {limit} lines, got {lines.Count}");
        }

        var full = MapBuilder.Format(map, 80);
        Assert.StartsWith("Folders (", full[0]);
        Assert.Contains(full, l => l.StartsWith("Most used types ("));
    }

    [Fact]
    public void Changed_ReportsOnlyTouchedTypesAndMembers()
    {
        RunGit("init");
        RunGit("config", "user.email", "test@example.com");
        RunGit("config", "user.name", "Test");

        WriteFile("Service.cs", """
            public class Service
            {
                public int First() => 1;
                public int Second() => 2;
            }
            """);
        WriteFile("Untouched.cs", "public class Untouched { public void Nope() { } }");
        RunGit("add", "-A");
        RunGit("commit", "-m", "initial");

        // Modify only Second()
        WriteFile("Service.cs", """
            public class Service
            {
                public int First() => 1;
                public int Second() => 42;
            }
            """);

        var files = FileWalker.EnumerateFiles(_tempDir);
        var results = files.Select(f => FileWalker.ScanFile(f.FullPath, f.RelativePath)).ToList();

        var uncommitted = GitDiffScanner.GetChanged(_tempDir, results, gitRef: null);
        Assert.Null(uncommitted.Error);
        Assert.Equal(["Service.cs:1 Service: Second():4"], Formatter.FormatOutline(uncommitted.Files));

        RunGit("add", "-A");
        RunGit("commit", "-m", "second");

        var sincePrev = GitDiffScanner.GetChanged(_tempDir, results, "HEAD~1");
        Assert.Null(sincePrev.Error);
        Assert.Equal(["Service.cs:1 Service: Second():4"], Formatter.FormatOutline(sincePrev.Files));
    }

    [Fact]
    public void Changed_StillNamesAFileWhoseChangeIsOutsideTheListedDeclarations()
    {
        RunGit("init");
        RunGit("config", "user.email", "test@example.com");
        RunGit("config", "user.name", "Test");
        WriteFile("page.ts", "const helper = 1;\nexport const page = 2;\n");
        RunGit("add", "-A");
        RunGit("commit", "-m", "initial");
        WriteFile("page.ts", "const helper = 3;\nexport const page = 2;\n");

        var results = FileWalker.EnumerateFiles(_tempDir).Select(f => FileWalker.ScanFile(f.FullPath, f.RelativePath)).ToList();
        var changed = GitDiffScanner.GetChanged(_tempDir, results, gitRef: null);

        Assert.Equal(["page.ts:1 (changed outside listed declarations)"], Formatter.FormatOutline(changed.Files));
    }

    private void RunGit(params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git")
        {
            WorkingDirectory = _tempDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        using var proc = System.Diagnostics.Process.Start(psi)!;
        proc.WaitForExit();
        Assert.True(proc.ExitCode == 0, $"git {string.Join(' ', args)} failed: {proc.StandardError.ReadToEnd()}");
    }

    [Fact]
    public void BodyWithCalls_PrintsMemberSourceAndRepoCalleeSignatures()
    {
        WriteFile("Caller.cs", """
            public class Caller
            {
                public int Run(int x)
                {
                    var h = new Helper();
                    return h.Compute(x);
                }
            }
            """);
        WriteFile("Helper.cs", """
            public class Helper
            {
                public int Compute(int value)
                {
                    return value * 2;
                }
            }
            """);

        var files = FileWalker.EnumerateFiles(_tempDir);
        var results = files.Select(f => FileWalker.ScanFile(f.FullPath, f.RelativePath)).ToList();
        var matches = Formatter.FindBodyMatches(results, "Run");
        var calls = CallScanner.FindCalledSignatures(results, matches);

        Assert.Single(calls);
        Assert.Equal("Compute", calls[0].Name);
        Assert.Equal("public int Compute(int value)", calls[0].Signature);

        var lines = Formatter.FormatBodyWithCalls(matches, calls);
        Assert.Contains("// Calls in repo:", lines);
        Assert.Contains(lines, l => l.EndsWith("public int Compute(int value)"));
    }

    [Fact]
    public void JsonFormatter_ProducesValidJsonForAllModes()
    {
        WriteFile("A.cs", """
            public class Alpha
            {
                public int Run(int x) => Help(x);
                public int Help(int v) => v + 1;
            }
            """);

        var files = FileWalker.EnumerateFiles(_tempDir);
        var results = files.Select(f => FileWalker.ScanFile(f.FullPath, f.RelativePath)).ToList();

        var outlineJson = JsonFormatter.SerializeOutline(results, showAll: true);
        Assert.Equal("outline", System.Text.Json.JsonDocument.Parse(outlineJson).RootElement.GetProperty("mode").GetString());

        var findJson = JsonFormatter.SerializeFind(results, "Run", showAll: true);
        Assert.Equal(1, System.Text.Json.JsonDocument.Parse(findJson).RootElement.GetProperty("total").GetInt32());

        var refsJson = JsonFormatter.SerializeRefs(RefScanner.FindRefs(results, "Help"), "Help", showAll: true);
        Assert.Equal(2, System.Text.Json.JsonDocument.Parse(refsJson).RootElement.GetProperty("total").GetInt32());

        var mapJson = JsonFormatter.SerializeMap(MapBuilder.Build(results), 20);
        Assert.Equal("map", System.Text.Json.JsonDocument.Parse(mapJson).RootElement.GetProperty("mode").GetString());

        var matches = Formatter.FindBodyMatches(results, "Run");
        var calls = CallScanner.FindCalledSignatures(results, matches);
        var bodyJson = JsonFormatter.SerializeBody(results, "Run", matches, calls);
        var bodyRoot = System.Text.Json.JsonDocument.Parse(bodyJson).RootElement;
        Assert.Equal(1, bodyRoot.GetProperty("matches").GetArrayLength());
        Assert.Equal(1, bodyRoot.GetProperty("calls").GetArrayLength());

        var changed = new ChangedResult("HEAD", results, null);
        var changedJson = JsonFormatter.SerializeChanged(changed, showAll: true);
        Assert.Equal("changed", System.Text.Json.JsonDocument.Parse(changedJson).RootElement.GetProperty("mode").GetString());
    }

    [Fact]
    public void WriteWithLimit_StopsAt200AndReportsOmitted()
    {
        var lines = Enumerable.Range(1, 205).Select(i => $"line {i}").ToList();

        using var limitedWriter = new StringWriter();
        Formatter.WriteWithLimit(limitedWriter, lines, showAll: false);
        var limitedOut = limitedWriter.ToString().TrimEnd().Split(Environment.NewLine);
        Assert.Equal(201, limitedOut.Length);
        Assert.Equal("... (5 more lines omitted; use --all to show all)", limitedOut[^1]);

        using var allWriter = new StringWriter();
        Formatter.WriteWithLimit(allWriter, lines, showAll: true);
        var allOut = allWriter.ToString().TrimEnd().Split(Environment.NewLine);
        Assert.Equal(205, allOut.Length);
    }
}
