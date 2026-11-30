// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Duende.Storage.Internal;

/// <summary>
/// Extension methods for obtaining the <see cref="IStorageInstanceRouter"/> registered in a
/// service collection.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
public static class StorageInstanceRouterExtensions
{
    extension(IServiceCollection services)
    {
        /// <summary>
        /// Gets the <see cref="IStorageInstanceRouter"/> registered in the service collection,
        /// registering a new one as a singleton if none exists yet.
        /// </summary>
        public IStorageInstanceRouter GetOrAddStorageInstanceRouter()
        {
            // The concrete router has its own registration, so it is still found after the
            // IStorageInstanceRouter registration has been replaced, for example by a decorator.
            var existing = services
                    .FirstOrDefault(x => x.ServiceType == typeof(StorageInstanceRouter))
                    ?.ImplementationInstance
                as StorageInstanceRouter;

            if (existing == null)
            {
                existing = new StorageInstanceRouter();
                _ = services.AddSingleton(existing);
                services.TryAddSingleton<IStorageInstanceRouter>(existing);
            }

            return existing;
        }
    }
}
