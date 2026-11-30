// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.ApiResources;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Stores.Storage.ApiResources;
using Microsoft.Extensions.DependencyInjection;
using SortDirection = Duende.IdentityServer.Models.SortDirection;

namespace Duende.IdentityServer.IntegrationTests.Admin.ApiResources;

/// <summary>
/// API resources carry <c>Created</c>/<c>LastUpdated</c> (decisions 5-7 of the admin-query-created-last-updated
/// plan): sortable and filterable by <see cref="ApiResourceSortField.Created"/>/<see cref="ApiResourceSortField.LastUpdated"/>
/// and <c>created_at</c>/<c>last_updated_at</c>, ties broken by entity id, exposed on
/// <see cref="ApiResourceListItem"/> and <see cref="ApiResourceConfiguration"/>.
/// </summary>
/// <remarks>
/// This class writes one row directly through the API resource repository (internal; bypassing
/// <see cref="IApiResourceAdmin"/> and its validation pipeline) to stand in for a resource saved by an
/// earlier server version, before the times were exposed: see
/// <see cref="Row_written_directly_through_the_repository_is_found_and_carries_its_stored_times"/>.
/// </remarks>
public sealed class ApiResourceTimestampQueryTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private ServiceProvider? _provider;
    private IServiceScope? _scope;

    private IApiResourceAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IApiResourceAdmin>();
    private IApiScopeAdmin ScopeAdmin => _scope!.ServiceProvider.GetRequiredService<IApiScopeAdmin>();
    private ApiResourceRepository Repository => _scope!.ServiceProvider.GetRequiredService<ApiResourceRepository>();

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

    private async Task<ApiResourceId> CreateAsync(string name, bool enabled = true, List<string>? scopes = null)
    {
        var result = await Admin.CreateAsync(new CreateApiResource { Name = name, Enabled = enabled, Scopes = scopes ?? [] }, _ct);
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
            Sort = ApiResourceSortField.Created,
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var ascSecond = await Admin.QueryAsync(new()
        {
            Sort = ApiResourceSortField.Created,
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(ascFirst.ResultsToken), 2)
        }, _ct);

        ascFirst.Results.Select(r => r.Id).ShouldBe([r1, r2]);
        ascSecond.Results.Select(r => r.Id).ShouldBe([r3]);

        var descFirst = await Admin.QueryAsync(new()
        {
            Sort = SortBy.Field(ApiResourceSortField.Created, SortDirection.Descending),
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var descSecond = await Admin.QueryAsync(new()
        {
            Sort = SortBy.Field(ApiResourceSortField.Created, SortDirection.Descending),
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

        var asc = await Admin.QueryAsync(new() { Sort = ApiResourceSortField.LastUpdated }, _ct);
        var desc = await Admin.QueryAsync(new() { Sort = SortBy.Field(ApiResourceSortField.LastUpdated, SortDirection.Descending) }, _ct);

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

        var asc = await Admin.QueryAsync(new() { Sort = ApiResourceSortField.Created }, _ct);
        var desc = await Admin.QueryAsync(new() { Sort = SortBy.Field(ApiResourceSortField.Created, SortDirection.Descending) }, _ct);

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
    public async Task Adding_a_secret_moves_last_updated_because_the_row_is_saved()
    {
        var t0 = _time.GetUtcNow();
        var id = await CreateAsync("r1");

        _time.Advance(TimeSpan.FromMinutes(1));
        var secretResult = await Admin.CreateSecretAsync(id, new CreateApiResourceSecret { PlaintextValue = "secret" }, _ct);
        secretResult.IsSuccess.ShouldBeTrue($"Create secret failed: {string.Join("; ", secretResult.Errors?.Select(e => e.Message) ?? [])}");

        var get = await Admin.GetAsync(id, _ct);
        get.Item!.Created.ShouldBe(t0);
        get.Item!.LastUpdated.ShouldBe(t0 + TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Deleting_a_secret_moves_last_updated_because_the_row_is_saved()
    {
        var t0 = _time.GetUtcNow();
        var id = await CreateAsync("r1");

        var secretResult = await Admin.CreateSecretAsync(id, new CreateApiResourceSecret { PlaintextValue = "secret" }, _ct);
        secretResult.IsSuccess.ShouldBeTrue();

        _time.Advance(TimeSpan.FromMinutes(1));
        var deleteResult = await Admin.DeleteSecretAsync(id, secretResult.Id!, _ct);
        deleteResult.IsSuccess.ShouldBeTrue($"Delete secret failed: {string.Join("; ", deleteResult.Errors?.Select(e => e.Message) ?? [])}");

        var get = await Admin.GetAsync(id, _ct);
        get.Item!.Created.ShouldBe(t0);
        get.Item!.LastUpdated.ShouldBe(t0 + TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task A_scope_link_change_through_update_moves_last_updated_because_the_row_is_saved_in_the_same_batch()
    {
        // ApiResourceRepository.UpdateAsync writes the resource's own UpdateOperation in the same batch
        // as the scope link/unlink operations, so a scope-only change still saves the parent row.
        await ScopeAdmin.CreateAsync(new Duende.IdentityServer.Admin.ApiScopes.CreateApiScope { Name = "scope1" }, _ct);

        var t0 = _time.GetUtcNow();
        var id = await CreateAsync("r1");

        _time.Advance(TimeSpan.FromMinutes(1));
        var current = await Admin.GetAsync(id, _ct);
        var update = current.Item!.ToUpdate();
        update.Scopes = ["scope1"];
        (await Admin.UpdateAsync(id, update, current.Version!, _ct)).IsSuccess.ShouldBeTrue();

        var get = await Admin.GetAsync(id, _ct);
        get.Item!.Created.ShouldBe(t0);
        get.Item!.LastUpdated.ShouldBe(t0 + TimeSpan.FromMinutes(1));
        get.Item!.Scopes.ShouldBe(["scope1"]);
    }

    [Fact]
    public async Task Attribute_sort_on_created_at_gives_the_same_order_as_the_typed_sort()
    {
        var r1 = await CreateAsync("r1");
        _time.Advance(TimeSpan.FromMinutes(1));
        var r2 = await CreateAsync("r2");

        var typed = await Admin.QueryAsync(new() { Sort = ApiResourceSortField.Created }, _ct);
        var attribute = await Admin.QueryAsync(new() { Sort = SortBy.Attribute(AttributeCode.Create("created_at")) }, _ct);

        typed.Results.Select(r => r.Id).ShouldBe([r1, r2]);
        attribute.Results.Select(r => r.Id).ShouldBe([r1, r2]);
    }

    [Fact]
    public async Task Row_written_directly_through_the_repository_is_found_and_carries_its_stored_times()
    {
        var t0 = _time.GetUtcNow();
        var id = Duende.Storage.UuidV7.New();
        var dso = new ApiResourceDso.V1
        {
            Id = id.Value,
            Name = "legacy-resource",
            Enabled = true,
            ShowInDiscoveryDocument = true,
            RequireResourceIndicator = false,
            UserClaims = [],
            AllowedAccessTokenSigningAlgorithms = [],
            ApiSecrets = []
        };

        var outcome = await Repository.CreateAsync(id, dso, [], _ct);
        outcome.Kind.ShouldBe(ApiResourceBatchOutcomeKind.Success);

        var found = await Admin.GetByNameAsync("legacy-resource", _ct);
        found.Found.ShouldBeTrue();
        found.Item!.Created.ShouldBe(t0);
        found.Item!.LastUpdated.ShouldBe(t0);

        var queried = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("created_at eq \"" + t0.ToString("O") + "\"") }, _ct);
        queried.Results.Select(r => r.Name).ShouldContain("legacy-resource");
    }
}
