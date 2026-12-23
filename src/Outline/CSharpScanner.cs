using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Outline;

public static class CSharpScanner
{
    private static readonly CSharpParseOptions ParseOptions =
        new(LanguageVersion.Preview);

    public static FileScanResult Scan(string fullPath, string relativePath, string source)
    {
        var lineCount = CountLines(source);
        var tree = CSharpSyntaxTree.ParseText(source, ParseOptions, path: fullPath);
        var errors = tree.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();

        if (errors.Count > 0)
        {
            var first = errors[0];
            var line = first.Location.GetLineSpan().StartLinePosition.Line + 1;
            var msg = first.GetMessage().Replace('\r', ' ').Replace('\n', ' ').Trim();
            var errorLine = errors.Count == 1
                ? $"{relativePath}: parse error (line {line}: {msg})"
                : $"{relativePath}: parse error ({errors.Count} errors, first at line {line}: {msg})";
            return new FileScanResult(relativePath, fullPath, [], errorLine, source, lineCount, tree);
        }

        var root = tree.GetCompilationUnitRoot();
        var types = new List<TypeInfo>();
        CollectTypes(root, prefix: null, types);
        return new FileScanResult(relativePath, fullPath, types, ErrorLine: null, source, lineCount, tree);
    }

    private static int CountLines(string source)
    {
        if (source.Length == 0)
            return 0;
        var count = 1;
        foreach (var ch in source)
        {
            if (ch == '\n')
                count++;
        }
        return source[^1] == '\n' ? count - 1 : count;
    }

