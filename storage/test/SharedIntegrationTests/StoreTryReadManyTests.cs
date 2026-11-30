// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal;
using Duende.Storage.Internal.Builder;
using Duende.Storage.Internal.Operations;

namespace Duende.Storage.IntegrationTests;

public partial class StoreTryReadManyTests
{
    private static readonly EntityType EntityType = TestDso.DsoVersion.EntityType;
    private readonly Ct _ct = TestContext.Current.CancellationToken;


    private async Task<IStorageFixture> CreateProviderAsync() =>
        await FixtureFactory.CreateAsync(_ct, services =>
        {
            services.AddDsoRegistration<TestDso>();
        });

    [Fact]
    public async Task TryReadManyReturnsAllFoundIdsAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var id1 = UuidV7.New();
        var id2 = UuidV7.New();
        var id3 = UuidV7.New();
        var value1 = new TestDso($"v1-{Guid.NewGuid()}");
        var value2 = new TestDso($"v2-{Guid.NewGuid()}");
        var value3 = new TestDso($"v3-{Guid.NewGuid()}");

        (await partitionedStorage.CreateAsync(id1, value1, [], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(id2, value2, [], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(id3, value3, [], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);

        var results = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<UuidV7> { id1, id2, id3 }, 100, _ct);

        results.Count.ShouldBe(3);
        results.ShouldAllBe(r => r.Found);
        results.Select(r => r.Id).ShouldBe([id1.Value, id2.Value, id3.Value], ignoreOrder: true);
    }

    [Fact]
    public async Task TryReadManySkipsMissingIdsAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var id1 = UuidV7.New();
        var id2 = UuidV7.New();
        var missingId = UuidV7.New();
        var value1 = new TestDso($"v1-{Guid.NewGuid()}");
        var value2 = new TestDso($"v2-{Guid.NewGuid()}");

        (await partitionedStorage.CreateAsync(id1, value1, [], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(id2, value2, [], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);

        var results = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<UuidV7> { id1, missingId, id2 }, 100, _ct);

        results.Count.ShouldBe(2);
        results.ShouldAllBe(r => r.Found);
        results.Select(r => r.Id).ShouldBe([id1.Value, id2.Value], ignoreOrder: true);
    }

    [Fact]
    public async Task TryReadManyReturnsEmptyListWhenAllIdsMissingAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var missingId1 = UuidV7.New();
        var missingId2 = UuidV7.New();

        var results = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<UuidV7> { missingId1, missingId2 }, 100, _ct);

