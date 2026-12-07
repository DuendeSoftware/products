// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.Clients;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Duende.IdentityServer.IntegrationTests.Admin.Clients;

/// <summary>
/// Integration tests verifying that <see cref="ClientConfiguration.ExtendedProperties"/>
/// are validated against the client schema and round-trip correctly through the admin store.
/// </summary>
public sealed class ClientExtendedPropertiesTests : IAsyncLifetime
{
    private readonly StorageTestFixture _fixture = new();
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task create_with_unknown_attribute_returns_validation_error()
    {
        var admin = _fixture.ClientAdmin;
        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };
        client.ExtendedProperties.Set(AttributeCode.Create("unknown_attribute"), "value");

        var result = await admin.CreateAsync(client, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task extended_properties_round_trip_after_create()
    {
        var admin = _fixture.ClientAdmin;
        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };
        client.ExtendedProperties.Set(TestClientAttributes.Department, "Engineering");
        client.ExtendedProperties.Set(TestClientAttributes.CostCenter, 1042);

        var createResult = await admin.CreateAsync(client, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var loaded = getResult.Item!;
        loaded.ExtendedProperties.Count.ShouldBe(2);

        var deptAttr = loaded.ExtendedProperties.FirstOrDefault(x => x.Code == TestClientAttributes.Department.Code);
        deptAttr.ShouldNotBeNull();
        deptAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("Engineering");

        var ccAttr = loaded.ExtendedProperties.FirstOrDefault(x => x.Code == TestClientAttributes.CostCenter.Code);
        ccAttr.ShouldNotBeNull();
        ccAttr.ShouldBeOfType<AttributeValue<int>>().TypedValue.ShouldBe(1042);
    }

    [Fact]
    public async Task extended_property_written_in_other_casing_is_read_in_schema_spelling()
    {
        var admin = _fixture.ClientAdmin;
        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };
        client.ExtendedProperties.Set(AttributeCode.Create("DEPARTMENT"), "Engineering");

        var createResult = await admin.CreateAsync(client, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var property = getResult.Item.ShouldNotBeNull().ExtendedProperties.ShouldHaveSingleItem();
        property.Code.Value.ShouldBe("department");
        property.UntypedValue.ShouldBe("Engineering");
    }

    [Fact]
    public async Task no_extended_properties_round_trips_as_empty_collection()
    {
        var admin = _fixture.ClientAdmin;
        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };

        var createResult = await admin.CreateAsync(client, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.ExtendedProperties.Count.ShouldBe(0);
    }

    [Fact]
    public async Task update_with_extended_properties_succeeds()
    {
        var admin = _fixture.ClientAdmin;
        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };

        var createResult = await admin.CreateAsync(client, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(TestClientAttributes.Department, "Finance");

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue();
        var deptAttr = afterUpdate.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == TestClientAttributes.Department.Code);
        deptAttr.ShouldNotBeNull();
        deptAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("Finance");
    }

    [Fact]
    public async Task update_with_unknown_attribute_returns_validation_error()
    {
        var admin = _fixture.ClientAdmin;
        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };

        var createResult = await admin.CreateAsync(client, _ct);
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
    public async Task update_can_clear_extended_properties()
    {
        var admin = _fixture.ClientAdmin;
        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };
        client.ExtendedProperties.Set(TestClientAttributes.Department, "Engineering");

        var createResult = await admin.CreateAsync(client, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Remove(TestClientAttributes.Department.Code);

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue($"Update (clear) failed: {updateResult}");

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue();
        afterUpdate.Item!.ExtendedProperties.Count.ShouldBe(0);
    }

