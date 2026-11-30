// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin.Clients;
using Duende.IdentityServer.Models;

namespace Duende.IdentityServer.IntegrationTests.Admin.Clients;

/// <summary>
/// Reproduces a bug on main: a filter expression passed to IClientAdmin.QueryAsync is ignored.
/// </summary>
public sealed class ClientQueryReproTests : IAsyncLifetime
{
    private readonly StorageTestFixture _fixture = new();
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Filter_expression_on_built_in_field_is_applied()
    {
        await CreateAsync("repro_alpha", "Alpha", "Engineering");
        await CreateAsync("repro_beta", "Beta", "Finance");

        var result = await _fixture.ClientAdmin.QueryAsync(
            new QueryRequest<ClientFilter, ClientSortField> { Filter = SearchExpression.Create("clientName sw \"Al\"") }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["repro_alpha"]);
    }

    [Fact]
    public async Task Filter_expression_on_extended_attribute_is_applied()
    {
        await CreateAsync("repro_alpha", "Alpha", "Engineering");
        await CreateAsync("repro_beta", "Beta", "Finance");

        var result = await _fixture.ClientAdmin.QueryAsync(
            new QueryRequest<ClientFilter, ClientSortField> { Filter = SearchExpression.Create("department eq \"Finance\"") }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["repro_beta"]);
    }

    private async Task CreateAsync(string clientId, string name, string department)
    {
        var client = new CreateClient { ClientId = clientId, ClientName = name };
        client.ExtendedProperties.Set(TestClientAttributes.Department, department);
        var result = await _fixture.ClientAdmin.CreateAsync(client, _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed: {result}");
    }

    public async ValueTask InitializeAsync() => await _fixture.InitializeAsync();

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();
}
