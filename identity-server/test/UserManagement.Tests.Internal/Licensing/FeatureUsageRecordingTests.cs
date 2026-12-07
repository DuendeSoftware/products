// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.Licensing.V2;
using Duende.UserManagement;
using Duende.UserManagement.Internal.Licensing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Duende.Platform.UserManagement.Licensing;

public sealed class FeatureUsageRecordingTests
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

    [Fact]
    public void No_feature_is_recorded_before_any_check()
    {
        using var services = BuildServices();
        var tracker = services.GetRequiredService<LicenseUsageTracker>();

        tracker.FeatureSkusUsed.ShouldBeEmpty();
    }

    [Fact]
    public void Profiles_feature_is_recorded_after_profiles_check()
    {
        using var services = BuildServices();
        var validator = services.GetRequiredService<UserManagementLicenseValidator>();
        var tracker = services.GetRequiredService<LicenseUsageTracker>();

        _ = validator.ValidateProfiles();

        tracker.FeatureSkusUsed.ShouldContain("UM-002");
    }

    [Fact]
    public void Account_lockout_check_is_not_recorded()
    {
        using var services = BuildServices();
        var validator = services.GetRequiredService<UserManagementLicenseValidator>();
        var tracker = services.GetRequiredService<LicenseUsageTracker>();

        _ = validator.ValidateAccountLockout();

        tracker.FeatureSkusUsed.ShouldNotContain("UM-009");
    }

    [Fact]
    public async Task User_count_is_recorded_after_count_check()
    {
        var counter = new FixedUserCountProvider(10);
        using var services = BuildServices(counter);
        var validator = services.GetRequiredService<UserManagementLicenseValidator>();
        var tracker = services.GetRequiredService<LicenseUsageTracker>();

        tracker.UserCount.ShouldBeNull();

        await validator.TryStartUserCountCheck().ShouldNotBeNull().WaitAsync(TimeSpan.FromSeconds(30));

        tracker.UserCount.ShouldNotBeNull();
        tracker.UserCount!.Count.ShouldBe(10);
    }

    private ServiceProvider BuildServices(IUserCountProvider? userCountProvider = null)
    {
        var services = new ServiceCollection();
        _ = services.AddLogging();
        _ = services.AddSingleton<TimeProvider>(_time);
        LicensingModule.Register(services);
        if (userCountProvider is not null)
        {
            _ = services.RemoveAll<IUserCountProvider>();
            _ = services.AddSingleton(userCountProvider);
        }

        _ = TestUserManagementLicense.Create().Register(services, _time);
        return services.BuildServiceProvider();
    }

    private sealed class FixedUserCountProvider(long total) : IUserCountProvider
    {
        public Task<long> GetUserCountAsync(Ct ct) => Task.FromResult(total);
    }
}
