// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Linq.Expressions;
using System.Reflection;
using Duende.IdentityServer.Licensing.V2;
using Duende.UserManagement.Internal.Licensing;
using Duende.UserManagement.Internal.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IdentityServer8.UnitTests.Licensing;

/// <summary>
/// <c>Duende.UserManagement.Internal.Licensing.LicensingModule</c> registers an unconfigured
/// <c>V2License</c> fallback (via <c>FallbackV2LicenseRegistration</c>) so User Management can be
/// added to a container without <c>AddIdentityServer</c>, for example in isolated unit tests. When
/// <c>AddIdentityServer</c> also registers the real, configured license (built from
/// <c>IdentityServerOptions.LicenseKey</c>) in the same container, it must be the one every consumer
/// resolves, regardless of whether User Management's fallback or IdentityServer's registration runs
/// first, and a license a host or customer registered directly must never be replaced.
/// </summary>
/// <remarks>
/// <para>
/// Genuine license keys are signed by Duende and validated against a public key embedded in the
/// closed-source Duende.Private.Licensing package (see the remarks on
/// <c>Duende.UserManagement.TestUserManagementLicense</c> in this repository), so no test project can
/// produce a <c>LicenseKey</c> string that parses into a configured license. These tests therefore
/// call the real module registration entry point
/// (<c>services.RegisterModule&lt;LicensingModule&gt;()</c>, the same one <c>AddUserManagement</c>
/// uses, accessible here via <c>InternalsVisibleTo</c>) for the User Management side, and the real
/// <see cref="FallbackV2LicenseRegistration.AddOrReplaceFallback"/> method, exactly as
/// <c>AddIdentityServer</c>'s Core.cs calls it, for the IdentityServer side, substituting a
/// reflection-built configured <c>V2License</c> for the one a genuine key would produce.
/// </para>
/// <para>
/// <c>V2License</c> itself is internal to Duende.Private.Licensing, which does not grant this test
/// project <c>InternalsVisibleTo</c>, so it is located and invoked by reflection, mirroring
/// <c>Duende.UserManagement.TestUserManagementLicense</c> and the sibling
/// <c>FallbackV2LicenseRegistrationOrderTests</c> in IdentityServer.UnitTests.
/// </para>
/// </remarks>
public class FallbackV2LicenseRegistrationOrderTests
{
    private static readonly Assembly IdentityServerAssembly = typeof(LicenseUsageTracker).Assembly;

    private static readonly Assembly LicensingAssembly = IdentityServerAssembly
        .GetReferencedAssemblies()
        .Where(a => a.Name == "Duende.Private.Licensing")
        .Select(Assembly.Load)
        .First();

    private static readonly Type V2LicenseType = LicensingAssembly.GetType("Duende.Private.Licencing.V2.V2License")!;

    private static readonly Type SkuEntitlementType =
        LicensingAssembly.GetType("Duende.Private.Licencing.V2.SkuEntitlement")!;

    private const string EntitledSkuId = "IS-001";
    private const string CustomerSkuId = "UM-999";

    [Fact]
    public void Configured_license_wins_when_user_management_licensing_is_registered_before_identity_server()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        // Real module registration: the same entry point AddUserManagement uses, registering the
        // unconfigured fallback before IdentityServer's real license is registered.
        services.RegisterModule<LicensingModule>();

        // Stands in for AddIdentityServer's Core.cs, which calls this exact method with a factory
        // built from the configured IdentityServerOptions.LicenseKey.
        InvokeAddOrReplaceFallback(services, CreateConfiguredLicense());

        services.TryAddSingleton(TimeProvider.System);

        using var sp = services.BuildServiceProvider();

