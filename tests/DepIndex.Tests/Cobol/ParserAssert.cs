using DepIndex.Core.Model;
using DepIndex.Core.Parsing;

namespace DepIndex.Tests.Cobol;

internal static class ParserAssert
{
    /// <summary>The one reference with this edge kind and target name.</summary>
    public static SymbolReference Single(ParseResult result, EdgeKind edge, string target) =>
        Assert.Single(result.References, r => r.Edge == edge && r.Target.Name == target);
}
