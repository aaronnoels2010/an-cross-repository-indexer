using DepIndex.Core.Model;
using DepIndex.Core.Queries;

namespace DepIndex.Tests.Core;

public sealed class VersionGroupsTests
{
    private static Edge Use(string from, params (string Key, string Value)[] attributes) =>
        new(from, "package:x", new EdgeKind("references"), new Evidence("r", "p", 1, "c"), Confidence.Exact, false,
            attributes.ToDictionary(a => a.Key, a => a.Value));

    [Fact]
    public void Versions_are_ordered_newest_first_with_numbers_as_numbers_and_a_release_above_its_previews()
    {
        var groups = VersionGroups.From(
        [
            Use("a", ("version", "9.0.1")),
            Use("b", ("version", "13.0.3-beta1")),
            Use("c", ("version", "13.0.3")),
            Use("d", ("version", "13.0.10")),
            Use("e"),
            Use("f", ("version", "13.0.3+build.5")),
        ]);

        Assert.Equal(["13.0.10", "13.0.3", "13.0.3+build.5", "13.0.3-beta1", "9.0.1", VersionGroups.Unspecified],
            groups.Select(g => g.Version));
    }

    [Fact]
    public void A_resolved_version_wins_over_the_requested_version_of_the_same_user()
    {
        var groups = VersionGroups.From(
        [
            Use("project:a", ("version", "13.*")),
            Use("project:a", ("resolved", "13.0.3"), ("requested", "[13.0.0, )")),
            Use("project:a", ("central", "true")),
        ]);

        var group = Assert.Single(groups);
        Assert.Equal("13.0.3", group.Version);
        Assert.Single(group.Users);
    }
}
