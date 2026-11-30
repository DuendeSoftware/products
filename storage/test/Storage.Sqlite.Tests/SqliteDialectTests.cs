// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying;
using Duende.Storage.Sqlite.Internal;

namespace Duende.Storage.Sqlite;

/// <summary>
/// Fast, no-database unit tests for <see cref="SqliteDialect.BuildPatternPredicate"/>'s GLOB wildcard escaping.
/// SQLite's GLOB has no ESCAPE clause, so literal '*', '?' and '[' in a search value must be rewritten using
/// GLOB's own single-character bracket-class syntax ('[*]', '[?]', '[[]') rather than a backslash escape.
/// </summary>
public sealed class SqliteDialectTests
{
    private static readonly SqliteDialect Dialect = new();

    private static string AddParameter(object value) => value is string s ? $"'{s}'" : value.ToString()!;

    [Theory]
    [InlineData("*", "[*]")]
    [InlineData("?", "[?]")]
    [InlineData("[", "[[]")]
    public void contains_escapes_a_single_glob_special_character(string literal, string escaped)
    {
        var sql = Dialect.BuildPatternPredicate("col", PatternMatchKind.Contains, literal, negate: false, AddParameter);

        sql.ShouldBe($"col GLOB '*{escaped}*'");
    }

    [Fact]
    public void an_unescaped_closing_bracket_is_left_as_is_since_it_has_no_special_meaning_on_its_own()
    {
        // ']' only matters as the closer of a bracket class opened by '[', which is itself escaped to "[[]";
        // a lone ']' is an ordinary GLOB character and needs no escaping.
        var sql = Dialect.BuildPatternPredicate("col", PatternMatchKind.Contains, "]", negate: false, AddParameter);

        sql.ShouldBe("col GLOB '*]*'");
    }

    [Fact]
    public void a_value_containing_a_literal_bracket_pair_matches_only_as_literal_text_not_as_a_bracket_class()
    {
        // "a[b]c" must become the literal pattern a[[]b]c (the '[' escaped, ']' untouched), never leaving an
        // unescaped '[' that GLOB would interpret as the start of a bracket-class.
        var sql = Dialect.BuildPatternPredicate("col", PatternMatchKind.StartsWith, "a[b]c", negate: false, AddParameter);

        sql.ShouldBe("col GLOB 'a[[]b]c*'");
    }

    [Fact]
    public void starts_with_appends_the_wildcard_only_at_the_end()
    {
        var sql = Dialect.BuildPatternPredicate("col", PatternMatchKind.StartsWith, "a*b", negate: false, AddParameter);

        sql.ShouldBe("col GLOB 'a[*]b*'");
    }

    [Fact]
    public void ends_with_prepends_the_wildcard_only_at_the_start()
    {
        var sql = Dialect.BuildPatternPredicate("col", PatternMatchKind.EndsWith, "a?b", negate: false, AddParameter);

        sql.ShouldBe("col GLOB '*a[?]b'");
    }

    [Fact]
    public void negate_uses_not_glob()
    {
        var sql = Dialect.BuildPatternPredicate("col", PatternMatchKind.Contains, "x", negate: true, AddParameter);

        sql.ShouldBe("col NOT GLOB '*x*'");
    }
}
