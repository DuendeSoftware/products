// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying;
using Duende.Storage.MsSql.Internal;

namespace Duende.Storage.MsSql;

/// <summary>
/// Pure unit tests for <see cref="MsSqlDialect.BuildPatternPredicate"/> — no database required.
/// </summary>
public sealed class MsSqlDialectPatternPredicateTests
{
    private static string[] CollectParams(PatternMatchKind kind, string value, bool negate, out string predicate)
    {
        var dialect = new MsSqlDialect();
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
    [InlineData("al%ice", "[%]")]
    [InlineData("al_ice", "[_]")]
    [InlineData("al[ice", "[[]")]
    public void contains_escapes_wildcards(string value, string escapedFragment)
    {
        var ps = CollectParams(PatternMatchKind.Contains, value, negate: false, out var p);
        ps[0].ShouldContain(escapedFragment);
        p.ShouldBe("col LIKE @p0");
    }

    [Fact]
    public void not_contains_negates()
    {
        _ = CollectParams(PatternMatchKind.Contains, "alice", negate: true, out var p);
        p.ShouldBe("col NOT LIKE @p0");
    }

    [Fact]
    public void ordinal_text_column_adds_a_binary_collation()
    {
        var dialect = new MsSqlDialect();

        // field_path_text has no explicit collation of its own (unlike string_value, which has
        // Latin1_General_100_BIN2), so on a database with an accent- or case-insensitive default
        // collation a plain LIKE against it could wrongly match a differently cased or accented
        // sibling path. OrdinalTextColumn forces a byte-for-byte comparison for this one predicate.
        dialect.OrdinalTextColumn("it0.field_path_text").ShouldBe("it0.field_path_text COLLATE Latin1_General_100_BIN2");
    }
}
