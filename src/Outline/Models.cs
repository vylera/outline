using Microsoft.CodeAnalysis;

namespace Outline;

public sealed record MemberInfo(
    string Name,
    string Display,
    int Line,
    int StartLine,
    int EndLine,
    string Kind);

public sealed record TypeInfo(
    string Name,
    string DisplayName,
    int Line,
    int StartLine,
    int EndLine,
    string Kind,
    IReadOnlyList<MemberInfo> Members);

public sealed record FileScanResult(
    string RelativePath,
    string FullPath,
    IReadOnlyList<TypeInfo> Types,
    string? ErrorLine,
    string? Source = null,
    int LineCount = 0,
    SyntaxTree? SyntaxTree = null);
