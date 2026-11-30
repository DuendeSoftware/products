// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.SamlServiceProviders;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Stores.Storage.SamlServiceProviders;
using Microsoft.Extensions.DependencyInjection;
using SortDirection = Duende.IdentityServer.Models.SortDirection;

namespace Duende.IdentityServer.IntegrationTests.Admin.SamlServiceProviders;

/// <summary>
/// SAML service providers carry <c>Created</c>/<c>LastUpdated</c> (decisions 5-7 of the
/// admin-query-created-last-updated plan): sortable and filterable by
/// <see cref="SamlServiceProviderSortField.Created"/>/<see cref="SamlServiceProviderSortField.LastUpdated"/> and
/// <c>created_at</c>/<c>last_updated_at</c>, ties broken by entity id, exposed on
/// <see cref="SamlServiceProviderListItem"/> and <see cref="SamlServiceProviderConfiguration"/>.
/// </summary>
/// <remarks>
/// This class writes one row directly through <see cref="SamlServiceProviderRepository"/> (internal;
/// bypassing <see cref="ISamlServiceProviderAdmin"/> and its validation pipeline) to stand in for a
/// service provider saved by an earlier server version, before the times were exposed: see
/// <see cref="Row_written_directly_through_the_repository_is_found_and_carries_its_stored_times"/>.
/// Certificates are managed inline on <see cref="ISamlServiceProviderAdmin.UpdateAsync"/> -- the whole row
/// is rewritten, exactly like the unchanged-values update -- so there is no separate "adding a
/// certificate moves last_updated" test; the unchanged-update test already covers every row rewrite.
/// </remarks>
public sealed class SamlServiceProviderTimestampQueryTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private ServiceProvider? _provider;
    private IServiceScope? _scope;

    private ISamlServiceProviderAdmin Admin => _scope!.ServiceProvider.GetRequiredService<ISamlServiceProviderAdmin>();
    private SamlServiceProviderRepository Repository => _scope!.ServiceProvider.GetRequiredService<SamlServiceProviderRepository>();

    public async ValueTask InitializeAsync()
    {
        _provider = await StorageTestFixture.CreateProviderAsync(
            builder => builder.AddSamlServiceProviderConfigurationValidator<NopSamlServiceProviderConfigurationValidator>(),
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

    private static CreateSamlServiceProvider MinimalConfig(string nameSlug, bool enabled = true) =>
        new()
        {
            EntityId = $"https://{nameSlug}.example.com",
            Enabled = enabled,
            AssertionConsumerServiceUrls =
            [
                new SamlIndexedEndpointConfiguration
                {
                    Location = $"https://{nameSlug}.example.com/acs",
                    Binding = SamlBinding.HttpPost,
                    Index = 0,
                    IsDefault = true
                }
            ]
        };

    private async Task<SamlServiceProviderId> CreateAsync(string nameSlug, bool enabled = true)
    {
        var result = await Admin.CreateAsync(MinimalConfig(nameSlug, enabled), _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed: {string.Join("; ", result.Errors?.Select(e => e.Message) ?? [])}");
        return result.Id!;
    }

    [Fact]
    public async Task Query_sorted_by_created_ascending_and_descending_pages_stably()
    {
        var sp1 = await CreateAsync("sp1");
        _time.Advance(TimeSpan.FromMinutes(1));
        var sp2 = await CreateAsync("sp2");
        _time.Advance(TimeSpan.FromMinutes(1));
        var sp3 = await CreateAsync("sp3");

        var ascFirst = await Admin.QueryAsync(new()
        {
            Sort = SamlServiceProviderSortField.Created,
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var ascSecond = await Admin.QueryAsync(new()
        {
            Sort = SamlServiceProviderSortField.Created,
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(ascFirst.ResultsToken), 2)
        }, _ct);

        ascFirst.Results.Select(r => r.Id).ShouldBe([sp1, sp2]);
        ascSecond.Results.Select(r => r.Id).ShouldBe([sp3]);

        var descFirst = await Admin.QueryAsync(new()
        {
            Sort = SortBy.Field(SamlServiceProviderSortField.Created, SortDirection.Descending),
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var descSecond = await Admin.QueryAsync(new()
        {
            Sort = SortBy.Field(SamlServiceProviderSortField.Created, SortDirection.Descending),
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(descFirst.ResultsToken), 2)
        }, _ct);

        descFirst.Results.Select(r => r.Id).ShouldBe([sp3, sp2]);
        descSecond.Results.Select(r => r.Id).ShouldBe([sp1]);
    }

    [Fact]
    public async Task Query_sorted_by_last_updated_after_update_moves_the_updated_entity()
    {
        var sp1 = await CreateAsync("sp1");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CreateAsync("sp2");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CreateAsync("sp3");

        _time.Advance(TimeSpan.FromMinutes(3));
        var current = await Admin.GetAsync(sp1, _ct);
        (await Admin.UpdateAsync(sp1, current.Item!.ToUpdate(), current.Version!, _ct)).IsSuccess.ShouldBeTrue();

        var asc = await Admin.QueryAsync(new() { Sort = SamlServiceProviderSortField.LastUpdated }, _ct);
        var desc = await Admin.QueryAsync(new() { Sort = SortBy.Field(SamlServiceProviderSortField.LastUpdated, SortDirection.Descending) }, _ct);

        asc.Results.Last().Id.ShouldBe(sp1);
        desc.Results.First().Id.ShouldBe(sp1);
    }

    [Fact]
    public async Task Tie_in_created_pages_without_duplicates_or_gaps_in_both_directions()
    {
        // Same instant for both, so the tie is broken by entity id ascending.
        var a = await CreateAsync("spa");
        var b = await CreateAsync("spb");
        var orderedById = new[] { a, b }.OrderBy(id => id.Value).ToList();

        var asc = await Admin.QueryAsync(new() { Sort = SamlServiceProviderSortField.Created }, _ct);
        var desc = await Admin.QueryAsync(new() { Sort = SortBy.Field(SamlServiceProviderSortField.Created, SortDirection.Descending) }, _ct);

        asc.Results.Select(r => r.Id).ShouldBe(orderedById);
        // Ties break by entity id ascending in both directions (the ORDER BY always ends `entity_id ASC`),
        // so the descending sort doesn't reverse the tied ids.
        desc.Results.Select(r => r.Id).ShouldBe(orderedById);
    }

    [Fact]
    public async Task Expression_on_last_updated_at_returns_exactly_the_matching_service_providers()
    {
        await CreateAsync("sp1");
        _time.Advance(TimeSpan.FromSeconds(90));
        await CreateAsync("sp2");

        var cutoff = _time.GetUtcNow().AddSeconds(-45).ToString("O");
        var result = await Admin.QueryAsync(new() { Filter = SearchExpression.Create($"last_updated_at gt \"{cutoff}\"") }, _ct);

        result.Results.Select(r => r.EntityId).ShouldBe(["https://sp2.example.com"]);
    }

    [Fact]
    public async Task Expression_on_created_at_combined_with_a_built_in_field_returns_exactly_the_matching_service_providers()
    {
        await CreateAsync("sp1");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CreateAsync("sp2", enabled: false);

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
        var id = await CreateAsync("sp1");

        var get = await Admin.GetAsync(id, _ct);
        get.Item!.Created.ShouldBe(t0);
        get.Item!.LastUpdated.ShouldBe(t0);

        var byEntityId = await Admin.GetByEntityIdAsync("https://sp1.example.com", _ct);
        byEntityId.Item!.Created.ShouldBe(t0);
        byEntityId.Item!.LastUpdated.ShouldBe(t0);

        var listed = await Admin.QueryAsync(new(), _ct);
        var item = listed.Results.Single(r => r.EntityId == "https://sp1.example.com");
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
        var sp1 = await CreateAsync("sp1");
        _time.Advance(TimeSpan.FromMinutes(1));
        var sp2 = await CreateAsync("sp2");

        var typed = await Admin.QueryAsync(new() { Sort = SamlServiceProviderSortField.Created }, _ct);
        var attribute = await Admin.QueryAsync(new() { Sort = SortBy.Attribute(AttributeCode.Create("created_at")) }, _ct);

        typed.Results.Select(r => r.Id).ShouldBe([sp1, sp2]);
        attribute.Results.Select(r => r.Id).ShouldBe([sp1, sp2]);
    }

    [Fact]
    public async Task Row_written_directly_through_the_repository_is_found_and_carries_its_stored_times()
    {
        var t0 = _time.GetUtcNow();
        var id = Duende.Storage.UuidV7.New();
        var dso = new SamlServiceProviderDso.V1
        {
            Id = id.Value,
            EntityId = "https://legacy-sp.example.com",
            Enabled = true,
            AssertionConsumerServiceUrls = [new SamlServiceProviderDso.IndexedEndpointDso("https://legacy-sp.example.com/acs", (int)SamlBinding.HttpPost, 0, true)],
            SingleLogoutServiceUrls = [],
            Certificates = [],
            AllowIdpInitiated = false,
            ClaimMappings = new Dictionary<string, string>(),
            AuthnContextMappings = new Dictionary<string, string>(),
            RequestedClaimTypes = [],
            AllowedSignatureAlgorithms = []
        };

        var outcome = await Repository.CreateAsync(id, dso, [], _ct);
        outcome.Kind.ShouldBe(SamlServiceProviderBatchOutcomeKind.Success);

        var found = await Admin.GetByEntityIdAsync("https://legacy-sp.example.com", _ct);
        found.Found.ShouldBeTrue();
        found.Item!.Created.ShouldBe(t0);
        found.Item!.LastUpdated.ShouldBe(t0);

        var queried = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("created_at eq \"" + t0.ToString("O") + "\"") }, _ct);
        queried.Results.Select(r => r.EntityId).ShouldContain("https://legacy-sp.example.com");
    }
}
