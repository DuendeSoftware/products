// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Private.Licencing.V2;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Duende.IdentityServer.Licensing.V2;

/// <summary>
/// Registers an unconfigured <see cref="V2License"/> as a fallback for modules (such as User Management or
/// Spaces) that can be registered without <c>AddIdentityServer</c>, for example in isolated unit tests.
/// </summary>
/// <remarks>
/// <para>
/// The fallback is registered with <see cref="ServiceCollectionDescriptorExtensions.TryAddSingleton{TService}(IServiceCollection, Func{IServiceProvider, TService})"/>,
/// so it only takes effect when nothing else has already registered a <see cref="V2License"/>.
/// </para>
/// <para>
/// When <c>AddIdentityServer</c> later registers the real, configured <see cref="V2License"/> (built from
/// the configured license key), it must win over this fallback regardless of registration
/// order. <see cref="AddOrReplaceFallback"/> recognizes this fallback's descriptor (by reference-comparing the
/// factory) and replaces it, so the real license always wins. A license a host or customer registered directly
/// is never a match here (its factory is a different delegate instance), so it is left untouched.
/// </para>
/// </remarks>
internal static class FallbackV2LicenseRegistration
{
    private static readonly Func<IServiceProvider, V2License> FallbackFactory = sp =>
    {
        var logger = sp.GetRequiredService<ILogger<V2LicenseAccessor>>();
        var accessor = new V2LicenseAccessor(() => null, logger);
        return accessor.Current;
    };

    /// <summary>
    /// Registers an unconfigured <see cref="V2License"/>, unless a <see cref="V2License"/> is already registered.
    /// </summary>
    public static void TryAddFallback(IServiceCollection services) => services.TryAddSingleton(FallbackFactory);

    /// <summary>
    /// Registers the real, configured <see cref="V2License"/>. If this fallback's unconfigured license is already
    /// registered, it is replaced so the real license wins regardless of registration order. A <see cref="V2License"/>
    /// registered by anything else (a host, a customer, or this method itself having already run) is left as-is.
    /// </summary>
    public static void AddOrReplaceFallback(IServiceCollection services, Func<IServiceProvider, V2License> realFactory)
    {
        // The effective registration is the last non-keyed V2License descriptor: that's the one the
        // container resolves. Only that one matters for deciding whether to replace the fallback or
        // leave an existing registration (the host's or IdentityServer's own, from a prior call) alone.
        var effective = services.LastOrDefault(d => d.ServiceType == typeof(V2License) && !d.IsKeyedService);

        if (effective is null)
        {
            services.TryAddSingleton(realFactory);
            return;
        }

        if (ReferenceEquals(effective.ImplementationFactory, FallbackFactory))
        {
            // Only the fallback (possibly registered more than once) is present: remove every fallback
            // descriptor and add the real one, so stray fallback descriptors can't affect resolution.
            for (var i = services.Count - 1; i >= 0; i--)
            {
                var descriptor = services[i];
                if (descriptor.ServiceType == typeof(V2License) && !descriptor.IsKeyedService
                    && ReferenceEquals(descriptor.ImplementationFactory, FallbackFactory))
                {
                    services.RemoveAt(i);
                }
            }

            services.Add(ServiceDescriptor.Singleton(realFactory));
        }

        // Otherwise a non-fallback registration (the host's, or IdentityServer's own from a previous
        // call) is already effective: leave it as-is, so it keeps winning.
    }
}
