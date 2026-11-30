// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal;
using Duende.Storage.Internal.Builder;
using Duende.Storage.Internal.Filtering;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Pagination;
using SortParameter = Duende.Storage.Internal.Querying.Sorting.SortParameter;
using SortDirection = Duende.Storage.Internal.Querying.SortDirection;

namespace Duende.Storage.IntegrationTests;

/// <summary>
/// Cross-provider tests proving that a field's declared <see cref="StringCasing"/> is honoured end to end:
/// Equals/In/Not/sort/keyset paging/projection/array filters/the SCIM <c>FilterTranslator</c> for a
/// <c>Sensitive</c> field only match the exact casing, the same matrix stays case-insensitive for an
/// <c>Insensitive</c> field (including non-ASCII on SQLite's GLOB-based pattern matching), and mixing a
/// Sensitive and an Insensitive field over the same stored path never cross-matches.
///
/// Task 8 (<see cref="QueryStoreBasicExpressionTests"/>, "StringCasingPatternMatch" partial) already covers
/// Contains/StartsWith/EndsWith pattern matching in depth; this file focuses on the rest of the matrix:
/// Equals/In/Not, sorting with keyset paging, projection, array Contains, ExactMatchField, array filters and
/// the SCIM filter string surface (eq/co/sw/ew).
/// </summary>
public partial class QueryStoreCaseSensitivityTests
{
    private readonly EntityType _testEntityType = new(3, "TestEntity");
    private readonly EntityType _guidEntityType = new(6, "GuidTestEntity");
    private readonly EntityType _userEntityType = new(2, "UserEntity");

    private readonly Ct _ct = TestContext.Current.CancellationToken;

    private static readonly StringField SensitiveNameField = new("name", casing: StringCasing.Sensitive);
    private static readonly StringField InsensitiveNameField = new("name");
    private static readonly StringArrayField SensitiveTagsField = new("tags", casing: StringCasing.Sensitive);
    private static readonly StringArrayField InsensitiveTagsField = new("tags");
    private static readonly ExactMatchField SensitiveApiKeyField = new("apiKey", casing: StringCasing.Sensitive);
    private static readonly ExactMatchField InsensitiveApiKeyField = new("apiKey");
    private static readonly StringField SensitiveEmailsTypeField = new("emails.type", casing: StringCasing.Sensitive);
    private static readonly StringField EmailsValueField = new("emails.value");

    private async Task<IStorageFixture> CreateProviderAsync() =>
        await FixtureFactory.CreateAsync(_ct, services =>
        {
            services.AddDsoRegistration<TestEntityDso>();
            services.AddDsoRegistration<TestGuidEntityDso>();
            services.AddDsoRegistration<TestUserDso>();
        });

    private static async Task<UuidV7> CreateNamedEntityAsync(
        IPartitionedStorage partitionedStorage, string name, StringField field, Ct ct)
    {
        var id = UuidV7.New();
        var dso = new TestEntityDso { Name = name };
        var searchFields = new SearchFieldsBuilder().Add(field, name).Build();
        var result = await partitionedStorage.CreateAsync(id, dso, [], searchFields, Expiration.NoExpiration, [], ct);
        result.ShouldBe(CreateResult.Success);
        return id;
    }

    private static async Task<UuidV7> CreateTaggedEntityAsync(
        IPartitionedStorage partitionedStorage, string name, string[] tags, StringArrayField tagsField, Ct ct)
    {
        var id = UuidV7.New();
        var dso = new TestEntityDso { Name = name };
        var builder = new SearchFieldsBuilder();
        for (var i = 0; i < tags.Length; i++)
        {
            _ = builder.Add(tagsField, i, tags[i]);
        }

        var result = await partitionedStorage.CreateAsync(id, dso, [], builder.Build(), Expiration.NoExpiration, [], ct);
        result.ShouldBe(CreateResult.Success);
        return id;
    }

