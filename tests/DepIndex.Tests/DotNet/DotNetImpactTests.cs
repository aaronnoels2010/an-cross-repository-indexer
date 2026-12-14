using DepIndex.Core.Graph;
using DepIndex.Core.Linking;
using DepIndex.Core.Model;
using DepIndex.Core.Modules;
using DepIndex.Core.Parsing;
using DepIndex.DotNet;

namespace DepIndex.Tests.DotNet;

/// <summary>The .NET module end to end in memory: real parsers, the linker and the impact walk.</summary>
public sealed class DotNetImpactTests
{
    private static readonly DotNetModule Module = new();
    private static readonly ModuleCatalog Catalog = new([Module]);

    private static FileParse File(string repo, string path, params string[] lines)
    {
        var parser = Catalog.ParserFor(path) ?? throw new InvalidOperationException($"No parser for {path}");
        return new FileParse(repo, path, "c1", false, parser.Parse(new SourceFile(repo, path, string.Join("\n", lines))));
    }

    private static string Project(string items) => $"""<Project Sdk="Microsoft.NET.Sdk">{items}</Project>""";

    private static readonly FileParse[] Landscape =
    [
        File("common", "src/Contoso.Common/Contoso.Common.csproj", Project(
            """<PropertyGroup><PackageId>Contoso.Common</PackageId></PropertyGroup>""" +
            """<ItemGroup><PackageReference Include="Newtonsoft.Json" Version="13.0.3" /></ItemGroup>""")),
        File("orders", "src/Orders.Api/Orders.Api.csproj", Project(
            """<ItemGroup><PackageReference Include="Contoso.Common" Version="2.0.0" /></ItemGroup>""")),
        File("orders", "src/Orders.Host/Orders.Host.csproj", Project(
            """<ItemGroup><ProjectReference Include="..\Orders.Api\Orders.Api.csproj" /></ItemGroup>""")),
        File("billing", "Directory.Packages.props",
            """<Project><ItemGroup><PackageVersion Include="Newtonsoft.Json" Version="12.0.3" /></ItemGroup></Project>"""),
        File("billing", "src/Billing/Billing.csproj", Project(
            """<ItemGroup><PackageReference Include="newtonsoft.json" /></ItemGroup>""")),
        File("tools", "src/Tool/Tool.csproj", Project(
            """<ItemGroup><PackageReference Include="Serilog" Version="3.1.1" /></ItemGroup>""")),
    ];

    private static async Task<Dictionary<string, ImpactItem>> Impact(string targetId)
    {
        var graph = new InMemoryGraph(Linker.Link(Landscape, Catalog, new LinkOptions()));
        var report = await ImpactAnalyzer.AnalyzeAsync(graph, Catalog, targetId);
        return report.Items.ToDictionary(i => i.Node.Id);
    }

    [Fact]
    public async Task Package_change_reaches_users_central_pins_project_references_and_consumers_of_internal_packages()
    {
        var items = await Impact("package:newtonsoft.json");

        Assert.Equal(
        [
            "dotnet_project:src/Billing@billing",
            "dotnet_project:src/Contoso.Common@common",
            "dotnet_project:src/Orders.Api@orders",
            "dotnet_project:src/Orders.Host@orders",
            "msbuild_props:Directory.Packages.props@billing",
            "package:contoso.common",
        ], items.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(
            ["package:newtonsoft.json", "dotnet_project:src/Contoso.Common@common", "package:contoso.common",
             "dotnet_project:src/Orders.Api@orders", "dotnet_project:src/Orders.Host@orders"],
            items["dotnet_project:src/Orders.Host@orders"].Path);
    }

    [Fact]
    public async Task Project_change_reaches_referencing_projects_and_the_users_of_its_package()
    {
        var items = await Impact("dotnet_project:src/Contoso.Common@common");

        Assert.Equal(
            ["dotnet_project:src/Orders.Api@orders", "dotnet_project:src/Orders.Host@orders", "package:contoso.common"],
            items.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Project_reference_to_a_project_missing_in_the_repo_stays_unresolved_and_folder_case_is_ignored()
    {
        FileParse[] files =
        [
            File("app", "src/Web/Web.csproj", Project(
                """<ItemGroup><ProjectReference Include="..\Core\Core.csproj" /><ProjectReference Include="..\lib\Lib.csproj" /></ItemGroup>""")),
            File("app", "src/Lib/Lib.csproj", Project(string.Empty)),
            File("other", "src/Core/Core.csproj", Project(string.Empty)),
        ];

        var graph = Linker.Link(files, Catalog, new LinkOptions());

        var edges = graph.Edges.Where(e => e.FromId == "dotnet_project:src/Web@app").ToDictionary(e => e.ToId, e => e.Confidence);
        Assert.Equal(Confidence.Unresolved, edges["dotnet_project:src/Core@?"]);
        Assert.Equal(Confidence.Exact, edges["dotnet_project:src/Lib@app"]);
    }
}
