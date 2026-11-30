// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Pagination;
using SortParameter = Duende.Storage.Internal.Querying.Sorting.SortParameter;

namespace Duende.Storage.IntegrationTests;

/// <summary>
/// Cross-provider tests for the case-sensitive pattern-match predicate (Contains/StartsWith/EndsWith) added
/// alongside <c>StringCasing.Sensitive</c> fields: a Sensitive field must only match the exact casing, an
/// Insensitive field must keep matching every casing, and values containing wildcard/escape characters for
/// every dialect (%, _, \, *, ?, [) must match literally rather than as a pattern.
/// </summary>
public partial class QueryStoreBasicExpressionTests
{
    private static readonly StringField SensitiveNameField = new("sensitiveName", casing: StringCasing.Sensitive);

    private static async Task<UuidV7> CreateSensitiveNamedEntityAsync(IPartitionedStorage partitionedStorage, string name, Ct ct)
    {
        var id = UuidV7.New();
        var dso = new TestEntityDso { Name = name };

        var searchFields = new SearchFieldsBuilder()
            .Add(SensitiveNameField, name)
            .Build();

        var result = await partitionedStorage.CreateAsync(id, dso, [], searchFields, Expiration.NoExpiration, [], ct);
        result.ShouldBe(CreateResult.Success);
        return id;
    }

