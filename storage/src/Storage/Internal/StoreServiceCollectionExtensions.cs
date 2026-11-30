// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Reflection;
using Duende.Storage.Internal.Builder;
using Duende.Storage.Internal.Outbox;
using Duende.Storage.Internal.Telemetry;
using Duende.Storage.Schema;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Duende.Storage.Internal;

internal static class StoreServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        /// <summary>
        /// Registers store services with a specific service key for multi-store scenarios.
        /// </summary>
        /// <param name="storageInstanceId">The storage instance being configured.</param>
        /// <param name="dbSystem">The lowercase telemetry database system identifier.</param>
        /// <param name="engine">
        /// The display name of the engine (e.g. "Sqlite"), reported in <see cref="StorageInstanceDescription"/>.
        /// </param>
        /// <param name="engineAssembly">
        /// The engine package's assembly, whose informational version is reported in
        /// <see cref="StorageInstanceDescription"/>.
        /// </param>
        internal IServiceCollection AddStore<TStoreBase>(StorageInstanceId storageInstanceId, string dbSystem, string engine, Assembly engineAssembly)
            where TStoreBase : class, IPartitionedStorage, IStorageInstanceSchema, ICrossPartitionStorage
        {
            var router = (StorageInstanceRouter)services.GetOrAddStorageInstanceRouter();
            router.RegisterInstance(storageInstanceId);
            router.SetEngineInfo(storageInstanceId, engine, StorageDescriptionProvider.GetInformationalVersion(engineAssembly));
            services.TryAddSingleton<IStorageDescriptionProvider>(_ => new StorageDescriptionProvider(router));

            _ = services.AddMetrics();
            services.TryAddSingleton<StorageMetrics>();
            services.TryAddSingleton<TimeProvider>(_ => TimeProvider.System);
            services.TryAddSingleton<DataStorageTypeRegistry>();
            // Options pattern: ConfigureOutboxProcessor() callers and the host supplying the
            // storage key each contribute an IConfigureOptions, so they compose regardless of
            // registration order. OutboxProcessor consumes IOptions<T> directly. The validator
            // rejects a negative MaxRetries when the host starts, or on first resolution of
            // OutboxProcessor when there is no host.
            _ = services.AddOptions<OutboxProcessorOptions>().ValidateOnStart();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OutboxProcessorOptions>, OutboxProcessorOptionsValidator>());
            services.TryAddTransient<IAmbientOutboxProcessingContextProvider, DefaultAmbientOutboxProcessingContextProvider>();

            _ = services.AddKeyedSingleton<OutboxSubscriptions>(storageInstanceId);
            services.TryAddSingleton<OutboxProcessor>();

            _ = services.AddKeyedTransient<IPartitionedStorage>(storageInstanceId,
                (sp, _) => Instrument<TStoreBase>(sp, storageInstanceId, dbSystem));
            _ = services.AddKeyedTransient<IStorageInstanceSchema>(storageInstanceId,
                (sp, _) => sp.GetRequiredKeyedService<TStoreBase>(storageInstanceId));
            _ = services.AddKeyedTransient<ICrossPartitionStorage>
                (storageInstanceId, (sp, _) => Instrument<TStoreBase>(sp, storageInstanceId, dbSystem));
            return services;
        }
    }

    private static InstrumentedStorageEngine<TStoreBase> Instrument<TStoreBase>(IServiceProvider sp, StorageInstanceId storageInstanceId, string dbSystem)
        where TStoreBase : class, IPartitionedStorage, ICrossPartitionStorage =>
        new(sp.GetRequiredKeyedService<TStoreBase>(storageInstanceId), sp.GetRequiredService<StorageMetrics>(), dbSystem);
}
