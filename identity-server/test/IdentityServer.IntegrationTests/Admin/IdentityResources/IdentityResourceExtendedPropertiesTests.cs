// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.IdentityResources;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Duende.IdentityServer.IntegrationTests.Admin.IdentityResources;

/// <summary>
/// Integration tests verifying that <see cref="IdentityResourceConfiguration.ExtendedProperties"/>
/// are validated against the identity resource schema and round-trip correctly through the admin store.
/// </summary>
public sealed class IdentityResourceExtendedPropertiesTests : IAsyncLifetime
{
    private readonly StorageTestFixture _fixture = new();
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task create_with_unknown_attribute_returns_validation_error()
    {
        var admin = _fixture.IdentityResourceAdmin;
        var resource = new CreateIdentityResource { Name = $"identity_{Guid.NewGuid():N}" };
        resource.ExtendedProperties.Set(AttributeCode.Create("unknown_attr"), "value");

        var result = await admin.CreateAsync(resource, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task extended_properties_round_trip_after_create()
    {
        var admin = _fixture.IdentityResourceAdmin;
        var resource = new CreateIdentityResource { Name = $"identity_{Guid.NewGuid():N}" };
        resource.ExtendedProperties.Set(TestIdentityResourceAttributes.Owner, "platform-team");
        resource.ExtendedProperties.Set(TestIdentityResourceAttributes.Version!, 2);

        var createResult = await admin.CreateAsync(resource, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var loaded = getResult.Item!;
        loaded.ExtendedProperties.Count.ShouldBe(2);

        loaded.ExtendedProperties.TryGet(TestIdentityResourceAttributes.Owner.Code, out var ownerAttr).ShouldBeTrue();
        ownerAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("platform-team");

        loaded.ExtendedProperties.TryGet(TestIdentityResourceAttributes.Version!.Code, out var versionAttr).ShouldBeTrue();
        versionAttr.ShouldBeOfType<AttributeValue<int>>().TypedValue.ShouldBe(2);
    }

    [Fact]
    public async Task update_with_extended_properties_succeeds()
    {
        var admin = _fixture.IdentityResourceAdmin;
        var resource = new CreateIdentityResource { Name = $"identity_{Guid.NewGuid():N}" };

        var createResult = await admin.CreateAsync(resource, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(TestIdentityResourceAttributes.Owner, "security-team");

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue();
        afterUpdate.Item!.ExtendedProperties.TryGet(TestIdentityResourceAttributes.Owner.Code, out var attr).ShouldBeTrue();
        attr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("security-team");
    }

    [Fact]
    public async Task update_with_unknown_attribute_returns_validation_error()
    {
        var admin = _fixture.IdentityResourceAdmin;
        var resource = new CreateIdentityResource { Name = $"identity_{Guid.NewGuid():N}" };

        var createResult = await admin.CreateAsync(resource, _ct);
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
    public async Task extended_properties_available_via_resource_store()
    {
        var admin = _fixture.IdentityResourceAdmin;
        var resourceStore = _fixture.ResourceStore;
        var name = $"identity_{Guid.NewGuid():N}";
        var resource = new CreateIdentityResource { Name = name };
        resource.ExtendedProperties.Set(TestIdentityResourceAttributes.Owner, "platform-team");

        var createResult = await admin.CreateAsync(resource, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var found = await resourceStore.FindIdentityResourcesByScopeNameAsync([name], _ct);
        var identityResource = found.ShouldHaveSingleItem();

        // Runtime Properties only contains string-typed extended attributes
        identityResource.Properties.ShouldContainKeyAndValue("owner", "platform-team");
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

        using var scope = provider.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<IIdentityResourceAdmin>();

        var resource = new CreateIdentityResource { Name = $"identity_{Guid.NewGuid():N}" };
        resource.ExtendedProperties.Set(TestIdentityResourceAttributes.Owner, "team");

        var result = await admin.CreateAsync(resource, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task update_with_extended_properties_fails_when_no_schema_configured()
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

        using var scope = provider.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<IIdentityResourceAdmin>();

        // Create a resource without extended properties (succeeds)
        var resource = new CreateIdentityResource { Name = $"identity_{Guid.NewGuid():N}" };
        var createResult = await admin.CreateAsync(resource, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        // Now update with extended properties (should fail)
        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(TestIdentityResourceAttributes.Owner, "team");

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors.ShouldNotBeNull();
        updateResult.Errors.ShouldContain(e => e.Code == "validation_failed");
    }

    public async ValueTask InitializeAsync() => await _fixture.InitializeAsync();

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    [Fact]
    public async Task Reading_an_identity_resource_whose_stored_values_no_longer_match_the_schema_skips_them_and_logs_one_warning()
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
        var admin = scope.ServiceProvider.GetRequiredService<IIdentityResourceAdmin>();
        var schemaAdmin = scope.ServiceProvider.GetRequiredService<ISchemaAdmin>();

        var noteCode = AttributeCode.Create("note");
        var detailCode = AttributeCode.Create("detail");
        var detailsCode = AttributeCode.Create("details");
        var legacyCode = AttributeCode.Create("legacy");

        var createSchemaResult = await schemaAdmin.CreateAsync(
            new SchemaConfiguration
            {
                SchemaId = SchemaId.IdentityResource,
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

        var resourceName = $"identity_{Guid.NewGuid():N}";
        var resource = new CreateIdentityResource { Name = resourceName };
        resource.ExtendedProperties.Set(detailCode, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["note"] = "ok" });
        resource.ExtendedProperties.Set(detailsCode, (IReadOnlyList<object>)new List<object> { "5", "not-a-number" });
        resource.ExtendedProperties.Set(legacyCode, "value");
        var createResult = await admin.CreateAsync(resource, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var currentSchema = await schemaAdmin.GetAsync(SchemaId.IdentityResource, _ct);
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
        (await schemaAdmin.UpdateAsync(SchemaId.IdentityResource, driftedSchema, currentSchema.Version!.Value, _ct)).IsSuccess.ShouldBeTrue();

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
        message.ShouldContain("identity_resource");
        message.ShouldContain(resourceName);
        message.ShouldContain(SchemaId.IdentityResource.Value);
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

    private async Task<(ServiceProvider Provider, IIdentityResourceAdmin Admin)> BuildProviderWithSchemaAsync(SchemaConfiguration schemaConfig)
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
        return (provider, scope.ServiceProvider.GetRequiredService<IIdentityResourceAdmin>());
    }

    [Fact]
    public async Task create_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.IdentityResource, AttributeDefinitions = [RequiredOwner] };
        var (provider, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = provider;

        var resource = new CreateIdentityResource { Name = $"identity_{Guid.NewGuid():N}" };

        var result = await admin.CreateAsync(resource, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("Required attribute"));
    }

    [Fact]
    public async Task update_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.IdentityResource, AttributeDefinitions = [RequiredOwner] };
        var (provider, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = provider;

        var resource = new CreateIdentityResource { Name = $"identity_{Guid.NewGuid():N}" };
        resource.ExtendedProperties.Set(RequiredOwner.Code, "team");
        var createResult = await admin.CreateAsync(resource, _ct);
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
        var admin = _fixture.IdentityResourceAdmin;
        var resource = new CreateIdentityResource { Name = $"identity_{Guid.NewGuid():N}" };

        var result = await admin.CreateAsync(resource, _ct);

        result.IsSuccess.ShouldBeTrue($"Create failed: {result}");
    }

    [Fact]
    public async Task update_with_no_extended_properties_succeeds_when_the_schema_has_no_required_attribute()
    {
        var admin = _fixture.IdentityResourceAdmin;
        var resource = new CreateIdentityResource { Name = $"identity_{Guid.NewGuid():N}" };
        var createResult = await admin.CreateAsync(resource, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");
    }

    public static IEnumerable<object[]> Rejection_cases() =>
        ExtendedPropertyRejectionCases.Build(TestIdentityResourceAttributes.Owner.Code, TestIdentityResourceAttributes.Detail.Code, TestIdentityResourceAttributes.Details.Code)
            .Select(c => new object[] { c.Name, c.Value });

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task create_with_a_non_compliant_value_built_through_load_is_rejected_and_stores_nothing(string name, AttributeValue value)
    {
        var admin = _fixture.IdentityResourceAdmin;
        var resourceName = $"identity_{Guid.NewGuid():N}";
        var resource = new CreateIdentityResource { Name = resourceName };
        resource.ExtendedProperties.Set(value);

        var result = await admin.CreateAsync(resource, _ct);

        result.IsSuccess.ShouldBeFalse(name);
        result.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed);

        var getResult = await admin.GetByNameAsync(resourceName, _ct);
        getResult.Found.ShouldBeFalse(name);
    }

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task update_with_a_non_compliant_value_built_through_load_is_rejected_and_leaves_the_resource_unchanged(string name, AttributeValue value)
    {
        var admin = _fixture.IdentityResourceAdmin;
        var resource = new CreateIdentityResource { Name = $"identity_{Guid.NewGuid():N}" };
        resource.ExtendedProperties.Set(TestIdentityResourceAttributes.Owner, "platform-team");

        var createResult = await admin.CreateAsync(resource, _ct);
        createResult.IsSuccess.ShouldBeTrue(name);

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(value);

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse(name);
        updateResult.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed);

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue(name);
        afterUpdate.Item!.ExtendedProperties.TryGet(TestIdentityResourceAttributes.Owner.Code, out var ownerAttr).ShouldBeTrue(name);
        ownerAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("platform-team", name);
    }
}
