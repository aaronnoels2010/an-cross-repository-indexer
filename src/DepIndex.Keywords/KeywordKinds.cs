using DepIndex.Core.Model;

namespace DepIndex.Keywords;

/// <summary>Node and edge kinds of the keyword module (decision D35).</summary>
public static class KeywordKinds
{
    /// <summary>A configured term, named as in the config. Unique in the organisation.</summary>
    public static readonly NodeKind Keyword = new("keyword");

    /// <summary>A file that mentions a term, named by its path in the repo.</summary>
    public static readonly NodeKind SourceFile = new("source_file");

    /// <summary>A file contains a term as text. A mention alone does not prove that the code uses the term.</summary>
    public static readonly EdgeKind Mentions = new("mentions");

    public static class Attributes
    {
        /// <summary>The text as the file spells it.</summary>
        public const string Match = "match";

        /// <summary>The number of places in the file that hold the term.</summary>
        public const string Occurrences = "occurrences";

        /// <summary>"text" when the content holds the term; "path" when only the file path does.</summary>
        public const string In = "in";

        public const string InText = "text";
        public const string InPath = "path";
    }
}
