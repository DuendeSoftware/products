// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal;
using Duende.Storage.Internal.Filtering;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Pagination;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Querying.Sorting;

namespace Duende.Storage.IntegrationTests;

/// <summary>
/// Cross-provider tests for co, sw and ew on a <see cref="StringArrayField"/>: they match when at least one
/// element contains, starts with or ends with the value (RFC 7644 Table 3), using the field's casing, while
/// eq and ne keep comparing the hash of the whole element.
/// </summary>
public partial class FilterTranslatorIntegrationTests
{
    private static readonly EntityType UserEntityType = new(2, "UserEntity");

    private static readonly StringArrayField GrantTypesField = new("grantTypes");
    private static readonly StringArrayField SensitiveTagsField = new("sensitiveTags", casing: StringCasing.Sensitive);

    private sealed class StringArrayAttributeResolver : IQueryAttributeTypeResolver
    {
        public Field ResolveField(string attributePath) => attributePath.ToLowerInvariant() switch
        {
            "granttypes" => new StringArrayField("grantTypes"),
            "sensitivetags" => new StringArrayField("sensitiveTags", casing: StringCasing.Sensitive),
            _ => throw new NotSupportedException($"Unknown attribute: {attributePath}")
        };
    }

    private static async Task CreateUserWithArrayAsync(
        IPartitionedStorage partitionedStorage, string name, StringArrayField field, string[] values, Ct ct)
    {
        var builder = new SearchFieldsBuilder();
        for (var i = 0; i < values.Length; i++)
        {
            _ = builder.Add(field, i, values[i]);
        }

        var result = await partitionedStorage.CreateAsync(
            UuidV7.New(), new TestUserDso { Name = name }, [], builder.Build(), Expiration.NoExpiration, [], ct);
        result.ShouldBe(CreateResult.Success);
    }

    private static async Task<List<string?>> TranslateAndQueryUserNamesAsync(
        IPartitionedStorage partitionedStorage, string filterString, Ct ct)
    {
        var filter = new FilterTranslator(new StringArrayAttributeResolver()).Translate(filterString)!;
        var result = await partitionedStorage.QueryAsync(UserEntityType, filter, SortParameter.Empty, DataRange.FromPage(1, 10), ct);
        return [.. result.Items.Select(e => ((TestUserDso)e.Value).Name)];
    }

    [Theory]
    [InlineData("grantTypes sw \"client\"")]
    [InlineData("grantTypes sw \"CLIENT\"")]
    [InlineData("grantTypes co \"_cred\"")]
    [InlineData("grantTypes co \"Credentials\"")]
    [InlineData("grantTypes ew \"_code\"")]
    [InlineData("grantTypes ew \"Code\"")]
    public async Task string_operator_on_insensitive_string_array_matches_part_of_an_element_in_any_casing(string filter)
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        await CreateUserWithArrayAsync(partitionedStorage, "Alice", GrantTypesField, ["client_credentials", "authorization_code"], _ct);
        await CreateUserWithArrayAsync(partitionedStorage, "Bob", GrantTypesField, ["implicit"], _ct);

        var names = await TranslateAndQueryUserNamesAsync(partitionedStorage, filter, _ct);

        names.ShouldBe(["Alice"]);
    }

    [Theory]
    [InlineData("sensitiveTags sw \"Admin\"")]
    [InlineData("sensitiveTags co \"min-T\"")]
    [InlineData("sensitiveTags ew \"Team\"")]
    public async Task string_operator_on_sensitive_string_array_only_matches_the_exact_casing(string filter)
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        await CreateUserWithArrayAsync(partitionedStorage, "Alice", SensitiveTagsField, ["Admin-Team"], _ct);
        await CreateUserWithArrayAsync(partitionedStorage, "Bob", SensitiveTagsField, ["admin-team"], _ct);

        var names = await TranslateAndQueryUserNamesAsync(partitionedStorage, filter, _ct);

        names.ShouldBe(["Alice"]);
    }

    [Fact]
    public async Task contains_on_string_array_does_not_match_across_two_elements()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        await CreateUserWithArrayAsync(partitionedStorage, "Alice", GrantTypesField, ["ab", "cd"], _ct);

        var names = await TranslateAndQueryUserNamesAsync(partitionedStorage, "grantTypes co \"bc\"", _ct);

        names.ShouldBeEmpty();
    }

    [Fact]
    public async Task eq_on_string_array_with_a_partial_value_finds_nothing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        await CreateUserWithArrayAsync(partitionedStorage, "Alice", GrantTypesField, ["client_credentials"], _ct);

        var partial = await TranslateAndQueryUserNamesAsync(partitionedStorage, "grantTypes eq \"client\"", _ct);
        var whole = await TranslateAndQueryUserNamesAsync(partitionedStorage, "grantTypes eq \"CLIENT_CREDENTIALS\"", _ct);

        partial.ShouldBeEmpty();
        whole.ShouldBe(["Alice"]);
    }

    [Fact]
    public async Task not_starts_with_on_string_array_excludes_entities_with_a_matching_element()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        await CreateUserWithArrayAsync(partitionedStorage, "Alice", GrantTypesField, ["implicit", "client_credentials"], _ct);
        await CreateUserWithArrayAsync(partitionedStorage, "Bob", GrantTypesField, ["implicit"], _ct);

        var names = await TranslateAndQueryUserNamesAsync(partitionedStorage, "not (grantTypes sw \"client\")", _ct);

        names.ShouldBe(["Bob"]);
    }
}
