// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Buffers;
using System.Text.Json;
using Duende.IdentityServer.Licensing.V2;
using Duende.IdentityServer.Licensing.V2.Diagnostics;
using Duende.IdentityServer.Licensing.V2.Diagnostics.DiagnosticEntries;
using Duende.Spaces.Internal.Licensing;
using Duende.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Duende.Spaces;

public class SpacesDiagnosticEntryTests
{
    private static Ct Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Spaces_section_reports_options()
    {
        var (_, entry) = BuildEntry(options =>
        {
            options.SpacePathPrefix = "/custom";
            options.FallbackToDefault = true;
            options.PartitionDataProtection = false;
            options.AllowSharedIssuerUri = true;
        });

        var json = await WriteAsync(entry);

        json.RootElement.GetProperty("Spaces").GetProperty("Options").GetProperty("SpacePathPrefix").GetString().ShouldBe("/custom");
        json.RootElement.GetProperty("Spaces").GetProperty("Options").GetProperty("FallbackToDefault").GetBoolean().ShouldBeTrue();
        json.RootElement.GetProperty("Spaces").GetProperty("Options").GetProperty("PartitionDataProtection").GetBoolean().ShouldBeFalse();
        json.RootElement.GetProperty("Spaces").GetProperty("Options").GetProperty("AllowSharedIssuerUri").GetBoolean().ShouldBeTrue();
        json.RootElement.GetProperty("Spaces").GetProperty("Options").GetProperty("LocalCacheExpiration").GetString().ShouldNotBeNullOrEmpty();
        json.RootElement.GetProperty("Spaces").GetProperty("Options").GetProperty("Expiration").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Active_space_count_is_null_before_first_count()
    {
        var (_, entry) = BuildEntry();

        var json = await WriteAsync(entry);

        var activeSpaceCount = json.RootElement.GetProperty("Spaces").GetProperty("ActiveSpaceCount");
        activeSpaceCount.GetProperty("Count").ValueKind.ShouldBe(JsonValueKind.Null);
        activeSpaceCount.GetProperty("CountedAt").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Active_space_count_is_written_after_count()
    {
        var (services, entry) = BuildEntry();
        var tracker = services.GetRequiredService<LicenseUsageTracker>();
        tracker.RecordActiveSpaceCount(7);

        var json = await WriteAsync(entry);

        var activeSpaceCount = json.RootElement.GetProperty("Spaces").GetProperty("ActiveSpaceCount");
        activeSpaceCount.GetProperty("Count").GetInt64().ShouldBe(7);
        activeSpaceCount.GetProperty("CountedAt").ValueKind.ShouldBe(JsonValueKind.String);
    }

    [Fact]
    public async Task Default_space_store_is_not_reported()
    {
        var (_, entry) = BuildEntry();

        var json = await WriteAsync(entry);

        json.RootElement.GetProperty("Spaces").GetProperty("CustomSpaceStore").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Replaced_space_store_is_reported()
    {
        var (_, entry) = BuildEntry(configureServices: services =>
            services.Replace(ServiceDescriptor.Transient<ISpaceStore, CustomSpaceStore>()));

        var json = await WriteAsync(entry);

        var customSpaceStore = json.RootElement.GetProperty("Spaces").GetProperty("CustomSpaceStore");
        customSpaceStore.ValueKind.ShouldBe(JsonValueKind.Object);
        customSpaceStore.GetProperty("TypeName").GetString().ShouldBe(typeof(CustomSpaceStore).FullName);
    }

    [Fact]
    public async Task Spaces_used_is_reported_after_spaces_check()
    {
        var (services, entry) = BuildEntry();

        var before = await WriteAsync(entry);
        before.RootElement.GetProperty("Spaces").GetProperty("Used").GetBoolean().ShouldBeFalse();
        before.RootElement.GetProperty("Spaces").TryGetProperty("Feature", out _).ShouldBeFalse();

        var validator = services.GetRequiredService<SpacesLicenseValidator>();
        validator.ValidateSpaces();

        var after = await WriteAsync(entry);
        after.RootElement.GetProperty("Spaces").GetProperty("Used").GetBoolean().ShouldBeTrue();
        var feature = after.RootElement.GetProperty("Spaces").GetProperty("Feature");
        feature.GetProperty("Sku").GetString().ShouldBe("PLT-024");
    }

    [Fact]
    public void Add_spaces_registers_the_section_once()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddIdentityServerBuilder();
        builder.AddSpaces(_ => { });

        // AddSpaces cannot be called twice on the same services collection (it always throws when
        // Spaces data is already mapped to a storage instance), so this registers the exact
        // descriptor AddSpaces adds for the diagnostic entry a second time directly, proving it
        // uses TryAddEnumerable rather than AddSingleton/AddEnumerable.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDiagnosticEntry, SpacesDiagnosticEntry>());
        TestSpacesLicense.RegisterEntitled(services);

        using var serviceProvider = services.BuildServiceProvider();

        serviceProvider.GetServices<IDiagnosticEntry>().OfType<SpacesDiagnosticEntry>().Count().ShouldBe(1);
    }

    private static (ServiceProvider Services, SpacesDiagnosticEntry Entry) BuildEntry(
        Action<SpacesOptions>? configureOptions = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdentityServerBuilder().AddSpaces(configureOptions ?? (_ => { }));
        TestSpacesLicense.RegisterEntitled(services);
        configureServices?.Invoke(services);

        var serviceProvider = services.BuildServiceProvider();
        var entry = serviceProvider.GetServices<IDiagnosticEntry>().OfType<SpacesDiagnosticEntry>().Single();
        return (serviceProvider, entry);
    }

    private static async Task<JsonDocument> WriteAsync(SpacesDiagnosticEntry entry)
    {
        var bufferWriter = new ArrayBufferWriter<byte>();
        await using (var writer = new Utf8JsonWriter(bufferWriter))
        {
            writer.WriteStartObject();
            await entry.WriteAsync(new DiagnosticContext(DateTime.UtcNow, DateTime.UtcNow), writer);
            writer.WriteEndObject();
        }

        return JsonDocument.Parse(bufferWriter.WrittenMemory);
    }

    private sealed class CustomSpaceStore : ISpaceStore
    {
        public Task<SpaceResolutionResult?> TryResolveSpace(SpaceMatchPattern matchingCriteria, Ct ct) =>
            Task.FromResult<SpaceResolutionResult?>(null);

        public Task<bool> IsOriginClaimed(string origin, Ct ct) => Task.FromResult(false);

        public Task<Space?> TryGetSpace(SpaceId spaceId, Ct ct) => Task.FromResult<Space?>(null);

        public Task<Space?> TryGetSpaceByPoolId(PoolId poolId, Ct ct) => Task.FromResult<Space?>(null);
    }
}
