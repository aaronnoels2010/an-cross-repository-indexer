using DepIndex.Cobol;
using DepIndex.Core.Modules;

namespace DepIndex.Tests.Cobol;

public class FileClassificationTests
{
    private static readonly ModuleCatalog Catalog = new([new CobolModule()]);

    [Theory]
    [InlineData("src/PAYB010.cbl", "cobol")]
    [InlineData("COPYLIB/CUSTREC", "cobol")]
    [InlineData("mainframe/cobol/PAYB010", "cobol")]
    [InlineData("jcl/PAYNIGHT.jcl", "jcl")]
    [InlineData("PROCLIB/PAYPROC", "jcl")]
    [InlineData("mainframe/JCL/PAYNIGHT", "jcl")]
    [InlineData("docs/README", null)]
    [InlineData("src/Program.cs", null)]
    [InlineData("COPYLIB/notes.txt", null)]
    public void Files_are_classified_by_extension_or_by_folder_when_they_have_no_extension(string path, string? parser) =>
        Assert.Equal(parser, Catalog.ParserFor(path)?.Id);

    [Fact]
    public void A_file_without_extension_in_a_copybook_folder_is_a_copybook()
    {
        var result = new CobolParser().Parse(new("r", "COPYLIB/CUSTREC", "000100 01  CUSTOMER-RECORD."));

        Assert.Equal(MainframeKinds.Copybook, Assert.Single(result.Definitions).Kind);
    }

    [Fact]
    public void A_file_without_extension_in_a_proc_folder_is_a_proc()
    {
        var result = new JclParser().Parse(new("r", "PROCLIB/PAYPROC", "//S1 EXEC PGM=PAYB010"));

        Assert.Equal(MainframeKinds.JclProc, Assert.Single(result.Definitions).Kind);
    }
}
