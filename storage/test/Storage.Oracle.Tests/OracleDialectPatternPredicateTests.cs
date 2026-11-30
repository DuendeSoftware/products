// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying;
using Duende.Storage.Oracle.Internal;

namespace Duende.Storage.Oracle;

/// <summary>
/// Pure unit tests for <see cref="OracleDialect.BuildPatternPredicate"/> — no database required.
/// </summary>
public sealed class OracleDialectPatternPredicateTests
{
    private static string[] CollectParams(PatternMatchKind kind, string value, bool negate, out string predicate)
    {
        var dialect = new OracleDialect();
        var collected = new List<string>();
        predicate = dialect.BuildPatternPredicate("col", kind, value, negate, v =>
        {
            var name = $":p{collected.Count}";
            collected.Add($"{name}={v}");
            return name;
        });
        return [.. collected];
    }

    [Theory]
    [InlineData("al%ice", "\\%")]
    [InlineData("al_ice", "\\_")]
    [InlineData("al\\ice", "\\\\")]
    public void contains_escapes_wildcards(string value, string escapedFragment)
    {
        var ps = CollectParams(PatternMatchKind.Contains, value, negate: false, out var p);
        ps[0].ShouldContain(escapedFragment);
        p.ShouldBe("col LIKE :p0 ESCAPE '\\'");
    }

    [Fact]
    public void starts_with_appends_trailing_percent()
    {
        var ps = CollectParams(PatternMatchKind.StartsWith, "alice", negate: false, out var p);
        ps[0].ShouldBe(":p0=alice%");
        p.ShouldBe("col LIKE :p0 ESCAPE '\\'");
    }

    [Fact]
    public void ends_with_prepends_leading_percent()
    {
        var ps = CollectParams(PatternMatchKind.EndsWith, "alice", negate: false, out var p);
        ps[0].ShouldBe(":p0=%alice");
        p.ShouldBe("col LIKE :p0 ESCAPE '\\'");
    }

    [Fact]
    public void not_contains_negates()
    {
        _ = CollectParams(PatternMatchKind.Contains, "alice", negate: true, out var p);
        p.ShouldBe("col NOT LIKE :p0 ESCAPE '\\'");
    }
}
