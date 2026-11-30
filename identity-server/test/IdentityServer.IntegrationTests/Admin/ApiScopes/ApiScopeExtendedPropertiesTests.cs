// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.ApiScopes;
using Duende.IdentityServer.DataExtensions;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.IntegrationTests.Admin.ApiScopes;

/// <summary>
/// Integration tests verifying that <see cref="ApiScopeConfiguration.ExtendedProperties"/>
/// are validated against the API scope schema and round-trip correctly through the admin store.
/// </summary>
public sealed class ApiScopeExtendedPropertiesTests : IAsyncLifetime
{
    private readonly StorageTestFixture _fixture = new();
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task complex_attribute_sub_values_are_loaded_with_their_schema_types()
    {
        var admin = _fixture.ApiScopeAdmin;
        var scope = new CreateApiScope { Name = $"scope_{Guid.NewGuid():N}" };
        var on = new DateOnly(2026, 1, 1);
        var at = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        scope.ExtendedProperties.Set(TestApiScopeAttributes.Item.Code, (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["count"] = 3,
            ["on"] = on,
            ["at"] = at
        });
        var createResult = await admin.CreateAsync(scope, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);

        getResult.Item!.ExtendedProperties.TryGet(TestApiScopeAttributes.Item.Code, out var attr).ShouldBeTrue();
        var item = attr.ShouldBeOfType<AttributeValue<IReadOnlyDictionary<string, object>>>().TypedValue;
        item["count"].ShouldBe(3);
        item["on"].ShouldBe(on);
        item["at"].ShouldBe(at);
    }

    [Fact]
    public async Task create_with_unknown_attribute_returns_validation_error()
    {
        var admin = _fixture.ApiScopeAdmin;
        var scope = new CreateApiScope { Name = $"scope_{Guid.NewGuid():N}" };
        scope.ExtendedProperties.Set(AttributeCode.Create("unknown_attr"), "value");

        var result = await admin.CreateAsync(scope, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task extended_properties_round_trip_after_create()
    {
        var admin = _fixture.ApiScopeAdmin;
        var scope = new CreateApiScope { Name = $"scope_{Guid.NewGuid():N}" };
        scope.ExtendedProperties.Set(TestApiScopeAttributes.Owner, "platform-team");
        scope.ExtendedProperties.Set(TestApiScopeAttributes.Version!, 2);

        var createResult = await admin.CreateAsync(scope, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var loaded = getResult.Item!;
        loaded.ExtendedProperties.Count.ShouldBe(2);

        loaded.ExtendedProperties.TryGet(TestApiScopeAttributes.Owner.Code, out var ownerAttr).ShouldBeTrue();
        ownerAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("platform-team");

        loaded.ExtendedProperties.TryGet(TestApiScopeAttributes.Version!.Code, out var versionAttr).ShouldBeTrue();
        versionAttr.ShouldBeOfType<AttributeValue<int>>().TypedValue.ShouldBe(2);
    }

    [Fact]
    public async Task update_with_extended_properties_succeeds()
    {
        var admin = _fixture.ApiScopeAdmin;
        var scope = new CreateApiScope { Name = $"scope_{Guid.NewGuid():N}" };

        var createResult = await admin.CreateAsync(scope, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(TestApiScopeAttributes.Owner, "security-team");

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue();
        afterUpdate.Item!.ExtendedProperties.TryGet(TestApiScopeAttributes.Owner.Code, out var attr).ShouldBeTrue();
        attr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("security-team");
    }

    [Fact]
    public async Task update_with_unknown_attribute_returns_validation_error()
    {
        var admin = _fixture.ApiScopeAdmin;
        var scope = new CreateApiScope { Name = $"scope_{Guid.NewGuid():N}" };

        var createResult = await admin.CreateAsync(scope, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(AttributeCode.Create("bad_attr"), "value");

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors.ShouldNotBeNull();
        updateResult.Errors.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task create_with_extended_properties_fails_when_no_schema_configured()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var dbName = $"test_{Guid.NewGuid():N}";
        services.AddIdentityServer()
            .AddStorage(storage =>
                storage.AddSqlite(opt =>
                    opt.ConnectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared"))
            .AddConfigurationStorage()
            .AddOperationalStorage();

        services.AddSingleton<ISchemaStore>(
            new InMemorySchemaStore([]));

        await using var provider = services.BuildServiceProvider();
        var schema = provider.GetRequiredService<Duende.Storage.Schema.IStorageInstanceSchema>();
        await schema.MigrateAsync(_ct);

        using var serviceScope = provider.CreateScope();
        var admin = serviceScope.ServiceProvider.GetRequiredService<IApiScopeAdmin>();

        var scope = new CreateApiScope { Name = $"scope_{Guid.NewGuid():N}" };
        scope.ExtendedProperties.Set(TestApiScopeAttributes.Owner, "team");

        var result = await admin.CreateAsync(scope, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed");
    }

    public async ValueTask InitializeAsync() => await _fixture.InitializeAsync();

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();
}