    private static async Task<UuidV7> CreateApiKeyEntityAsync(
        IPartitionedStorage partitionedStorage, string name, string apiKey, ExactMatchField apiKeyField, Ct ct)
    {
        var id = UuidV7.New();
        var dso = new TestGuidEntityDso { Name = name, ApiKey = apiKey };
        var searchFields = new SearchFieldsBuilder().Add(apiKeyField, apiKey).Build();
        var result = await partitionedStorage.CreateAsync(id, dso, [], searchFields, Expiration.NoExpiration, [], ct);
        result.ShouldBe(CreateResult.Success);
        return id;
    }

    private static async Task<UuidV7> CreateUserWithEmailTypeAsync(
        IPartitionedStorage partitionedStorage, string name, string emailType, StringField emailsTypeField, Ct ct)
    {
        var id = UuidV7.New();
        var dso = new TestUserDso { Name = name, Emails = [new EmailAddress { Type = emailType, Value = $"{name}@example.com" }] };
        var builder = new SearchFieldsBuilder()
            .Add(emailsTypeField, 0, emailType)
            .Add(EmailsValueField, 0, $"{name}@example.com");
        var result = await partitionedStorage.CreateAsync(id, dso, [], builder.Build(), Expiration.NoExpiration, [], ct);
        result.ShouldBe(CreateResult.Success);
        return id;
    }

    private static async Task<UuidV7> CreateUserWithExactMatchEmailTypeAsync(
        IPartitionedStorage partitionedStorage, string name, string emailType, ExactMatchField emailsTypeField, Ct ct)
    {
        var id = UuidV7.New();
        var dso = new TestUserDso { Name = name, Emails = [new EmailAddress { Type = emailType, Value = $"{name}@example.com" }] };
        var builder = new SearchFieldsBuilder()
            .Add(emailsTypeField, 0, emailType)
            .Add(EmailsValueField, 0, $"{name}@example.com");
        var result = await partitionedStorage.CreateAsync(id, dso, [], builder.Build(), Expiration.NoExpiration, [], ct);
        result.ShouldBe(CreateResult.Success);
        return id;
    }

