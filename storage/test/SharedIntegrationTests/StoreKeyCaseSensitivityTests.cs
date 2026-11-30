// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal;
using Duende.Storage.Internal.Builder;
using Duende.Storage.Internal.Operations;

namespace Duende.Storage.IntegrationTests;

/// <summary>
/// Cross-provider tests proving that <c>[CaseInsensitive]</c>-marked key properties fold to uppercase before
/// being used as an alternate lookup key, end to end through <see cref="IPartitionedStorage.CreateAsync{TDso}"/>
/// and <see cref="IPartitionedStorage.TryReadAsync(EntityType, DataStorageKey, Ct)"/>: a key marked
/// <c>[CaseInsensitive]</c> finds the entity regardless of the casing used to look it up, an unmarked key
/// does not, and two entities whose <c>[CaseInsensitive]</c> keys differ only by case collide as a uniqueness
/// conflict.
/// </summary>
public partial class StoreKeyCaseSensitivityTests
{
    private readonly EntityType _entityType = TestDso.DsoVersion.EntityType;

    private readonly Ct _ct = TestContext.Current.CancellationToken;

    private enum CaseSensitivityTestKeys
    {
        UpperFolded = 9910,
        Unmarked = 9912,
    }

    private sealed record UpperFoldedKeyDsk([property: CaseInsensitive] string Name) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(CaseSensitivityTestKeys.UpperFolded, 1);
    }

    private sealed record UnmarkedKeyDsk(string Name) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(CaseSensitivityTestKeys.Unmarked, 1);
    }

    private async Task<IStorageFixture> CreateProviderAsync() =>
        await FixtureFactory.CreateAsync(_ct, services => services.AddDsoRegistration<TestDso>());

    [Fact]
    public async Task upper_folded_case_insensitive_key_finds_the_entity_regardless_of_lookup_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var id = UuidV7.New();
        var writeKey = DataStorageKey.Create(new UpperFoldedKeyDsk("MiXeD-Case"));
        (await partitionedStorage.CreateAsync(id, new TestDso("value"), [writeKey], [], Expiration.NoExpiration, [], _ct))
            .ShouldBe(CreateResult.Success);

        foreach (var lookupName in new[] { "MiXeD-Case", "mixed-case", "MIXED-CASE" })
        {
            var lookupKey = DataStorageKey.Create(new UpperFoldedKeyDsk(lookupName));
            var result = await partitionedStorage.TryReadAsync(_entityType, lookupKey, _ct);
            result.Found.ShouldBeTrue();
        }
    }

    [Fact]
    public async Task unmarked_key_does_not_find_the_entity_with_a_different_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var id = UuidV7.New();
        var writeKey = DataStorageKey.Create(new UnmarkedKeyDsk("MiXeD-Case"));
        (await partitionedStorage.CreateAsync(id, new TestDso("value"), [writeKey], [], Expiration.NoExpiration, [], _ct))
            .ShouldBe(CreateResult.Success);

        var sameCasingResult = await partitionedStorage.TryReadAsync(_entityType, DataStorageKey.Create(new UnmarkedKeyDsk("MiXeD-Case")), _ct);
        sameCasingResult.Found.ShouldBeTrue();

        var differentCasingResult = await partitionedStorage.TryReadAsync(_entityType, DataStorageKey.Create(new UnmarkedKeyDsk("mixed-case")), _ct);
        differentCasingResult.Found.ShouldBeFalse();
    }

    [Fact]
    public async Task upper_folded_case_insensitive_keys_differing_only_by_case_raise_a_uniqueness_conflict()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var firstId = UuidV7.New();
        var firstKey = DataStorageKey.Create(new UpperFoldedKeyDsk("Alice"));
        (await partitionedStorage.CreateAsync(firstId, new TestDso("first"), [firstKey], [], Expiration.NoExpiration, [], _ct))
            .ShouldBe(CreateResult.Success);

        var secondId = UuidV7.New();
        var secondKey = DataStorageKey.Create(new UpperFoldedKeyDsk("ALICE")); // Same key once folded.
        var result = await partitionedStorage.CreateAsync(secondId, new TestDso("second"), [secondKey], [], Expiration.NoExpiration, [], _ct);

        result.ShouldBe(CreateResult.KeyConflict);
    }

    [Fact]
    public async Task unmarked_keys_differing_only_by_case_do_not_conflict()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var firstId = UuidV7.New();
        var firstKey = DataStorageKey.Create(new UnmarkedKeyDsk("Alice"));
        (await partitionedStorage.CreateAsync(firstId, new TestDso("first"), [firstKey], [], Expiration.NoExpiration, [], _ct))
            .ShouldBe(CreateResult.Success);

        var secondId = UuidV7.New();
        var secondKey = DataStorageKey.Create(new UnmarkedKeyDsk("ALICE")); // Different key: casing kept raw.
        var result = await partitionedStorage.CreateAsync(secondId, new TestDso("second"), [secondKey], [], Expiration.NoExpiration, [], _ct);

        result.ShouldBe(CreateResult.Success);
    }

    // --- Bulk read-by-key (TryReadManyAsync by alternate key) ---

    [Fact]
    public async Task try_read_many_by_upper_folded_case_insensitive_keys_finds_all_regardless_of_lookup_casing()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var id1 = UuidV7.New();
        var id2 = UuidV7.New();
        var writeKey1 = DataStorageKey.Create(new UpperFoldedKeyDsk("MiXeD-Case"));
        var writeKey2 = DataStorageKey.Create(new UpperFoldedKeyDsk("Other-Key"));
        (await partitionedStorage.CreateAsync(id1, new TestDso("first"), [writeKey1], [], Expiration.NoExpiration, [], _ct))
            .ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(id2, new TestDso("second"), [writeKey2], [], Expiration.NoExpiration, [], _ct))
            .ShouldBe(CreateResult.Success);

        // Look up with different casing for each key than was written.
        var lookupKeys = new HashSet<DataStorageKey>
        {
            DataStorageKey.Create(new UpperFoldedKeyDsk("mixed-case")),
            DataStorageKey.Create(new UpperFoldedKeyDsk("OTHER-KEY")),
        };

        var results = await partitionedStorage.TryReadManyAsync(_entityType, lookupKeys, 100, _ct);

        results.Count.ShouldBe(2);
        results.Values.Select(r => r.Id).ShouldBe([id1.Value, id2.Value], ignoreOrder: true);
    }

    [Fact]
    public async Task try_read_many_by_unmarked_keys_with_different_casing_does_not_find_them()
    {
        await using var fixture = await CreateProviderAsync();
        var partitionedStorage = fixture.PartitionedStorage;

        var id1 = UuidV7.New();
        var id2 = UuidV7.New();
        var writeKey1 = DataStorageKey.Create(new UnmarkedKeyDsk("MiXeD-Case"));
        var writeKey2 = DataStorageKey.Create(new UnmarkedKeyDsk("Other-Key"));
        (await partitionedStorage.CreateAsync(id1, new TestDso("first"), [writeKey1], [], Expiration.NoExpiration, [], _ct))
            .ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(id2, new TestDso("second"), [writeKey2], [], Expiration.NoExpiration, [], _ct))
            .ShouldBe(CreateResult.Success);

        // Same-casing lookups find both; different-casing lookups find neither.
        var sameCasingResults = await partitionedStorage.TryReadManyAsync(_entityType, new HashSet<DataStorageKey>
        {
            DataStorageKey.Create(new UnmarkedKeyDsk("MiXeD-Case")),
            DataStorageKey.Create(new UnmarkedKeyDsk("Other-Key")),
        }, 100, _ct);
        sameCasingResults.Count.ShouldBe(2);

        var differentCasingResults = await partitionedStorage.TryReadManyAsync(_entityType, new HashSet<DataStorageKey>
        {
            DataStorageKey.Create(new UnmarkedKeyDsk("mixed-case")),
            DataStorageKey.Create(new UnmarkedKeyDsk("OTHER-KEY")),
        }, 100, _ct);
        differentCasingResults.Count.ShouldBe(0);
    }
}
