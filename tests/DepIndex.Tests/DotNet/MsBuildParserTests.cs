using DepIndex.Core.Model;
using DepIndex.Core.Parsing;
using DepIndex.DotNet;
using static DepIndex.DotNet.DotNetKinds;
using static DepIndex.Tests.Cobol.ParserAssert;

namespace DepIndex.Tests.DotNet;

public sealed class MsBuildParserTests
{
    private static ParseResult Parse(string path, params string[] lines) =>
        new MsBuildParser().Parse(new SourceFile("repo-a", path, string.Join("\n", lines)));

    [Fact]
    public void Project_file_defines_a_project_named_by_its_folder_and_references_its_packages()
    {
        var result = Parse("src/Orders.Api/Orders.Api.csproj",
            """<Project Sdk="Microsoft.NET.Sdk">""",
            "  <ItemGroup>",
            """    <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />""",
            "  </ItemGroup>",
            "</Project>");

        var project = Assert.Single(result.Definitions);
        Assert.Equal(new SymbolKey(DotNetProject, "src/Orders.Api"), project.Key);
        var reference = Single(result, References, "newtonsoft.json");
        Assert.Equal(project.Key, reference.From);
        Assert.Equal(Package, reference.Target.Kind);
        Assert.Equal("13.0.3", reference.Attributes["version"]);
        Assert.Equal(3, reference.Line);
        Assert.Equal(Confidence.Exact, reference.Confidence);
    }

    [Fact]
    public void Version_comes_from_a_child_element_or_a_property_of_the_same_file()
    {
        var result = Parse("Billing.csproj",
            """<Project Sdk="Microsoft.NET.Sdk">""",
            "  <PropertyGroup><SerilogVersion>3.1.1</SerilogVersion></PropertyGroup>",
            "  <ItemGroup>",
            """    <PackageReference Include="Serilog" Version="$(SerilogVersion)" />""",
            """    <PackageReference Include="Dapper"><Version>2.1.35</Version></PackageReference>""",
            """    <PackageReference Include="Polly" Version="$(PollyVersion)" />""",
            "  </ItemGroup>",
            "</Project>");

        Assert.Equal(".", Assert.Single(result.Definitions).Name);
        Assert.Equal("3.1.1", Single(result, References, "serilog").Attributes["version"]);
        Assert.Equal("2.1.35", Single(result, References, "dapper").Attributes["version"]);
        Assert.Equal("$(PollyVersion)", Single(result, References, "polly").Attributes["version"]);
    }

    [Fact]
    public void Reference_without_a_version_uses_the_central_version_and_VersionOverride_wins()
    {
        var result = Parse("src/Api/Api.csproj",
            """<Project Sdk="Microsoft.NET.Sdk">""",
            "  <ItemGroup>",
            """    <PackageReference Include="Serilog" />""",
            """    <PackageReference Include="Dapper" VersionOverride="2.0.0" />""",
            "  </ItemGroup>",
            "</Project>");

        var central = Single(result, References, "serilog");
        Assert.Equal("true", central.Attributes["central"]);
        Assert.False(central.Attributes.ContainsKey("version"));
        var overridden = Single(result, References, "dapper");
        Assert.Equal("2.0.0", overridden.Attributes["version"]);
        Assert.Equal("true", overridden.Attributes["versionOverride"]);
    }

    [Fact]
    public void Central_package_file_pins_versions_and_global_references_apply_to_all_projects()
    {
        var result = Parse("Directory.Packages.props",
            "<Project>",
            "  <PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>",
            "  <ItemGroup>",
            """    <PackageVersion Include="Serilog" Version="3.1.1" />""",
            """    <GlobalPackageReference Include="Nerdbank.GitVersioning" Version="3.6.133" />""",
            "  </ItemGroup>",
            "</Project>");

        var props = Assert.Single(result.Definitions);
        Assert.Equal(new SymbolKey(MsBuildProps, "Directory.Packages.props"), props.Key);
        var pin = Single(result, Pins, "serilog");
        Assert.Equal(props.Key, pin.From);
        Assert.Equal("3.1.1", pin.Attributes["version"]);
        Assert.Equal(4, pin.Line);
        Assert.Equal("3.6.133", Single(result, References, "nerdbank.gitversioning").Attributes["version"]);
    }

