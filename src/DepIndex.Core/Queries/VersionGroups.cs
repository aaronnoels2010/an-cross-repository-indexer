using System.Globalization;
using DepIndex.Core.Model;

namespace DepIndex.Core.Queries;

/// <summary>The users of a node that use one version of it.</summary>
public sealed record VersionGroup(string Version, IReadOnlyList<Edge> Users);

/// <summary>
/// Groups the incoming edges of a node by version, newest first (D29). A module states the version of an edge in the
/// attribute "resolved" (what a build used) or "version" (what a file asks for). Per user, resolved versions win over
/// requested ones. A user with no versioned edge is in the group <see cref="Unspecified"/>.
/// </summary>
public static class VersionGroups
{
    public const string Unspecified = "unspecified";

    public static IReadOnlyList<VersionGroup> From(IEnumerable<Edge> incoming)
    {
        var uses = new List<(string Version, Edge Edge)>();
        foreach (var user in incoming.GroupBy(e => e.FromId))
        {
            var chosen = new[] { EdgeAttributes.Resolved, EdgeAttributes.Version }
                .Select(attribute => Versioned(user, attribute))
                .FirstOrDefault(versions => versions.Count > 0) ?? [(Unspecified, user.First())];
            uses.AddRange(chosen);
        }

        return uses.GroupBy(u => u.Version)
            .OrderByDescending(g => g.Key, NewestFirst.Instance)
            .Select(g => new VersionGroup(g.Key, g.Select(u => u.Edge).ToList()))
            .ToList();
    }

    private static List<(string Version, Edge Edge)> Versioned(IEnumerable<Edge> edges, string attribute) =>
        edges.Select(e => (Version: e.Attributes.GetValueOrDefault(attribute) ?? string.Empty, Edge: e))
            .Where(u => !string.IsNullOrWhiteSpace(u.Version))
            .DistinctBy(u => u.Version)
            .ToList();

    /// <summary>
    /// SemVer-like order: release parts compare as numbers when all digits (13.0.10 &gt; 13.0.3 &gt; 9.0.1); a release is
    /// newer than its pre-releases (13.0.3 &gt; 13.0.3-beta1); build metadata after '+' is ignored. Ranges such as
    /// "[1.0, )" compare as text. <see cref="Unspecified"/> is the oldest.
    /// </summary>
    private sealed class NewestFirst : IComparer<string>
    {
        public static readonly NewestFirst Instance = new();

        public int Compare(string? x, string? y)
        {
            if (x == Unspecified || y == Unspecified)
            {
                return (x == Unspecified ? -1 : 0) + (y == Unspecified ? 1 : 0);
            }

            var (leftRelease, leftPre) = Split(x ?? string.Empty);
            var (rightRelease, rightPre) = Split(y ?? string.Empty);
            var result = CompareParts(leftRelease, rightRelease);
            if (result != 0)
            {
                return result;
            }

            return (leftPre, rightPre) switch
            {
                (null, null) => 0,
                (null, _) => 1,
                (_, null) => -1,
                _ => CompareParts(leftPre, rightPre),
            };
        }

        private static (string Release, string? PreRelease) Split(string version)
        {
            var plus = version.IndexOf('+');
            var core = plus < 0 ? version : version[..plus];
            var dash = core.IndexOf('-');
            return dash < 0 ? (core, null) : (core[..dash], core[(dash + 1)..]);
        }

        /// <summary>
        /// Dot parts: numbers as numbers, text by ordinal, then the count of parts. A number is always below text
        /// (as in SemVer); without this rule the order is not transitive (10 &gt; 9, but "5a" sorts between them).
        /// </summary>
        private static int CompareParts(string left, string right)
        {
            var a = left.Split('.');
            var b = right.Split('.');
            for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                var aNumber = long.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var an);
                var bNumber = long.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var bn);
                var result = (aNumber, bNumber) switch
                {
                    (true, true) => an.CompareTo(bn),
                    (true, false) => -1,
                    (false, true) => 1,
                    _ => string.CompareOrdinal(a[i], b[i]),
                };
                if (result != 0)
                {
                    return result;
                }
            }

            return a.Length.CompareTo(b.Length);
        }
    }
}
