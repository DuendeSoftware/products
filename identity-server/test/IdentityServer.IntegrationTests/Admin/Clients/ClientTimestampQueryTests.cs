// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.Clients;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Stores.Storage.Clients;
using Duende.IdentityServer.Validation;
using Microsoft.Extensions.DependencyInjection;
using SortDirection = Duende.IdentityServer.Models.SortDirection;

namespace Duende.IdentityServer.IntegrationTests.Admin.Clients;

/// <summary>
/// Clients carry <c>Created</c>/<c>LastUpdated</c> (decisions 5-7 of the admin-query-created-last-updated
/// plan): sortable and filterable by <see cref="ClientSortField.Created"/>/<see cref="ClientSortField.LastUpdated"/>
/// and <c>created_at</c>/<c>last_updated_at</c>, ties broken by entity id, exposed on <see cref="ClientListItem"/>
/// and <see cref="ClientConfiguration"/>.
/// </summary>
/// <remarks>
/// This class writes one row directly through the client repository (internal; bypassing
/// <see cref="IClientAdmin"/> and its validation pipeline) to stand in for a client saved by an
/// earlier server version, before the times were exposed: see
/// <see cref="Row_written_directly_through_the_repository_is_found_and_carries_its_stored_times"/>.
/// </remarks>
public sealed class ClientTimestampQueryTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private ServiceProvider? _provider;
    private IServiceScope? _scope;

    private IClientAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IClientAdmin>();
    private ClientRepository Repository => _scope!.ServiceProvider.GetRequiredService<ClientRepository>();

    public async ValueTask InitializeAsync()
    {
        _provider = await StorageTestFixture.CreateProviderAsync(
            builder => builder.AddClientConfigurationValidator<NopClientConfigurationValidator>(),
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

    private async Task<ClientId> CreateAsync(string clientId)
    {
        var result = await Admin.CreateAsync(new CreateClient { ClientId = clientId }, _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed: {string.Join("; ", result.Errors?.Select(e => e.Message) ?? [])}");
        return result.Id!;
    }

    [Fact]
    public async Task Query_sorted_by_created_ascending_and_descending_pages_stably()
    {
        var c1 = await CreateAsync("c1");
        _time.Advance(TimeSpan.FromMinutes(1));
        var c2 = await CreateAsync("c2");
        _time.Advance(TimeSpan.FromMinutes(1));
        var c3 = await CreateAsync("c3");

        var ascFirst = await Admin.QueryAsync(new()
        {
            Sort = ClientSortField.Created,
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var ascSecond = await Admin.QueryAsync(new()
        {
            Sort = ClientSortField.Created,
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(ascFirst.ResultsToken), 2)
        }, _ct);

        ascFirst.Results.Select(c => c.Id).ShouldBe([c1, c2]);
        ascSecond.Results.Select(c => c.Id).ShouldBe([c3]);

        var descFirst = await Admin.QueryAsync(new()
        {
            Sort = SortBy.Field(ClientSortField.Created, SortDirection.Descending),
            Range = DataRange.FromContinuationToken(null, 2)
        }, _ct);
        var descSecond = await Admin.QueryAsync(new()
        {
            Sort = SortBy.Field(ClientSortField.Created, SortDirection.Descending),
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(descFirst.ResultsToken), 2)
        }, _ct);

        descFirst.Results.Select(c => c.Id).ShouldBe([c3, c2]);
        descSecond.Results.Select(c => c.Id).ShouldBe([c1]);
    }

    [Fact]
    public async Task Query_sorted_by_last_updated_after_update_moves_the_updated_entity()
    {
        var c1 = await CreateAsync("c1");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CreateAsync("c2");
        _time.Advance(TimeSpan.FromMinutes(1));
        await CreateAsync("c3");

        _time.Advance(TimeSpan.FromMinutes(3));
        var current = await Admin.GetAsync(c1, _ct);
        (await Admin.UpdateAsync(c1, current.Item!.ToUpdate(), current.Version!, _ct)).IsSuccess.ShouldBeTrue();

        var asc = await Admin.QueryAsync(new() { Sort = ClientSortField.LastUpdated }, _ct);
        var desc = await Admin.QueryAsync(new() { Sort = SortBy.Field(ClientSortField.LastUpdated, SortDirection.Descending) }, _ct);

        asc.Results.Last().Id.ShouldBe(c1);
        desc.Results.First().Id.ShouldBe(c1);
    }

    [Fact]
    public async Task Tie_in_created_pages_without_duplicates_or_gaps_in_both_directions()
    {
        // Same instant for both, so the tie is broken by entity id ascending.
        var a = await CreateAsync("a");
        var b = await CreateAsync("b");
        var orderedByid = new[] { a, b }.OrderBy(id => id.Value).ToList();

        var asc = await Admin.QueryAsync(new() { Sort = ClientSortField.Created }, _ct);
        var desc = await Admin.QueryAsync(new() { Sort = SortBy.Field(ClientSortField.Created, SortDirection.Descending) }, _ct);

        asc.Results.Select(c => c.Id).ShouldBe(orderedByid);
        // Ties break by entity id ascending in both directions (the ORDER BY always ends `entity_id ASC`),
        // so the descending sort doesn't reverse the tied ids.
        desc.Results.Select(c => c.Id).ShouldBe(orderedByid);
    }

    [Fact]
    public async Task Expression_on_last_updated_at_returns_exactly_the_matching_clients()
    {
        await CreateAsync("c1");
        _time.Advance(TimeSpan.FromSeconds(90));
        await CreateAsync("c2");

        var cutoff = _time.GetUtcNow().AddSeconds(-45).ToString("O");
        var result = await Admin.QueryAsync(new() { Filter = SearchExpression.Create($"last_updated_at gt \"{cutoff}\"") }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["c2"]);
    }

    [Fact]
    public async Task Expression_on_created_at_combined_with_a_built_in_field_returns_exactly_the_matching_clients()
    {
        await CreateAsync("c1");
        _time.Advance(TimeSpan.FromMinutes(1));
        var c2 = await Admin.CreateAsync(new CreateClient { ClientId = "c2", Enabled = false }, _ct);
        c2.IsSuccess.ShouldBeTrue();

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
        var id = await CreateAsync("c1");

        var get = await Admin.GetAsync(id, _ct);
        get.Item!.Created.ShouldBe(t0);
        get.Item!.LastUpdated.ShouldBe(t0);

        var byClientId = await Admin.GetByClientIdAsync("c1", _ct);
        byClientId.Item!.Created.ShouldBe(t0);
        byClientId.Item!.LastUpdated.ShouldBe(t0);

        var listed = await Admin.QueryAsync(new(), _ct);
        var item = listed.Results.Single(c => c.ClientId == "c1");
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
        var id = await CreateAsync("c1");

        _time.Advance(TimeSpan.FromMinutes(1));
        var secretResult = await Admin.CreateSecretAsync(id, new CreateClientSecret { PlaintextValue = "secret" }, _ct);
        secretResult.IsSuccess.ShouldBeTrue($"Create secret failed: {string.Join("; ", secretResult.Errors?.Select(e => e.Message) ?? [])}");

        var get = await Admin.GetAsync(id, _ct);
        get.Item!.Created.ShouldBe(t0);
        get.Item!.LastUpdated.ShouldBe(t0 + TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Attribute_sort_on_created_at_gives_the_same_order_as_the_typed_sort()
    {
        var c1 = await CreateAsync("c1");
        _time.Advance(TimeSpan.FromMinutes(1));
        var c2 = await CreateAsync("c2");

        var typed = await Admin.QueryAsync(new() { Sort = ClientSortField.Created }, _ct);
        var attribute = await Admin.QueryAsync(new() { Sort = SortBy.Attribute(AttributeCode.Create("created_at")) }, _ct);

        typed.Results.Select(c => c.Id).ShouldBe([c1, c2]);
        attribute.Results.Select(c => c.Id).ShouldBe([c1, c2]);
    }

    [Fact]
    public async Task Row_written_directly_through_the_repository_is_found_and_carries_its_stored_times()
    {
        var t0 = _time.GetUtcNow();
        var id = Duende.Storage.UuidV7.New();
        var dso = new ClientDso.V1
        {
            Id = id.Value,
            ClientId = "legacy-client",
            Enabled = true,
            ProtocolType = IdentityServerConstants.ProtocolTypes.OpenIdConnect,
            RequireClientSecret = true,
            RequirePkce = true,
            AllowPlainTextPkce = false,
            RequireRequestObject = false,
            RequireDPoP = false,
            DPoPValidationMode = 0,
            DPoPClockSkewTicks = TimeSpan.FromMinutes(5).Ticks,
            RequireConsent = false,
            AllowRememberConsent = true,
            AllowAccessTokensViaBrowser = false,
            AllowOfflineAccess = false,
            AccessTokenType = 0,
            IncludeJwtId = true,
            IdentityTokenLifetime = 300,
            AccessTokenLifetime = 3600,
            AuthorizationCodeLifetime = 300,
            AbsoluteRefreshTokenLifetime = 2592000,
            SlidingRefreshTokenLifetime = 1296000,
            RefreshTokenUsage = 0,
            RefreshTokenExpiration = 0,
            UpdateAccessTokenClaimsOnRefresh = false,
            AlwaysIncludeUserClaimsInIdToken = false,
            AlwaysSendClientClaims = false,
            EnableLocalLogin = true,
            FrontChannelLogoutSessionRequired = true,
            BackChannelLogoutSessionRequired = true,
            RequirePushedAuthorization = false,
            DeviceCodeLifetime = 300,
            AllowedGrantTypes = [],
            RedirectUris = [],
            PostLogoutRedirectUris = [],
            AllowedIdentityTokenSigningAlgorithms = [],
            IdentityProviderRestrictions = [],
            AllowedCorsOrigins = [],
            ClientSecrets = [],
            Claims = []
        };

        var outcome = await Repository.CreateAsync(id, dso, [], _ct);
        outcome.Kind.ShouldBe(ClientBatchOutcomeKind.Success);

        var found = await Admin.GetByClientIdAsync("legacy-client", _ct);
        found.Found.ShouldBeTrue();
        found.Item!.Created.ShouldBe(t0);
        found.Item!.LastUpdated.ShouldBe(t0);

        var queried = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("created_at eq \"" + t0.ToString("O") + "\"") }, _ct);
        queried.Results.Select(c => c.ClientId).ShouldContain("legacy-client");
    }
}
