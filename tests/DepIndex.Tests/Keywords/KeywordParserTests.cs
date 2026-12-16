using DepIndex.Cli;
using DepIndex.Cobol;
using DepIndex.Core.Graph;
using DepIndex.Core.Linking;
using DepIndex.Core.Model;
using DepIndex.Core.Modules;
using DepIndex.Core.Parsing;
using DepIndex.DotNet;
using DepIndex.Keywords;

namespace DepIndex.Tests.Keywords;

public sealed class KeywordParserTests
{
    private static KeywordParser Parser(params KeywordTerm[] terms) => new(new KeywordOptions { Terms = [.. terms] });

    private static ParseResult Parse(KeywordParser parser, string path, string text) => parser.Parse(new SourceFile("repo", path, text));

    [Fact]
    public void A_term_matches_without_case_and_reports_the_first_line_and_the_number_of_hits()
    {
        var result = Parse(Parser(new KeywordTerm { Name = "AddDocument" }), "src/Client.cs",
            "class C {\n  void M() => facade.adddocument(x);\n  void N() => facade.ADDDOCUMENT(y);\n}");

        var reference = Assert.Single(result.References);
        Assert.Equal(KeywordKinds.Mentions, reference.Edge);
        Assert.Equal(new SymbolKey(KeywordKinds.Keyword, "AddDocument"), reference.Target);
        Assert.Equal(new SymbolKey(KeywordKinds.SourceFile, "src/Client.cs"), reference.From);
        Assert.Equal(2, reference.Line);
        Assert.Equal(Confidence.Inferred, reference.Confidence);
        Assert.Equal("adddocument", reference.Attributes[KeywordKinds.Attributes.Match]);
        Assert.Equal("2", reference.Attributes[KeywordKinds.Attributes.Occurrences]);
        Assert.Equal(new SymbolDefinition(KeywordKinds.SourceFile, "src/Client.cs", 1), Assert.Single(result.Definitions));
    }

    [Fact]
    public void An_alias_gives_an_edge_to_the_term_and_several_spellings_in_one_file_give_one_edge()
    {
        var result = Parse(Parser(new KeywordTerm { Name = "IGFacade", Aliases = ["IG Facade"] }), "app.config",
            "<!-- IG Facade -->\n<add key=\"IGFacade\" />");

        var reference = Assert.Single(result.References);
        Assert.Equal("IGFacade", reference.Target.Name);
        Assert.Equal(1, reference.Line);
        Assert.Equal("2", reference.Attributes[KeywordKinds.Attributes.Occurrences]);
    }

    [Fact]
    public void A_file_name_that_holds_the_term_counts_when_the_content_does_not()
    {
        var result = Parse(Parser(new KeywordTerm { Name = "WWGetDocumentsService.svc" }), "svc/WWGetDocumentsService.svc", "<%@ ServiceHost Service=\"X\" %>");

        var reference = Assert.Single(result.References);
        Assert.Equal(1, reference.Line);
        Assert.Equal(KeywordKinds.Attributes.InPath, reference.Attributes[KeywordKinds.Attributes.In]);
    }

    [Fact]
    public void Terms_that_overlap_each_keep_their_own_first_line_match_and_count()
    {
        var result = Parse(
            Parser(
                new KeywordTerm { Name = "AHIG_StorageToolBox" },
                new KeywordTerm { Name = "StorageToolBox" },
                new KeywordTerm { Name = "aa" },
                new KeywordTerm { Name = "Absent" }),
            "a.cs",
            "x\nstoragetoolbox AHIG_StorageToolBox\naaa");

        Assert.Equal(["AHIG_StorageToolBox", "StorageToolBox", "aa"], result.References.Select(r => r.Target.Name));
        Assert.Equal([2, 2, 3], result.References.Select(r => r.Line));
        Assert.Equal(["AHIG_StorageToolBox", "storagetoolbox", "aa"], result.References.Select(r => r.Attributes[KeywordKinds.Attributes.Match]));
        Assert.Equal(["1", "2", "1"], result.References.Select(r => r.Attributes[KeywordKinds.Attributes.Occurrences]));
    }

    [Fact]
    public void A_term_with_extensions_ignores_other_file_types_and_a_file_without_a_match_gives_nothing()
    {
        var parser = Parser(new KeywordTerm { Name = "IGToolbox", Extensions = [".csproj", ".cs"] }, new KeywordTerm { Name = "Other" });

        Assert.Empty(Parse(parser, "docs/notes.xml", "IGToolbox").References);
        Assert.Single(Parse(parser, "a/b.csproj", "<x>IGToolbox</x>").References);
        Assert.Equal(ParseResult.Empty, Parse(parser, "a/b.cs", "nothing here"));
    }

