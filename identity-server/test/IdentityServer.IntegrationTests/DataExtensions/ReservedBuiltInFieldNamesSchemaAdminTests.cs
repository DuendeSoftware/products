// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Stores.Storage;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.IntegrationTests.DataExtensions;

/// <summary>
/// Tests verifying that <see cref="ISchemaAdmin"/>, backed by real (Sqlite) storage, rejects a schema
/// attribute definition whose code collides with a built-in search field.
/// </summary>
public sealed class ReservedBuiltInFieldNamesSchemaAdminTests
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task schema_admin_create_rejects_a_reserved_code()
    {
        await using var provider = await CreateDynamicSchemaProviderAsync();
        var schemaAdmin = provider.GetRequiredService<ISchemaAdmin>();

        var result = await schemaAdmin.CreateAsync(new SchemaConfiguration
        {
            SchemaId = SchemaId.Client,
            AttributeDefinitions = [new TypedAttributeDefinition<bool>(AttributeCode.Create("enabled"), new ScalarAttributeType(ScalarDataType.Boolean))]
        }, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("enabled"));
    }

    [Fact]
    public async Task schema_admin_update_rejects_a_reserved_code()
    {
        await using var provider = await CreateDynamicSchemaProviderAsync();
        var schemaAdmin = provider.GetRequiredService<ISchemaAdmin>();

        var createResult = await schemaAdmin.CreateAsync(new SchemaConfiguration
        {
            SchemaId = SchemaId.Client,
            AttributeDefinitions = [new TypedAttributeDefinition<string>(AttributeCode.Create("department"), new ScalarAttributeType(ScalarDataType.String))]
        }, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await schemaAdmin.GetAsync(SchemaId.Client, _ct);
        var schema = getResult.Item!;
        schema.AttributeDefinitions.Add(new TypedAttributeDefinition<string>(AttributeCode.Create("clientName"), new ScalarAttributeType(ScalarDataType.String)));

        var updateResult = await schemaAdmin.UpdateAsync(SchemaId.Client, schema, createResult.Version!.Value, _ct);

        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors.ShouldNotBeNull();
        updateResult.Errors.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("clientName"));
    }

    private async Task<ServiceProvider> CreateDynamicSchemaProviderAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var dbName = $"schema_reserved_{Guid.NewGuid():N}";
        services.AddIdentityServer()
            .AddStorage(storage => storage.AddSqlite(opt => opt.ConnectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared"))
            .AddConfigurationStorage()
            .AddOperationalStorage()
            .AddDynamicSchemas();

        var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<Duende.Storage.Schema.IStorageInstanceSchema>().MigrateAsync(_ct);
        return provider;
    }
}
