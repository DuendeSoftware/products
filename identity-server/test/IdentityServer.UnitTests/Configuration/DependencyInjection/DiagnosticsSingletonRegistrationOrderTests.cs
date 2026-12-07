// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Linq.Expressions;
using System.Reflection;
using Duende.IdentityServer;
using Duende.IdentityServer.Licensing.V2;
using Duende.IdentityServer.Licensing.V2.Diagnostics;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace UnitTests.Configuration.DependencyInjection;

/// <summary>
/// <see cref="LicenseUsageTracker"/>, <see cref="ServiceCollectionAccessor"/> and
/// <see cref="ServiceRegistrationInspector"/> are registered both by <c>AddIdentityServer()</c> (Core.cs) and
/// by <c>AddUserManagement</c>/<c>AddSpaces</c>, which may run before or after Core's registration depending
/// on how a host builds its builder. All three registrations must use <c>TryAdd</c> so exactly one descriptor
/// exists regardless of order, and every consumer (validators, diagnostics entries, the public
/// <c>LicenseUsageSummary</c>) resolves the same instance.
/// </summary>
public class DiagnosticsSingletonRegistrationOrderTests
{
    [Fact]
    public void LicenseUsageTracker_is_registered_exactly_once_regardless_of_registration_order()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        // Simulates AddUserManagement's LicensingModule (or AddSpaces) registering the tracker before
        // AddIdentityServer() runs.
        services.TryAddSingleton<LicenseUsageTracker>();

        var builder = services.AddIdentityServer();
        builder.AddSpaces(_ => { });

        services.Count(d => d.ServiceType == typeof(LicenseUsageTracker)).ShouldBe(1);
    }

    [Fact]
    public void ServiceCollectionAccessor_is_registered_exactly_once_regardless_of_registration_order()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        services.TryAddSingleton(new ServiceCollectionAccessor(services));

        var builder = services.AddIdentityServer();
        builder.AddSpaces(_ => { });

        services.Count(d => d.ServiceType == typeof(ServiceCollectionAccessor)).ShouldBe(1);
    }

    [Fact]
    public async Task Validators_diagnostics_and_license_usage_summary_resolve_the_same_tracker_instance()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        // Pre-register the tracker, as if AddUserManagement/AddSpaces ran first.
        services.TryAddSingleton<LicenseUsageTracker>();

        var builder = services.AddIdentityServer();
        builder.AddLicenseSummary();
        builder.AddStorage(storage => storage.AddSqliteInMemory());

        await using var sp = services.BuildServiceProvider();

        var tracker = sp.GetRequiredService<LicenseUsageTracker>();
        var summaryBefore = sp.GetRequiredService<Duende.IdentityServer.Licensing.LicenseUsageSummary>();
        summaryBefore.FeaturesUsed.ShouldBeEmpty();

        tracker.FeatureUsed("UM-002");

        var fromProvider = sp.GetRequiredService<LicenseUsageTracker>();
        fromProvider.ShouldBeSameAs(tracker);

        // The public summary is produced from the same tracker: a feature recorded on the instance
        // resolved earlier must be reflected in a freshly-resolved summary too.
        var summaryAfter = sp.GetRequiredService<Duende.IdentityServer.Licensing.LicenseUsageSummary>();
        summaryAfter.FeaturesUsed.Count.ShouldBe(1);
    }
}

/// <summary>
/// <see cref="Duende.UserManagement.Internal.Licensing.LicensingModule"/> registers an unconfigured
/// <c>V2License</c> fallback (via <see cref="FallbackV2LicenseRegistration"/>) so User Management and Spaces
/// can be added to a container without <c>AddIdentityServer</c>, for example in isolated unit tests. When
/// <c>AddIdentityServer</c> also runs in the same container, its real license (built from
/// <c>IdentityServerOptions.LicenseKey</c>) must be the one every consumer resolves, regardless of whether
/// User Management's fallback or IdentityServer's real registration runs first.
/// </summary>
public class FallbackV2LicenseRegistrationOrderTests
{
    private static readonly Assembly IdentityServerAssembly = typeof(LicenseUsageTracker).Assembly;

