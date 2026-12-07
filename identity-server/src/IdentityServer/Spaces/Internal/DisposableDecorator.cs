// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.Spaces.Internal;

internal class DisposableDecorator<TService>(TService instance)
    : Decorator<TService>(instance), IDisposable, IAsyncDisposable
{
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