    private async Task<List<TestEntityDso>> QueryNamesAsync(IPartitionedStorage partitionedStorage, IQueryFilterExpression filter, Ct ct)
    {
        var page = DataRange.FromPage(1, 50);
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, SortParameter.Empty, page, ct);
        return [.. result.Items.Select(e => (TestEntityDso)e.Value)];
    }

    // --- Equals / In / Not ---------------------------------------------------------------------------------

    [Fact]
    public async Task sensitive_string_field_equals_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "BOB", SensitiveNameField, _ct);

        var items = await QueryNamesAsync(partitionedStorage, SensitiveNameField.Equals("Bob"), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == "Bob");
    }

    [Fact]
    public async Task sensitive_string_field_equals_matches_non_ascii_exact_casing_only()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Ärger", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "ärger", SensitiveNameField, _ct);

        var items = await QueryNamesAsync(partitionedStorage, SensitiveNameField.Equals("Ärger"), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == "Ärger");
    }

    [Fact]
    public async Task insensitive_string_field_equals_matches_every_casing_including_non_ascii()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Ärger", InsensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "ärger", InsensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "ÄRGER", InsensitiveNameField, _ct);

        var items = await QueryNamesAsync(partitionedStorage, InsensitiveNameField.Equals("ärger"), _ct);

        items.Count.ShouldBe(3);
    }

    [Fact]
    public async Task sensitive_string_field_in_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "Alice", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "BOB", SensitiveNameField, _ct);

        var items = await QueryNamesAsync(partitionedStorage, SensitiveNameField.In(["Bob", "alice"]), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == "Bob");
    }

    [Fact]
    public async Task insensitive_string_field_in_matches_every_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob", InsensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "bob", InsensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "BOB", InsensitiveNameField, _ct);

        var items = await QueryNamesAsync(partitionedStorage, InsensitiveNameField.In(["bob"]), _ct);

        items.Count.ShouldBe(3);
    }

    [Fact]
    public async Task sensitive_string_field_not_equals_excludes_only_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "BOB", SensitiveNameField, _ct);

        var items = await QueryNamesAsync(partitionedStorage, Query.Not(SensitiveNameField.Equals("Bob")), _ct);

        items.Count.ShouldBe(2);
        items.ShouldContain(x => x.Name == "bob");
        items.ShouldContain(x => x.Name == "BOB");
    }

    [Fact]
    public async Task sensitive_string_field_not_contains_excludes_only_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob Smith", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "bob jones", SensitiveNameField, _ct);

        var items = await QueryNamesAsync(partitionedStorage, Query.Not(SensitiveNameField.Contains("Bob")), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == "bob jones");
    }

    // --- Sort with keyset cursor paging ----------------------------------------------------------------------

    [Fact]
    public async Task sensitive_string_field_sort_ascending_with_keyset_paging_orders_by_raw_byte_value()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "BOB", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "alice", SensitiveNameField, _ct);

        var sort = new SortParameter(SensitiveNameField);
        var page1 = await partitionedStorage.QueryAsync(_testEntityType, Query.All(), sort, DataRange.FromContinuationToken(ContinuationToken.Beginning, 2), _ct);
        page1.Items.Count.ShouldBe(2);
        _ = page1.NextToken.ShouldNotBeNull();

        var page2 = await partitionedStorage.QueryAsync(_testEntityType, Query.All(), sort, DataRange.FromContinuationToken(page1.NextToken!.Value, 2), _ct);
        page2.Items.Count.ShouldBe(2);

        var orderedNames = page1.Items.Concat(page2.Items).Select(e => ((TestEntityDso)e.Value).Name).ToList();
        // Exact ordinal (byte-value) order: uppercase 'B' (0x42) sorts before lowercase 'a'/'b' (0x61/0x62), and
        // within the two "B.."-prefixed names, 'O' (0x4F) sorts before 'o' (0x6F) at the second character.
        orderedNames.ShouldBe(["BOB", "Bob", "alice", "bob"]);
    }

    [Fact]
    public async Task sensitive_string_field_sort_descending_with_keyset_paging_returns_all_distinct_casings()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "BOB", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "alice", SensitiveNameField, _ct);

        var sort = new SortParameter(SensitiveNameField, SortDirection.Descending);
        var page1 = await partitionedStorage.QueryAsync(_testEntityType, Query.All(), sort, DataRange.FromContinuationToken(ContinuationToken.Beginning, 3), _ct);
        var page2 = await partitionedStorage.QueryAsync(_testEntityType, Query.All(), sort, DataRange.FromContinuationToken(page1.NextToken!.Value, 3), _ct);

        var orderedNames = page1.Items.Concat(page2.Items).Select(e => ((TestEntityDso)e.Value).Name).ToList();
        // Exact reverse-ordinal order of the ascending sequence above.
        orderedNames.ShouldBe(["bob", "alice", "Bob", "BOB"]);
    }

    [Fact]
    public async Task insensitive_string_field_sort_treats_different_casings_as_equal_order_keys()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "bob", InsensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob", InsensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "alice", InsensitiveNameField, _ct);

        var sort = new SortParameter(InsensitiveNameField);
        var result = await partitionedStorage.QueryAsync(_testEntityType, Query.All(), sort, DataRange.FromPage(1, 10), _ct);

        result.Items.Count.ShouldBe(3);
        // "alice" (-> ALICE) sorts before both "bob"/"Bob" (-> BOB).
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("alice");
    }

    // --- Projection ------------------------------------------------------------------------------------------

    [Fact]
    public async Task projection_of_sensitive_string_field_returns_the_raw_stored_value()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob Smith", SensitiveNameField, _ct);

        var fields = new List<Field> { SensitiveNameField };
        var result = await partitionedStorage.QueryFieldsAsync(_testEntityType, fields, SensitiveNameField.Equals("Bob Smith"), SortParameter.Empty, DataRange.FromPage(1, 10), _ct);

        result.Items.Count.ShouldBe(1);
        result.Items[0].Fields["NAME"].ShouldBe("Bob Smith");
    }

    [Fact]
    public async Task projection_of_insensitive_string_field_returns_the_uppercased_stored_value()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob Smith", InsensitiveNameField, _ct);

        var fields = new List<Field> { InsensitiveNameField };
        var result = await partitionedStorage.QueryFieldsAsync(_testEntityType, fields, InsensitiveNameField.Equals("bob smith"), SortParameter.Empty, DataRange.FromPage(1, 10), _ct);

        result.Items.Count.ShouldBe(1);
        result.Items[0].Fields["NAME"].ShouldBe("BOB SMITH");
    }

    [Fact]
    public async Task projection_requesting_the_same_path_with_both_casings_throws()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob Smith", SensitiveNameField, _ct);

        // Same path text ("NAME"), different casing: the sensitive and insensitive projected values would
        // collide on the same dictionary key in ProjectedResult.Fields, so this is rejected up front.
        var fields = new List<Field> { SensitiveNameField, InsensitiveNameField };

        var ex = await Should.ThrowAsync<ArgumentException>(() =>
            partitionedStorage.QueryFieldsAsync(_testEntityType, fields, Query.All(), SortParameter.Empty, DataRange.FromPage(1, 10), _ct));

        ex.Message.ShouldContain("NAME");
        ex.Message.ShouldContain("different casing");
    }

    [Fact]
    public async Task projection_requesting_the_same_path_with_cursor_paging_and_both_casings_throws()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob Smith", SensitiveNameField, _ct);

        var fields = new List<Field> { SensitiveNameField, InsensitiveNameField };

        var ex = await Should.ThrowAsync<ArgumentException>(() =>
            partitionedStorage.QueryFieldsAsync(_testEntityType, fields, Query.All(), SortParameter.Empty, DataRange.FromContinuationToken(ContinuationToken.Beginning, 10), _ct));

        ex.Message.ShouldContain("different casing");
    }

    [Fact]
    public async Task projection_requesting_the_same_path_with_the_same_casing_twice_succeeds()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob Smith", SensitiveNameField, _ct);

        // Requesting the identical field twice is not a casing collision: today's behaviour (last one wins
        // in the dictionary, with no observable difference since both values are identical) is kept.
        var fields = new List<Field> { SensitiveNameField, SensitiveNameField };
        var result = await partitionedStorage.QueryFieldsAsync(_testEntityType, fields, Query.All(), SortParameter.Empty, DataRange.FromPage(1, 10), _ct);

        result.Items.Count.ShouldBe(1);
        result.Items[0].Fields["NAME"].ShouldBe("Bob Smith");
    }

    // --- StringArrayField.Contains -----------------------------------------------------------------------------

    [Fact]
    public async Task sensitive_string_array_field_contains_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTaggedEntityAsync(partitionedStorage, "Entity1", ["Bob", "admin"], SensitiveTagsField, _ct);
        _ = await CreateTaggedEntityAsync(partitionedStorage, "Entity2", ["bob", "user"], SensitiveTagsField, _ct);

        var items = await QueryNamesAsync(partitionedStorage, SensitiveTagsField.Contains("Bob"), _ct);

        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == "Entity1");
    }

    [Fact]
    public async Task insensitive_string_array_field_contains_matches_every_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTaggedEntityAsync(partitionedStorage, "Entity1", ["Bob", "admin"], InsensitiveTagsField, _ct);
        _ = await CreateTaggedEntityAsync(partitionedStorage, "Entity2", ["bob", "user"], InsensitiveTagsField, _ct);

        var items = await QueryNamesAsync(partitionedStorage, InsensitiveTagsField.Contains("BOB"), _ct);

        items.Count.ShouldBe(2);
    }

    // --- ExactMatchField ---------------------------------------------------------------------------------------

    [Fact]
    public async Task sensitive_exact_match_field_equals_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity1", "AbC123", SensitiveApiKeyField, _ct);
        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity2", "abc123", SensitiveApiKeyField, _ct);

        var page = DataRange.FromPage(1, 10);
        var result = await partitionedStorage.QueryAsync(_guidEntityType, SensitiveApiKeyField.Equals("AbC123"), SortParameter.Empty, page, _ct);

        result.Items.Count.ShouldBe(1);
        ((TestGuidEntityDso)result.Items[0].Value).Name.ShouldBe("Entity1");
    }

    [Fact]
    public async Task sensitive_exact_match_field_in_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity1", "AbC123", SensitiveApiKeyField, _ct);
        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity2", "abc123", SensitiveApiKeyField, _ct);

        var page = DataRange.FromPage(1, 10);
        var result = await partitionedStorage.QueryAsync(_guidEntityType, SensitiveApiKeyField.In(["AbC123"]), SortParameter.Empty, page, _ct);

        result.Items.Count.ShouldBe(1);
        ((TestGuidEntityDso)result.Items[0].Value).Name.ShouldBe("Entity1");
    }

    [Fact]
    public async Task insensitive_exact_match_field_equals_matches_every_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity1", "AbC123", InsensitiveApiKeyField, _ct);
        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity2", "ABC123", InsensitiveApiKeyField, _ct);

        var page = DataRange.FromPage(1, 10);
        var result = await partitionedStorage.QueryAsync(_guidEntityType, InsensitiveApiKeyField.Equals("abc123"), SortParameter.Empty, page, _ct);

        result.Items.Count.ShouldBe(2);
    }

    // --- Array filter (Query.ArrayFilter) with a Sensitive inner field ------------------------------------------

    [Fact]
    public async Task array_filter_with_sensitive_inner_field_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateUserWithEmailTypeAsync(partitionedStorage, "Alice", "Work", SensitiveEmailsTypeField, _ct);
        _ = await CreateUserWithEmailTypeAsync(partitionedStorage, "Bob", "work", SensitiveEmailsTypeField, _ct);

        var filter = Query.ArrayFilter("emails", new StringField("type", casing: StringCasing.Sensitive).Equals("Work"));
        var page = DataRange.FromPage(1, 10);
        var result = await partitionedStorage.QueryAsync(_userEntityType, filter, SortParameter.Empty, page, _ct);

        result.Items.Count.ShouldBe(1);
        ((TestUserDso)result.Items[0].Value).Name.ShouldBe("Alice");
    }

    [Fact]
    public async Task array_filter_with_insensitive_inner_field_matches_every_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateUserWithEmailTypeAsync(partitionedStorage, "Alice", "Work", new StringField("emails.type"), _ct);
        _ = await CreateUserWithEmailTypeAsync(partitionedStorage, "Bob", "work", new StringField("emails.type"), _ct);

        var filter = Query.ArrayFilter("emails", new StringField("type").Equals("WORK"));
        var page = DataRange.FromPage(1, 10);
        var result = await partitionedStorage.QueryAsync(_userEntityType, filter, SortParameter.Empty, page, _ct);

        result.Items.Count.ShouldBe(2);
    }

    // --- NOT Contains / NOT StartsWith on Sensitive fields (StringArrayField items and array-filter inner fields) ---

    [Fact]
    public async Task not_sensitive_string_array_field_contains_excludes_only_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTaggedEntityAsync(partitionedStorage, "Entity1", ["Bob", "admin"], SensitiveTagsField, _ct); // has exact "Bob" tag
        _ = await CreateTaggedEntityAsync(partitionedStorage, "Entity2", ["bob", "user"], SensitiveTagsField, _ct); // only differently-cased "bob"
        _ = await CreateTaggedEntityAsync(partitionedStorage, "Entity3", ["other"], SensitiveTagsField, _ct); // no "Bob"/"bob" at all

        var items = await QueryNamesAsync(partitionedStorage, Query.Not(SensitiveTagsField.Contains("Bob")), _ct);

        // Entity1 is excluded (has the exact-case "Bob"); Entity2 and Entity3 are kept, because
        // Sensitive comparison means "bob" != "Bob".
        items.Count.ShouldBe(2);
        items.ShouldContain(x => x.Name == "Entity2");
        items.ShouldContain(x => x.Name == "Entity3");
        items.ShouldNotContain(x => x.Name == "Entity1");
    }

    [Fact]
    public async Task array_filter_not_starts_with_sensitive_inner_field_excludes_only_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateUserWithEmailTypeAsync(partitionedStorage, "Alice", "Work-primary", SensitiveEmailsTypeField, _ct); // starts with "Work"
        _ = await CreateUserWithEmailTypeAsync(partitionedStorage, "Bob", "work-primary", SensitiveEmailsTypeField, _ct); // starts with lowercase "work"
        _ = await CreateUserWithEmailTypeAsync(partitionedStorage, "Charlie", "personal", SensitiveEmailsTypeField, _ct); // doesn't start with either casing

        var filter = Query.ArrayFilter(
            "emails",
            Query.Not(new StringField("type", casing: StringCasing.Sensitive).StartsWith("Work")));
        var page = DataRange.FromPage(1, 10);
        var result = await partitionedStorage.QueryAsync(_userEntityType, filter, SortParameter.Empty, page, _ct);

        var names = result.Items.Select(e => ((TestUserDso)e.Value).Name).ToList();

        // Alice is excluded (her email type starts with the exact-case "Work"); Bob and Charlie are kept,
        // because Sensitive comparison means "work-primary" doesn't start with "Work".
        names.ShouldContain("Bob");
        names.ShouldContain("Charlie");
        names.ShouldNotContain("Alice");
    }

    // --- SCIM filter string (FilterTranslator) ----------------------------------------------------------------

    private sealed class SensitiveEmailTypeAttributeResolver : IQueryAttributeTypeResolver
    {
        public Field ResolveField(string attributePath) => attributePath.ToLowerInvariant() switch
        {
            "name" => new StringField("name", casing: StringCasing.Sensitive),
            _ => throw new NotSupportedException($"Unknown attribute: {attributePath}")
        };
    }

    private static async Task<QueryResult<MetadataEnvelope>> TranslateAndQuerySensitiveAsync(
        IPartitionedStorage partitionedStorage, string filterString, EntityType entityType, Ct ct)
    {
        var translator = new FilterTranslator(new SensitiveEmailTypeAttributeResolver());
        var filter = translator.Translate(filterString)!;
        var page = DataRange.FromPage(1, 10);
        return await partitionedStorage.QueryAsync(entityType, filter, SortParameter.Empty, page, ct);
    }

    [Fact]
    public async Task scim_filter_eq_on_sensitive_field_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "bob", SensitiveNameField, _ct);

        var result = await TranslateAndQuerySensitiveAsync(partitionedStorage, "name eq \"Bob\"", _testEntityType, _ct);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("Bob");
    }

    [Fact]
    public async Task scim_filter_co_on_sensitive_field_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob Smith", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "bob jones", SensitiveNameField, _ct);

        var result = await TranslateAndQuerySensitiveAsync(partitionedStorage, "name co \"Bob\"", _testEntityType, _ct);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("Bob Smith");
    }

    [Fact]
    public async Task scim_filter_sw_on_sensitive_field_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob Smith", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "bob jones", SensitiveNameField, _ct);

        var result = await TranslateAndQuerySensitiveAsync(partitionedStorage, "name sw \"Bob\"", _testEntityType, _ct);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("Bob Smith");
    }

    [Fact]
    public async Task scim_filter_ew_on_sensitive_field_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Smith Bob", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "Jones bob", SensitiveNameField, _ct);

        var result = await TranslateAndQuerySensitiveAsync(partitionedStorage, "name ew \"Bob\"", _testEntityType, _ct);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("Smith Bob");
    }

    [Fact]
    public async Task scim_filter_eq_on_sensitive_field_matches_non_ascii_exact_casing_only()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateNamedEntityAsync(partitionedStorage, "Ärger", SensitiveNameField, _ct);
        _ = await CreateNamedEntityAsync(partitionedStorage, "ärger", SensitiveNameField, _ct);

        var result = await TranslateAndQuerySensitiveAsync(partitionedStorage, "name eq \"Ärger\"", _testEntityType, _ct);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("Ärger");
    }

    // --- SCIM filter string on ExactMatchField (FilterTranslator eq/ne compare hashes) --------------------------

    private sealed class ApiKeyAttributeResolver(StringCasing casing) : IQueryAttributeTypeResolver
    {
        public Field ResolveField(string attributePath) => attributePath.ToLowerInvariant() switch
        {
            "apikey" => new ExactMatchField("apiKey", casing: casing),
            _ => throw new NotSupportedException($"Unknown attribute: {attributePath}")
        };
    }

    private static async Task<QueryResult<MetadataEnvelope>> TranslateAndQueryApiKeyAsync(
        IPartitionedStorage partitionedStorage, string filterString, StringCasing casing, EntityType entityType, Ct ct)
    {
        var translator = new FilterTranslator(new ApiKeyAttributeResolver(casing));
        var filter = translator.Translate(filterString)!;
        var page = DataRange.FromPage(1, 10);
        return await partitionedStorage.QueryAsync(entityType, filter, SortParameter.Empty, page, ct);
    }

    [Fact]
    public async Task scim_filter_eq_on_sensitive_exact_match_field_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity1", "Abc", SensitiveApiKeyField, _ct);
        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity2", "abc", SensitiveApiKeyField, _ct);

        var result = await TranslateAndQueryApiKeyAsync(partitionedStorage, "apiKey eq \"Abc\"", StringCasing.Sensitive, _guidEntityType, _ct);

        result.Items.Count.ShouldBe(1);
        ((TestGuidEntityDso)result.Items[0].Value).Name.ShouldBe("Entity1");
    }

    [Fact]
    public async Task scim_filter_eq_on_insensitive_exact_match_field_matches_any_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity1", "Abc", InsensitiveApiKeyField, _ct);
        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity2", "ABC", InsensitiveApiKeyField, _ct);

        var result = await TranslateAndQueryApiKeyAsync(partitionedStorage, "apiKey eq \"abc\"", StringCasing.Insensitive, _guidEntityType, _ct);

        result.Items.Count.ShouldBe(2);
    }

    [Fact]
    public async Task scim_filter_ne_on_exact_match_field_excludes_only_the_exact_hash()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity1", "Abc", SensitiveApiKeyField, _ct);
        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity2", "xyz", SensitiveApiKeyField, _ct);

        var result = await TranslateAndQueryApiKeyAsync(partitionedStorage, "apiKey ne \"Abc\"", StringCasing.Sensitive, _guidEntityType, _ct);

        result.Items.Count.ShouldBe(1);
        ((TestGuidEntityDso)result.Items[0].Value).Name.ShouldBe("Entity2");
    }

    [Fact]
    public async Task scim_filter_pr_on_exact_match_field_is_unchanged()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateApiKeyEntityAsync(partitionedStorage, "Entity1", "Abc", SensitiveApiKeyField, _ct);

        var result = await TranslateAndQueryApiKeyAsync(partitionedStorage, "apiKey pr", StringCasing.Sensitive, _guidEntityType, _ct);

        result.Items.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("co")]
    [InlineData("sw")]
    [InlineData("ew")]
    public async Task scim_filter_string_operators_on_exact_match_field_throw(string op)
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var ex = await Should.ThrowAsync<FilterParseException>(() =>
            TranslateAndQueryApiKeyAsync(partitionedStorage, $"apiKey {op} \"Abc\"", StringCasing.Sensitive, _guidEntityType, _ct));

        ex.Message.ShouldContain("only supports eq, ne and pr");
    }

    [Fact]
    public async Task scim_filter_eq_on_exact_match_array_subfield_only_matches_the_exact_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var sensitiveEmailsTypeExactMatchField = new ExactMatchField("emails.type", casing: StringCasing.Sensitive);
        _ = await CreateUserWithExactMatchEmailTypeAsync(partitionedStorage, "Alice", "Work", sensitiveEmailsTypeExactMatchField, _ct);
        _ = await CreateUserWithExactMatchEmailTypeAsync(partitionedStorage, "Bob", "work", sensitiveEmailsTypeExactMatchField, _ct);

        var resolver = new ExactMatchEmailsTypeAttributeResolver(StringCasing.Sensitive);
        var translator = new FilterTranslator(resolver);
        var filter = translator.Translate("emails[type eq \"Work\"]")!;
        var page = DataRange.FromPage(1, 10);
        var result = await partitionedStorage.QueryAsync(_userEntityType, filter, SortParameter.Empty, page, _ct);

        result.Items.Count.ShouldBe(1);
        ((TestUserDso)result.Items[0].Value).Name.ShouldBe("Alice");
    }

    private sealed class ExactMatchEmailsTypeAttributeResolver(StringCasing casing) : IQueryAttributeTypeResolver
    {
        public Field ResolveField(string attributePath) => attributePath.ToLowerInvariant() switch
        {
            "emails.type" => new ExactMatchField("emails.type", casing: casing),
            _ => throw new NotSupportedException($"Unknown attribute: {attributePath}")
        };
    }

    // --- Mismatch: writing with one casing and querying with the other field finds nothing ---------------------

    [Fact]
    public async Task querying_an_insensitive_written_value_with_a_sensitive_field_of_the_same_path_finds_nothing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        // Written as Insensitive: stored value is uppercased ("BOB").
        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob", InsensitiveNameField, _ct);

        var items = await QueryNamesAsync(partitionedStorage, SensitiveNameField.Equals("Bob"), _ct);

        items.ShouldBeEmpty();
    }

    [Fact]
    public async Task querying_a_sensitive_written_value_with_an_insensitive_field_of_the_same_path_finds_nothing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        // Written as Sensitive: stored value keeps its original casing ("Bob").
        _ = await CreateNamedEntityAsync(partitionedStorage, "Bob", SensitiveNameField, _ct);

        var items = await QueryNamesAsync(partitionedStorage, InsensitiveNameField.Equals("Bob"), _ct);

        items.ShouldBeEmpty();
    }

    // --- Compatibility: Insensitive writes still produce the pre-change pinned hashes ---------------------------

    [Fact]
    public void insensitive_field_search_field_value_matches_the_pinned_pre_change_hashes()
    {
        // Golden literals copied from Storage.Tests/Internal/Querying/SearchFieldHashCompatibilityTests.cs
        // ("Tag" field, "Straße-Ärger" value). Never recompute them: that would defeat the point of the pin.
        var tagField = new StringField("Tag");
        var searchFields = new SearchFieldsBuilder()
            .Add(tagField, "Straße-Ärger")
            .Build();

        var field = searchFields.Single();
        field.FieldPath.ShouldBe("TAG");
        field.StringValue.ShouldBe("STRAßE-ÄRGER");
        field.GuidValue.ShouldBe(Guid.Parse("06507a9c-f4f8-b2d9-ea25-8d113aeb297f"));
    }

    [Fact]
    public async Task insensitive_field_written_with_the_pre_change_shape_is_found_by_equals_and_in()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var id = UuidV7.New();
        var dso = new TestEntityDso { Name = "Straße-Ärger" };
        var tagField = new StringField("name"); // Insensitive by default: pre-change behavior.
        var searchFields = new SearchFieldsBuilder().Add(tagField, "Straße-Ärger").Build();

        var builtField = searchFields.Single();
        // Same pinned hash as the golden "Tag" field test above: StringNormalization folds by value+casing,
        // not by field path, so the "name" field's GuidValue for this value must equal the pinned hash too.
        builtField.GuidValue.ShouldBe(Guid.Parse("06507a9c-f4f8-b2d9-ea25-8d113aeb297f"));

        var result = await partitionedStorage.CreateAsync(id, dso, [], searchFields, Expiration.NoExpiration, [], _ct);
        result.ShouldBe(CreateResult.Success);

        var items = await QueryNamesAsync(partitionedStorage, tagField.Equals("straße-ärger"), _ct);
        items.Count.ShouldBe(1);
        items.ShouldContain(x => x.Name == "Straße-Ärger");

        var inItems = await QueryNamesAsync(partitionedStorage, tagField.In(["STRASSE-ÄRGER".Replace("SS", "ß"), "straße-ärger"]), _ct);
        inItems.Count.ShouldBe(1);
    }
}
