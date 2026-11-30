// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal;
using Duende.Storage.Internal.Builder;
using Duende.Storage.Internal.Filtering;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Querying.Sorting;
using Duende.Storage.Internal.Pagination;

namespace Duende.Storage.IntegrationTests;

public partial class FilterTranslatorIntegrationTests
{


    private readonly EntityType _testEntityType = new(3, "TestEntity");

    private readonly Ct _ct = TestContext.Current.CancellationToken;

    private static readonly StringField NameField = new("name");
    private static readonly NumberField ScoreField = new("score");
    private static readonly NumberField PriceField = new("price");
    private static readonly DateTimeField RecordedAtField = new("recordedAt");
    private static readonly DateTimeField LastLoginField = new("lastLogin");
    private static readonly BooleanField IsActiveField = new("isActive");
    private static readonly StringField StatusField = new("status");

    private static readonly StringField SensitiveNameField = new("sensitiveName", casing: StringCasing.Sensitive);

    private sealed class TestEntityAttributeResolver : IQueryAttributeTypeResolver
    {
        public Field ResolveField(string attributePath) => attributePath.ToLowerInvariant() switch
        {
            "name" => new StringField("name"),
            "score" => new NumberField("score"),
            "price" => new NumberField("price"),
            "recordedat" => new DateTimeField("recordedAt"),
            "lastlogin" => new DateTimeField("lastLogin"),
            "isactive" => new BooleanField("isActive"),
            "status" => new StringField("status"),
            "sensitivename" => new StringField("sensitiveName", casing: StringCasing.Sensitive),
            "contacts.created_at" or "contacts.last_updated_at" => new StringField(attributePath),
            _ => throw new NotSupportedException($"Unknown attribute: {attributePath}")
        };
    }

    private static async Task<UuidV7> CreateSensitiveNamedEntityForFilterTestsAsync(
        IPartitionedStorage partitionedStorage, string name, Ct ct)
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

    private async Task<IStorageFixture> CreateProviderAsync() =>
        await FixtureFactory.CreateAsync(_ct, services =>
        {
            services.AddDsoRegistration<TestEntityDso>();
            services.AddDsoRegistration<TestUserDso>();
            services.AddDsoRegistration<TestSortDso>();
        });

    private static async Task<UuidV7> CreateTestEntityAsync(
        IPartitionedStorage partitionedStorage,
        string name,
        int? score = null,
        decimal? price = null,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? lastLogin = null,
        bool? isActive = null,
        string? status = null,
        Ct ct = default)
    {
        var id = UuidV7.New();
        var dso = new TestEntityDso
        {
            Name = name,
            Score = score,
            Price = price,
            CreatedAt = createdAt,
            LastLogin = lastLogin,
            IsActive = isActive,
            Status = status
        };

        var searchFieldsBuilder = new SearchFieldsBuilder();
        _ = searchFieldsBuilder.Add(NameField, name);
        if (score.HasValue)
        {
            _ = searchFieldsBuilder.Add(ScoreField, score.Value);
        }

        if (price.HasValue)
        {
            _ = searchFieldsBuilder.Add(PriceField, price.Value);
        }

        if (createdAt.HasValue)
        {
            _ = searchFieldsBuilder.Add(RecordedAtField, createdAt.Value);
        }

        if (lastLogin.HasValue)
        {
            _ = searchFieldsBuilder.Add(LastLoginField, lastLogin.Value);
        }

        if (isActive.HasValue)
        {
            _ = searchFieldsBuilder.Add(IsActiveField, isActive.Value);
        }

        if (status != null)
        {
            _ = searchFieldsBuilder.Add(StatusField, status);
        }

        var searchFields = searchFieldsBuilder.Build();

        var result = await partitionedStorage.CreateAsync(id, dso, Array.Empty<DataStorageKey>(), searchFields, Expiration.NoExpiration, [], ct);
        result.ShouldBe(CreateResult.Success);
        return id;
    }

    private static async Task<QueryResult<MetadataEnvelope>> TranslateAndQueryAsync(
        IPartitionedStorage partitionedStorage, string filterString, EntityType entityType)
    {
        var resolver = new TestEntityAttributeResolver();
        var translator = new FilterTranslator(resolver);
        var filter = translator.Translate(filterString)!;
        var page = DataRange.FromPage(1, 10);
        return await partitionedStorage.QueryAsync(entityType, filter, SortParameter.Empty, page, Ct.None);
    }

