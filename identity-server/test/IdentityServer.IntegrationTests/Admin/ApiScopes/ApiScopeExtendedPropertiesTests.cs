// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.ApiScopes;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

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

    [Fact]
    public async Task Reading_an_api_scope_whose_stored_values_no_longer_match_the_schema_skips_them_and_logs_one_warning()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        await using var provider = await Duende.IdentityServer.IntegrationTests.Admin.StorageTestFixture.CreateProviderAsync(
            builder =>
            {
                builder.AddDynamicSchemas();
                builder.Services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs)));
            },
            _ct);
        using var scope = provider.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<IApiScopeAdmin>();
        var schemaAdmin = scope.ServiceProvider.GetRequiredService<ISchemaAdmin>();

        var noteCode = AttributeCode.Create("note");
        var detailCode = AttributeCode.Create("detail");
        var detailsCode = AttributeCode.Create("details");
        var legacyCode = AttributeCode.Create("legacy");

        var createSchemaResult = await schemaAdmin.CreateAsync(
            new SchemaConfiguration
            {
                SchemaId = SchemaId.ApiScope,
                AttributeDefinitions =
                [
                    new AttributeDefinition
                    {
                        Code = detailCode,
                        AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                        {
                            [noteCode] = ComplexAttributeProperty.Of(ScalarDataType.String)
                        })
                    },
                    new AttributeDefinition { Code = detailsCode, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)) },
                    new AttributeDefinition { Code = legacyCode, AttributeType = new ScalarAttributeType(ScalarDataType.String) }
                ]
            },
            _ct);
        createSchemaResult.IsSuccess.ShouldBeTrue();

        var scopeName = $"scope_{Guid.NewGuid():N}";
        var apiScope = new CreateApiScope { Name = scopeName };
        apiScope.ExtendedProperties.Set(detailCode, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["note"] = "ok" });
        apiScope.ExtendedProperties.Set(detailsCode, (IReadOnlyList<object>)new List<object> { "5", "not-a-number" });
        apiScope.ExtendedProperties.Set(legacyCode, "value");
        var createResult = await admin.CreateAsync(apiScope, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var currentSchema = await schemaAdmin.GetAsync(SchemaId.ApiScope, _ct);
        var driftedSchema = new SchemaConfiguration
        {
            SchemaId = currentSchema.Item!.SchemaId,
            DisplayName = currentSchema.Item!.DisplayName,
            Description = currentSchema.Item!.Description,
            AttributeDefinitions =
            [
                new AttributeDefinition
                {
                    Code = detailCode,
                    AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                    {
                        [noteCode] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
                    })
                },
                new AttributeDefinition { Code = detailsCode, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.Integer)) }
            ]
        };
        (await schemaAdmin.UpdateAsync(SchemaId.ApiScope, driftedSchema, currentSchema.Version!.Value, _ct)).IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();
        var detailAfterRead = getResult.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailCode);
        detailAfterRead.ShouldBeOfType<AttributeValue<IReadOnlyDictionary<string, object>>>().TypedValue.ShouldNotContainKey("note");
        getResult.Item!.ExtendedProperties.TryGet(legacyCode, out _).ShouldBeFalse();
        var detailsAfterRead = getResult.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailsCode);
        detailsAfterRead.ShouldBeOfType<AttributeValue<IReadOnlyList<object>>>().TypedValue.ShouldBe([5]);

        var warnings = logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warnings.Count.ShouldBe(1);
        var message = warnings[0].Message;
        message.ShouldContain("api_scope");
        message.ShouldContain(scopeName);
        message.ShouldContain(SchemaId.ApiScope.Value);
        message.ShouldContain("detail.note");
        message.ShouldContain("details[1]");
        message.ShouldContain("legacy");
        foreach (var record in logs.GetSnapshot())
        {
            record.Message.ShouldNotContain("ok");
            record.Message.ShouldNotContain("not-a-number");
        }

        var toUpdate = getResult.Item!.ToUpdate();
        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");

        var secondGet = await admin.GetAsync(createResult.Id!, _ct);
        var detailAfterUpdate = secondGet.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailCode);
        detailAfterUpdate.ShouldBeOfType<AttributeValue<IReadOnlyDictionary<string, object>>>().TypedValue.ShouldNotContainKey("note");
        secondGet.Item!.ExtendedProperties.TryGet(legacyCode, out _).ShouldBeFalse();

        var warningsAfterUnchangedRead = logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warningsAfterUnchangedRead.Count.ShouldBe(1);
    }

    private static readonly AttributeDefinition RequiredOwner = new()
    {
        Code = AttributeCode.Create("required_owner"),
        AttributeType = new ScalarAttributeType(ScalarDataType.String),
        IsRequired = true
    };

    private async Task<(ServiceProvider Provider, IApiScopeAdmin Admin)> BuildProviderWithSchemaAsync(SchemaConfiguration schemaConfig)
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

        services.AddSingleton<ISchemaStore>(new InMemorySchemaStore([schemaConfig]));

        var provider = services.BuildServiceProvider();
        var schema = provider.GetRequiredService<Duende.Storage.Schema.IStorageInstanceSchema>();
        await schema.MigrateAsync(_ct);

        var scope = provider.CreateScope();
        return (provider, scope.ServiceProvider.GetRequiredService<IApiScopeAdmin>());
    }

    [Fact]
    public async Task create_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.ApiScope, AttributeDefinitions = [RequiredOwner] };
        var (provider, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = provider;

        var scope = new CreateApiScope { Name = $"scope_{Guid.NewGuid():N}" };

        var result = await admin.CreateAsync(scope, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("Required attribute"));
    }

    [Fact]
    public async Task update_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.ApiScope, AttributeDefinitions = [RequiredOwner] };
        var (provider, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = provider;

        var scope = new CreateApiScope { Name = $"scope_{Guid.NewGuid():N}" };
        scope.ExtendedProperties.Set(RequiredOwner.Code, "team");
        var createResult = await admin.CreateAsync(scope, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Remove(RequiredOwner.Code);

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors.ShouldNotBeNull();
        updateResult.Errors.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("Required attribute"));
    }

    [Fact]
    public async Task create_with_no_extended_properties_succeeds_when_the_schema_has_no_required_attribute()
    {
        var admin = _fixture.ApiScopeAdmin;
        var scope = new CreateApiScope { Name = $"scope_{Guid.NewGuid():N}" };

        var result = await admin.CreateAsync(scope, _ct);

        result.IsSuccess.ShouldBeTrue($"Create failed: {result}");
    }

    [Fact]
    public async Task update_with_no_extended_properties_succeeds_when_the_schema_has_no_required_attribute()
    {
        var admin = _fixture.ApiScopeAdmin;
        var scope = new CreateApiScope { Name = $"scope_{Guid.NewGuid():N}" };
        var createResult = await admin.CreateAsync(scope, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");
    }

    public async ValueTask InitializeAsync() => await _fixture.InitializeAsync();

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    public static IEnumerable<object[]> Rejection_cases() =>
        ExtendedPropertyRejectionCases.Build(TestApiScopeAttributes.Owner.Code, TestApiScopeAttributes.Detail.Code, TestApiScopeAttributes.Details.Code)
            .Select(c => new object[] { c.Name, c.Value });

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task create_with_a_non_compliant_value_built_through_load_is_rejected_and_stores_nothing(string name, AttributeValue value)
    {
        var admin = _fixture.ApiScopeAdmin;
        var scopeName = $"scope_{Guid.NewGuid():N}";
        var scope = new CreateApiScope { Name = scopeName };
        scope.ExtendedProperties.Set(value);

        var result = await admin.CreateAsync(scope, _ct);

        result.IsSuccess.ShouldBeFalse(name);
        result.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed);

        var getResult = await admin.GetByNameAsync(scopeName, _ct);
        getResult.Found.ShouldBeFalse(name);
    }

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task update_with_a_non_compliant_value_built_through_load_is_rejected_and_leaves_the_scope_unchanged(string name, AttributeValue value)
    {
        var admin = _fixture.ApiScopeAdmin;
        var scope = new CreateApiScope { Name = $"scope_{Guid.NewGuid():N}" };
        scope.ExtendedProperties.Set(TestApiScopeAttributes.Owner, "platform-team");

        var createResult = await admin.CreateAsync(scope, _ct);
        createResult.IsSuccess.ShouldBeTrue(name);

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(value);

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse(name);
        updateResult.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed);

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue(name);
        afterUpdate.Item!.ExtendedProperties.TryGet(TestApiScopeAttributes.Owner.Code, out var ownerAttr).ShouldBeTrue(name);
        ownerAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("platform-team", name);
    }
}