    private async Task<List<TestEntityDso>> QuerySensitiveNameAsync(IPartitionedStorage partitionedStorage, IQueryFilterExpression filter, Ct ct)
    {
        var page = DataRange.FromPage(1, 10);
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, SortParameter.Empty, page, ct);
        return [.. result.Items.Select(e => (TestEntityDso)e.Value)];
    }

    [Fact]
    public async Task query_sensitive_string_field_contains_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, "Bob Smith", _ct);
        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, "bob jones", _ct);
        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, "BOB JOHNSON", _ct);

        var items = await QuerySensitiveNameAsync(partitionedStorage, SensitiveNameField.Contains("Bob"), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == "Bob Smith");
    }

    [Fact]
    public async Task query_sensitive_string_field_starts_with_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, "Bob Smith", _ct);
        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, "bob jones", _ct);
        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, "BOB JOHNSON", _ct);

        var items = await QuerySensitiveNameAsync(partitionedStorage, SensitiveNameField.StartsWith("Bob"), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == "Bob Smith");
    }

    [Fact]
    public async Task query_sensitive_string_field_ends_with_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, "Smith Bob", _ct);
        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, "Jones bob", _ct);
        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, "Johnson BOB", _ct);

        var items = await QuerySensitiveNameAsync(partitionedStorage, SensitiveNameField.EndsWith("Bob"), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == "Smith Bob");
    }

    [Fact]
    public async Task query_insensitive_string_field_contains_still_matches_every_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Bob Smith", ct: _ct);
        _ = await CreateTestEntityAsync(partitionedStorage, "bob jones", ct: _ct);
        _ = await CreateTestEntityAsync(partitionedStorage, "BOB JOHNSON", ct: _ct);

        var filter = new StringField("name").Contains("bob");
        var items = await QuerySensitiveNameAsync(partitionedStorage, filter, _ct);

        items.Count.ShouldBe(3);
    }

    [Theory]
    [InlineData("100%off")]
    [InlineData("under_score")]
    [InlineData(@"back\slash")]
    [InlineData("star*value")]
    [InlineData("question?value")]
    [InlineData("bracket[value")]
    public async Task query_sensitive_string_field_contains_treats_wildcard_characters_as_literal(string name)
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, name, _ct);
        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, "unrelated", _ct);

        // Use a middle slice of the literal value as the Contains needle, so the wildcard character
        // itself is in the middle of the pattern rather than at an edge.
        var needle = name[2..^2];
        var items = await QuerySensitiveNameAsync(partitionedStorage, SensitiveNameField.Contains(needle), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == name);
    }

    // --- Negative controls: a decoy differing only at the wildcard/escape position must not match. ---

    public static IEnumerable<object[]> WildcardAndEscapeCharacters()
    {
        yield return ["%"];
        yield return ["_"];
        yield return [@"\"];
        yield return ["*"];
        yield return ["?"];
        yield return ["["];
        yield return ["]"];
        yield return ["-"];
    }

    [Theory]
    [MemberData(nameof(WildcardAndEscapeCharacters))]
    public async Task query_sensitive_string_field_contains_does_not_match_a_decoy_differing_only_at_the_wildcard_position(string wildcard)
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var value = $"ab{wildcard}cd";
        var decoy = "abXcd"; // differs only at the wildcard/escape position

        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, value, _ct);
        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, decoy, _ct);

        var items = await QuerySensitiveNameAsync(partitionedStorage, SensitiveNameField.Contains(value), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == value);
        items.ShouldNotContain(x => x.Name == decoy);
    }

    [Theory]
    [MemberData(nameof(WildcardAndEscapeCharacters))]
    public async Task query_sensitive_string_field_starts_with_does_not_match_a_decoy_differing_only_at_the_wildcard_position(string wildcard)
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var value = $"{wildcard}cd";
        var decoy = "Xcd"; // differs only at the wildcard/escape position

        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, value, _ct);
        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, decoy, _ct);

        var items = await QuerySensitiveNameAsync(partitionedStorage, SensitiveNameField.StartsWith(value), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == value);
        items.ShouldNotContain(x => x.Name == decoy);
    }

    [Theory]
    [MemberData(nameof(WildcardAndEscapeCharacters))]
    public async Task query_sensitive_string_field_ends_with_does_not_match_a_decoy_differing_only_at_the_wildcard_position(string wildcard)
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var value = $"ab{wildcard}";
        var decoy = "abX"; // differs only at the wildcard/escape position

        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, value, _ct);
        _ = await CreateSensitiveNamedEntityAsync(partitionedStorage, decoy, _ct);

        var items = await QuerySensitiveNameAsync(partitionedStorage, SensitiveNameField.EndsWith(value), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == value);
        items.ShouldNotContain(x => x.Name == decoy);
    }

    // --- PostgreSQL sargable-range boundary values for a non-ASCII prefix (PrefixUpperBound-derived range) ---

    // The prefix "Tag-\u00C4rg" ("Ärg") exercises a non-ASCII last scalar value. Its boundary values are:
    //   - the prefix itself ("...Ärg")
    //   - the prefix followed by U+FFFF, the highest BMP code unit ("...ÄrgEXTRA" with U+FFFF appended)
    //   - the prefix followed by a surrogate pair (supplementary-plane scalar value)
    //   - the next value after the prefix under scalar-value order ("...Ärh", last char incremented)
    //   - a value just below the prefix ("...Äqz", sorts strictly before)
    // All must be correctly included/excluded by StartsWith("...Ärg"), on both Sensitive and Insensitive fields.
    private const string NonAsciiPrefix = "Tag-\u00C4rg"; // "Tag-Ärg"

    private static async Task<(string Exact, string PlusFfff, string PlusSurrogatePair, string NextValue, string JustBelow)>
        SeedNonAsciiBoundaryEntitiesAsync(Func<string, Ct, Task> create, Ct ct)
    {
        var exact = NonAsciiPrefix;
        var plusFfff = NonAsciiPrefix + "\uFFFF";
        var plusSurrogatePair = NonAsciiPrefix + "\U0001F600";
        var nextValue = "Tag-\u00C4rh"; // last char incremented: Ärg -> Ärh
        var justBelow = "Tag-\u00C4rf"; // sorts strictly before the prefix

        await create(exact, ct);
        await create(plusFfff, ct);
        await create(plusSurrogatePair, ct);
        await create(nextValue, ct);
        await create(justBelow, ct);

        return (exact, plusFfff, plusSurrogatePair, nextValue, justBelow);
    }

    [Fact]
    public async Task query_sensitive_string_field_starts_with_non_ascii_prefix_matches_exact_boundary_set()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var (exact, plusFfff, plusSurrogatePair, nextValue, justBelow) = await SeedNonAsciiBoundaryEntitiesAsync(
            (name, ct) => CreateSensitiveNamedEntityAsync(partitionedStorage, name, ct), _ct);

        var items = await QuerySensitiveNameAsync(partitionedStorage, SensitiveNameField.StartsWith(NonAsciiPrefix), _ct);

        items.Select(x => x.Name).ShouldBe([exact, plusFfff, plusSurrogatePair], ignoreOrder: true);
        items.ShouldNotContain(x => x.Name == nextValue);
        items.ShouldNotContain(x => x.Name == justBelow);
    }

    [Fact]
    public async Task query_insensitive_string_field_starts_with_non_ascii_prefix_matches_exact_boundary_set()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var (exact, plusFfff, plusSurrogatePair, nextValue, justBelow) = await SeedNonAsciiBoundaryEntitiesAsync(
            (name, ct) => CreateTestEntityAsync(partitionedStorage, name, ct: ct), _ct);

        var filter = new StringField("name").StartsWith(NonAsciiPrefix);
        var items = await QuerySensitiveNameAsync(partitionedStorage, filter, _ct);

        items.Select(x => x.Name).ShouldBe([exact, plusFfff, plusSurrogatePair], ignoreOrder: true);
        items.ShouldNotContain(x => x.Name == nextValue);
        items.ShouldNotContain(x => x.Name == justBelow);
    }
}

