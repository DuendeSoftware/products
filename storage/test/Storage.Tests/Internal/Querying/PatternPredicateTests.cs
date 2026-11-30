// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Sqlite.Internal;

namespace Duende.Storage.Internal.Querying;

/// <summary>
/// Unit tests for <see cref="ISqlDialect.BuildPatternPredicate"/> covering escaping of case-sensitive
/// values (including values that themselves contain GLOB wildcard characters).
/// </summary>
public sealed class PatternPredicateTests
{
    private static string[] CollectParams(ISqlDialect dialect, PatternMatchKind kind, string value, bool negate, out string predicate)
    {
        var collected = new List<string>();
        predicate = dialect.BuildPatternPredicate("col", kind, value, negate, v =>
        {
            var name = $"@p{collected.Count}";
            collected.Add($"{name}={v}");
            return name;
        });
        return [.. collected];
    }

    // --- SQLite: GLOB with bracket escaping of *, ?, [ ---

    [Theory]
    [InlineData("a*b", "[*]")]
    [InlineData("a?b", "[?]")]
    [InlineData("a[b", "[[]")]
    public void sqlite_contains_escapes_glob_wildcards(string value, string escapedFragment)
    {
        var dialect = new SqliteDialect();
        var predicate = CollectParams(dialect, PatternMatchKind.Contains, value, negate: false, out var p);
        predicate[0].ShouldContain(escapedFragment);
        p.ShouldBe("col GLOB @p0");
    }

    [Fact]
    public void sqlite_starts_with_wraps_with_trailing_star_only()
    {
        var dialect = new SqliteDialect();
        var ps = CollectParams(dialect, PatternMatchKind.StartsWith, "alice", negate: false, out _);
        ps[0].ShouldBe("@p0=alice*");
    }

    [Fact]
    public void sqlite_ends_with_wraps_with_leading_star_only()
    {
        var dialect = new SqliteDialect();
        var ps = CollectParams(dialect, PatternMatchKind.EndsWith, "alice", negate: false, out _);
        ps[0].ShouldBe("@p0=*alice");
    }

    [Fact]
    public void sqlite_not_contains_uses_not_glob()
    {
        var dialect = new SqliteDialect();
        _ = CollectParams(dialect, PatternMatchKind.Contains, "alice", negate: true, out var p);
        p.ShouldBe("col NOT GLOB @p0");
    }

    [Fact]
    public void sqlite_percent_and_underscore_are_not_escaped_because_they_are_not_glob_wildcards()
    {
        var dialect = new SqliteDialect();
        var ps = CollectParams(dialect, PatternMatchKind.Contains, "al%ice_test", negate: false, out _);
        ps[0].ShouldBe("@p0=*al%ice_test*");
    }
}
