// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Storage;

public sealed class StorageDescriptionRegistrationTests
{
    private static readonly StorageInstanceId Named = StorageInstanceId.Create("named");
    private static readonly DataCategoryName Category = DataCategoryName.Create("category");

    [Fact]
    public void Description_includes_instances_registered_after_the_router_was_decorated()
    {
        var services = new ServiceCollection();
        _ = services.AddStorageInternal(StorageInstanceId.Default, storage => storage.AddSqliteInMemory());

        // Replace the router registration with a decorator, as test infrastructure does.
        var descriptor = services.Last(d => d.ServiceType == typeof(IStorageInstanceRouter));
        _ = services.Remove(descriptor);
        _ = services.AddSingleton<IStorageInstanceRouter>(new PassThroughRouter((IStorageInstanceRouter)descriptor.ImplementationInstance!));

        _ = services.AddStorageInternal(Named, storage => storage.AddSqliteInMemory());
        services.GetOrAddStorageInstanceRouter().AddMapping(Category, Named);

        using var provider = services.BuildServiceProvider();
        var description = provider.GetRequiredService<IStorageDescriptionProvider>().GetDescription();

        description.Instances.Select(x => x.Id).ShouldBe([StorageInstanceId.Default, Named]);
        description.Instances.Single(x => x.Id == Named).DataCategories.ShouldBe([Category]);
        provider.GetRequiredService<IStorageInstanceRouter>().Resolve(Category).ShouldBe(Named);
    }

    private sealed class PassThroughRouter(IStorageInstanceRouter inner) : IStorageInstanceRouter
    {
        public void AddMapping(DataCategoryName dataCategory, StorageInstanceId storageInstanceId) => inner.AddMapping(dataCategory, storageInstanceId);

        public StorageInstanceId Resolve(DataCategoryName dataCategory) => inner.Resolve(dataCategory);

        public void RegisterInstance(StorageInstanceId storageInstanceId) => inner.RegisterInstance(storageInstanceId);

        public IReadOnlyCollection<StorageInstanceId> GetAll() => inner.GetAll();
    }
}
