// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.Licensing.V2.Diagnostics.DiagnosticEntries;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace IdentityServer.UnitTests.Licensing.V2.DiagnosticEntries;

public class StorageDiagnosticEntryTests
{
    [Fact]
    public async Task Storage_section_is_omitted_when_no_storage_instance_is_registered()
    {
        var services = new ServiceCollection();
        var subject = new StorageDiagnosticEntry(services.BuildServiceProvider());

        var result = await DiagnosticEntryTestHelper.WriteEntryToJson(subject);

        result.RootElement.TryGetProperty("Storage", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Storage_section_lists_each_instance_with_engine_and_categories()
    {
        var instance = new StorageInstanceDescription(
            StorageInstanceId.Create("configuration"),
            "Sqlite",
            "3.46.0",
            [DataCategoryName.Create("clients"), DataCategoryName.Create("resources")]);
        var description = new StorageDescription("1.0", [instance]);

        var services = new ServiceCollection();
        services.AddSingleton<IStorageDescriptionProvider>(new StubStorageDescriptionProvider(description));
        var subject = new StorageDiagnosticEntry(services.BuildServiceProvider());

        var result = await DiagnosticEntryTestHelper.WriteEntryToJson(subject);

        var storage = result.RootElement.GetProperty("Storage");
        var instances = storage.GetProperty("Instances").EnumerateArray().ToList();
        instances.Count.ShouldBe(1);
        instances[0].GetProperty("Id").GetString().ShouldBe("configuration");
        instances[0].GetProperty("Engine").GetString().ShouldBe("Sqlite");
        instances[0].GetProperty("EngineVersion").GetString().ShouldBe("3.46.0");
        instances[0].GetProperty("DataCategories").EnumerateArray().Select(e => e.GetString())
            .ShouldBe(["clients", "resources"]);
    }

    [Fact]
    public async Task Storage_section_describes_a_real_sqlite_instance()
    {
        var services = new ServiceCollection();
        services.AddStorageInternal(storage => storage.AddSqliteInMemory());
        var subject = new StorageDiagnosticEntry(services.BuildServiceProvider());

        var result = await DiagnosticEntryTestHelper.WriteEntryToJson(subject);

        result.RootElement.TryGetProperty("Storage", out var storage).ShouldBeTrue();
        var instances = storage.GetProperty("Instances").EnumerateArray().ToList();
        instances.Count.ShouldBe(1);
        instances[0].GetProperty("Id").GetString().ShouldBe(StorageInstanceId.Default.Value);
        instances[0].GetProperty("Engine").GetString().ShouldBe("Sqlite");
    }

    private class StubStorageDescriptionProvider(StorageDescription description) : IStorageDescriptionProvider
    {
        public StorageDescription GetDescription() => description;
    }
}
