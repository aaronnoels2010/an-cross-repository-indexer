using DepIndex.Core.Model;
using DepIndex.Core.Parsing;
using DepIndex.DotNet;
using static DepIndex.DotNet.DotNetKinds;
using static DepIndex.Tests.Cobol.ParserAssert;

namespace DepIndex.Tests.DotNet;

public sealed class LockFileParserTests
{
    private const string LockFile = """
        {
          "version": 1,
          "dependencies": {
            "net8.0": {
              "Serilog": {
                "type": "Direct",
                "requested": "[3.1.1, )",
                "resolved": "3.1.1"
              },
              "System.Text.Json": {
                "type": "Transitive",
                "resolved": "8.0.4"
              },
              "Orders.Domain": {
                "type": "Project"
              }
            },
            "net48": {
              "Serilog": {
                "type": "Direct",
                "requested": "[3.1.1, )",
                "resolved": "3.1.1"
              }
            }
          }
        }
        """;

    private static ParseResult Parse(string path, string text) =>
        new LockFileParser().Parse(new SourceFile("repo-a", path, text));

    [Fact]
    public void Lock_file_adds_resolved_direct_and_transitive_packages_to_the_project_of_its_folder()
    {
        var result = Parse("src/Orders.Api/packages.lock.json", LockFile);

        Assert.Empty(result.Definitions);
        var direct = Single(result, References, "serilog");
        Assert.Equal(new SymbolKey(DotNetProject, "src/Orders.Api"), direct.From);
        Assert.Equal("3.1.1", direct.Attributes["resolved"]);
        Assert.Equal("[3.1.1, )", direct.Attributes["requested"]);
        Assert.Equal("net8.0,net48", direct.Attributes["framework"]);
        Assert.False(direct.Attributes.ContainsKey("transitive"));
        Assert.Equal(5, direct.Line);

        var transitive = Single(result, References, "system.text.json");
        Assert.Equal("true", transitive.Attributes["transitive"]);
        Assert.Equal("8.0.4", transitive.Attributes["resolved"]);
        Assert.DoesNotContain(result.References, r => r.Target.Name == "orders.domain");
    }

    [Theory]
    [InlineData("src/A/packages.lock.json", true)]
    [InlineData("packages.lock.json", true)]
    [InlineData("src/A/project.assets.json", false)]
    public void Parser_accepts_only_NuGet_lock_files(string path, bool expected) =>
        Assert.Equal(expected, new LockFileParser().CanParse(path));
}