    [Theory]
    [InlineData("src/A/A.csproj", true)]
    [InlineData("src/B/B.VBPROJ", true)]
    [InlineData("src/C/C.fsproj", true)]
    [InlineData("Directory.Packages.props", true)]
    [InlineData("src/directory.build.props", true)]
    [InlineData("Directory.Build.targets", true)]
    [InlineData("src/A/packages.config", true)]
    [InlineData("src/A/App.config", false)]
    [InlineData("build/Common.props", false)]
    [InlineData("src/A/packages.lock.json", false)]
    public void Parser_accepts_project_files_props_files_and_packages_config(string path, bool expected) =>
        Assert.Equal(expected, new MsBuildParser().CanParse(path));

    [Fact]
    public void Packages_config_adds_references_to_the_project_of_its_folder_without_a_second_definition()
    {
        var result = Parse("src/Legacy/packages.config",
            """<?xml version="1.0" encoding="utf-8"?>""",
            "<packages>",
            """  <package id="EntityFramework" version="6.4.4" targetFramework="net48" />""",
            "</packages>");

        Assert.Empty(result.Definitions);
        var reference = Single(result, References, "entityframework");
        Assert.Equal(new SymbolKey(DotNetProject, "src/Legacy"), reference.From);
        Assert.Equal("6.4.4", reference.Attributes["version"]);
        Assert.Equal("net48", reference.Attributes["framework"]);
        Assert.Equal(3, reference.Line);
    }

    [Fact]
    public void Project_reference_points_to_the_folder_of_the_other_project_and_a_path_outside_the_repo_is_unresolved()
    {
        var result = Parse("src/Orders.Api/Orders.Api.csproj",
            """<Project Sdk="Microsoft.NET.Sdk">""",
            "  <ItemGroup>",
            """    <ProjectReference Include="..\Orders.Domain\Orders.Domain.csproj" />""",
            """    <ProjectReference Include="../../../other-repo/Lib/Lib.csproj" />""",
            "  </ItemGroup>",
            "</Project>");

        var inRepo = Single(result, ProjectRef, "src/Orders.Domain");
        Assert.Equal(Confidence.Exact, inRepo.Confidence);
        Assert.Equal(DotNetProject, inRepo.Target.Kind);
        Assert.Equal(3, inRepo.Line);
        var outside = Single(result, ProjectRef, "../../../other-repo/Lib/Lib.csproj");
        Assert.Equal(Confidence.Unresolved, outside.Confidence);
    }

    [Fact]
    public void Old_style_project_with_the_msbuild_namespace_is_read_the_same_way()
    {
        var result = Parse("Legacy/Legacy.csproj",
            """<Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">""",
            """  <ItemGroup><ProjectReference Include="..\Shared\Shared.csproj" /></ItemGroup>""",
            """  <ItemGroup><PackageReference Include="NLog"><Version>5.2.8</Version></PackageReference></ItemGroup>""",
            "</Project>");

        Assert.Equal("5.2.8", Single(result, References, "nlog").Attributes["version"]);
        Single(result, ProjectRef, "Shared");
    }

    [Fact]
    public void Project_with_a_PackageId_publishes_that_package()
    {
        var result = Parse("src/Contoso.Common/Contoso.Common.csproj",
            """<Project Sdk="Microsoft.NET.Sdk">""",
            "  <PropertyGroup>",
            "    <PackageId>Contoso.Common</PackageId>",
            "  </PropertyGroup>",
            "</Project>");

        var published = Single(result, PublishedBy, "src/Contoso.Common");
        Assert.Equal(new SymbolKey(Package, "contoso.common"), published.From);
        Assert.Equal(3, published.Line);
    }

    [Theory]
    [InlineData("<IsPackable>true</IsPackable>", "contoso.tools")]
    [InlineData("<GeneratePackageOnBuild>True</GeneratePackageOnBuild><AssemblyName>Contoso.Cli</AssemblyName>", "contoso.cli")]
    public void Packable_project_without_a_PackageId_publishes_its_assembly_name(string properties, string expected)
    {
        var result = Parse("tools/Contoso.Tools.csproj",
            """<Project Sdk="Microsoft.NET.Sdk">""",
            $"  <PropertyGroup>{properties}</PropertyGroup>",
            "</Project>");

        Assert.Equal(expected, Assert.Single(result.References, r => r.Edge == PublishedBy).From.Name);
    }

