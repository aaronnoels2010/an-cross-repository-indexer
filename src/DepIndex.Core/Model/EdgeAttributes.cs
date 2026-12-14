namespace DepIndex.Core.Model;

/// <summary>Edge attribute names that Core reads. Any module that sets them gets the versions query (D29).</summary>
public static class EdgeAttributes
{
    /// <summary>The version as a file asks for it.</summary>
    public const string Version = "version";

    /// <summary>The version a build used (for example from a lock file). It wins over <see cref="Version"/>.</summary>
    public const string Resolved = "resolved";
}
