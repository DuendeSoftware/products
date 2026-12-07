// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Reflection;
using Duende.IdentityServer.Licensing.V2;
using Duende.IdentityServer.Licensing.V2.Diagnostics.DiagnosticEntries;
using Duende.UserManagement;
using Duende.UserManagement.Internal.Licensing;
using Microsoft.Extensions.DependencyInjection;

namespace IdentityServer8.UnitTests.Diagnostics;

/// <summary>
/// Classifies every UM-prefixed SKU id as either reported under <c>UserManagement.FeaturesUsed</c>
/// (<see cref="UserManagementDiagnosticEntry.ReportableSkuIds"/>) or explicitly excluded
/// (<see cref="UserManagementDiagnosticEntry.ExcludedUmSkuIds"/>), so a new UM SKU cannot silently go
/// unreported, and that every recorded feature usage on <see cref="UserManagementLicenseValidator"/> maps to
/// a reportable SKU, so a new caller for an excluded SKU cannot silently start being reported (or vice versa).
/// </summary>
public sealed class UserManagementSkuClassificationTests
{
    // Read from the licensing package's SKU catalog by reflection (see SkuCatalog), not hand-maintained,
    // so a new UM SKU added to the catalog is picked up automatically instead of needing this test updated.
    private static readonly IReadOnlyList<string> AllUmSkuIds = SkuCatalog.IdsWithPrefix("UM-");

    [Fact]
    public void Every_um_sku_in_the_catalog_is_reportable_or_excluded()
    {
        AllUmSkuIds.ShouldNotBeEmpty();

        var reportable = UserManagementDiagnosticEntry.ReportableSkuIds;
        var excluded = UserManagementDiagnosticEntry.ExcludedUmSkuIds;

        var uncovered = AllUmSkuIds.Where(id => !reportable.Contains(id) && !excluded.Contains(id)).ToList();
        uncovered.ShouldBeEmpty();

        var doubleCounted = AllUmSkuIds.Where(id => reportable.Contains(id) && excluded.Contains(id)).ToList();
        doubleCounted.ShouldBeEmpty();
    }

    // Every internal Validate* feature method on UserManagementLicenseValidator that calls FeatureUsed must
    // record an id from ReportableSkuIds (so WriteFeaturesUsed can surface it), and every method whose SKU is
    // excluded must not call FeatureUsed at all (so a new caller for an excluded SKU cannot silently start
    // being reported without ReportableSkuIds/ExcludedUmSkuIds being updated to match).
    [Fact]
    public void Every_recorded_um_feature_is_reportable()
    {
        var time = TimeProvider.System;
        var services = new ServiceCollection();
        _ = services.AddLogging();
        _ = services.AddSingleton(time);
        LicensingModule.Register(services);
        _ = TestUserManagementLicense.Create().Register(services, time);
        using var provider = services.BuildServiceProvider();

        var validator = provider.GetRequiredService<UserManagementLicenseValidator>();
        var tracker = provider.GetRequiredService<LicenseUsageTracker>();

        var methods = typeof(UserManagementLicenseValidator)
            .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(m => m.Name.StartsWith("Validate", StringComparison.Ordinal)
                        && m.ReturnType == typeof(bool)
                        && m.GetParameters().Length == 0)
            .ToList();

        methods.ShouldNotBeEmpty();

        foreach (var method in methods)
        {
            var before = tracker.FeatureSkusUsed.ToHashSet();

            _ = method.Invoke(validator, []);

            var recorded = tracker.FeatureSkusUsed.Except(before).ToList();

            foreach (var skuId in recorded)
            {
                UserManagementDiagnosticEntry.ReportableSkuIds.ShouldContain(skuId,
                    $"{method.Name} recorded {skuId}, which is not in ReportableSkuIds");
            }
        }
    }
}