    private static void CollectTypes(SyntaxNode container, string? prefix, List<TypeInfo> types)
    {
        foreach (var node in container.ChildNodes())
        {
            switch (node)
            {
                case BaseNamespaceDeclarationSyntax ns:
                    CollectTypes(ns, prefix, types);
                    break;

                case TypeDeclarationSyntax td:
                    var fullName = prefix is null ? td.Identifier.Text : $"{prefix}.{td.Identifier.Text}";
                    var displayName = FormatTypeName(fullName, td.ParameterList);
                    var (startLine, endLine) = GetLineRange(td);
                    var declLine = GetTokenLine(td.Identifier);
                    var members = CollectTypeMembers(td);
                    var kind = td switch
                    {
                        ClassDeclarationSyntax => "class",
                        StructDeclarationSyntax => "struct",
                        InterfaceDeclarationSyntax => "interface",
                        RecordDeclarationSyntax r when r.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) => "record struct",
                        RecordDeclarationSyntax => "record",
                        _ => "type"
                    };

                    types.Add(new TypeInfo(fullName, displayName, declLine, startLine, endLine, kind, members));

                    // Recurse into nested types (they get their own line with Outer.Inner)
                    CollectTypes(td, fullName, types);
                    break;

                case EnumDeclarationSyntax ed:
                    var enumName = prefix is null ? ed.Identifier.Text : $"{prefix}.{ed.Identifier.Text}";
                    var (enumStart, enumEnd) = GetLineRange(ed);
                    var enumLine = GetTokenLine(ed.Identifier);
                    var enumMembers = new List<MemberInfo>(ed.Members.Count);
                    foreach (var em in ed.Members)
                    {
                        var (ms, me) = GetLineRange(em);
                        enumMembers.Add(new MemberInfo(em.Identifier.Text, em.Identifier.Text, GetTokenLine(em.Identifier), ms, me, "enum"));
                    }
                    types.Add(new TypeInfo(enumName, enumName, enumLine, enumStart, enumEnd, "enum", enumMembers));
                    break;

                case DelegateDeclarationSyntax dd:
                    var delName = prefix is null ? dd.Identifier.Text : $"{prefix}.{dd.Identifier.Text}";
                    var delParams = FormatParameters(dd.ParameterList);
                    var (delStart, delEnd) = GetLineRange(dd);
                    types.Add(new TypeInfo(delName, $"{delName}{delParams}", GetTokenLine(dd.Identifier), delStart, delEnd, "delegate", []));
                    break;
            }
        }
    }

    private static List<MemberInfo> CollectTypeMembers(TypeDeclarationSyntax td)
    {
        var members = new List<MemberInfo>();

        foreach (var member in td.Members)
        {
            switch (member)
            {
                case MethodDeclarationSyntax m:
                {
                    var name = m.Identifier.Text;
                    var display = $"{name}{FormatParameters(m.ParameterList)}";
                    var (s, e) = GetLineRange(m);
                    members.Add(new MemberInfo(name, display, GetTokenLine(m.Identifier), s, e, "method"));
                    break;
                }
                case ConstructorDeclarationSyntax c:
                {
                    var name = c.Identifier.Text;
                    var display = $"{name}{FormatParameters(c.ParameterList)}";
                    var (s, e) = GetLineRange(c);
                    members.Add(new MemberInfo(name, display, GetTokenLine(c.Identifier), s, e, "ctor"));
                    break;
                }
                case DestructorDeclarationSyntax d:
                {
                    var name = $"~{d.Identifier.Text}";
                    var (s, e) = GetLineRange(d);
                    members.Add(new MemberInfo(name, $"{name}()", GetTokenLine(d.Identifier), s, e, "dtor"));
                    break;
                }
                case PropertyDeclarationSyntax p:
                {
                    var name = p.Identifier.Text;
                    var (s, e) = GetLineRange(p);
                    members.Add(new MemberInfo(name, name, GetTokenLine(p.Identifier), s, e, "property"));
                    break;
                }
                case IndexerDeclarationSyntax idx:
                {
                    var name = "this";
                    var display = $"this[{string.Join(", ", idx.ParameterList.Parameters.Select(p => p.Identifier.Text))}]";
                    var (s, e) = GetLineRange(idx);
                    members.Add(new MemberInfo(name, display, GetTokenLine(idx.ThisKeyword), s, e, "indexer"));
                    break;
                }
                case EventDeclarationSyntax ev:
                {
                    var name = ev.Identifier.Text;
                    var (s, e) = GetLineRange(ev);
                    members.Add(new MemberInfo(name, name, GetTokenLine(ev.Identifier), s, e, "event"));
                    break;
                }
                case EventFieldDeclarationSyntax evf:
                {
                    var (s, e) = GetLineRange(evf);
                    foreach (var v in evf.Declaration.Variables)
                    {
                        var name = v.Identifier.Text;
                        members.Add(new MemberInfo(name, name, GetTokenLine(v.Identifier), s, e, "event"));
                    }
                    break;
                }
                case FieldDeclarationSyntax f:
                {
                    var (s, e) = GetLineRange(f);
                    foreach (var v in f.Declaration.Variables)
                    {
                        var name = v.Identifier.Text;
                        members.Add(new MemberInfo(name, name, GetTokenLine(v.Identifier), s, e, "field"));
                    }
                    break;
                }
                case OperatorDeclarationSyntax op:
                {
                    var name = $"operator {op.OperatorToken.Text}";
                    var display = $"{name}{FormatParameters(op.ParameterList)}";
                    var (s, e) = GetLineRange(op);
                    members.Add(new MemberInfo(name, display, GetTokenLine(op.OperatorToken), s, e, "operator"));
                    break;
                }
                case ConversionOperatorDeclarationSyntax cop:
                {
                    var name = $"{cop.ImplicitOrExplicitKeyword.Text} operator {cop.Type}";
                    var display = $"{name}{FormatParameters(cop.ParameterList)}";
                    var (s, e) = GetLineRange(cop);
                    members.Add(new MemberInfo(name, display, GetTokenLine(cop.OperatorKeyword), s, e, "operator"));
                    break;
                }
            }
        }

        return members;
    }

    private static string FormatTypeName(string name, ParameterListSyntax? primaryParams)
    {
        if (primaryParams is null)
            return name;
        return $"{name}{FormatParameters(primaryParams)}";
    }

    private static string FormatParameters(ParameterListSyntax? parameterList)
    {
        if (parameterList is null || parameterList.Parameters.Count == 0)
            return "()";

        var names = parameterList.Parameters.Select(p => p.Identifier.Text);
        return $"({string.Join(", ", names)})";
    }

    private static (int StartLine, int EndLine) GetLineRange(SyntaxNode node)
    {
        var span = node.GetLocation().GetLineSpan();
        return (span.StartLinePosition.Line + 1, span.EndLinePosition.Line + 1);
    }

    private static int GetTokenLine(SyntaxToken token)
    {
        return token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
    }
}
