// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying;
using Duende.Storage.PostgreSql.Internal;

namespace Duende.Storage.PostgreSql;

/// <summary>
/// Pure unit tests for <see cref="PostgreSqlDialect.BuildPatternPredicate"/> — no database required.
/// Covers escaping of case-sensitive values and the StartsWith sargable-range optimization. The upper-bound
/// computation itself (surrogate handling, max code point, empty prefix) is shared code, tested directly in
/// <c>StringNormalizationTests.PrefixUpperBound</c>; this file only checks that the dialect wires it in
/// (adds the range when there's a bound, omits it when there isn't).
/// </summary>
public sealed class PostgreSqlDialectPatternPredicateTests
{
    private static string[] CollectParams(PatternMatchKind kind, string value, bool negate, out string predicate)
    {
        var dialect = new PostgreSqlDialect();
        var collected = new List<string>();
        predicate = dialect.BuildPatternPredicate("col", kind, value, negate, v =>
        {
            var name = $"@p{collected.Count}";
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
        p.ShouldBe("col LIKE @p0");
    }

    [Fact]
    public void ends_with_stays_plain_like()
    {
        _ = CollectParams(PatternMatchKind.EndsWith, "alice", negate: false, out var p);
        p.ShouldBe("col LIKE @p0");
    }

    [Fact]
    public void negated_starts_with_stays_plain_not_like_without_a_range()
    {
        var ps = CollectParams(PatternMatchKind.StartsWith, "alice", negate: true, out var p);
        p.ShouldBe("col NOT LIKE @p0");
        ps.Length.ShouldBe(1);
    }

    [Fact]
    public void starts_with_adds_a_sargable_range_alongside_the_like_recheck()
    {
        var ps = CollectParams(PatternMatchKind.StartsWith, "alice", negate: false, out var p);

        // pattern, lo, hi
        ps.Length.ShouldBe(3);
        ps[0].ShouldBe("@p0=alice%");
        ps[1].ShouldBe("@p1=alice");
        ps[2].ShouldBe("@p2=alicf");
        p.ShouldBe("(col >= @p1 AND col < @p2 AND col LIKE @p0)");
    }

    [Fact]
    public void starts_with_empty_value_omits_the_range()
    {
        var ps = CollectParams(PatternMatchKind.StartsWith, "", negate: false, out var p);
        ps.Length.ShouldBe(1);
        p.ShouldBe("col LIKE @p0");
    }

    [Fact]
    public void starts_with_value_ending_in_max_codepoint_omits_the_range()
    {
        var maxCodePointChar = char.ConvertFromUtf32(0x10FFFF);
        var ps = CollectParams(PatternMatchKind.StartsWith, $"a{maxCodePointChar}", negate: false, out var p);
        ps.Length.ShouldBe(1);
        p.ShouldBe("col LIKE @p0");
    }

    [Fact]
    public void ordinal_text_column_adds_a_binary_collation()
    {
        var dialect = new PostgreSqlDialect();

        // field_path_text has no explicit collation of its own (unlike string_value, which has "C"), so
        // on a database with an accent- or case-insensitive default collation a plain LIKE against it
        // could wrongly match a differently cased or accented sibling path. OrdinalTextColumn forces a
        // byte-for-byte comparison for this one predicate.
        dialect.OrdinalTextColumn("it0.field_path_text").ShouldBe("it0.field_path_text COLLATE \"C\"");
    }
}
