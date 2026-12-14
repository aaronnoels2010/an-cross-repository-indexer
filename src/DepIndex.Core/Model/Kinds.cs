namespace DepIndex.Core.Model;

/// <summary>The kind of a graph node, for example "program" or "copybook". Modules define their own kinds.</summary>
public readonly record struct NodeKind(string Value)
{
    public override string ToString() => Value;
}

/// <summary>The kind of a graph edge, for example "includes" or "calls". Modules define their own kinds.</summary>
public readonly record struct EdgeKind(string Value)
{
    public override string ToString() => Value;
}

/// <summary>How sure the index is about an edge. A higher value is weaker.</summary>
public enum Confidence
{
    Exact = 0,
    Inferred = 1,
    Dynamic = 2,
    Ambiguous = 3,
    Unresolved = 4,
}

public static class Labels
{
    /// <summary>The lower-case name of an enum value, as shown in reports, for example "exact" or "stale".</summary>
    public static string ToLabel<T>(this T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
}