    [Theory]
    [InlineData("src/Client.cs", true)]
    [InlineData("web.CONFIG", true)]
    [InlineData("src/logo.png", false)]
    [InlineData("src/App.dll", false)]
    [InlineData("node_modules/x/index.json", false)]
    [InlineData("src/obj/Debug/x.cs", false)]
    [InlineData("README", false)]
    public void Only_text_file_types_outside_ignored_folders_are_read(string path, bool expected) =>
        Assert.Equal(expected, Parser(new KeywordTerm { Name = "X" }).CanParse(path));

    [Fact]
    public void Without_terms_no_file_is_read()
    {
        Assert.False(new KeywordParser(new KeywordOptions()).CanParse("src/Client.cs"));
    }

    [Fact]
    public void The_version_changes_with_the_terms_and_the_file_types()
    {
        var one = Parser(new KeywordTerm { Name = "A" }).Version;

        Assert.Equal(one, Parser(new KeywordTerm { Name = "A" }).Version);
        Assert.NotEqual(one, Parser(new KeywordTerm { Name = "B" }).Version);
        Assert.NotEqual(one, new KeywordParser(new KeywordOptions { Terms = [new KeywordTerm { Name = "A" }], Extensions = [".cs"] }).Version);
    }

    [Fact]
    public void A_file_gets_the_first_matching_parser_plus_the_supplementary_ones_and_a_file_with_no_keyword_type_keeps_its_parser()
    {
        var catalog = new ModuleCatalog([new CobolModule(), new DotNetModule(), new KeywordsModule(new KeywordOptions { Terms = [new KeywordTerm { Name = "X" }] })]);

        Assert.Equal("msbuild+keywords", catalog.ParserFor("src/A/A.csproj")?.Id);
        Assert.Equal("keywords", catalog.ParserFor("src/Client.cs")?.Id);
        Assert.Equal("cobol", catalog.ParserFor("src/PAYB010.cbl")?.Id);
        Assert.Null(catalog.ParserFor("src/logo.png"));
    }

    [Fact]
    public void The_config_file_section_turns_the_module_on_with_comments_in_the_json()
    {
        var path = Path.Combine(Path.GetTempPath(), $"depindex-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {
              "keywords": {
                "terms": [
                  // a service file
                  { "name": "WWGetDocumentsService.svc", "extensions": [".csproj"] },
                  { "name": "IGFacade", "aliases": ["IG Facade"] }
                ]
              }
            }
            """);

        try
        {
            var catalog = AppConfig.Load(path).CreateCatalog();

            Assert.Equal("keywords", catalog.ParserFor("src/Client.cs")?.Id);
            Assert.Equal(["IG Facade"], AppConfig.Load(path).Keywords.Terms[1].Aliases);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_project_file_gives_its_package_edges_and_its_keyword_edges_and_impact_lists_the_files()
    {
        var catalog = new ModuleCatalog([new DotNetModule(), new KeywordsModule(new KeywordOptions { Terms = [new KeywordTerm { Name = "IGFacade" }] })]);
        FileParse Parsed(string repo, string path, string text) =>
            new(repo, path, "c1", false, catalog.ParserFor(path)!.Parse(new SourceFile(repo, path, text)));

        var graph = new InMemoryGraph(Linker.Link(
        [
            Parsed("orders", "src/Orders/Orders.csproj",
                """<Project><ItemGroup><PackageReference Include="Serilog" Version="3.1.1" /><Reference Include="IGFacade" /></ItemGroup></Project>"""),
            Parsed("orders", "src/Orders/Client.cs", "var c = new IGFacade();"),
        ], catalog, new LinkOptions()));

        var package = await graph.GetIncomingEdgesAsync("package:serilog");
        Assert.Equal("dotnet_project:src/Orders@orders", Assert.Single(package).FromId);

        var report = await ImpactAnalyzer.AnalyzeAsync(graph, catalog, "keyword:IGFacade");
        Assert.Equal(
            ["source_file:src/Orders/Client.cs@orders", "source_file:src/Orders/Orders.csproj@orders"],
            report.Items.Select(i => i.Node.Id).Order());
    }
}
