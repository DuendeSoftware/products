// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal;
using Duende.Storage.Internal.Builder;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Pagination;
using SortDirection = Duende.Storage.Internal.Querying.SortDirection;
using SortParameter = Duende.Storage.Internal.Querying.Sorting.SortParameter;

namespace Duende.Storage.IntegrationTests;

/// <summary>
/// Tests for sorting functionality across all storage implementations.
/// Covers sorting by different field types (string, number, datetime) in both directions,
/// and verifies correct behavior with filtering and pagination.
/// </summary>
public partial class QueryStoreSortTests
{

    private readonly EntityType _testEntityType = new(4, "SortTestEntity");

    private readonly Ct _ct = TestContext.Current.CancellationToken;

    private static readonly StringField NameField = new("name");
    private static readonly NumberField RankField = new("rank");
    private static readonly NumberField RatingField = new("rating");
    private static readonly DateTimeField TimestampField = new("timestamp");
    private static readonly StringField CategoryField = new("category");

    private async Task<IStorageFixture> CreateProviderAsync() =>
        await FixtureFactory.CreateAsync(_ct, services =>
        {
            services.AddDsoRegistration<TestEntityDso>();
            services.AddDsoRegistration<TestUserDso>();
            services.AddDsoRegistration<TestSortDso>();
        });

    private static async Task<UuidV7> CreateEntityAsync(
        IPartitionedStorage partitionedStorage,
        string name,
        int? rank = null,
        decimal? rating = null,
        DateTimeOffset? timestamp = null,
        string? category = null,
        Ct ct = default)
    {
        var id = UuidV7.New();
        var dso = new TestSortDso
        {
            Name = name,
            Rank = rank,
            Rating = rating,
            Timestamp = timestamp,
            Category = category
        };

        var searchFieldsBuilder = new SearchFieldsBuilder();
        _ = searchFieldsBuilder.Add(NameField, name);
        if (rank.HasValue)
        {
            _ = searchFieldsBuilder.Add(RankField, rank.Value);
        }

        if (rating.HasValue)
        {
            _ = searchFieldsBuilder.Add(RatingField, rating.Value);
        }

        if (timestamp.HasValue)
        {
            _ = searchFieldsBuilder.Add(TimestampField, timestamp.Value);
        }

        if (category != null)
        {
            _ = searchFieldsBuilder.Add(CategoryField, category);
        }

        var searchFields = searchFieldsBuilder.Build();

        var storeInterface = partitionedStorage;
        var result = await storeInterface.CreateAsync(id, dso, Array.Empty<DataStorageKey>(), searchFields, Expiration.NoExpiration, [], ct);
        result.ShouldBe(CreateResult.Success);
        return id;
    }

