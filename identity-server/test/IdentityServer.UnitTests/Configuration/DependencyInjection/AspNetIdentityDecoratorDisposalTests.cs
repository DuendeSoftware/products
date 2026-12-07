// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

extern alias AspNetIdentity;

#nullable enable

using Duende.IdentityServer.AspNetIdentity;
using Microsoft.Extensions.DependencyInjection;

namespace UnitTests.Configuration.DependencyInjection;

/// <summary>
/// Covers the same decorator disposal behavior as DecoratorDisposalTests for the AspNetIdentity copy of
/// Decorator/DisposableDecorator (Duende.IdentityServer.AspNetIdentity.IdentityServerBuilderExtensions.AddDecorator).
/// </summary>
public class AspNetIdentityDecoratorDisposalTests
{
    private static void AddWithFactory<TService>(IServiceCollection services, ServiceLifetime lifetime, Func<IServiceProvider, TService> factory)
        where TService : class
    {
        switch (lifetime)
        {
            case ServiceLifetime.Scoped:
                services.AddScoped(typeof(TService), sp => factory(sp));
                break;
            default:
                services.AddSingleton(typeof(TService), sp => factory(sp));
                break;
        }
    }

    [Fact]
    public async Task Scoped_factory_registered_service_implementing_only_iasyncdisposable_is_disposed_asynchronously_when_decorated_and_scope_disposed_asynchronously()
    {
        AsyncOnlyDisposableService? created = null;
        var services = new ServiceCollection();
        AddWithFactory<IDecoratedService>(services, ServiceLifetime.Scoped, _ => created = new AsyncOnlyDisposableService());
        AspNetIdentity::Microsoft.Extensions.DependencyInjection.IdentityServerBuilderExtensions.AddDecorator<IDecoratedService>(services);

        await using var provider = services.BuildServiceProvider();
        await using (var scope = provider.CreateAsyncScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<Decorator<IDecoratedService>>();
        }

        created.ShouldNotBeNull();
        created.WasDisposedAsync.ShouldBeTrue();
    }

    [Fact]
    public void Scoped_factory_registered_service_implementing_both_disposable_interfaces_gets_dispose_when_decorated_and_scope_disposed_synchronously()
    {
        SyncAndAsyncDisposableService? created = null;
        var services = new ServiceCollection();
        AddWithFactory<IDecoratedService>(services, ServiceLifetime.Scoped, _ => created = new SyncAndAsyncDisposableService());
        AspNetIdentity::Microsoft.Extensions.DependencyInjection.IdentityServerBuilderExtensions.AddDecorator<IDecoratedService>(services);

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
        AspNetIdentity::Microsoft.Extensions.DependencyInjection.IdentityServerBuilderExtensions.AddDecorator<IDecoratedService>(services);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        _ = scope.ServiceProvider.GetRequiredService<Decorator<IDecoratedService>>();

        Should.Throw<InvalidOperationException>(() => scope.Dispose());
    }
}