    // Mirrors IdentityServer.UnitTests.Licensing.V2.TestLicense: these types live in the closed-source
    // Duende.Private.Licensing package, which this test project does not reference directly, so they must
    // be located and invoked via reflection.
    private static readonly Assembly LicensingAssembly = IdentityServerAssembly
        .GetReferencedAssemblies()
        .Where(a => a.Name == "Duende.Private.Licensing")
        .Select(Assembly.Load)
        .First();

    private static readonly Type V2LicenseType = LicensingAssembly.GetType("Duende.Private.Licencing.V2.V2License")!;

    private static readonly Type SkuEntitlementType =
        LicensingAssembly.GetType("Duende.Private.Licencing.V2.SkuEntitlement")!;

    private static readonly Type FallbackRegistrationType =
        IdentityServerAssembly.GetType("Duende.IdentityServer.Licensing.V2.FallbackV2LicenseRegistration")!;

    private const string EntitledSkuId = "IS-001";

    [Fact]
    public void Configured_license_is_used_when_user_management_licensing_is_registered_first()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        // Simulates AddUserManagement/AddSpaces's LicensingModule registering its unconfigured fallback
        // before AddIdentityServer runs.
        InvokeTryAddFallback(services);
        InvokeAddOrReplaceFallback(services, CreateConfiguredLicense());

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<LicenseUsageTracker>();

        using var sp = services.BuildServiceProvider();

        AssertResolvedLicenseIsConfigured(sp);
    }

    [Fact]
    public void Configured_license_is_used_when_identity_server_licensing_is_registered_first()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        // Simulates AddIdentityServer registering the real, configured license before
        // AddUserManagement/AddSpaces's LicensingModule registers its unconfigured fallback.
        InvokeAddOrReplaceFallback(services, CreateConfiguredLicense());
        InvokeTryAddFallback(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<LicenseUsageTracker>();

        using var sp = services.BuildServiceProvider();

        AssertResolvedLicenseIsConfigured(sp);
    }

    private static void AssertResolvedLicenseIsConfigured(ServiceProvider sp)
    {
        var license = sp.GetRequiredService(V2LicenseType);
        var isConfigured = (bool)V2LicenseType.GetProperty("IsConfigured")!.GetValue(license)!;
        isConfigured.ShouldBeTrue();

        var tracker = sp.GetRequiredService<LicenseUsageTracker>();
        tracker.EntitledSkuIds.ShouldNotBeEmpty();
        tracker.EntitledSkuIds.ShouldContain(EntitledSkuId);
    }

    private static void InvokeTryAddFallback(IServiceCollection services) =>
        FallbackRegistrationType.GetMethod("TryAddFallback")!.Invoke(null, [services]);

    private static void InvokeAddOrReplaceFallback(IServiceCollection services, object configuredLicense)
    {
        var funcType = typeof(Func<,>).MakeGenericType(typeof(IServiceProvider), V2LicenseType);
        var parameter = Expression.Parameter(typeof(IServiceProvider), "sp");
        var body = Expression.Constant(configuredLicense, V2LicenseType);
        var factory = Expression.Lambda(funcType, body, parameter).Compile();

        FallbackRegistrationType.GetMethod("AddOrReplaceFallback")!.Invoke(null, [services, factory]);
    }

    private static object CreateConfiguredLicense()
    {
        var listType = typeof(List<>).MakeGenericType(SkuEntitlementType);
        var list = (System.Collections.IList)Activator.CreateInstance(listType)!;
        list.Add(Activator.CreateInstance(SkuEntitlementType,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
            [EntitledSkuId, (int?)null, (int?)null], null)!);

        return Activator.CreateInstance(V2LicenseType,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
            [
                "P-003", "Test Company", "test@test.com", 1,
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1), list
            ], null)!;
    }
}
