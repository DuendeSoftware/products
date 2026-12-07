// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Configuration.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace UnitTests.Configuration.DependencyInjection;

public interface IDecoratedService;

public class AsyncOnlyDisposableService : IDecoratedService, IAsyncDisposable
{
    public bool WasDisposedAsync { get; private set; }

    public ValueTask DisposeAsync()
    {
        WasDisposedAsync = true;
        return default;
    }
}

public class SyncAndAsyncDisposableService : IDecoratedService, IDisposable, IAsyncDisposable
{
    public bool WasDisposedAsync { get; private set; }
    public bool WasDisposedSync { get; private set; }

    public void Dispose() => WasDisposedSync = true;

    public ValueTask DisposeAsync()
    {
        WasDisposedAsync = true;
        return default;
    }
}

/// <summary>
/// Covers the bug where a decorated service registered with an implementation factory was not
/// disposed the way the container would dispose it without the decoration: asynchronous provider
/// disposal must call the inner service's <see cref="IAsyncDisposable.DisposeAsync"/> when it
/// implements it, just like a non-decorated registration would.
/// </summary>
public class DecoratorDisposalTests
{
    public static TheoryData<ServiceLifetime> Lifetimes => new()
    {
        ServiceLifetime.Transient,
        ServiceLifetime.Scoped,
        ServiceLifetime.Singleton,
    };

