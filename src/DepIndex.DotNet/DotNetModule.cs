using DepIndex.Core.Modules;
using DepIndex.Core.Parsing;
using static DepIndex.DotNet.DotNetKinds;

namespace DepIndex.DotNet;

/// <summary>.NET projects and NuGet packages: parsers, node kinds and impact rules (decisions D23–D28).</summary>
public sealed class DotNetModule : IIndexModule
{
    public string Name => "dotnet";

    public IReadOnlyList<IDependencyParser> Parsers { get; } = [new MsBuildParser(), new LockFileParser()];

    public IReadOnlyList<NodeKindInfo> NodeKinds { get; } =
    [
        new(DotNetProject, IsGlobal: false, ".NET project (C#, VB, F#), named by its folder", RepoLocal: true),
        new(MsBuildProps, IsGlobal: false, "Directory.Packages.props or Directory.Build.props/.targets"),
        new(Package, IsGlobal: true, "NuGet package, lower-case id"),
    ];

    /// <summary>
    /// A package change reaches its users, the central files that pin it, projects that reference those users, and,
    /// through packages those users publish, the users of those packages.
    /// </summary>
    public IReadOnlyList<ImpactRule> ImpactRules { get; } =
    [
        new(Package, Follow: [References, Pins, ProjectRef, PublishedBy], WalkThrough: [DotNetProject, Package]),
        new(DotNetProject, Follow: [References, ProjectRef, PublishedBy], WalkThrough: [DotNetProject, Package]),
    ];
}