    [Fact]
    public async Task QuerySortByStringAscendingShouldReturnAlphabeticalOrderAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "Zebra");
        _ = await CreateEntityAsync(partitionedStorage, "Apple");
        _ = await CreateEntityAsync(partitionedStorage, "Mango");
        _ = await CreateEntityAsync(partitionedStorage, "Banana");

        var filter = Query.All();
        var sort = new SortParameter(new StringField("name"));
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(4);
        ((TestSortDso)result.Items[0].Value).Name.ShouldBe("Apple");
        ((TestSortDso)result.Items[1].Value).Name.ShouldBe("Banana");
        ((TestSortDso)result.Items[2].Value).Name.ShouldBe("Mango");
        ((TestSortDso)result.Items[3].Value).Name.ShouldBe("Zebra");
    }

    [Fact]
    public async Task QuerySortByStringDescendingShouldReturnReverseAlphabeticalOrderAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "Alpha");
        _ = await CreateEntityAsync(partitionedStorage, "Bravo");
        _ = await CreateEntityAsync(partitionedStorage, "Charlie");
        _ = await CreateEntityAsync(partitionedStorage, "Delta");

        var filter = Query.All();
        var sort = new SortParameter(new StringField("name"), SortDirection.Descending);
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(4);
        ((TestSortDso)result.Items[0].Value).Name.ShouldBe("Delta");
        ((TestSortDso)result.Items[1].Value).Name.ShouldBe("Charlie");
        ((TestSortDso)result.Items[2].Value).Name.ShouldBe("Bravo");
        ((TestSortDso)result.Items[3].Value).Name.ShouldBe("Alpha");
    }

    [Fact]
    public async Task QuerySortByStringWithNumbersShouldSortLexicographicallyAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "Item10");
        _ = await CreateEntityAsync(partitionedStorage, "Item2");
        _ = await CreateEntityAsync(partitionedStorage, "Item1");
        _ = await CreateEntityAsync(partitionedStorage, "Item20");

        var filter = Query.All();
        var sort = new SortParameter(new StringField("name"));
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert - Lexicographic order, not numeric
        result.Items.Count.ShouldBe(4);
        ((TestSortDso)result.Items[0].Value).Name.ShouldBe("Item1");
        ((TestSortDso)result.Items[1].Value).Name.ShouldBe("Item10");
        ((TestSortDso)result.Items[2].Value).Name.ShouldBe("Item2");
        ((TestSortDso)result.Items[3].Value).Name.ShouldBe("Item20");
    }

    [Fact]
    public async Task QuerySortByNumberAscendingShouldReturnSmallestToLargestAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "Item1", rank: 42);
        _ = await CreateEntityAsync(partitionedStorage, "Item2", rank: 7);
        _ = await CreateEntityAsync(partitionedStorage, "Item3", rank: 99);
        _ = await CreateEntityAsync(partitionedStorage, "Item4", rank: 23);

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"));
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(4);
        ((TestSortDso)result.Items[0].Value).Rank.ShouldBe(7);
        ((TestSortDso)result.Items[1].Value).Rank.ShouldBe(23);
        ((TestSortDso)result.Items[2].Value).Rank.ShouldBe(42);
        ((TestSortDso)result.Items[3].Value).Rank.ShouldBe(99);
    }

    [Fact]
    public async Task QuerySortByNumberDescendingShouldReturnLargestToSmallestAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "Item1", rank: 10);
        _ = await CreateEntityAsync(partitionedStorage, "Item2", rank: 50);
        _ = await CreateEntityAsync(partitionedStorage, "Item3", rank: 30);
        _ = await CreateEntityAsync(partitionedStorage, "Item4", rank: 40);

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"), SortDirection.Descending);
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(4);
        ((TestSortDso)result.Items[0].Value).Rank.ShouldBe(50);
        ((TestSortDso)result.Items[1].Value).Rank.ShouldBe(40);
        ((TestSortDso)result.Items[2].Value).Rank.ShouldBe(30);
        ((TestSortDso)result.Items[3].Value).Rank.ShouldBe(10);
    }

    [Fact]
    public async Task QuerySortByDecimalAscendingShouldHandlePrecisionAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "Product1", rating: 4.5m);
        _ = await CreateEntityAsync(partitionedStorage, "Product2", rating: 4.25m);
        _ = await CreateEntityAsync(partitionedStorage, "Product3", rating: 4.75m);
        _ = await CreateEntityAsync(partitionedStorage, "Product4", rating: 4.1m);

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rating"));
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(4);
        ((TestSortDso)result.Items[0].Value).Rating.ShouldBe(4.1m);
        ((TestSortDso)result.Items[1].Value).Rating.ShouldBe(4.25m);
        ((TestSortDso)result.Items[2].Value).Rating.ShouldBe(4.5m);
        ((TestSortDso)result.Items[3].Value).Rating.ShouldBe(4.75m);
    }

    [Fact]
    public async Task QuerySortByNumberWithNegativeValuesShouldSortCorrectlyAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "Item1", rank: -10);
        _ = await CreateEntityAsync(partitionedStorage, "Item2", rank: 5);
        _ = await CreateEntityAsync(partitionedStorage, "Item3", rank: -25);
        _ = await CreateEntityAsync(partitionedStorage, "Item4", rank: 0);

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"));
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(4);
        ((TestSortDso)result.Items[0].Value).Rank.ShouldBe(-25);
        ((TestSortDso)result.Items[1].Value).Rank.ShouldBe(-10);
        ((TestSortDso)result.Items[2].Value).Rank.ShouldBe(0);
        ((TestSortDso)result.Items[3].Value).Rank.ShouldBe(5);
    }

    [Fact]
    public async Task QuerySortByDateTimeAscendingShouldReturnOldestToNewestAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;
        var date1 = new DateTimeOffset(2024, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var date2 = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var date3 = new DateTimeOffset(2024, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var date4 = new DateTimeOffset(2024, 3, 1, 0, 0, 0, TimeSpan.Zero);

        _ = await CreateEntityAsync(partitionedStorage, "Event1", timestamp: date1);
        _ = await CreateEntityAsync(partitionedStorage, "Event2", timestamp: date2);
        _ = await CreateEntityAsync(partitionedStorage, "Event3", timestamp: date3);
        _ = await CreateEntityAsync(partitionedStorage, "Event4", timestamp: date4);

        var filter = Query.All();
        var sort = new SortParameter(new DateTimeField("timestamp"));
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(4);
        ((TestSortDso)result.Items[0].Value).Name.ShouldBe("Event2"); // Jan 1
        ((TestSortDso)result.Items[1].Value).Name.ShouldBe("Event4"); // Mar 1
        ((TestSortDso)result.Items[2].Value).Name.ShouldBe("Event1"); // Jun 1
        ((TestSortDso)result.Items[3].Value).Name.ShouldBe("Event3"); // Dec 1
    }

    [Fact]
    public async Task QuerySortByDateTimeDescendingShouldReturnNewestToOldestAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;
        var date1 = new DateTimeOffset(2023, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var date2 = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var date3 = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var date4 = new DateTimeOffset(2022, 1, 1, 0, 0, 0, TimeSpan.Zero);

        _ = await CreateEntityAsync(partitionedStorage, "Event2023", timestamp: date1);
        _ = await CreateEntityAsync(partitionedStorage, "Event2024", timestamp: date2);
        _ = await CreateEntityAsync(partitionedStorage, "Event2025", timestamp: date3);
        _ = await CreateEntityAsync(partitionedStorage, "Event2022", timestamp: date4);

        var filter = Query.All();
        var sort = new SortParameter(new DateTimeField("timestamp"), SortDirection.Descending);
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(4);
        ((TestSortDso)result.Items[0].Value).Name.ShouldBe("Event2025");
        ((TestSortDso)result.Items[1].Value).Name.ShouldBe("Event2024");
        ((TestSortDso)result.Items[2].Value).Name.ShouldBe("Event2023");
        ((TestSortDso)result.Items[3].Value).Name.ShouldBe("Event2022");
    }

    [Fact]
    public async Task QuerySortByDateTimeWithSameDateShouldSortByTimeAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;
        var time1 = new DateTimeOffset(2024, 6, 1, 14, 0, 0, TimeSpan.Zero);
        var time2 = new DateTimeOffset(2024, 6, 1, 9, 0, 0, TimeSpan.Zero);
        var time3 = new DateTimeOffset(2024, 6, 1, 18, 0, 0, TimeSpan.Zero);
        var time4 = new DateTimeOffset(2024, 6, 1, 6, 0, 0, TimeSpan.Zero);

        _ = await CreateEntityAsync(partitionedStorage, "Event14:00", timestamp: time1);
        _ = await CreateEntityAsync(partitionedStorage, "Event09:00", timestamp: time2);
        _ = await CreateEntityAsync(partitionedStorage, "Event18:00", timestamp: time3);
        _ = await CreateEntityAsync(partitionedStorage, "Event06:00", timestamp: time4);

        var filter = Query.All();
        var sort = new SortParameter(new DateTimeField("timestamp"));
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(4);
        ((TestSortDso)result.Items[0].Value).Name.ShouldBe("Event06:00");
        ((TestSortDso)result.Items[1].Value).Name.ShouldBe("Event09:00");
        ((TestSortDso)result.Items[2].Value).Name.ShouldBe("Event14:00");
        ((TestSortDso)result.Items[3].Value).Name.ShouldBe("Event18:00");
    }

    [Fact]
    public async Task QuerySortWithFilterShouldApplyBothCorrectlyAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "Alice", rank: 80, category: "premium");
        _ = await CreateEntityAsync(partitionedStorage, "Bob", rank: 60, category: "basic");
        _ = await CreateEntityAsync(partitionedStorage, "Charlie", rank: 95, category: "premium");
        _ = await CreateEntityAsync(partitionedStorage, "David", rank: 70, category: "basic");
        _ = await CreateEntityAsync(partitionedStorage, "Eve", rank: 85, category: "premium");

        var filter = new StringField("category").Equals("premium");
        var sort = new SortParameter(new NumberField("rank"), SortDirection.Descending);
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(3);
        ((TestSortDso)result.Items[0].Value).Name.ShouldBe("Charlie"); // 95
        ((TestSortDso)result.Items[1].Value).Name.ShouldBe("Eve");     // 85
        ((TestSortDso)result.Items[2].Value).Name.ShouldBe("Alice");   // 80
    }

    [Fact]
    public async Task QuerySortByDateTimeWithRangeFilterShouldWorkAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;
        var jan = new DateTimeOffset(2024, 1, 15, 0, 0, 0, TimeSpan.Zero);
        var mar = new DateTimeOffset(2024, 3, 15, 0, 0, 0, TimeSpan.Zero);
        var jun = new DateTimeOffset(2024, 6, 15, 0, 0, 0, TimeSpan.Zero);
        var sep = new DateTimeOffset(2024, 9, 15, 0, 0, 0, TimeSpan.Zero);
        var dec = new DateTimeOffset(2024, 12, 15, 0, 0, 0, TimeSpan.Zero);

        _ = await CreateEntityAsync(partitionedStorage, "Event1", timestamp: jan);
        _ = await CreateEntityAsync(partitionedStorage, "Event2", timestamp: mar);
        _ = await CreateEntityAsync(partitionedStorage, "Event3", timestamp: jun);
        _ = await CreateEntityAsync(partitionedStorage, "Event4", timestamp: sep);
        _ = await CreateEntityAsync(partitionedStorage, "Event5", timestamp: dec);

        // Filter: events in second half of year (after June)
        var midYear = new DateTime(2024, 6, 30, 23, 59, 59, DateTimeKind.Utc);
        var filter = new DateTimeField("timestamp").GreaterThan(midYear);
        var sort = new SortParameter(new DateTimeField("timestamp"));
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(2);
        ((TestSortDso)result.Items[0].Value).Name.ShouldBe("Event4"); // Sep (earlier)
        ((TestSortDso)result.Items[1].Value).Name.ShouldBe("Event5"); // Dec (later)
    }

    [Fact]
    public async Task QuerySortWithPaginationShouldMaintainOrderAcrossPagesAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        for (var i = 1; i <= 10; i++)
        {
            _ = await CreateEntityAsync(partitionedStorage, $"Item{i:D2}", rank: i * 10);
        }

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"), SortDirection.Descending);

        // Act - Get first page
        var page1 = DataRange.FromPage(1, 3);
        var result1 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page1, Ct.None);

        // Act - Get second page
        var page2 = DataRange.FromPage(2, 3);
        var result2 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page2, Ct.None);

        // Act - Get third page
        var page3 = DataRange.FromPage(3, 3);
        var result3 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page3, Ct.None);

        // Assert
        result1.Items.Count.ShouldBe(3);
        ((TestSortDso)result1.Items[0].Value).Rank.ShouldBe(100);
        ((TestSortDso)result1.Items[1].Value).Rank.ShouldBe(90);
        ((TestSortDso)result1.Items[2].Value).Rank.ShouldBe(80);

        result2.Items.Count.ShouldBe(3);
        ((TestSortDso)result2.Items[0].Value).Rank.ShouldBe(70);
        ((TestSortDso)result2.Items[1].Value).Rank.ShouldBe(60);
        ((TestSortDso)result2.Items[2].Value).Rank.ShouldBe(50);

        result3.Items.Count.ShouldBe(3);
        ((TestSortDso)result3.Items[0].Value).Rank.ShouldBe(40);
        ((TestSortDso)result3.Items[1].Value).Rank.ShouldBe(30);
        ((TestSortDso)result3.Items[2].Value).Rank.ShouldBe(20);
    }

    [Fact]
    public async Task QueryNoSortWithPaginationShouldReturnConsistentResultsAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        for (var i = 1; i <= 5; i++)
        {
            _ = await CreateEntityAsync(partitionedStorage, $"Item{i}");
        }

        var filter = Query.All();
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, SortParameter.Empty, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(5);
        result.TotalCount.ShouldBe(5);
    }

    [Fact]
    public async Task QuerySortWithDuplicateValuesShouldReturnAllItemsAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "Alice", rank: 100);
        _ = await CreateEntityAsync(partitionedStorage, "Bob", rank: 100);
        _ = await CreateEntityAsync(partitionedStorage, "Charlie", rank: 100);
        _ = await CreateEntityAsync(partitionedStorage, "David", rank: 50);

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"), SortDirection.Descending);
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(4);
        // First three should all have rank 100
        ((TestSortDso)result.Items[0].Value).Rank.ShouldBe(100);
        ((TestSortDso)result.Items[1].Value).Rank.ShouldBe(100);
        ((TestSortDso)result.Items[2].Value).Rank.ShouldBe(100);
        // Last should have rank 50
        ((TestSortDso)result.Items[3].Value).Rank.ShouldBe(50);
        ((TestSortDso)result.Items[3].Value).Name.ShouldBe("David");
    }

    [Fact]
    public async Task QuerySortEmptyResultShouldReturnEmptyListAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "Alice", rank: 100);
        _ = await CreateEntityAsync(partitionedStorage, "Bob", rank: 200);

        var filter = new NumberField("rank").GreaterThan(300);
        var sort = new SortParameter(new NumberField("rank"));
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(0);
        result.TotalCount.ShouldBe(0);
    }

    [Fact]
    public async Task QuerySortSingleItemShouldReturnThatItemAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "OnlyOne", rank: 42);

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"), SortDirection.Descending);
        var page = DataRange.FromPage(1, 10);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(1);
        ((TestSortDso)result.Items[0].Value).Name.ShouldBe("OnlyOne");
        ((TestSortDso)result.Items[0].Value).Rank.ShouldBe(42);
    }

    [Fact]
    public async Task QuerySortLargeDatasetShouldHandleEfficientlyAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        // Create 100 items with random-ish ranks
        for (var i = 1; i <= 100; i++)
        {
            var rank = (i * 7) % 100; // Creates a pseudo-random distribution
            _ = await CreateEntityAsync(partitionedStorage, $"Item{i:D3}", rank: rank);
        }

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"));
        var page = DataRange.FromPage(1, 20);

        // Act
        var result = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, page, Ct.None);

        // Assert
        result.Items.Count.ShouldBe(20);
        result.TotalCount.ShouldBe(100);

        // Verify ordering of first page
        for (var i = 0; i < result.Items.Count - 1; i++)
        {
            _ = ((TestSortDso)result.Items[i].Value).Rank.ShouldNotBeNull();
            _ = ((TestSortDso)result.Items[i + 1].Value).Rank.ShouldNotBeNull();
            ((TestSortDso)result.Items[i].Value).Rank!.Value.ShouldBeLessThanOrEqualTo(((TestSortDso)result.Items[i + 1].Value).Rank!.Value);
        }
    }

    [Fact]
    public async Task QuerySortedPagingShouldPreserveOrderAcrossAllPagesAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        // Create 17 items (to test partial last page)
        for (var i = 1; i <= 17; i++)
        {
            _ = await CreateEntityAsync(partitionedStorage, $"Item{i:D2}", rank: i * 5);
        }

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"), SortDirection.Descending);

        // Act - Get all 4 pages (5+5+5+2)
        var page1 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(1, 5), Ct.None);
        var page2 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(2, 5), Ct.None);
        var page3 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(3, 5), Ct.None);
        var page4 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(4, 5), Ct.None);

        // Assert metadata
        page1.TotalCount.ShouldBe(17);
        page1.HasMoreData.ShouldBeTrue();

        page2.HasMoreData.ShouldBeTrue();

        page3.HasMoreData.ShouldBeTrue();

        page4.Items.Count.ShouldBe(2); // Partial last page
        page4.HasMoreData.ShouldBeFalse();

        // Assert descending order across pages
        ((TestSortDso)page1.Items[0].Value).Rank.ShouldBe(85); // Highest
        ((TestSortDso)page1.Items[4].Value).Rank.ShouldBe(65);

        ((TestSortDso)page2.Items[0].Value).Rank.ShouldBe(60);
        ((TestSortDso)page2.Items[4].Value).Rank.ShouldBe(40);

        ((TestSortDso)page3.Items[0].Value).Rank.ShouldBe(35);
        ((TestSortDso)page3.Items[4].Value).Rank.ShouldBe(15);

        ((TestSortDso)page4.Items[0].Value).Rank.ShouldBe(10);
        ((TestSortDso)page4.Items[1].Value).Rank.ShouldBe(5); // Lowest
    }

    [Fact]
    public async Task QuerySortByDateTimeWithPagingShouldHandlePageBreaksCorrectlyAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        // Create 11 events (to test exact break: 4+4+3)
        for (var i = 1; i <= 11; i++)
        {
            var date = new DateTimeOffset(2024, 1, i, 10, 0, 0, TimeSpan.Zero);
            _ = await CreateEntityAsync(partitionedStorage, $"Event{i:D2}", timestamp: date);
        }

        var filter = Query.All();
        var sort = new SortParameter(new DateTimeField("timestamp"));

        // Act
        var page1 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(1, 4), Ct.None);
        var page2 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(2, 4), Ct.None);
        var page3 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(3, 4), Ct.None);

        // Assert correct dates across pages
        page1.Items.Count.ShouldBe(4);
        ((TestSortDso)page1.Items[0].Value).Name.ShouldBe("Event01");
        ((TestSortDso)page1.Items[3].Value).Name.ShouldBe("Event04");

        page2.Items.Count.ShouldBe(4);
        ((TestSortDso)page2.Items[0].Value).Name.ShouldBe("Event05");
        ((TestSortDso)page2.Items[3].Value).Name.ShouldBe("Event08");

        page3.Items.Count.ShouldBe(3);
        ((TestSortDso)page3.Items[0].Value).Name.ShouldBe("Event09");
        ((TestSortDso)page3.Items[2].Value).Name.ShouldBe("Event11");
    }

    [Fact]
    public async Task QuerySortByStringWithPageBreakAtDuplicatesShouldHandleCorrectlyAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        // Create items with duplicate names around page break
        _ = await CreateEntityAsync(partitionedStorage, "Alpha", rank: 1);
        _ = await CreateEntityAsync(partitionedStorage, "Alpha", rank: 2);
        _ = await CreateEntityAsync(partitionedStorage, "Alpha", rank: 3); // Page 1 ends here (page size 3)
        _ = await CreateEntityAsync(partitionedStorage, "Beta", rank: 4);  // Page 2 starts here
        _ = await CreateEntityAsync(partitionedStorage, "Beta", rank: 5);
        _ = await CreateEntityAsync(partitionedStorage, "Charlie", rank: 6);

        var filter = Query.All();
        var sort = new SortParameter(new StringField("name"));

        // Act
        var page1 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(1, 3), Ct.None);
        var page2 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(2, 3), Ct.None);

        // Assert - All Alphas should be on page 1, Betas and Charlie on page 2
        page1.Items.Count.ShouldBe(3);
        page1.Items.Select(e => (TestSortDso)e.Value).ShouldAllBe(x => x.Name == "Alpha");

        page2.Items.Count.ShouldBe(3);
        ((TestSortDso)page2.Items[0].Value).Name.ShouldBe("Beta");
        ((TestSortDso)page2.Items[1].Value).Name.ShouldBe("Beta");
        ((TestSortDso)page2.Items[2].Value).Name.ShouldBe("Charlie");
    }

    [Fact]
    public async Task QuerySortDescendingWithSmallPageSizeShouldReverseOrderAcrossPagesAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        for (var i = 10; i <= 19; i++)
        {
            _ = await CreateEntityAsync(partitionedStorage, $"Item{i}", rank: i);
        }

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"), SortDirection.Descending);

        // Act - Page size of 3 creates 4 pages (3+3+3+1)
        var page1 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(1, 3), Ct.None);
        var page2 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(2, 3), Ct.None);
        var page3 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(3, 3), Ct.None);
        var page4 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(4, 3), Ct.None);

        // Assert - Should be in descending order
        ((TestSortDso)page1.Items[0].Value).Rank.ShouldBe(19);
        ((TestSortDso)page1.Items[2].Value).Rank.ShouldBe(17);

        ((TestSortDso)page2.Items[0].Value).Rank.ShouldBe(16);
        ((TestSortDso)page2.Items[2].Value).Rank.ShouldBe(14);

        ((TestSortDso)page3.Items[0].Value).Rank.ShouldBe(13);
        ((TestSortDso)page3.Items[2].Value).Rank.ShouldBe(11);

        page4.Items.Count.ShouldBe(1);
        ((TestSortDso)page4.Items[0].Value).Rank.ShouldBe(10);
    }

    [Fact]
    public async Task QuerySortWithFilterPagingAcrossPageBreaksShouldMaintainOrderAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        // Create 30 items
        for (var i = 1; i <= 30; i++)
        {
            _ = await CreateEntityAsync(partitionedStorage, $"Item{i:D2}",
                rank: i,
                category: i % 2 == 0 ? "even" : "odd");
        }

        // Filter for even numbers (15 results)
        var filter = new StringField("category").Equals("even");
        var sort = new SortParameter(new NumberField("rank"));

        // Act - Page size 4 creates 4 pages (4+4+4+3)
        var page1 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(1, 4), Ct.None);
        var page2 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(2, 4), Ct.None);
        var page3 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(3, 4), Ct.None);
        var page4 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(4, 4), Ct.None);

        // Assert
        page1.TotalCount.ShouldBe(15);
        ((TestSortDso)page1.Items[0].Value).Rank.ShouldBe(2);
        ((TestSortDso)page1.Items[3].Value).Rank.ShouldBe(8);

        ((TestSortDso)page2.Items[0].Value).Rank.ShouldBe(10);
        ((TestSortDso)page2.Items[3].Value).Rank.ShouldBe(16);

        ((TestSortDso)page3.Items[0].Value).Rank.ShouldBe(18);
        ((TestSortDso)page3.Items[3].Value).Rank.ShouldBe(24);

        page4.Items.Count.ShouldBe(3);
        ((TestSortDso)page4.Items[0].Value).Rank.ShouldBe(26);
        ((TestSortDso)page4.Items[2].Value).Rank.ShouldBe(30);
    }

    [Fact]
    public async Task QueryExactMultipleOfPageSizeShouldNotHaveExtraEmptyPageAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        // Create exactly 15 items (exactly 3 pages of 5)
        for (var i = 1; i <= 15; i++)
        {
            _ = await CreateEntityAsync(partitionedStorage, $"Item{i:D2}", rank: i);
        }

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"));

        // Act
        var page3 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(3, 5), Ct.None);
        var page4 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(4, 5), Ct.None);

        // Assert
        page3.Items.Count.ShouldBe(5); // Full last page
        page3.HasMoreData.ShouldBeFalse();
        ((TestSortDso)page3.Items[0].Value).Rank.ShouldBe(11);
        ((TestSortDso)page3.Items[4].Value).Rank.ShouldBe(15);

        // Page 4 should be empty
        page4.Items.Count.ShouldBe(0);
    }

    [Fact]
    public async Task QuerySingleItemPerPageShouldIterateCorrectlyAsync()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        _ = await CreateEntityAsync(partitionedStorage, "First", rank: 1);
        _ = await CreateEntityAsync(partitionedStorage, "Second", rank: 2);
        _ = await CreateEntityAsync(partitionedStorage, "Third", rank: 3);

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"));

        // Act - Page size of 1
        var page1 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(1, 1), Ct.None);
        var page2 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(2, 1), Ct.None);
        var page3 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(3, 1), Ct.None);
        var page4 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(4, 1), Ct.None);

        // Assert
        page1.Items.Count.ShouldBe(1);
        ((TestSortDso)page1.Items[0].Value).Name.ShouldBe("First");
        page1.HasMoreData.ShouldBeTrue();

        page2.Items.Count.ShouldBe(1);
        ((TestSortDso)page2.Items[0].Value).Name.ShouldBe("Second");

        page3.Items.Count.ShouldBe(1);
        ((TestSortDso)page3.Items[0].Value).Name.ShouldBe("Third");
        page3.HasMoreData.ShouldBeFalse();

        page4.Items.Count.ShouldBe(0);
    }

    [Fact]
    public async Task QueryLargePageSizeShouldFitAllOnOnePage()
    {
        // Arrange
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        for (var i = 1; i <= 10; i++)
        {
            _ = await CreateEntityAsync(partitionedStorage, $"Item{i}", rank: i);
        }

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"));

        // Act - Page size larger than total items
        var page1 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(1, 100), Ct.None);
        var page2 = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(2, 100), Ct.None);

        // Assert
        page1.Items.Count.ShouldBe(10);
        page1.HasMoreData.ShouldBeFalse();

        page2.Items.Count.ShouldBe(0);
    }

    [Theory]
    [InlineData(SortDirection.Ascending)]
    [InlineData(SortDirection.Descending)]
    public async Task Offset_paging_with_nulls_returns_each_item_exactly_once_in_requested_order(SortDirection direction)
    {
        // Arrange - a mix of null and non-null ranks, small page size so paging crosses the null/non-null boundary
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var nonNullIds = new List<Guid>();
        var nullIds = new List<Guid>();
        for (var i = 1; i <= 6; i++)
        {
            nonNullIds.Add((await CreateEntityAsync(partitionedStorage, $"NonNull{i:D2}", rank: i * 10)).Value);
        }

        for (var i = 1; i <= 4; i++)
        {
            nullIds.Add((await CreateEntityAsync(partitionedStorage, $"Null{i:D2}")).Value);
        }

        var filter = Query.All();
        var sort = new SortParameter(new NumberField("rank"), direction);

        // Act - page through with a small page size so some pages straddle the null/non-null boundary
        const int pageSize = 3;
        var collected = new List<Guid>();
        for (var pageNumber = 1; ; pageNumber++)
        {
            var page = await partitionedStorage.QueryAsync(_testEntityType, filter, sort, DataRange.FromPage(pageNumber, pageSize), Ct.None);
            if (page.Items.Count == 0)
            {
                break;
            }

            collected.AddRange(page.Items.Select(i => i.Id));
        }

        // Assert - every item exactly once, and RFC 7644 3.4.2.3 null placement: ascending nulls
        // last, descending nulls first (NULL treated as larger than any value).
        collected.Count.ShouldBe(10);
        collected.Distinct().Count().ShouldBe(10);
        collected.ToHashSet().SetEquals(nonNullIds.Concat(nullIds)).ShouldBeTrue();

        if (direction == SortDirection.Ascending)
        {
            var firstNullIndex = collected.FindIndex(nullIds.Contains);
            for (var i = firstNullIndex; i < collected.Count; i++)
            {
                nullIds.ShouldContain(collected[i]);
            }
        }
        else
        {
            var lastNullIndex = collected.FindLastIndex(nullIds.Contains);
            for (var i = 0; i <= lastNullIndex; i++)
            {
                nullIds.ShouldContain(collected[i]);
            }
        }
    }

}
