// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


namespace Duende.IdentityServer.Configuration.DependencyInjection;

internal class Decorator<TService>
{
    public TService Instance { get; set; }

    public Decorator(TService instance) => Instance = instance;
}

internal class Decorator<TService, TImpl> : Decorator<TService>
    where TImpl : class, TService
{
    public Decorator(TImpl instance) : base(instance)
    {
    }
}

internal class DisposableDecorator<TService> : Decorator<TService>, IDisposable, IAsyncDisposable
{
    public DisposableDecorator(TService instance) : base(instance)
    {
    }

    public void Dispose()
    {
        if (Instance is IDisposable disposable)
        {
            disposable.Dispose();
        }
        else if (Instance is IAsyncDisposable)
        {
            throw new InvalidOperationException(
                $"'{Instance!.GetType()}' type only implements IAsyncDisposable. Use DisposeAsync to dispose the container.");
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Instance is IAsyncDisposable asyncDisposable)
        {
            return asyncDisposable.DisposeAsync();
        }

        (Instance as IDisposable)?.Dispose();
        return default;
    }
}