        results.Count.ShouldBe(0);
    }

    [Fact]
    public async Task TryReadManyReturnsEmptyListWhenInputIsEmptyAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var results = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<UuidV7>(), 100, _ct);

        results.Count.ShouldBe(0);
    }

    [Fact]
    public async Task TryReadManyThrowsWhenIdsExceedsMaximumAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var ids = Enumerable.Range(0, 5).Select(_ => UuidV7.New()).ToHashSet();

        var ex = await Should.ThrowAsync<InvalidOperationException>(
            () => partitionedStorage.TryReadManyAsync(EntityType, ids, 3, _ct));

        ex.Message.ShouldContain("5");
        ex.Message.ShouldContain("3");
    }

    [Fact]
    public async Task TryReadManySucceedsWhenIdsEqualsMaximumAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var id1 = UuidV7.New();
        var id2 = UuidV7.New();
        (await partitionedStorage.CreateAsync(id1, new TestDso($"v1-{Guid.NewGuid()}"), [], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(id2, new TestDso($"v2-{Guid.NewGuid()}"), [], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);

        // Exactly at the maximum — should not throw
        var results = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<UuidV7> { id1, id2 }, 2, _ct);

        results.Count.ShouldBe(2);
    }

    [Fact]
    public async Task TryReadManyReturnsCorrectDsoValuesAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var id = UuidV7.New();
        var value = new TestDso($"expected-{Guid.NewGuid()}");
        (await partitionedStorage.CreateAsync(id, value, [], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);

        var results = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<UuidV7> { id }, 100, _ct);

        results.Count.ShouldBe(1);
        var result = results[0];
        result.Found.ShouldBeTrue();
        result.Id.ShouldBe(id.Value);
        result.Version.ShouldBe(1);
        var dso = result.Dso.ShouldBeOfType<TestDso>();
        dso.Value.ShouldBe(value.Value);
    }

    [Fact]
    public async Task TryReadManyReflectsUpdatedVersionAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var id = UuidV7.New();
        var original = new TestDso($"original-{Guid.NewGuid()}");
        var updated = new TestDso($"updated-{Guid.NewGuid()}");
        (await partitionedStorage.CreateAsync(id, original, [], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        var version = (await partitionedStorage.TryReadAsync(EntityType, id, _ct)).Version!.Value;
        (await partitionedStorage.UpdateAsync(id, updated, version, [], [], expiration: null, [], _ct)).ShouldBe(UpdateResult.Success);

        var results = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<UuidV7> { id }, 100, _ct);

        results.Count.ShouldBe(1);
        results[0].Version.ShouldBe(version + 1);
        ((TestDso)results[0].Dso!).Value.ShouldBe(updated.Value);
    }

    [Fact]
    public async Task TryReadManyOmitsDeletedEntitiesAsync()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var id1 = UuidV7.New();
        var id2 = UuidV7.New();
        (await partitionedStorage.CreateAsync(id1, new TestDso("keep"), [], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(id2, new TestDso("delete"), [], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);

        (await partitionedStorage.DeleteAsync(EntityType, id2, [], _ct)).ShouldBe(DeleteResult.Success);

        var results = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<UuidV7> { id1, id2 }, 100, _ct);

        results.Count.ShouldBe(1);
        results[0].Id.ShouldBe(id1.Value);
    }

    [Fact]
    public async Task when_reading_many_entities_by_keys_expect_each_entity_under_its_key_equal_to_the_single_key_read()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var firstKey = DataStorageKey.Create(new TestJsonKeyDsk($"first-{Guid.NewGuid()}"));
        var secondKey = DataStorageKey.Create(new TestJsonKeyDsk($"second-{Guid.NewGuid()}"));
        (await partitionedStorage.CreateAsync(UuidV7.New(), new TestDso($"first-{Guid.NewGuid()}"), [firstKey], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(UuidV7.New(), new TestDso($"second-{Guid.NewGuid()}"), [secondKey], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);

        var entitiesByKey = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<DataStorageKey> { firstKey, secondKey }, maximum: 100, _ct);

        entitiesByKey.Count.ShouldBe(2, "both stored keys found their entity");
        foreach (var key in new[] { firstKey, secondKey })
        {
            var singleRead = await partitionedStorage.TryReadAsync(EntityType, key, _ct);
            var manyRead = entitiesByKey[key];
            manyRead.Id.ShouldBe(singleRead.Id, "the entity read by many keys is the one the single key read finds");
            manyRead.Version.ShouldBe(singleRead.Version, "the version read by many keys matches the single key read");
            ((TestDso)manyRead.Dso!).ShouldBe((TestDso)singleRead.Dso!, "the value read by many keys matches the single key read");
        }
    }

    [Fact]
    public async Task when_reading_many_entities_by_keys_and_one_key_matches_nothing_expect_that_key_absent()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var storedKey = DataStorageKey.Create(new TestJsonKeyDsk($"stored-{Guid.NewGuid()}"));
        var unstoredKey = DataStorageKey.Create(new TestJsonKeyDsk($"unstored-{Guid.NewGuid()}"));
        (await partitionedStorage.CreateAsync(UuidV7.New(), new TestDso($"stored-{Guid.NewGuid()}"), [storedKey], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);

        var entitiesByKey = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<DataStorageKey> { storedKey, unstoredKey }, maximum: 100, _ct);

        entitiesByKey.Keys.ShouldBe([storedKey], "only the key that matches a stored entity is in the result");
    }

    [Fact]
    public async Task when_reading_many_entities_by_two_key_objects_with_the_same_contents_expect_one_entity_under_the_key()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var keyValue = new TestJsonKeyDsk($"same-{Guid.NewGuid()}");
        (await partitionedStorage.CreateAsync(UuidV7.New(), new TestDso($"same-{Guid.NewGuid()}"), [DataStorageKey.Create(keyValue)], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        var keys = new HashSet<DataStorageKey> { DataStorageKey.Create(keyValue), DataStorageKey.Create(keyValue) };
        keys.Count.ShouldBe(1, "two key objects made from the same key value are one key");

        var entitiesByKey = await partitionedStorage.TryReadManyAsync(EntityType, keys, maximum: 100, _ct);

        entitiesByKey.Count.ShouldBe(1, "one key finds one entity");
        entitiesByKey.ContainsKey(DataStorageKey.Create(keyValue)).ShouldBeTrue("a third key object with the same contents finds the entity");
    }

    [Fact]
    public async Task when_reading_many_entities_by_an_empty_set_of_keys_expect_an_empty_result()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var entitiesByKey = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<DataStorageKey>(), maximum: 100, _ct);

        entitiesByKey.ShouldBeEmpty("no keys were requested");
    }

    [Fact]
    public async Task when_reading_many_entities_by_more_keys_than_the_maximum_expect_invalid_operation()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var keys = Enumerable.Range(0, 5).Select(_ => DataStorageKey.Create(new TestJsonKeyDsk($"key-{Guid.NewGuid()}"))).ToHashSet();

        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => partitionedStorage.TryReadManyAsync(EntityType, keys, maximum: 3, _ct));

        exception.Message.ShouldContain("(5)", customMessage: "the message names the number of requested keys");
        exception.Message.ShouldContain("(3)", customMessage: "the message names the maximum");
    }

    [Fact]
    public async Task when_reading_many_entities_by_keys_with_a_maximum_above_one_thousand_expect_argument_out_of_range()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var keys = new HashSet<DataStorageKey> { DataStorageKey.Create(new TestJsonKeyDsk($"key-{Guid.NewGuid()}")) };

        _ = await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => partitionedStorage.TryReadManyAsync(EntityType, keys, maximum: StorageConstants.ReadManyByKeyMaxKeys + 1, _ct),
            "one read of many entities by key accepts at most 1,000 keys, so it stays one query within every provider's limits");
    }

    [Fact]
    public async Task when_reading_many_entities_by_keys_of_two_key_types_expect_argument_exception()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var keys = new HashSet<DataStorageKey>
        {
            DataStorageKey.Create(new TestJsonKeyDsk($"json-{Guid.NewGuid()}")),
            DataStorageKey.Create(new TestUuidV4KeyDsk(Guid.NewGuid()))
        };

        _ = await Should.ThrowAsync<ArgumentException>(
            () => partitionedStorage.TryReadManyAsync(EntityType, keys, maximum: 100, _ct),
            "a single lookup compares keys of one key type only");
    }

    [Fact]
    public async Task when_reading_many_entities_by_a_key_stored_in_another_pool_expect_no_entity()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var key = DataStorageKey.Create(new TestJsonKeyDsk($"pool-{Guid.NewGuid()}"));
        partitionedStorage.SetPoolId(2);
        (await partitionedStorage.CreateAsync(UuidV7.New(), new TestDso($"pool-{Guid.NewGuid()}"), [key], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        partitionedStorage.SetPoolId(PoolId.Default);

        var entitiesByKey = await partitionedStorage.TryReadManyAsync(EntityType, new HashSet<DataStorageKey> { key }, maximum: 100, _ct);

        entitiesByKey.ShouldBeEmpty("the key is stored in pool 2, and the read runs in the default pool");
    }

    [Fact]
    public async Task when_reading_many_entities_by_one_thousand_keys_expect_all_one_thousand_entities()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        const int keyCount = 1000;
        var keys = new HashSet<DataStorageKey>();
        for (var i = 0; i < keyCount; i++)
        {
            var key = DataStorageKey.Create(new TestJsonKeyDsk($"bulk-{i}-{Guid.NewGuid()}"));
            (await partitionedStorage.CreateAsync(UuidV7.New(), new TestDso($"bulk-{i}"), [key], [], Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
            _ = keys.Add(key);
        }

        var entitiesByKey = await partitionedStorage.TryReadManyAsync(EntityType, keys, maximum: keyCount, _ct);

        entitiesByKey.Count.ShouldBe(keyCount, "every one of the one thousand keys found its entity");
    }
}
