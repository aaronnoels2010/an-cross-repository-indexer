using DepIndex.Core.Model;
using DepIndex.Core.Parsing;

namespace DepIndex.DotNet;

/// <summary>Node and edge kinds for .NET projects and NuGet packages (decisions D23–D28).</summary>
public static class DotNetKinds
{
    /// <summary>A .NET project, named by its folder in the repo (D24).</summary>
    public static readonly NodeKind DotNetProject = new("dotnet_project");

    /// <summary>A NuGet package, named by its lower-case id (D25).</summary>
    public static readonly NodeKind Package = new("package");

    /// <summary>A central MSBuild file: Directory.Packages.props, Directory.Build.props or .targets, named by its path (D27).</summary>
    public static readonly NodeKind MsBuildProps = new("msbuild_props");

    /// <summary>A project or props file uses a package.</summary>
    public static readonly EdgeKind References = new("references");

    /// <summary>A project uses another project of the same repo (ProjectReference).</summary>
    public static readonly EdgeKind ProjectRef = new("project_ref");

    /// <summary>A package is made by a project of a repo (PackageId, GeneratePackageOnBuild or IsPackable, D28).</summary>
    public static readonly EdgeKind PublishedBy = new("published_by");

    /// <summary>A Directory.Packages.props sets the central version of a package.</summary>
    public static readonly EdgeKind Pins = new("pins");

    /// <summary>Edge attributes of this module. "version" and "resolved" are the generic names of Core (D29).</summary>
    public static class Attributes
    {
        public const string Version = EdgeAttributes.Version;
        public const string Resolved = EdgeAttributes.Resolved;
        public const string Requested = "requested";
        public const string Framework = "framework";
        public const string Central = "central";
        public const string VersionOverride = "versionOverride";
        public const string Transitive = "transitive";
    }

    /// <summary>A package node key: NuGet ids ignore case, so the id is lower case (D25).</summary>
    internal static SymbolKey PackageKey(string id) => new(Package, id.ToLowerInvariant());

    /// <summary>The project of a file: the folder of the file, with forward slashes (D24).</summary>
    internal static SymbolKey ProjectKey(string filePath) => new(DotNetProject, Folder(filePath));

    internal static string Folder(string filePath)
    {
        var normalized = filePath.Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        return slash < 0 ? "." : normalized[..slash];
    }
}
