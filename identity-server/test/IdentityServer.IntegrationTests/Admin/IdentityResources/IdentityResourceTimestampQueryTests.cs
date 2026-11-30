// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.IdentityResources;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Stores.Storage.IdentityResources;
using Microsoft.Extensions.DependencyInjection;
using SortDirection = Duende.IdentityServer.Models.SortDirection;

namespace Duende.IdentityServer.IntegrationTests.Admin.IdentityResources;

/// <summary>
/// Identity resources carry <c>Created</c>/<c>LastUpdated</c> (decisions 5-7 of the
/// admin-query-created-last-updated plan): sortable and filterable by
/// <see cref="IdentityResourceSortField.Created"/>/<see cref="IdentityResourceSortField.LastUpdated"/> and
/// <c>created_at</c>/<c>last_updated_at</c>, ties broken by entity id, exposed on
/// <see cref="IdentityResourceListItem"/> and <see cref="IdentityResourceConfiguration"/>.
/// </summary>
/// <remarks>
/// This class writes one row directly through the identity resource repository (internal; bypassing
/// <see cref="IIdentityResourceAdmin"/> and its validation pipeline) to stand in for a resource saved by
/// an earlier server version, before the times were exposed: see
/// <see cref="Row_written_directly_through_the_repository_is_found_and_carries_its_stored_times"/>.
/// An identity resource has no links of its own (nothing a resource's own <c>UpdateAsync</c> changes besides
/// its own row), so there is no separate "a link change moves last_updated" test here; the row is always
/// rewritten on update, which the unchanged-values test already covers.
/// </remarks>
public sealed class IdentityResourceTimestampQueryTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private ServiceProvider? _provider;
    private IServiceScope? _scope;

    private IIdentityResourceAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IIdentityResourceAdmin>();
    private IdentityResourceRepository Repository => _scope!.ServiceProvider.GetRequiredService<IdentityResourceRepository>();

    public async ValueTask InitializeAsync()
    {
        _provider = await StorageTestFixture.CreateProviderAsync(
            _ => { },
            _ct,
            _time);
        _scope = _provider.CreateScope();
    }

    public async ValueTask DisposeAsync()
    {
        _scope?.Dispose();
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
    }

    private async Task<IdentityResourceId> CreateAsync(string name, bool enabled = true)
    {
        var result = await Admin.CreateAsync(new CreateIdentityResource { Name = name, Enabled = enabled }, _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed: {string.Join("; ", result.Errors?.Select(e => e.Message) ?? [])}");
        return result.Id!;
    }

    [Fact]
    public async Task Query_sorted_by_created_ascending_and_descending_pages_stably()
    {
        var r1 = await CreateAsync("r1");
        _time.Advance(TimeSpan.FromMinutes(1));
        var r2 = await CreateAsync("r2");
        _time.Advance(TimeSpan.FromMinutes(1));
        var r3 = await CreateAsync("r3");

        var ascFirst = await Admin.QueryAsync(new()
        {
            Sort = IdentityResourceSortField.Created,
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var ascSecond = await Admin.QueryAsync(new()
        {
            Sort = IdentityResourceSortField.Created,
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(ascFirst.ResultsToken), 2)
        }, _ct);

        ascFirst.Results.Select(r => r.Id).ShouldBe([r1, r2]);
        ascSecond.Results.Select(r => r.Id).ShouldBe([r3]);

        var descFirst = await Admin.QueryAsync(new()
        {
            Sort = SortBy.Field(IdentityResourceSortField.Created, SortDirection.Descending),
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var descSecond = await Admin.QueryAsync(new()
        {
            Sort = SortBy.Field(IdentityResourceSortField.Created, SortDirection.Descending),
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(descFirst.ResultsToken), 2)
        }, _ct);

        descFirst.Results.Select(r => r.Id).ShouldBe([r3, r2]);
        descSecond.Results.Select(r => r.Id).ShouldBe([r1]);
    }

    [Fact]
    public async Task Query_sorted_by_last_updated_after_update_moves_the_updated_entity()
    {
        var r1 = await CreateAsync("r1");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CreateAsync("r2");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CreateAsync("r3");

        _time.Advance(TimeSpan.FromMinutes(3));
        var current = await Admin.GetAsync(r1, _ct);
        (await Admin.UpdateAsync(r1, current.Item!.ToUpdate(), current.Version!, _ct)).IsSuccess.ShouldBeTrue();

        var asc = await Admin.QueryAsync(new() { Sort = IdentityResourceSortField.LastUpdated }, _ct);
        var desc = await Admin.QueryAsync(new() { Sort = SortBy.Field(IdentityResourceSortField.LastUpdated, SortDirection.Descending) }, _ct);

        asc.Results.Last().Id.ShouldBe(r1);
        desc.Results.First().Id.ShouldBe(r1);
    }

    [Fact]
    public async Task Tie_in_created_pages_without_duplicates_or_gaps_in_both_directions()
    {
        // Same instant for both, so the tie is broken by entity id ascending.
        var a = await CreateAsync("a");
        var b = await CreateAsync("b");
        var orderedById = new[] { a, b }.OrderBy(id => id.Value).ToList();

        var asc = await Admin.QueryAsync(new() { Sort = IdentityResourceSortField.Created }, _ct);
        var desc = await Admin.QueryAsync(new() { Sort = SortBy.Field(IdentityResourceSortField.Created, SortDirection.Descending) }, _ct);

        asc.Results.Select(r => r.Id).ShouldBe(orderedById);
        // Ties break by entity id ascending in both directions (the ORDER BY always ends `entity_id ASC`),
        // so the descending sort doesn't reverse the tied ids.
        desc.Results.Select(r => r.Id).ShouldBe(orderedById);
    }

    [Fact]
    public async Task Expression_on_last_updated_at_returns_exactly_the_matching_resources()
    {
        await CreateAsync("r1");
        _time.Advance(TimeSpan.FromSeconds(90));
        await CreateAsync("r2");

        var cutoff = _time.GetUtcNow().AddSeconds(-45).ToString("O");
        var result = await Admin.QueryAsync(new() { Filter = SearchExpression.Create($"last_updated_at gt \"{cutoff}\"") }, _ct);

        result.Results.Select(r => r.Name).ShouldBe(["r2"]);
    }

    [Fact]
    public async Task Expression_on_created_at_combined_with_a_built_in_field_returns_exactly_the_matching_resources()
    {
        await CreateAsync("r1");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CreateAsync("r2", enabled: false);

        var cutoff = _time.GetUtcNow().AddSeconds(-30).ToString("O");
        var result = await Admin.QueryAsync(new()
        {
            Filter = SearchExpression.Create($"created_at gt \"{cutoff}\" and enabled eq true")
        }, _ct);

        result.Results.ShouldBeEmpty();
    }

    [Fact]
    public async Task Get_and_list_items_return_created_and_last_updated()
    {
        var t0 = _time.GetUtcNow();
        var id = await CreateAsync("r1");

        var get = await Admin.GetAsync(id, _ct);
        get.Item!.Created.ShouldBe(t0);
        get.Item!.LastUpdated.ShouldBe(t0);

        var byName = await Admin.GetByNameAsync("r1", _ct);
        byName.Item!.Created.ShouldBe(t0);
        byName.Item!.LastUpdated.ShouldBe(t0);

        var listed = await Admin.QueryAsync(new(), _ct);
        var item = listed.Results.Single(r => r.Name == "r1");
        item.Created.ShouldBe(t0);
        item.LastUpdated.ShouldBe(t0);

        _time.Advance(TimeSpan.FromMinutes(1));
        var current = await Admin.GetAsync(id, _ct);
        (await Admin.UpdateAsync(id, current.Item!.ToUpdate(), current.Version!, _ct)).IsSuccess.ShouldBeTrue();

        var afterUpdate = await Admin.GetAsync(id, _ct);
        afterUpdate.Item!.Created.ShouldBe(t0);
        afterUpdate.Item!.LastUpdated.ShouldBe(t0 + TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Attribute_sort_on_created_at_gives_the_same_order_as_the_typed_sort()
    {
        var r1 = await CreateAsync("r1");
        _time.Advance(TimeSpan.FromMinutes(1));
        var r2 = await CreateAsync("r2");

        var typed = await Admin.QueryAsync(new() { Sort = IdentityResourceSortField.Created }, _ct);
        var attribute = await Admin.QueryAsync(new() { Sort = SortBy.Attribute(AttributeCode.Create("created_at")) }, _ct);

        typed.Results.Select(r => r.Id).ShouldBe([r1, r2]);
        attribute.Results.Select(r => r.Id).ShouldBe([r1, r2]);
    }

    [Fact]
    public async Task Row_written_directly_through_the_repository_is_found_and_carries_its_stored_times()
    {
        var t0 = _time.GetUtcNow();
        var id = Duende.Storage.UuidV7.New();
        var dso = new IdentityResourceDso.V1
        {
            Id = id.Value,
            Name = "legacy-identity-resource",
            Enabled = true,
            ShowInDiscoveryDocument = true,
            Required = false,
            Emphasize = false,
            UserClaims = []
        };

        var outcome = await Repository.CreateAsync(id, dso, _ct);
        outcome.Kind.ShouldBe(ScopeNameBatchOutcomeKind.Success);

        var found = await Admin.GetByNameAsync("legacy-identity-resource", _ct);
        found.Found.ShouldBeTrue();
        found.Item!.Created.ShouldBe(t0);
        found.Item!.LastUpdated.ShouldBe(t0);

        var queried = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("created_at eq \"" + t0.ToString("O") + "\"") }, _ct);
        queried.Results.Select(r => r.Name).ShouldContain("legacy-identity-resource");
    }
}