    [Fact]
    public void Class_library_without_packaging_settings_publishes_nothing()
    {
        var result = Parse("src/Lib/Lib.csproj",
            """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><IsPackable>false</IsPackable></PropertyGroup></Project>""");

        Assert.DoesNotContain(result.References, r => r.Edge == PublishedBy);
    }

    [Fact]
    public void File_with_a_DTD_is_refused_so_entities_cannot_expand_or_read_files()
    {
        var hostile = string.Join("\n",
            """<?xml version="1.0"?>""",
            """<!DOCTYPE Project [ <!ENTITY a "aaaaaaaaaa"> ]>""",
            """<Project><ItemGroup><PackageReference Include="&a;" Version="1.0.0" /></ItemGroup></Project>""");

        Assert.Throws<System.Xml.XmlException>(() => new MsBuildParser().Parse(new SourceFile("repo-a", "A/A.csproj", hostile)));
    }

    [Fact]
    public void MSBuildProjectName_is_known_and_an_unknown_property_in_a_PackageId_publishes_nothing()
    {
        var known = Parse("src/Contoso.Data/Contoso.Data.csproj",
            """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><PackageId>$(MSBuildProjectName).Core</PackageId></PropertyGroup></Project>""");
        Assert.Equal("contoso.data.core", Assert.Single(known.References, r => r.Edge == PublishedBy).From.Name);

        var unknown = Parse("src/A/A.csproj",
            """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><PackageId>$(CompanyPrefix).A</PackageId></PropertyGroup></Project>""");
        Assert.DoesNotContain(unknown.References, r => r.Edge == PublishedBy);
        Assert.Contains(unknown.Warnings, w => w.Contains("$(CompanyPrefix)"));
    }

    [Theory]
    [InlineData("<PackageId>Contoso.Tests</PackageId><IsPackable>false</IsPackable>")]
    [InlineData("<GeneratePackageOnBuild>true</GeneratePackageOnBuild><IsPackable>false</IsPackable>")]
    [InlineData("""<IsPackable Condition="'$(Configuration)'=='Release'">true</IsPackable>""")]
    public void IsPackable_false_or_a_conditional_flag_publishes_nothing(string properties)
    {
        var result = Parse("tests/Contoso.Tests/Contoso.Tests.csproj",
            $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>{properties}</PropertyGroup></Project>""");

        Assert.DoesNotContain(result.References, r => r.Edge == PublishedBy);
    }

    [Fact]
    public void Package_id_with_an_unknown_property_is_unresolved_and_an_include_list_gives_one_reference_each()
    {
        var result = Parse("A/A.csproj",
            """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>""",
            """  <PackageReference Include="$(LoggingPackage)" Version="1.0.0" />""",
            """  <PackageReference Include="Polly;Dapper" Version="2.0.0" />""",
            "</ItemGroup></Project>");

        Assert.Equal(Confidence.Unresolved, Single(result, References, "$(LoggingPackage)").Confidence);
        Assert.Equal("2.0.0", Single(result, References, "polly").Attributes["version"]);
        Single(result, References, "dapper");
    }

    [Theory]
    [InlineData("$(MSBuildThisFileDirectory)..\\Lib\\Lib.csproj")]
    [InlineData("C:\\src\\Lib\\Lib.csproj")]
    [InlineData("/home/build/Lib/Lib.csproj")]
    public void Project_reference_with_a_property_or_an_absolute_path_is_unresolved(string include)
    {
        var result = Parse("src/A/A.csproj",
            $"""<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="{include}" /></ItemGroup></Project>""");

        Assert.Equal(Confidence.Unresolved, Assert.Single(result.References).Confidence);
    }

    [Fact]
    public void Central_pin_without_a_version_is_not_marked_central()
    {
        var result = Parse("Directory.Packages.props", """<Project><ItemGroup><PackageVersion Include="Serilog" /></ItemGroup></Project>""");

        Assert.False(Single(result, Pins, "serilog").Attributes.ContainsKey("central"));
    }
}