    private static void AddWithFactory<TService>(IServiceCollection services, ServiceLifetime lifetime, Func<IServiceProvider, TService> factory)
        where TService : class
    {
        switch (lifetime)
        {
            case ServiceLifetime.Transient:
                services.AddTransient(typeof(TService), sp => factory(sp));
                break;
            case ServiceLifetime.Scoped:
                services.AddScoped(typeof(TService), sp => factory(sp));
                break;
            default:
                services.AddSingleton(typeof(TService), sp => factory(sp));
                break;
        }
    }

    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task Factory_registered_service_implementing_only_iasyncdisposable_is_disposed_asynchronously_when_decorated(ServiceLifetime lifetime)
    {
        AsyncOnlyDisposableService? created = null;
        var services = new ServiceCollection();
        AddWithFactory<IDecoratedService>(services, lifetime, _ => created = new AsyncOnlyDisposableService());
        IdentityServerBuilderExtensionsCore.AddDecorator<IDecoratedService>(services);

        await using (var provider = services.BuildServiceProvider())
        {
            _ = provider.GetRequiredService<Decorator<IDecoratedService>>();
        }

        created.ShouldNotBeNull();
        created.WasDisposedAsync.ShouldBeTrue();
    }

    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task Factory_registered_service_implementing_both_disposable_interfaces_gets_disposeasync_when_decorated_and_disposed_asynchronously(ServiceLifetime lifetime)
    {
        SyncAndAsyncDisposableService? created = null;
        var services = new ServiceCollection();
        AddWithFactory<IDecoratedService>(services, lifetime, _ => created = new SyncAndAsyncDisposableService());
        IdentityServerBuilderExtensionsCore.AddDecorator<IDecoratedService>(services);

        await using (var provider = services.BuildServiceProvider())
        {
            _ = provider.GetRequiredService<Decorator<IDecoratedService>>();
        }

        created.ShouldNotBeNull();
        created.WasDisposedAsync.ShouldBeTrue();
        created.WasDisposedSync.ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(Lifetimes))]
    public void Factory_registered_service_implementing_both_disposable_interfaces_gets_dispose_when_decorated_and_disposed_synchronously(ServiceLifetime lifetime)
    {
        SyncAndAsyncDisposableService? created = null;
        var services = new ServiceCollection();
        AddWithFactory<IDecoratedService>(services, lifetime, _ => created = new SyncAndAsyncDisposableService());
        IdentityServerBuilderExtensionsCore.AddDecorator<IDecoratedService>(services);

        using (var provider = services.BuildServiceProvider())
        {
            _ = provider.GetRequiredService<Decorator<IDecoratedService>>();
        }

        created.ShouldNotBeNull();
        created.WasDisposedSync.ShouldBeTrue();
        created.WasDisposedAsync.ShouldBeFalse();
    }

    [Fact]
    public async Task Implementation_type_registered_service_disposal_is_unchanged_by_decoration()
    {
        var services = new ServiceCollection();
        services.AddScoped<IDecoratedService, SyncAndAsyncDisposableService>();
        IdentityServerBuilderExtensionsCore.AddDecorator<IDecoratedService>(services);

        SyncAndAsyncDisposableService created;
        await using var provider = services.BuildServiceProvider();
        await using (var scope = provider.CreateAsyncScope())
        {
            created = (SyncAndAsyncDisposableService)scope.ServiceProvider.GetRequiredService<SyncAndAsyncDisposableService>();
            _ = scope.ServiceProvider.GetRequiredService<Decorator<IDecoratedService>>();
        }

        created.WasDisposedAsync.ShouldBeTrue();
        created.WasDisposedSync.ShouldBeFalse();
    }

    [Fact]
    public async Task Instance_registered_service_is_never_disposed_by_the_container_decorated_or_not()
    {
        var instance = new SyncAndAsyncDisposableService();
        var services = new ServiceCollection();
        services.AddSingleton<IDecoratedService>(instance);
        IdentityServerBuilderExtensionsCore.AddDecorator<IDecoratedService>(services);

        await using (var provider = services.BuildServiceProvider())
        {
            _ = provider.GetRequiredService<Decorator<IDecoratedService>>();
        }

        // The container never owns the lifetime of a caller-supplied instance, decorated or not.
        instance.WasDisposedAsync.ShouldBeFalse();
        instance.WasDisposedSync.ShouldBeFalse();
    }

    [Fact]
    public async Task Scoped_factory_registered_service_implementing_only_iasyncdisposable_is_disposed_asynchronously_when_decorated_and_scope_disposed_asynchronously()
    {
        AsyncOnlyDisposableService? created = null;
        var services = new ServiceCollection();
        AddWithFactory<IDecoratedService>(services, ServiceLifetime.Scoped, _ => created = new AsyncOnlyDisposableService());
        IdentityServerBuilderExtensionsCore.AddDecorator<IDecoratedService>(services);

        await using var provider = services.BuildServiceProvider();
        await using (var scope = provider.CreateAsyncScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<Decorator<IDecoratedService>>();
        }

        created.ShouldNotBeNull();
        created.WasDisposedAsync.ShouldBeTrue();
    }

    [Fact]
    public async Task Scoped_factory_registered_service_implementing_both_disposable_interfaces_gets_disposeasync_when_decorated_and_scope_disposed_asynchronously()
    {
        SyncAndAsyncDisposableService? created = null;
        var services = new ServiceCollection();
        AddWithFactory<IDecoratedService>(services, ServiceLifetime.Scoped, _ => created = new SyncAndAsyncDisposableService());
        IdentityServerBuilderExtensionsCore.AddDecorator<IDecoratedService>(services);

        await using var provider = services.BuildServiceProvider();
        await using (var scope = provider.CreateAsyncScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<Decorator<IDecoratedService>>();
        }

        created.ShouldNotBeNull();
        created.WasDisposedAsync.ShouldBeTrue();
        created.WasDisposedSync.ShouldBeFalse();
    }

    [Fact]
    public void Scoped_factory_registered_service_implementing_both_disposable_interfaces_gets_dispose_when_decorated_and_scope_disposed_synchronously()
    {
        SyncAndAsyncDisposableService? created = null;
        var services = new ServiceCollection();
        AddWithFactory<IDecoratedService>(services, ServiceLifetime.Scoped, _ => created = new SyncAndAsyncDisposableService());
        IdentityServerBuilderExtensionsCore.AddDecorator<IDecoratedService>(services);

        using var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<Decorator<IDecoratedService>>();
        }

        created.ShouldNotBeNull();
        created.WasDisposedSync.ShouldBeTrue();
        created.WasDisposedAsync.ShouldBeFalse();
    }

    [Fact]
    public void Scoped_factory_registered_service_implementing_only_iasyncdisposable_throws_when_decorated_and_scope_disposed_synchronously()
    {
        var services = new ServiceCollection();
        AddWithFactory<IDecoratedService>(services, ServiceLifetime.Scoped, _ => new AsyncOnlyDisposableService());
        IdentityServerBuilderExtensionsCore.AddDecorator<IDecoratedService>(services);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        _ = scope.ServiceProvider.GetRequiredService<Decorator<IDecoratedService>>();

        Should.Throw<InvalidOperationException>(() => scope.Dispose());
    }
}
