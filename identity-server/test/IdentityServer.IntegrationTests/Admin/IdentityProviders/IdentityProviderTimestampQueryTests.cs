// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.IdentityProviders;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Stores.Storage.IdentityProviders;
using Microsoft.Extensions.DependencyInjection;
using SortDirection = Duende.IdentityServer.Models.SortDirection;

namespace Duende.IdentityServer.IntegrationTests.Admin.IdentityProviders;

/// <summary>
/// Identity providers carry <c>Created</c>/<c>LastUpdated</c> (decisions 5-7 of the
/// admin-query-created-last-updated plan): sortable and filterable by
/// <see cref="IdentityProviderSortField.Created"/>/<see cref="IdentityProviderSortField.LastUpdated"/> and
/// <c>created_at</c>/<c>last_updated_at</c>, in both <c>QueryAsync</c> overloads, ties broken by entity id,
/// exposed on <see cref="IdentityProviderListItem"/> and <see cref="IdentityProviderConfiguration"/>.
/// </summary>
/// <remarks>
/// This class writes one row directly through the identity provider repository (internal; bypassing
/// <see cref="IIdentityProviderAdmin"/> and its validation pipeline) to stand in for a provider
/// saved by an earlier server version, before the times were exposed: see
/// <see cref="Row_written_directly_through_the_repository_is_found_and_carries_its_stored_times"/>.
/// </remarks>
public sealed class IdentityProviderTimestampQueryTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private ServiceProvider? _provider;
    private IServiceScope? _scope;

    private IIdentityProviderAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IIdentityProviderAdmin>();
    private IdentityProviderRepository Repository => _scope!.ServiceProvider.GetRequiredService<IdentityProviderRepository>();

    public async ValueTask InitializeAsync()
    {
        _provider = await StorageTestFixture.CreateProviderAsync(
            builder => builder.AddIdentityProviderConfigurationValidator<NopIdentityProviderConfigurationValidator>(),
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

    private async Task<IdentityProviderId> CreateAsync(string scheme, bool enabled = true)
    {
        var result = await Admin.CreateAsync(new CreateIdentityProvider { Scheme = scheme, Type = "oidc", Enabled = enabled }, _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed: {string.Join("; ", result.Errors?.Select(e => e.Message) ?? [])}");
        return result.Id!;
    }

    [Fact]
    public async Task Query_sorted_by_created_ascending_and_descending_pages_stably()
    {
        var p1 = await CreateAsync("p1");
        _time.Advance(TimeSpan.FromMinutes(1));
        var p2 = await CreateAsync("p2");
        _time.Advance(TimeSpan.FromMinutes(1));
        var p3 = await CreateAsync("p3");

        var ascFirst = await Admin.QueryAsync(new()
        {
            Sort = IdentityProviderSortField.Created,
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var ascSecond = await Admin.QueryAsync(new()
        {
            Sort = IdentityProviderSortField.Created,
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(ascFirst.ResultsToken), 2)
        }, _ct);

        ascFirst.Results.Select(p => p.Id).ShouldBe([p1, p2]);
        ascSecond.Results.Select(p => p.Id).ShouldBe([p3]);

        var descFirst = await Admin.QueryAsync(new()
        {
            Sort = SortBy.Field(IdentityProviderSortField.Created, SortDirection.Descending),
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var descSecond = await Admin.QueryAsync(new()
        {
            Sort = SortBy.Field(IdentityProviderSortField.Created, SortDirection.Descending),
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(descFirst.ResultsToken), 2)
        }, _ct);

        descFirst.Results.Select(p => p.Id).ShouldBe([p3, p2]);
        descSecond.Results.Select(p => p.Id).ShouldBe([p1]);
    }

    [Fact]
    public async Task Query_sorted_by_last_updated_after_update_moves_the_updated_entity()
    {
        var p1 = await CreateAsync("p1");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CreateAsync("p2");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CreateAsync("p3");

        _time.Advance(TimeSpan.FromMinutes(3));
        var current = await Admin.GetAsync(p1, _ct);
        (await Admin.UpdateAsync(p1, current.Item!.ToUpdate(), current.Version!, _ct)).IsSuccess.ShouldBeTrue();

        var asc = await Admin.QueryAsync(new() { Sort = IdentityProviderSortField.LastUpdated }, _ct);
        var desc = await Admin.QueryAsync(new() { Sort = SortBy.Field(IdentityProviderSortField.LastUpdated, SortDirection.Descending) }, _ct);

        asc.Results.Last().Id.ShouldBe(p1);
        desc.Results.First().Id.ShouldBe(p1);
    }

    [Fact]
    public async Task Tie_in_created_pages_without_duplicates_or_gaps_in_both_directions()
    {
        var a = await CreateAsync("a");
        var b = await CreateAsync("b");
        var orderedById = new[] { a, b }.OrderBy(id => id.Value).ToList();

        var asc = await Admin.QueryAsync(new() { Sort = IdentityProviderSortField.Created }, _ct);
        var desc = await Admin.QueryAsync(new() { Sort = SortBy.Field(IdentityProviderSortField.Created, SortDirection.Descending) }, _ct);

        asc.Results.Select(p => p.Id).ShouldBe(orderedById);
        // Ties break by entity id ascending in both directions (the ORDER BY always ends `entity_id ASC`),
        // so the descending sort doesn't reverse the tied ids.
        desc.Results.Select(p => p.Id).ShouldBe(orderedById);
    }

    [Fact]
    public async Task Expression_on_last_updated_at_returns_exactly_the_matching_providers()
    {
        await CreateAsync("p1");
        _time.Advance(TimeSpan.FromSeconds(90));
        await CreateAsync("p2");

        var cutoff = _time.GetUtcNow().AddSeconds(-45).ToString("O");
        var result = await Admin.QueryAsync(new() { Filter = SearchExpression.Create($"last_updated_at gt \"{cutoff}\"") }, _ct);

        result.Results.Select(p => p.Scheme).ShouldBe(["p2"]);
    }

    [Fact]
    public async Task Expression_on_created_at_combined_with_a_built_in_field_returns_exactly_the_matching_providers()
    {
        await CreateAsync("p1");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CreateAsync("p2", enabled: false);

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
        var id = await CreateAsync("p1");

        var get = await Admin.GetAsync(id, _ct);
        get.Item!.Created.ShouldBe(t0);
        get.Item!.LastUpdated.ShouldBe(t0);

        var byScheme = await Admin.GetBySchemeAsync("p1", _ct);
        byScheme.Item!.Created.ShouldBe(t0);
        byScheme.Item!.LastUpdated.ShouldBe(t0);

        var listed = await Admin.QueryAsync(new(), _ct);
        var item = listed.Results.Single(p => p.Scheme == "p1");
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
        var p1 = await CreateAsync("p1");
        _time.Advance(TimeSpan.FromMinutes(1));
        var p2 = await CreateAsync("p2");

        var typed = await Admin.QueryAsync(new() { Sort = IdentityProviderSortField.Created }, _ct);
        var attribute = await Admin.QueryAsync(new() { Sort = SortBy.Attribute(AttributeCode.Create("created_at")) }, _ct);

        typed.Results.Select(p => p.Id).ShouldBe([p1, p2]);
        attribute.Results.Select(p => p.Id).ShouldBe([p1, p2]);
    }

    [Fact]
    public async Task Created_at_and_last_updated_at_work_in_the_schema_scoped_query_overload()
    {
        var p1 = await CreateAsync("p1");
        _time.Advance(TimeSpan.FromMinutes(1));
        var p2 = await CreateAsync("p2");

        var result = await Admin.QueryAsync(SchemaId.OidcIdentityProvider, new() { Sort = IdentityProviderSortField.Created }, _ct);

        result.Results.Select(p => p.Id).ShouldBe([p1, p2]);

        var cutoff = _time.GetUtcNow().AddSeconds(-30).ToString("O");
        var filtered = await Admin.QueryAsync(
            SchemaId.OidcIdentityProvider,
            new() { Filter = SearchExpression.Create($"created_at gt \"{cutoff}\"") },
            _ct);

        filtered.Results.Select(p => p.Scheme).ShouldBe(["p2"]);
    }

    [Fact]
    public async Task Row_written_directly_through_the_repository_is_found_and_carries_its_stored_times()
    {
        var t0 = _time.GetUtcNow();
        var id = Duende.Storage.UuidV7.New();
        var dso = new IdentityProviderDso.V1
        {
            Id = id.Value,
            Scheme = "legacy-provider",
            Enabled = true,
            Type = "oidc"
        };

        var outcome = await Repository.CreateAsync(id, dso, _ct);
        outcome.Kind.ShouldBe(IdentityProviderBatchOutcomeKind.Success);

        var found = await Admin.GetBySchemeAsync("legacy-provider", _ct);
        found.Found.ShouldBeTrue();
        found.Item!.Created.ShouldBe(t0);
        found.Item!.LastUpdated.ShouldBe(t0);

        var queried = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("created_at eq \"" + t0.ToString("O") + "\"") }, _ct);
        queried.Results.Select(p => p.Scheme).ShouldContain("legacy-provider");
    }
}
