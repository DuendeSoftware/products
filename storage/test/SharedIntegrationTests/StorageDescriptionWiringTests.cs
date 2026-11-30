// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text.Json;
using Duende.Storage.Internal;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Storage.IntegrationTests;

public partial class StorageDescriptionWiringTests
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    private Task<IStorageFixture> CreateProviderAsync(Action<IServiceCollection>? configureServices = null) =>
        FixtureFactory.CreateAsync(_ct, configureServices);

    [Fact]
    public async Task Description_lists_the_single_registered_instance_with_its_engine_and_categories()
    {
        var category = DataCategoryName.Create("some_category");

        await using var fixture = await CreateProviderAsync(services =>
            services.GetOrAddStorageInstanceRouter().AddMapping(category, StorageInstanceId.Default));

        var provider = fixture.ServiceProvider.GetRequiredService<IStorageDescriptionProvider>();
        var description = provider.GetDescription();

        var instance = description.Instances.ShouldHaveSingleItem();
        instance.Id.ShouldBe(StorageInstanceId.Default);
        instance.Engine.ShouldBe(ExpectedEngine);
        instance.EngineVersion.ShouldNotBeNullOrWhiteSpace();
        instance.DataCategories.ShouldBe([category]);
    }

    [Fact]
    public async Task Description_lists_each_configured_storage_instance_once()
    {
        var namedInstanceId = StorageInstanceId.Create("some_instance");
        var namedCategory = DataCategoryName.Create("some_category");

        await using var fixture = await CreateProviderAsync(services =>
        {
            _ = services.AddStorageInternal(namedInstanceId, FixtureFactory.AddStorageInstance);
            services.GetOrAddStorageInstanceRouter().AddMapping(namedCategory, namedInstanceId);
        });

        var provider = fixture.ServiceProvider.GetRequiredService<IStorageDescriptionProvider>();
        var description = provider.GetDescription();

        description.Instances.Count.ShouldBe(2);
        var defaultInstance = description.Instances.Where(x => x.Id == StorageInstanceId.Default).ShouldHaveSingleItem();
        defaultInstance.Engine.ShouldBe(ExpectedEngine);
        defaultInstance.DataCategories.ShouldBeEmpty();

        var namedInstance = description.Instances.Where(x => x.Id == namedInstanceId).ShouldHaveSingleItem();
        namedInstance.Engine.ShouldBe(ExpectedEngine);
        namedInstance.DataCategories.ShouldBe([namedCategory]);
    }

    [Fact]
    public async Task Description_never_exposes_the_connection_string_or_its_parts()
    {
        await using var fixture = await CreateProviderAsync();

        var provider = fixture.ServiceProvider.GetRequiredService<IStorageDescriptionProvider>();
        var description = provider.GetDescription();

        var json = JsonSerializer.Serialize(description);

        var connectionStrings = GetConnectionStrings(fixture).ToArray();
        connectionStrings.ShouldNotBeEmpty("the engine's fixture should expose at least one connection string to check against");

        foreach (var connectionString in connectionStrings)
        {
            json.ShouldNotContain(connectionString);

            foreach (var part in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var value = part.Split('=', 2, StringSplitOptions.TrimEntries) is [_, var v] ? v : part;

                // Boolean connection string flags (e.g. "TrustServerCertificate=True") are not
                // secrets, and coincidentally match unrelated booleans in the serialized DTOs
                // (e.g. StorageInstanceId's IsDefault), so they are excluded from this check.
                if (!string.IsNullOrWhiteSpace(value)
                    && value.Length > 2
                    && !bool.TryParse(value, out _))
                {
                    // Case-sensitive: a user name such as "postgres" must not match the
                    // engine name "PostgreSql".
                    json.ShouldNotContain(value, Case.Sensitive);
                }
            }
        }
    }
}
