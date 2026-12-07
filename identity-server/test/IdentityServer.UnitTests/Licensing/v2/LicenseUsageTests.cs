// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.Licensing.V2;

namespace IdentityServer.UnitTests.Licensing.V2;

public class LicenseUsageTests
{
    private LicenseUsageTracker _licenseUsageTracker;

    private void Init() => _licenseUsageTracker = LicenseUsageTracker.CreateForTests();

    [Fact]
    public void used_features_are_reported()
    {
        Init();

        _licenseUsageTracker.KeyManagementUsed();
        _licenseUsageTracker.ParUsed();
        _licenseUsageTracker.ResourceIsolationUsed();
        _licenseUsageTracker.DynamicProvidersUsed();
        _licenseUsageTracker.CibaUsed();
        _licenseUsageTracker.ServerSideSessionsUsed();
        _licenseUsageTracker.DPoPUsed();

        var summary = _licenseUsageTracker.GetSummary();

        summary.FeaturesUsed.Count.ShouldBe(7);
        summary.FeaturesUsed.ShouldContain("Automatic Key Management");
        summary.FeaturesUsed.ShouldContain("PAR (RFC 9126)");
        summary.FeaturesUsed.ShouldContain("Server-side Sessions");
        summary.FeaturesUsed.ShouldContain("Resource Isolation");
        summary.FeaturesUsed.ShouldContain("Dynamic Providers");
        summary.FeaturesUsed.ShouldContain("CIBA");
        summary.FeaturesUsed.ShouldContain("DPoP (RFC 9449)");
    }

    [Fact]
    public void used_clients_are_reported()
    {
        Init();

        _licenseUsageTracker.ClientUsed("mvc.code");
        _licenseUsageTracker.ClientUsed("mvc.dpop");

        var summary = _licenseUsageTracker.GetSummary();

        summary.ClientsUsed.Count.ShouldBe(2);
        summary.ClientsUsed.ShouldContain("mvc.code");
        summary.ClientsUsed.ShouldContain("mvc.dpop");
    }

    [Fact]
    public void used_issuers_are_reported()
    {
        Init();

        _licenseUsageTracker.IssuerUsed("https://localhost:5001");
        _licenseUsageTracker.IssuerUsed("https://acme.com");

        var summary = _licenseUsageTracker.GetSummary();

        summary.IssuersUsed.Count.ShouldBe(2);
        summary.IssuersUsed.ShouldContain("https://localhost:5001");
        summary.IssuersUsed.ShouldContain("https://acme.com");
    }

    [Fact]
    public void resource_indicator_used_tracks_feature()
    {
        Init();

        _licenseUsageTracker.ResourceIndicatorUsed("https://api.example.com");

        var summary = _licenseUsageTracker.GetSummary();

        summary.FeaturesUsed.ShouldContain("Resource Isolation");
    }

    [Fact]
    public void null_resource_indicator_does_not_track()
    {
        Init();

        _licenseUsageTracker.ResourceIndicatorUsed(null);

        var summary = _licenseUsageTracker.GetSummary();

        summary.FeaturesUsed.ShouldBeEmpty();
    }

    [Fact]
    public void No_feature_is_recorded_before_any_check()
    {
        Init();

        _licenseUsageTracker.FeatureSkusUsed.ShouldBeEmpty();
    }

    [Fact]
    public void Profiles_feature_is_recorded_after_profiles_check()
    {
        Init();

        _licenseUsageTracker.FeatureUsed("UM_002");

        _licenseUsageTracker.FeatureSkusUsed.ShouldContain("UM_002");
    }

    [Fact]
    public void User_count_is_recorded_after_count_check()
    {
        Init();

        _licenseUsageTracker.UserCount.ShouldBeNull();

        _licenseUsageTracker.RecordUserCount(42);

        _licenseUsageTracker.UserCount.ShouldNotBeNull();
        _licenseUsageTracker.UserCount!.Count.ShouldBe(42);
    }

    [Fact]
    public void Active_space_count_is_recorded_after_count_check()
    {
        Init();

        _licenseUsageTracker.ActiveSpaceCount.ShouldBeNull();

        _licenseUsageTracker.RecordActiveSpaceCount(7);

        _licenseUsageTracker.ActiveSpaceCount.ShouldNotBeNull();
        _licenseUsageTracker.ActiveSpaceCount!.Count.ShouldBe(7);
    }
}
