// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.Storage.Internal;
using Duende.Storage.Schema;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using SortDirection = Duende.IdentityServer.Models.SortDirection;

namespace Duende.Spaces;

/// <summary>
/// Spaces carry <c>Created</c>/<c>LastUpdated</c> (decisions 5-7 of the admin-query-created-last-updated
/// plan): sortable and filterable by <see cref="SpaceSortField.Created"/>/<see cref="SpaceSortField.LastUpdated"/>
/// and <c>created_at</c>/<c>last_updated_at</c>, ties broken by entity id, exposed on <see cref="SpaceListItem"/>
/// and <see cref="SpaceConfiguration"/>.
/// </summary>
public sealed class SpaceTimestampQueryTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private ServiceProvider _services = null!;
    private ISpaceAdmin _admin = null!;

    public async ValueTask InitializeAsync()
    {
        var sc = new ServiceCollection();
        sc.AddLogging();

        // Register FakeTimeProvider before storage registration so TryAddSingleton won't overwrite it.
        sc.AddSingleton<TimeProvider>(_time);

        sc.AddIdentityServerBuilder().AddSpaces(_ => { });
        TestSpacesLicense.RegisterEntitled(sc);
        sc.AddStorageInternal(b => b.AddSqliteInMemory());
        _services = sc.BuildServiceProvider();

        var storageInstanceSchema = _services.GetRequiredService<IStorageInstanceSchema>();
        await storageInstanceSchema.MigrateAsync(_ct);

        _admin = _services.GetRequiredService<ISpaceAdmin>();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    private async Task<SpaceId> CreateAsync(string name, string origin)
    {
        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = name,
                MatchPatterns = [new SpaceMatchPattern { Origin = origin }]
            },
            _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed: {string.Join("; ", result.Errors?.Select(e => e.Message) ?? [])}");
        return result.Id!;
    }

    [Fact]
    public async Task Query_sorted_by_created_ascending_and_descending_pages_stably()
    {
        var s1 = await CreateAsync("s1", "https://s1.example.com");
        _time.Advance(TimeSpan.FromSeconds(10));
        var s2 = await CreateAsync("s2", "https://s2.example.com");
        _time.Advance(TimeSpan.FromSeconds(10));
        var s3 = await CreateAsync("s3", "https://s3.example.com");

        var ascFirst = await _admin.QueryAsync(new()
        {
            Sort = SpaceSortField.Created,
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var ascSecond = await _admin.QueryAsync(new()
        {
            Sort = SpaceSortField.Created,
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(ascFirst.ResultsToken), 2)
        }, _ct);

        ascFirst.Results.Select(s => s.Id).ShouldBe([s1, s2]);
        ascSecond.Results.Select(s => s.Id).ShouldBe([s3]);

        var descFirst = await _admin.QueryAsync(new()
        {
            Sort = SortBy.Field(SpaceSortField.Created, SortDirection.Descending),
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var descSecond = await _admin.QueryAsync(new()
        {
            Sort = SortBy.Field(SpaceSortField.Created, SortDirection.Descending),
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(descFirst.ResultsToken), 2)
        }, _ct);

        descFirst.Results.Select(s => s.Id).ShouldBe([s3, s2]);
        descSecond.Results.Select(s => s.Id).ShouldBe([s1]);
    }

    [Fact]
    public async Task Query_sorted_by_last_updated_after_update_moves_the_updated_entity()
    {
        var s1 = await CreateAsync("s1", "https://s1.example.com");
        _time.Advance(TimeSpan.FromSeconds(10));
        await CreateAsync("s2", "https://s2.example.com");
        _time.Advance(TimeSpan.FromSeconds(10));
        await CreateAsync("s3", "https://s3.example.com");

        _time.Advance(TimeSpan.FromSeconds(30));
        var current = await _admin.GetAsync(s1, _ct);
        (await _admin.UpdateAsync(s1, current.Item!.ToUpdate(), current.Version!, _ct)).IsSuccess.ShouldBeTrue();

        var asc = await _admin.QueryAsync(new() { Sort = SpaceSortField.LastUpdated }, _ct);
        var desc = await _admin.QueryAsync(new() { Sort = SortBy.Field(SpaceSortField.LastUpdated, SortDirection.Descending) }, _ct);

        asc.Results.Last().Id.ShouldBe(s1);
        desc.Results.First().Id.ShouldBe(s1);
    }

    [Fact]
    public async Task Tie_in_created_pages_without_duplicates_or_gaps_in_both_directions()
    {
        // Same instant for both, so the tie is broken by entity id ascending.
        var a = await CreateAsync("a", "https://a.example.com");
        var b = await CreateAsync("b", "https://b.example.com");
        var orderedById = new[] { a, b }.OrderBy(id => id.Value).ToList();

        var asc = await _admin.QueryAsync(new() { Sort = SpaceSortField.Created }, _ct);
        var desc = await _admin.QueryAsync(new() { Sort = SortBy.Field(SpaceSortField.Created, SortDirection.Descending) }, _ct);

        asc.Results.Select(s => s.Id).ShouldBe(orderedById);
        // Ties break by entity id ascending in both directions (the ORDER BY always ends `entity_id ASC`),
        // so the descending sort doesn't reverse the tied ids.
        desc.Results.Select(s => s.Id).ShouldBe(orderedById);
    }

    [Fact]
    public async Task Expression_on_last_updated_at_returns_exactly_the_matching_spaces()
    {
        await CreateAsync("s1", "https://s1.example.com");
        _time.Advance(TimeSpan.FromSeconds(90));
        await CreateAsync("s2", "https://s2.example.com");

        var cutoff = _time.GetUtcNow().AddSeconds(-45).ToString("O");
        var result = await _admin.QueryAsync(new() { Filter = SearchExpression.Create($"last_updated_at gt \"{cutoff}\"") }, _ct);

        result.Results.Select(s => s.Name).ShouldBe(["s2"]);
    }

    [Fact]
    public async Task Expression_on_created_at_combined_with_is_deleted_returns_exactly_the_matching_spaces()
    {
        var s1 = await CreateAsync("s1", "https://s1.example.com");
        _time.Advance(TimeSpan.FromSeconds(10));
        await CreateAsync("s2", "https://s2.example.com");

        (await _admin.DeleteAsync(s1, _ct)).IsSuccess.ShouldBeTrue();

        var cutoff = _time.GetUtcNow().AddSeconds(-20).ToString("O");
        var result = await _admin.QueryAsync(new()
        {
            Filter = SearchExpression.Create($"created_at gt \"{cutoff}\" and isDeleted eq false")
        }, _ct);

        result.Results.Select(s => s.Name).ShouldBe(["s2"]);
    }

    [Fact]
    public async Task Get_and_list_items_return_created_and_last_updated()
    {
        var t0 = _time.GetUtcNow();
        var id = await CreateAsync("s1", "https://s1.example.com");

        var get = await _admin.GetAsync(id, _ct);
        get.Item!.Created.ShouldBe(t0);
        get.Item!.LastUpdated.ShouldBe(t0);

        var listed = await _admin.QueryAsync(new(), _ct);
        var item = listed.Results.Single(s => s.Id == id);
        item.Created.ShouldBe(t0);
        item.LastUpdated.ShouldBe(t0);

        _time.Advance(TimeSpan.FromSeconds(10));
        var current = await _admin.GetAsync(id, _ct);
        (await _admin.UpdateAsync(id, current.Item!.ToUpdate(), current.Version!, _ct)).IsSuccess.ShouldBeTrue();

        var afterUpdate = await _admin.GetAsync(id, _ct);
        afterUpdate.Item!.Created.ShouldBe(t0);
        afterUpdate.Item!.LastUpdated.ShouldBe(t0 + TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Unchanged_update_moves_last_updated_and_keeps_created()
    {
        var t0 = _time.GetUtcNow();
        var id = await CreateAsync("s1", "https://s1.example.com");

        _time.Advance(TimeSpan.FromSeconds(10));
        var current = await _admin.GetAsync(id, _ct);
        var update = current.Item!.ToUpdate();
        (await _admin.UpdateAsync(id, update, current.Version!, _ct)).IsSuccess.ShouldBeTrue();

        var after = await _admin.GetAsync(id, _ct);
        after.Item!.Created.ShouldBe(t0);
        after.Item!.LastUpdated.ShouldBe(t0 + TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Logical_delete_and_undelete_move_last_updated()
    {
        var t0 = _time.GetUtcNow();
        var id = await CreateAsync("s1", "https://s1.example.com");

        _time.Advance(TimeSpan.FromSeconds(10));
        (await _admin.DeleteAsync(id, _ct)).IsSuccess.ShouldBeTrue();

        var afterDelete = await _admin.GetAsync(id, _ct);
        afterDelete.Item!.Created.ShouldBe(t0);
        afterDelete.Item!.LastUpdated.ShouldBe(t0 + TimeSpan.FromSeconds(10));
        afterDelete.Item!.IsDeleted.ShouldBeTrue();

        _time.Advance(TimeSpan.FromSeconds(10));
        (await _admin.UndeleteAsync(id, _ct)).IsSuccess.ShouldBeTrue();

        var afterUndelete = await _admin.GetAsync(id, _ct);
        afterUndelete.Item!.Created.ShouldBe(t0);
        afterUndelete.Item!.LastUpdated.ShouldBe(t0 + TimeSpan.FromSeconds(20));
        afterUndelete.Item!.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Attribute_sort_on_created_at_gives_the_same_order_as_the_typed_sort()
    {
        var s1 = await CreateAsync("s1", "https://s1.example.com");
        _time.Advance(TimeSpan.FromSeconds(10));
        var s2 = await CreateAsync("s2", "https://s2.example.com");

        var typed = await _admin.QueryAsync(new() { Sort = SpaceSortField.Created }, _ct);
        var attribute = await _admin.QueryAsync(new() { Sort = SortBy.Attribute(AttributeCode.Create("created_at")) }, _ct);

        typed.Results.Select(s => s.Id).ShouldBe([s1, s2]);
        attribute.Results.Select(s => s.Id).ShouldBe([s1, s2]);
    }

    [Fact]
    public async Task Default_sort_stays_pool_id_ascending()
    {
        var s1 = await CreateAsync("s1", "https://s1.example.com");
        _time.Advance(TimeSpan.FromSeconds(10));
        var s2 = await CreateAsync("s2", "https://s2.example.com");

        var result = await _admin.QueryAsync(new(), _ct);

        var orderedByPoolId = result.Results.OrderBy(s => s.PoolId.Value).Select(s => s.Id).ToList();
        result.Results.Select(s => s.Id).ShouldBe(orderedByPoolId);
        result.Results.Select(s => s.Id).ShouldContain(s1);
        result.Results.Select(s => s.Id).ShouldContain(s2);
    }
}