    [Fact]
    public async Task FilterAndQueryArraySubfieldNamedLikeSystemFieldAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var storage = fixture.PartitionedStorage;
        var created = new StringField("contacts.created_at");
        var updated = new StringField("contacts.last_updated_at");
        foreach (var (name, createdLabel, updatedLabel) in new[]
                 {
                     ("Alice", "imported", "manual"),
                     ("Bob", "manual", "imported")
                 })
        {
            var fields = new SearchFieldsBuilder().Add(created, 0, createdLabel).Add(updated, 0, updatedLabel).Build();
            var result = await storage.CreateAsync(UuidV7.New(), new TestEntityDso { Name = name }, [], fields, Expiration.NoExpiration, [], _ct);
            result.ShouldBe(CreateResult.Success);
        }
        var byCreated = await TranslateAndQueryAsync(storage, """contacts[created_at eq "imported"]""", _testEntityType);
        ((TestEntityDso)byCreated.Items.ShouldHaveSingleItem().Value).Name.ShouldBe("Alice");
        var byUpdated = await TranslateAndQueryAsync(storage, """contacts[last_updated_at eq "imported"]""", _testEntityType);
        ((TestEntityDso)byUpdated.Items.ShouldHaveSingleItem().Value).Name.ShouldBe("Bob");
    }

    [Fact]
    public async Task FilterAndQuerySimpleEqualityAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Alice");
        _ = await CreateTestEntityAsync(partitionedStorage, "Bob");
        _ = await CreateTestEntityAsync(partitionedStorage, "Charlie");

        var result = await TranslateAndQueryAsync(partitionedStorage, "name eq \"Alice\"", _testEntityType);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("Alice");
    }

    [Fact]
    public async Task FilterAndQueryNotEqualAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Alice");
        _ = await CreateTestEntityAsync(partitionedStorage, "Bob");
        _ = await CreateTestEntityAsync(partitionedStorage, "Charlie");

        var result = await TranslateAndQueryAsync(partitionedStorage, "name ne \"Alice\"", _testEntityType);

        result.Items.Count.ShouldBe(2);
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "Bob");
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "Charlie");
    }

    [Fact]
    public async Task FilterAndQueryContainsAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Alice Smith");
        _ = await CreateTestEntityAsync(partitionedStorage, "Bob Jones");
        _ = await CreateTestEntityAsync(partitionedStorage, "Charlie Smith");

        var result = await TranslateAndQueryAsync(partitionedStorage, "name co \"Smith\"", _testEntityType);

        result.Items.Count.ShouldBe(2);
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "Alice Smith");
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "Charlie Smith");
    }

    [Fact]
    public async Task FilterAndQueryStartsWithAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Alpha");
        _ = await CreateTestEntityAsync(partitionedStorage, "Beta");
        _ = await CreateTestEntityAsync(partitionedStorage, "Alpha Centauri");

        var result = await TranslateAndQueryAsync(partitionedStorage, "name sw \"Alpha\"", _testEntityType);

        result.Items.Count.ShouldBe(2);
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "Alpha");
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "Alpha Centauri");
    }

    [Fact]
    public async Task FilterAndQueryEndsWithAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Alice Smith");
        _ = await CreateTestEntityAsync(partitionedStorage, "Bob Jones");
        _ = await CreateTestEntityAsync(partitionedStorage, "John Smith");

        var result = await TranslateAndQueryAsync(partitionedStorage, "name ew \"Smith\"", _testEntityType);

        result.Items.Count.ShouldBe(2);
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "Alice Smith");
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "John Smith");
    }

    [Fact]
    public async Task FilterAndQueryPresentAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "WithScore1", score: 80);
        _ = await CreateTestEntityAsync(partitionedStorage, "NoScore");
        _ = await CreateTestEntityAsync(partitionedStorage, "WithScore2", score: 50);

        var result = await TranslateAndQueryAsync(partitionedStorage, "score pr", _testEntityType);

        result.Items.Count.ShouldBe(2);
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "WithScore1");
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "WithScore2");
    }

    [Fact]
    public async Task FilterAndQueryBooleanEqualityAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Active", isActive: true);
        _ = await CreateTestEntityAsync(partitionedStorage, "Inactive", isActive: false);
        _ = await CreateTestEntityAsync(partitionedStorage, "Unknown");

        var result = await TranslateAndQueryAsync(partitionedStorage, "isActive eq true", _testEntityType);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("Active");
    }

    [Fact]
    public async Task FilterAndQueryNumberGreaterThanAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Low", score: 50);
        _ = await CreateTestEntityAsync(partitionedStorage, "Boundary", score: 75);
        _ = await CreateTestEntityAsync(partitionedStorage, "High", score: 100);

        var result = await TranslateAndQueryAsync(partitionedStorage, "score gt 75", _testEntityType);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("High");
    }

    [Fact]
    public async Task FilterAndQueryNumberLessOrEqualAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Low", score: 25);
        _ = await CreateTestEntityAsync(partitionedStorage, "Boundary", score: 50);
        _ = await CreateTestEntityAsync(partitionedStorage, "High", score: 75);

        var result = await TranslateAndQueryAsync(partitionedStorage, "score le 50", _testEntityType);

        result.Items.Count.ShouldBe(2);
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "Low");
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "Boundary");
    }

    [Fact]
    public async Task FilterAndQueryNumberEqualDecimalAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Cheap", price: 19.99m);
        _ = await CreateTestEntityAsync(partitionedStorage, "Expensive", price: 29.99m);

        var result = await TranslateAndQueryAsync(partitionedStorage, "price eq 19.99", _testEntityType);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("Cheap");
    }

    [Fact]
    public async Task FilterAndQueryDateTimeGreaterThanAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "May", createdAt: new DateTimeOffset(2024, 5, 1, 0, 0, 0, TimeSpan.Zero));
        _ = await CreateTestEntityAsync(partitionedStorage, "July", createdAt: new DateTimeOffset(2024, 7, 1, 0, 0, 0, TimeSpan.Zero));
        _ = await CreateTestEntityAsync(partitionedStorage, "December", createdAt: new DateTimeOffset(2024, 12, 1, 0, 0, 0, TimeSpan.Zero));

        var result = await TranslateAndQueryAsync(partitionedStorage, "recordedAt gt \"2024-06-01T00:00:00Z\"", _testEntityType);

        result.Items.Count.ShouldBe(2);
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "July");
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "December");
    }

    [Fact]
    public async Task FilterAndQueryAndCombinationAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "User1", score: 30);
        _ = await CreateTestEntityAsync(partitionedStorage, "User2", score: 80);
        _ = await CreateTestEntityAsync(partitionedStorage, "Admin1", score: 90);

        var result = await TranslateAndQueryAsync(partitionedStorage, "name sw \"User\" and score gt 50", _testEntityType);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("User2");
    }

    [Fact]
    public async Task FilterAndQueryOrCombinationAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "ActiveEntity", status: "active");
        _ = await CreateTestEntityAsync(partitionedStorage, "PendingEntity", status: "pending");
        _ = await CreateTestEntityAsync(partitionedStorage, "ArchivedEntity", status: "archived");

        var result = await TranslateAndQueryAsync(partitionedStorage, "status eq \"active\" or status eq \"pending\"", _testEntityType);

        result.Items.Count.ShouldBe(2);
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "ActiveEntity");
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "PendingEntity");
    }

    [Fact]
    public async Task FilterAndQueryNotExpressionAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Alice");
        _ = await CreateTestEntityAsync(partitionedStorage, "Bob");
        _ = await CreateTestEntityAsync(partitionedStorage, "Charlie");

        var result = await TranslateAndQueryAsync(partitionedStorage, "not (name eq \"Alice\")", _testEntityType);

        result.Items.Count.ShouldBe(2);
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "Bob");
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "Charlie");
    }

    [Fact]
    public async Task FilterAndQueryComplexNestedAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "A", score: 80, isActive: true, status: "standard");
        _ = await CreateTestEntityAsync(partitionedStorage, "B", score: 30, isActive: true, status: "premium");
        _ = await CreateTestEntityAsync(partitionedStorage, "C", score: 80, isActive: false, status: "standard");
        _ = await CreateTestEntityAsync(partitionedStorage, "D", score: 20, isActive: false, status: "basic");

        var result = await TranslateAndQueryAsync(
            partitionedStorage,
            "(score gt 50 and isActive eq true) or status eq \"premium\"",
            _testEntityType);

        result.Items.Count.ShouldBe(2);
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "A");
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "B");
    }

    [Fact]
    public async Task FilterAndQueryPrecedenceAndBindsTighterThanOrAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "a", score: 10);
        _ = await CreateTestEntityAsync(partitionedStorage, "b", score: 80);
        _ = await CreateTestEntityAsync(partitionedStorage, "c", score: 90);

        var result = await TranslateAndQueryAsync(
            partitionedStorage,
            "name eq \"a\" or name eq \"b\" and score gt 50",
            _testEntityType);

        result.Items.Count.ShouldBe(2);
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "a");
        result.Items.Select(e => (TestEntityDso)e.Value).ShouldContain(x => x.Name == "b");
    }

    // Guards against the padded-string-equality bug (SQL Server's `=` ignores trailing spaces under ANSI
    // padding): a SCIM `eq` filter must behave exactly like the typed StringField.Equals helper, matching
    // only the literal value and never a trailing-space variant, for both Insensitive and Sensitive fields.

    [Fact]
    public async Task filter_and_query_equality_does_not_match_trailing_space_variant_insensitive()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "Bob");
        _ = await CreateTestEntityAsync(partitionedStorage, "Bob ");

        var result = await TranslateAndQueryAsync(partitionedStorage, "name eq \"Bob\"", _testEntityType);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("Bob");

        var typedFilterResult = await partitionedStorage.QueryAsync(
            _testEntityType, NameField.Equals("Bob"), Duende.Storage.Internal.Querying.Sorting.SortParameter.Empty,
            DataRange.FromPage(1, 10), _ct);
        typedFilterResult.Items.Count.ShouldBe(1);
        ((TestEntityDso)typedFilterResult.Items[0].Value).Name.ShouldBe("Bob");
    }

    [Fact]
    public async Task filter_and_query_equality_does_not_match_trailing_space_variant_sensitive()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateSensitiveNamedEntityForFilterTestsAsync(partitionedStorage, "Bob", _ct);
        _ = await CreateSensitiveNamedEntityForFilterTestsAsync(partitionedStorage, "Bob ", _ct);

        var result = await TranslateAndQueryAsync(partitionedStorage, "sensitiveName eq \"Bob\"", _testEntityType);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("Bob");

        var typedFilterResult = await partitionedStorage.QueryAsync(
            _testEntityType, SensitiveNameField.Equals("Bob"), Duende.Storage.Internal.Querying.Sorting.SortParameter.Empty,
            DataRange.FromPage(1, 10), _ct);
        typedFilterResult.Items.Count.ShouldBe(1);
        ((TestEntityDso)typedFilterResult.Items[0].Value).Name.ShouldBe("Bob");
    }

    // A non-string literal (e.g. `name eq 3`) on a StringField must be converted to its invariant string
    // form and go through the same deterministic-hash comparison as a quoted literal ("3"), never the raw
    // string_value column - both so it finds the stored value at all, and so it still gets the ANSI-padding
    // protection the quoted-literal case has (a stored "3 " must not match).

    [Fact]
    public async Task filter_and_query_equality_with_unquoted_numeric_literal_matches_string_field()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "3");
        _ = await CreateTestEntityAsync(partitionedStorage, "4");

        var result = await TranslateAndQueryAsync(partitionedStorage, "name eq 3", _testEntityType);

        result.Items.Count.ShouldBe(1);
        ((TestEntityDso)result.Items[0].Value).Name.ShouldBe("3");
    }

    [Fact]
    public async Task filter_and_query_equality_with_unquoted_numeric_literal_does_not_match_trailing_space_variant()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateTestEntityAsync(partitionedStorage, "3 ");

        var result = await TranslateAndQueryAsync(partitionedStorage, "name eq 3", _testEntityType);

        result.Items.Count.ShouldBe(0);
    }
}
