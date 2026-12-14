using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DepIndex.Core.Model;
using DepIndex.Core.Parsing;
using static DepIndex.DotNet.DotNetKinds;
using Attr = DepIndex.DotNet.DotNetKinds.Attributes;

namespace DepIndex.DotNet;

/// <summary>
/// Reads MSBuild project files, central props files and packages.config as XML text. It never runs MSBuild (D11, D23).
/// </summary>
public sealed partial class MsBuildParser : IDependencyParser
{
    private static readonly string[] ProjectExtensions = [".csproj", ".vbproj", ".fsproj"];
    private static readonly string[] PropsFiles = ["Directory.Packages.props", "Directory.Build.props", "Directory.Build.targets"];
    private static readonly string[] PackFlags = ["GeneratePackageOnBuild", "IsPackable"];

    public string Id => "msbuild";

    public string Version => "2";

    public bool CanParse(string path) =>
        IsProjectFile(path) || PropsFiles.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase) || IsPackagesConfig(path);

    public ParseResult Parse(SourceFile file)
    {
        var document = Load(file.Text);
        if (IsPackagesConfig(file.Path))
        {
            return PackagesConfig(document, ProjectKey(file.Path));
        }

        var isProject = IsProjectFile(file.Path);
        var owner = isProject ? ProjectKey(file.Path) : new SymbolKey(MsBuildProps, file.Path.Replace('\\', '/'));
        var properties = new Properties(document, file.Path);
        var references = new List<SymbolReference>();
        var warnings = new List<string>();
        foreach (var item in document.Descendants())
        {
            if (((string?)item.Attribute("Include"))?.Trim() is not { Length: > 0 } include)
            {
                continue;
            }

            switch (item.Name.LocalName)
            {
                case "PackageReference" or "GlobalPackageReference":
                    references.AddRange(PackageEdges(owner, References, include, item, properties));
                    break;
                case "PackageVersion":
                    references.AddRange(PackageEdges(owner, Pins, include, item, properties));
                    break;
                case "ProjectReference":
                    references.AddRange(SplitIncludes(include).Select(path => ProjectEdge(owner, file.Path, path, item)));
                    break;
            }
        }

        if (isProject)
        {
            AddPublishedPackage(owner, file.Path, properties, references, warnings);
        }

        return new ParseResult([new SymbolDefinition(owner.Kind, owner.Name, 1)], references, warnings);
    }

    /// <summary>A DTD fails the parse: no entity expansion, no external files (D23).</summary>
    private static XDocument Load(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader, LoadOptions.SetLineInfo);
    }

    /// <summary>One edge per package id; an Include can list several ids. An id with an unknown property is unresolved.</summary>
    private static IEnumerable<SymbolReference> PackageEdges(SymbolKey owner, EdgeKind edge, string include, XElement item, Properties properties)
    {
        var attributes = VersionAttributes(item, properties, central: edge == References);
        foreach (var id in SplitIncludes(properties.Expand(include)))
        {
            yield return Properties.IsUnknown(id)
                ? new SymbolReference(owner, edge, new SymbolKey(Package, id), Line(item), Confidence.Unresolved, attributes)
                : new SymbolReference(owner, edge, PackageKey(id), Line(item), Confidence.Exact, attributes);
        }
    }

    /// <summary>
    /// "version" as written (properties of this file are expanded). A PackageReference without a version uses
    /// Central Package Management: the version is in Directory.Packages.props, so "central" is set (D27).
    /// </summary>
    private static Dictionary<string, string> VersionAttributes(XElement item, Properties properties, bool central)
    {
        if (Value(item, "VersionOverride") is { Length: > 0 } overridden)
        {
            return new() { [Attr.Version] = properties.Expand(overridden), [Attr.VersionOverride] = "true" };
        }

        if (Value(item, "Version") is { Length: > 0 } version)
        {
            return new() { [Attr.Version] = properties.Expand(version) };
        }

        return central ? new() { [Attr.Central] = "true" } : [];
    }

    /// <summary>
    /// The target is the folder of the referenced project file, relative to the repo root (D24). A path that leaves
    /// the repo, is absolute or holds a property cannot be resolved from this file, so the edge is unresolved.
    /// </summary>
    private static SymbolReference ProjectEdge(SymbolKey owner, string filePath, string include, XElement item)
    {
        var relative = include.Replace('\\', '/');
        var resolvable = !Properties.IsUnknown(relative) && !relative.StartsWith('/') && !DriveLetter().IsMatch(relative);
        return resolvable && RepoPath(Folder(filePath), relative) is { } resolved
            ? new SymbolReference(owner, ProjectRef, ProjectKey(resolved), Line(item), Confidence.Exact, SymbolReference.NoAttributes)
            : new SymbolReference(owner, ProjectRef, new SymbolKey(DotNetProject, relative), Line(item), Confidence.Unresolved,
                SymbolReference.NoAttributes);
    }

    /// <summary>Joins a folder and a relative path. Null when the result is outside the repo root.</summary>
    private static string? RepoPath(string folder, string relative)
    {
        var parts = new List<string>();
        foreach (var part in (folder == "." ? relative : $"{folder}/{relative}").Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    return null;
                }

                parts.RemoveAt(parts.Count - 1);
            }
            else if (part != ".")
            {
                parts.Add(part);
            }
        }

        return string.Join('/', parts);
    }

    /// <summary>
    /// The package this project makes, only when the project says so (D28): PackageId, or GeneratePackageOnBuild /
    /// IsPackable set to true, and IsPackable not false. Without PackageId, NuGet uses the AssemblyName, else the
    /// project name. An id with an unknown property gives a warning and no edge, so no false global package appears.
    /// </summary>
    private static void AddPublishedPackage(SymbolKey project, string path, Properties properties,
        List<SymbolReference> references, List<string> warnings)
    {
        if (properties.Is("IsPackable", "false"))
        {
            return;
        }

        var packageId = properties.Get("PackageId");
        var element = packageId ?? PackFlags.Where(flag => properties.Is(flag, "true")).Select(properties.Get).FirstOrDefault();
        if (element is null)
        {
            return;
        }

        var id = properties.Expand(packageId?.Value.Trim() ?? properties.Get("AssemblyName")?.Value.Trim() ?? "$(MSBuildProjectName)");
        if (Properties.IsUnknown(id) || id.Length == 0)
        {
            warnings.Add($"Package id '{id}' of {path} uses a property that is not in this file; no published package recorded.");
            return;
        }

        references.Add(new SymbolReference(PackageKey(id), PublishedBy, project, Line(element),
            Confidence.Exact, SymbolReference.NoAttributes));
    }

    /// <summary>
    /// packages.config of an old .NET Framework project. The project file of the same folder defines the project,
    /// so this file only adds references to it (D24).
    /// </summary>
    private static ParseResult PackagesConfig(XDocument document, SymbolKey project)
    {
        var references = new List<SymbolReference>();
        foreach (var package in document.Descendants().Where(e => e.Name.LocalName == "package"))
        {
            if (((string?)package.Attribute("id"))?.Trim() is not { Length: > 0 } id)
            {
                continue;
            }

            var attributes = new Dictionary<string, string> { [Attr.Version] = ((string?)package.Attribute("version"))?.Trim() ?? string.Empty };
            if (((string?)package.Attribute("targetFramework"))?.Trim() is { Length: > 0 } framework)
            {
                attributes[Attr.Framework] = framework;
            }

            references.Add(new SymbolReference(project, References, PackageKey(id), Line(package),
                Confidence.Exact, attributes));
        }

        return new ParseResult([], references, []);
    }

    private static bool IsPackagesConfig(string path) =>
        Path.GetFileName(path).Equals("packages.config", StringComparison.OrdinalIgnoreCase);

    private static bool IsProjectFile(string path) =>
        ProjectExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>An item metadata value: the attribute, else the child element.</summary>
    private static string Value(XElement item, string name) =>
        ((string?)item.Attribute(name) ?? item.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value ?? string.Empty).Trim();

    private static string[] SplitIncludes(string include) =>
        include.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static int Line(XElement element) => ((IXmlLineInfo)element).LineNumber;

    [GeneratedRegex("^[A-Za-z]:/")]
    private static partial Regex DriveLetter();

    /// <summary>
    /// The unconditional properties of this file, plus MSBuildProjectName. Other files (Directory.Build.props) are
    /// not visible (D27). A property with a Condition is left out: the index cannot know if it applies.
    /// </summary>
    private sealed partial class Properties
    {
        private readonly Dictionary<string, XElement> _elements;
        private readonly string _projectName;

        public Properties(XDocument document, string path)
        {
            _projectName = Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));
            _elements = document.Descendants()
                .Where(e => e.Parent?.Name.LocalName == "PropertyGroup" && !e.HasElements &&
                            e.Attribute("Condition") is null && e.Parent.Attribute("Condition") is null)
                .GroupBy(e => e.Name.LocalName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
        }

        public XElement? Get(string name) => _elements.GetValueOrDefault(name);

        public bool Is(string name, string value) => Get(name)?.Value.Trim().Equals(value, StringComparison.OrdinalIgnoreCase) == true;

        /// <summary>Replaces each "$(Name)" with a known property; an unknown one stays as written.</summary>
        public string Expand(string value) => PropertyPattern().Replace(value, m =>
            m.Groups[1].Value.Equals("MSBuildProjectName", StringComparison.OrdinalIgnoreCase)
                ? _projectName
                : _elements.TryGetValue(m.Groups[1].Value, out var element) && !element.Value.Contains("$(") ? element.Value.Trim() : m.Value);

        public static bool IsUnknown(string value) => value.Contains("$(");

        [GeneratedRegex(@"\$\(([A-Za-z_][A-Za-z0-9_.-]*)\)")]
        private static partial Regex PropertyPattern();
    }
}