        AssertResolvedLicenseIsConfigured(sp);
    }

    [Fact]
    public void Configured_license_wins_when_user_management_licensing_is_registered_after_identity_server()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        // Normal order: IdentityServer's real license registration runs before User Management's
        // module registration.
        InvokeAddOrReplaceFallback(services, CreateConfiguredLicense());

        services.RegisterModule<LicensingModule>();

        services.TryAddSingleton(TimeProvider.System);

        using var sp = services.BuildServiceProvider();

        AssertResolvedLicenseIsConfigured(sp);
    }

    [Fact]
    public void Customer_registered_license_instance_is_not_replaced()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var customerLicense = CreateConfiguredLicense(CustomerSkuId);
        services.AddSingleton(V2LicenseType, customerLicense);

        services.RegisterModule<LicensingModule>();
        InvokeAddOrReplaceFallback(services, CreateConfiguredLicense());

        services.TryAddSingleton(TimeProvider.System);

        using var sp = services.BuildServiceProvider();

        var resolved = sp.GetRequiredService(V2LicenseType);
        resolved.ShouldBeSameAs(customerLicense);
    }

    [Fact]
    public void Customer_registered_license_factory_is_not_replaced()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var customerLicense = CreateConfiguredLicense(CustomerSkuId);
        services.AddSingleton(V2LicenseType, _ => customerLicense);

        services.RegisterModule<LicensingModule>();
        InvokeAddOrReplaceFallback(services, CreateConfiguredLicense());

        services.TryAddSingleton(TimeProvider.System);

        using var sp = services.BuildServiceProvider();

        var resolved = sp.GetRequiredService(V2LicenseType);
        resolved.ShouldBeSameAs(customerLicense);
    }

    [Fact]
    public void Host_registered_license_instance_wins_when_fallback_is_registered_before_it_and_identity_server_runs_last()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        // User Management's fallback is registered first.
        services.RegisterModule<LicensingModule>();

        // The host then registers its own V2License instance directly.
        var hostLicense = CreateConfiguredLicense(CustomerSkuId);
        services.AddSingleton(V2LicenseType, hostLicense);

        // IdentityServer's registration runs last; it must not override the host's registration.
        InvokeAddOrReplaceFallback(services, CreateConfiguredLicense());

        services.TryAddSingleton(TimeProvider.System);

        using var sp = services.BuildServiceProvider();

        var resolved = sp.GetRequiredService(V2LicenseType);
        resolved.ShouldBeSameAs(hostLicense);
    }

    [Fact]
    public void Host_registered_license_factory_wins_when_fallback_is_registered_before_it_and_identity_server_runs_last()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        // User Management's fallback is registered first.
        services.RegisterModule<LicensingModule>();

        // The host then registers its own V2License factory directly.
        var hostLicense = CreateConfiguredLicense(CustomerSkuId);
        services.AddSingleton(V2LicenseType, _ => hostLicense);

        // IdentityServer's registration runs last; it must not override the host's registration.
        InvokeAddOrReplaceFallback(services, CreateConfiguredLicense());

        services.TryAddSingleton(TimeProvider.System);

        using var sp = services.BuildServiceProvider();

        var resolved = sp.GetRequiredService(V2LicenseType);
        resolved.ShouldBeSameAs(hostLicense);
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

    private static void InvokeAddOrReplaceFallback(IServiceCollection services, object configuredLicense)
    {
        var funcType = typeof(Func<,>).MakeGenericType(typeof(IServiceProvider), V2LicenseType);
        var parameter = Expression.Parameter(typeof(IServiceProvider), "sp");
        var body = Expression.Constant(configuredLicense, V2LicenseType);
        var factory = Expression.Lambda(funcType, body, parameter).Compile();

        typeof(FallbackV2LicenseRegistration).GetMethod("AddOrReplaceFallback")!.Invoke(null, [services, factory]);
    }

    private static object CreateConfiguredLicense(string skuId = EntitledSkuId)
    {
        var listType = typeof(List<>).MakeGenericType(SkuEntitlementType);
        var list = (System.Collections.IList)Activator.CreateInstance(listType)!;
        list.Add(Activator.CreateInstance(SkuEntitlementType,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
            [skuId, (int?)null, (int?)null], null)!);

        return Activator.CreateInstance(V2LicenseType,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
            [
                "P-003", "Test Company", "test@test.com", 1,
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1), list
            ], null)!;
    }
}
