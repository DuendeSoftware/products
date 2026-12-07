// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Licensing.V2;
using Duende.Private.Licencing.V2;
using Duende.UserManagement.Internal.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Duende.UserManagement.Internal.Licensing;

internal sealed class LicensingModule : IDuendeModule
{
    public static void Register(IServiceCollection services)
    {
        FallbackV2LicenseRegistration.TryAddFallback(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<LicenseValidator>();
        services.TryAddSingleton<LicenseUsageTracker>();
        services.TryAddScoped<IUserCountProvider, StorageUserCountProvider>();
        services.TryAddSingleton<UserManagementLicenseValidator>();
    }
}