    [Fact]
    public async Task adding_a_secret_succeeds_when_a_stored_value_no_longer_complies_and_the_value_is_dropped()
    {
        await using var provider = await StorageTestFixture.CreateProviderAsync(builder => builder.AddDynamicSchemas(), _ct);
        using var scope = provider.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<IClientAdmin>();
        var schemaAdmin = scope.ServiceProvider.GetRequiredService<ISchemaAdmin>();

        var detailCode = AttributeCode.Create("detail");
        var detailType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("age")] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
        });
        var createSchemaResult = await schemaAdmin.CreateAsync(
            new SchemaConfiguration { SchemaId = SchemaId.Client, AttributeDefinitions = [new AttributeDefinition { Code = detailCode, AttributeType = detailType }] },
            _ct);
        createSchemaResult.IsSuccess.ShouldBeTrue();

        var client = new CreateClient
        {
            ClientId = $"client_{Guid.NewGuid():N}",
            AllowedGrantTypes = [GrantType.AuthorizationCode],
            RedirectUris = ["https://example.com/cb"],
            ClientSecrets = [new CreateClientSecret { PlaintextValue = "initial-secret" }]
        };
        client.ExtendedProperties.Set(detailCode, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["age"] = 5 });
        var createResult = await admin.CreateAsync(client, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        // Redefine "detail" as a scalar integer: the stored complex value no longer complies with the schema.
        var currentSchema = await schemaAdmin.GetAsync(SchemaId.Client, _ct);
        currentSchema.Item!.AttributeDefinitions.Remove(currentSchema.Item!.AttributeDefinitions.Single(d => d.Code == detailCode));
        currentSchema.Item!.AttributeDefinitions.Add(new AttributeDefinition { Code = detailCode, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) });
        (await schemaAdmin.UpdateAsync(SchemaId.Client, currentSchema.Item!, currentSchema.Version!.Value, _ct)).IsSuccess.ShouldBeTrue();

        var secretResult = await admin.CreateSecretAsync(createResult.Id!, new CreateClientSecret { PlaintextValue = "after-drift" }, _ct);
        secretResult.IsSuccess.ShouldBeTrue($"CreateSecret failed: {secretResult}");

        var afterSecret = await admin.GetAsync(createResult.Id!, _ct);
        afterSecret.Item!.ExtendedProperties.TryGet(detailCode, out _).ShouldBeFalse();
        afterSecret.Item!.ClientSecrets.ShouldContain(s => s.Id == secretResult.Id);

        var deleteResult = await admin.DeleteSecretAsync(createResult.Id!, secretResult.Id!, _ct);
        deleteResult.IsSuccess.ShouldBeTrue($"DeleteSecret failed: {deleteResult}");

        var afterDelete = await admin.GetAsync(createResult.Id!, _ct);
        afterDelete.Item!.ExtendedProperties.TryGet(detailCode, out _).ShouldBeFalse();
        afterDelete.Item!.ClientSecrets.ShouldNotContain(s => s.Id == secretResult.Id);
        afterDelete.Item!.ClientSecrets.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Reading_a_client_whose_stored_values_no_longer_match_the_schema_skips_them_and_logs_one_warning()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        await using var provider = await StorageTestFixture.CreateProviderAsync(
            builder =>
            {
                builder.AddDynamicSchemas();
                builder.AddClientConfigurationValidator<Duende.IdentityServer.Validation.NopClientConfigurationValidator>();
                builder.Services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs)));
            },
            _ct);
        using var scope = provider.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<IClientAdmin>();
        var schemaAdmin = scope.ServiceProvider.GetRequiredService<ISchemaAdmin>();

        var noteCode = AttributeCode.Create("note");
        var detailCode = AttributeCode.Create("detail");
        var detailsCode = AttributeCode.Create("details");
        var legacyCode = AttributeCode.Create("legacy");

        var createSchemaResult = await schemaAdmin.CreateAsync(
            new SchemaConfiguration
            {
                SchemaId = SchemaId.Client,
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

        var clientId = $"client_{Guid.NewGuid():N}";
        var client = new CreateClient { ClientId = clientId };
        client.ExtendedProperties.Set(detailCode, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["note"] = "ok" });
        client.ExtendedProperties.Set(detailsCode, (IReadOnlyList<object>)new List<object> { "5", "not-a-number" });
        client.ExtendedProperties.Set(legacyCode, "value");
        var createResult = await admin.CreateAsync(client, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        // Drift the schema: "detail.note" becomes Integer (stored "ok" no longer parses), "details"
        // becomes a list of Integer ("not-a-number" at index 1 no longer parses), and "legacy" is removed.
        var currentSchema = await schemaAdmin.GetAsync(SchemaId.Client, _ct);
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
        (await schemaAdmin.UpdateAsync(SchemaId.Client, driftedSchema, currentSchema.Version!.Value, _ct)).IsSuccess.ShouldBeTrue();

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
        message.ShouldContain("client");
        message.ShouldContain(clientId);
        message.ShouldContain(SchemaId.Client.Value);
        message.ShouldContain("detail.note");
        message.ShouldContain("details[1]");
        message.ShouldContain("legacy");
        message.ShouldNotContain("ok");
        message.ShouldNotContain("not-a-number");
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
        var admin = scope.ServiceProvider.GetRequiredService<IClientAdmin>();

        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };
        client.ExtendedProperties.Set(TestClientAttributes.Department, "Engineering");

        var result = await admin.CreateAsync(client, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed");
    }

    public async ValueTask InitializeAsync() => await _fixture.InitializeAsync();

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    private static readonly AttributeDefinition RequiredDepartment = new()
    {
        Code = AttributeCode.Create("required_department"),
        AttributeType = new ScalarAttributeType(ScalarDataType.String),
        IsRequired = true
    };

    private async Task<(ServiceProvider Provider, IClientAdmin Admin)> BuildProviderWithSchemaAsync(SchemaConfiguration schemaConfig)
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
            .AddClientConfigurationValidator<Duende.IdentityServer.Validation.NopClientConfigurationValidator>();

        services.AddSingleton<ISchemaStore>(new InMemorySchemaStore([schemaConfig]));

        var provider = services.BuildServiceProvider();
        var schema = provider.GetRequiredService<Duende.Storage.Schema.IStorageInstanceSchema>();
        await schema.MigrateAsync(_ct);

        var scope = provider.CreateScope();
        return (provider, scope.ServiceProvider.GetRequiredService<IClientAdmin>());
    }

    [Fact]
    public async Task create_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.Client, AttributeDefinitions = [RequiredDepartment] };
        var (provider, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = provider;

        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };

        var result = await admin.CreateAsync(client, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("Required attribute"));
    }

    [Fact]
    public async Task update_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.Client, AttributeDefinitions = [RequiredDepartment] };
        var (provider, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = provider;

        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };
        client.ExtendedProperties.Set(RequiredDepartment.Code, "Engineering");
        var createResult = await admin.CreateAsync(client, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Remove(RequiredDepartment.Code);

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors.ShouldNotBeNull();
        updateResult.Errors.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("Required attribute"));
    }

    [Fact]
    public async Task create_with_no_extended_properties_succeeds_when_the_schema_has_no_required_attribute()
    {
        var admin = _fixture.ClientAdmin;
        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };

        var result = await admin.CreateAsync(client, _ct);

        result.IsSuccess.ShouldBeTrue($"Create failed: {result}");
    }

    [Fact]
    public async Task update_with_no_extended_properties_succeeds_when_the_schema_has_no_required_attribute()
    {
        var admin = _fixture.ClientAdmin;
        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };
        var createResult = await admin.CreateAsync(client, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");
    }

    public static IEnumerable<object[]> Rejection_cases() =>
        ExtendedPropertyRejectionCases.Build(TestClientAttributes.Department.Code, TestClientAttributes.Detail.Code, TestClientAttributes.Details.Code)
            .Select(c => new object[] { c.Name, c.Value });

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task create_with_a_non_compliant_value_built_through_load_is_rejected_and_stores_nothing(string name, AttributeValue value)
    {
        var admin = _fixture.ClientAdmin;
        var clientId = $"client_{Guid.NewGuid():N}";
        var client = new CreateClient { ClientId = clientId };
        client.ExtendedProperties.Set(value);

        var result = await admin.CreateAsync(client, _ct);

        result.IsSuccess.ShouldBeFalse(name);
        result.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed);

        var getResult = await admin.GetByClientIdAsync(clientId, _ct);
        getResult.Found.ShouldBeFalse(name);
    }

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task update_with_a_non_compliant_value_built_through_load_is_rejected_and_leaves_the_client_unchanged(string name, AttributeValue value)
    {
        var admin = _fixture.ClientAdmin;
        var client = new CreateClient { ClientId = $"client_{Guid.NewGuid():N}" };
        client.ExtendedProperties.Set(TestClientAttributes.Department, "Engineering");

        var createResult = await admin.CreateAsync(client, _ct);
        createResult.IsSuccess.ShouldBeTrue(name);

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(value);

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse(name);
        updateResult.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed);

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue(name);
        var deptAttr = afterUpdate.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == TestClientAttributes.Department.Code);
        deptAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("Engineering", name);
    }

    public static IEnumerable<object[]> Nested_collision_cases()
    {
        var address = AttributeCode.Create("address");
        yield return
        [
            "nested complex value",
            AttributeValue.Load(address, (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
            {
                ["details"] = new Dictionary<string, object> { ["city"] = "Berlin", ["City"] = "Paris" }
            }),
            "Property 'city' in attribute 'address.details' is set by more than one key."
        ];
        yield return
        [
            "complex element of a nested list",
            AttributeValue.Load(address, (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
            {
                ["stops"] = new List<object> { new Dictionary<string, object> { ["city"] = "Berlin", ["City"] = "Paris" } }
            }),
            "Property 'city' in attribute 'address.stops[0]' is set by more than one key."
        ];
    }

    [Theory]
    [MemberData(nameof(Nested_collision_cases))]
    public async Task create_with_case_colliding_keys_in_a_nested_value_is_rejected_and_stores_nothing(string name, AttributeValue value, string expectedMessage)
    {
        var city = ComplexAttributeProperty.Of(ScalarDataType.String);
        var place = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("city")] = city
        });
        var schemaConfig = new SchemaConfiguration
        {
            SchemaId = SchemaId.Client,
            AttributeDefinitions =
            [
                new AttributeDefinition
                {
                    Code = AttributeCode.Create("address"),
                    AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                    {
                        [AttributeCode.Create("details")] = ComplexAttributeProperty.Of(place),
                        [AttributeCode.Create("stops")] = ComplexAttributeProperty.Of(new ListAttributeType(place))
                    })
                }
            ]
        };
        var (provider, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = provider;
        var clientId = $"client_{Guid.NewGuid():N}";
        var client = new CreateClient { ClientId = clientId };
        client.ExtendedProperties.Set(value);

        var result = await admin.CreateAsync(client, _ct);

        result.IsSuccess.ShouldBeFalse(name);
        result.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed && e.Message.Contains(expectedMessage));
        (await admin.GetByClientIdAsync(clientId, _ct)).Found.ShouldBeFalse(name);
    }
}
