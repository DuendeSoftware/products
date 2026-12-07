// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.SamlServiceProviders;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Stores.Storage;
using Duende.Storage.Schema;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Duende.IdentityServer.IntegrationTests.Admin.SamlServiceProviders;

/// <summary>
/// Integration tests verifying that <see cref="SamlServiceProviderConfiguration.ExtendedProperties"/>
/// are validated against the schema (<c>saml_service_provider</c>) and round-trip correctly
/// through the admin store.
/// </summary>
public sealed class SamlServiceProviderExtendedPropertiesTests : IAsyncLifetime
{
    private readonly StorageTestFixture _fixture = new();
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    private static CreateSamlServiceProvider CreateMinimalConfig() =>
        new()
        {
            EntityId = $"https://sp-{Guid.NewGuid():N}.example.com",
            AssertionConsumerServiceUrls =
            [
                new SamlIndexedEndpointConfiguration
                {
                    Location = "https://sp.example.com/acs",
                    Binding = SamlBinding.HttpPost,
                    Index = 0,
                    IsDefault = true
                }
            ],
            AllowedScopes = ["openid"]
        };

    [Fact]
    public async Task create_with_valid_extended_properties_round_trips_correctly()
    {
        var admin = _fixture.SamlServiceProviderAdmin;
        var sp = CreateMinimalConfig();
        sp.ExtendedProperties.Set(TestSamlServiceProviderAttributes.Environment, "production");

        var createResult = await admin.CreateAsync(sp, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var loaded = getResult.Item!;
        loaded.ExtendedProperties.Count.ShouldBe(1);
        loaded.ExtendedProperties.TryGet(TestSamlServiceProviderAttributes.Environment.Code, out var attr).ShouldBeTrue();
        attr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("production");
    }

    [Fact]
    public async Task create_with_unknown_attribute_returns_validation_error()
    {
        var admin = _fixture.SamlServiceProviderAdmin;
        var sp = CreateMinimalConfig();
        sp.ExtendedProperties.Set(AttributeCode.Create("unknown_attr"), "value");

        var result = await admin.CreateAsync(sp, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task create_with_empty_extended_properties_and_no_schema_succeeds()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var dbName = $"test_{Guid.NewGuid():N}";

        services.AddIdentityServer()
            .AddStorage(storage =>
                storage.AddSqlite(opt =>
                    opt.ConnectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared"))
            .AddConfigurationStorage()
            .AddOperationalStorage()
            .AddSamlServiceProviderConfigurationValidator<NopSamlServiceProviderConfigurationValidator>();

        services.AddSingleton<ISchemaStore>(new InMemorySchemaStore([]));

        await using var provider = services.BuildServiceProvider();
        var schema = provider.GetRequiredService<IStorageInstanceSchema>();
        await schema.MigrateAsync(_ct);

        using var scope = provider.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<ISamlServiceProviderAdmin>();

        var sp = CreateMinimalConfig();
        sp.AllowedScopes = [];
        // No extended properties set

        var result = await admin.CreateAsync(sp, _ct);
        result.IsSuccess.ShouldBeTrue($"Create with empty extended properties failed: {result}");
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
            .AddOperationalStorage()
            .AddSamlServiceProviderConfigurationValidator<NopSamlServiceProviderConfigurationValidator>();

        services.AddSingleton<ISchemaStore>(new InMemorySchemaStore([]));

        await using var provider = services.BuildServiceProvider();
        var schema = provider.GetRequiredService<IStorageInstanceSchema>();
        await schema.MigrateAsync(_ct);

        using var scope = provider.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<ISamlServiceProviderAdmin>();

        var sp = CreateMinimalConfig();
        sp.AllowedScopes = [];
        sp.ExtendedProperties.Set(AttributeCode.Create("some_attr"), "value");

        var result = await admin.CreateAsync(sp, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task update_with_valid_extended_properties_round_trips_correctly()
    {
        var admin = _fixture.SamlServiceProviderAdmin;
        var sp = CreateMinimalConfig();

        var createResult = await admin.CreateAsync(sp, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(TestSamlServiceProviderAttributes.Environment, "staging");

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue();
        afterUpdate.Item!.ExtendedProperties.TryGet(TestSamlServiceProviderAttributes.Environment.Code, out var attr).ShouldBeTrue();
        attr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("staging");
    }

    [Fact]
    public async Task update_with_invalid_attribute_returns_validation_error()
    {
        var admin = _fixture.SamlServiceProviderAdmin;
        var sp = CreateMinimalConfig();

        var createResult = await admin.CreateAsync(sp, _ct);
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

    public async ValueTask InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await _fixture.EnsureIdentityResourcesAsync("openid");
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    [Fact]
    public async Task Reading_a_saml_service_provider_whose_stored_values_no_longer_match_the_schema_skips_them_and_logs_one_warning()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        await using var provider = await Duende.IdentityServer.IntegrationTests.Admin.StorageTestFixture.CreateProviderAsync(
            builder =>
            {
                builder.AddDynamicSchemas();
                builder.AddSamlServiceProviderConfigurationValidator<NopSamlServiceProviderConfigurationValidator>();
                builder.Services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs)));
            },
            _ct);
        using var scope = provider.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<ISamlServiceProviderAdmin>();
        var schemaAdmin = scope.ServiceProvider.GetRequiredService<ISchemaAdmin>();

        var noteCode = AttributeCode.Create("note");
        var detailCode = AttributeCode.Create("detail");
        var detailsCode = AttributeCode.Create("details");
        var legacyCode = AttributeCode.Create("legacy");

        var createSchemaResult = await schemaAdmin.CreateAsync(
            new SchemaConfiguration
            {
                SchemaId = SchemaId.SamlServiceProvider,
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

        var entityId = $"https://sp-{Guid.NewGuid():N}.example.com";
        var config = new CreateSamlServiceProvider
        {
            EntityId = entityId,
            AssertionConsumerServiceUrls =
            [
                new SamlIndexedEndpointConfiguration
                {
                    Location = "https://sp.example.com/acs",
                    Binding = SamlBinding.HttpPost,
                    Index = 0,
                    IsDefault = true
                }
            ]
        };
        config.ExtendedProperties.Set(detailCode, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["note"] = "ok" });
        config.ExtendedProperties.Set(detailsCode, (IReadOnlyList<object>)new List<object> { "5", "not-a-number" });
        config.ExtendedProperties.Set(legacyCode, "value");
        var createResult = await admin.CreateAsync(config, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var currentSchema = await schemaAdmin.GetAsync(SchemaId.SamlServiceProvider, _ct);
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
        (await schemaAdmin.UpdateAsync(SchemaId.SamlServiceProvider, driftedSchema, currentSchema.Version!.Value, _ct)).IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetByEntityIdAsync(entityId, _ct);
        getResult.Found.ShouldBeTrue();
        var detailAfterRead = getResult.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailCode);
        detailAfterRead.ShouldBeOfType<AttributeValue<IReadOnlyDictionary<string, object>>>().TypedValue.ShouldNotContainKey("note");
        getResult.Item!.ExtendedProperties.TryGet(legacyCode, out _).ShouldBeFalse();
        var detailsAfterRead = getResult.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailsCode);
        detailsAfterRead.ShouldBeOfType<AttributeValue<IReadOnlyList<object>>>().TypedValue.ShouldBe([5]);

        var warnings = logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warnings.Count.ShouldBe(1);
        var message = warnings[0].Message;
        message.ShouldContain("saml_service_provider");
        message.ShouldContain(entityId);
        message.ShouldContain(SchemaId.SamlServiceProvider.Value);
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

        var secondGet = await admin.GetByEntityIdAsync(entityId, _ct);
        var detailAfterUpdate = secondGet.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailCode);
        detailAfterUpdate.ShouldBeOfType<AttributeValue<IReadOnlyDictionary<string, object>>>().TypedValue.ShouldNotContainKey("note");
        secondGet.Item!.ExtendedProperties.TryGet(legacyCode, out _).ShouldBeFalse();

        var warningsAfterUnchangedRead = logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warningsAfterUnchangedRead.Count.ShouldBe(1);
    }

    private static readonly AttributeDefinition RequiredEnvironment = new()
    {
        Code = AttributeCode.Create("required_environment"),
        AttributeType = new ScalarAttributeType(ScalarDataType.String),
        IsRequired = true
    };

    private async Task<(ServiceProvider Provider, ISamlServiceProviderAdmin Admin)> BuildProviderWithSchemaAsync(SchemaConfiguration schemaConfig)
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var dbName = $"test_{Guid.NewGuid():N}";
        services.AddIdentityServer()
            .AddStorage(storage =>
                storage.AddSqlite(opt =>
                    opt.ConnectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared"))
            .AddConfigurationStorage()
            .AddOperationalStorage()
            .AddSamlServiceProviderConfigurationValidator<NopSamlServiceProviderConfigurationValidator>();

        services.AddSingleton<ISchemaStore>(new InMemorySchemaStore([schemaConfig]));

        var provider = services.BuildServiceProvider();
        var schema = provider.GetRequiredService<IStorageInstanceSchema>();
        await schema.MigrateAsync(_ct);

        var scope = provider.CreateScope();
        return (provider, scope.ServiceProvider.GetRequiredService<ISamlServiceProviderAdmin>());
    }

    [Fact]
    public async Task create_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.SamlServiceProvider, AttributeDefinitions = [RequiredEnvironment] };
        var (provider, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = provider;

        var sp = CreateMinimalConfig();
        sp.AllowedScopes = [];

        var result = await admin.CreateAsync(sp, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("Required attribute"));
    }

    [Fact]
    public async Task update_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.SamlServiceProvider, AttributeDefinitions = [RequiredEnvironment] };
        var (provider, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = provider;

        var sp = CreateMinimalConfig();
        sp.AllowedScopes = [];
        sp.ExtendedProperties.Set(RequiredEnvironment.Code, "production");
        var createResult = await admin.CreateAsync(sp, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Remove(RequiredEnvironment.Code);

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors.ShouldNotBeNull();
        updateResult.Errors.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("Required attribute"));
    }

    [Fact]
    public async Task create_with_no_extended_properties_succeeds_when_the_schema_has_no_required_attribute()
    {
        var admin = _fixture.SamlServiceProviderAdmin;
        var sp = CreateMinimalConfig();

        var result = await admin.CreateAsync(sp, _ct);

        result.IsSuccess.ShouldBeTrue($"Create failed: {result}");
    }

    [Fact]
    public async Task update_with_no_extended_properties_succeeds_when_the_schema_has_no_required_attribute()
    {
        var admin = _fixture.SamlServiceProviderAdmin;
        var sp = CreateMinimalConfig();
        var createResult = await admin.CreateAsync(sp, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");
    }

    public static IEnumerable<object[]> Rejection_cases() =>
        ExtendedPropertyRejectionCases.Build(TestSamlServiceProviderAttributes.Environment.Code, TestSamlServiceProviderAttributes.Detail.Code, TestSamlServiceProviderAttributes.Details.Code)
            .Select(c => new object[] { c.Name, c.Value });

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task create_with_a_non_compliant_value_built_through_load_is_rejected_and_stores_nothing(string name, AttributeValue value)
    {
        var admin = _fixture.SamlServiceProviderAdmin;
        var sp = CreateMinimalConfig();
        sp.ExtendedProperties.Set(value);

        var result = await admin.CreateAsync(sp, _ct);

        result.IsSuccess.ShouldBeFalse(name);
        result.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed);

        var getResult = await admin.GetByEntityIdAsync(sp.EntityId, _ct);
        getResult.Found.ShouldBeFalse(name);
    }

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task update_with_a_non_compliant_value_built_through_load_is_rejected_and_leaves_the_provider_unchanged(string name, AttributeValue value)
    {
        var admin = _fixture.SamlServiceProviderAdmin;
        var sp = CreateMinimalConfig();
        sp.ExtendedProperties.Set(TestSamlServiceProviderAttributes.Environment, "production");

        var createResult = await admin.CreateAsync(sp, _ct);
        createResult.IsSuccess.ShouldBeTrue(name);

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(value);

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse(name);
        updateResult.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed);

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue(name);
        afterUpdate.Item!.ExtendedProperties.TryGet(TestSamlServiceProviderAttributes.Environment.Code, out var envAttr).ShouldBeTrue(name);
        envAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("production", name);
    }
}
