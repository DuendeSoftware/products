// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage;
using Duende.Storage.Internal;

namespace Duende.IdentityServer.IntegrationTests.Admin;

/// <summary>
/// Decorates the real <see cref="IPartitionedStorageFactory"/> so a test can pause a specific
/// <see cref="IPartitionedStorageFactory.GetPartitionedStorageAsync"/> call deterministically (no
/// <c>Task.Delay</c>), to prove that code validates and persists values captured before a pending
/// read resolves, not whatever the caller's model holds once the read completes.
/// </summary>
/// <remarks>
/// <see cref="IPartitionedStorage"/> itself can't be implemented outside Duende.Storage's own assembly
/// (it declares an internal member, <c>SetPoolId</c>), so this wraps the one call that every repository
/// method makes before using the store it returns, rather than the store's individual methods.
/// Register this in place of <see cref="IPartitionedStorageFactory"/> with the same (scoped) lifetime,
/// so every repository resolved from that scope shares the one instance this test controls.
/// </remarks>
internal sealed class PausingPartitionedStorageFactory(IPartitionedStorageFactory inner) : IPartitionedStorageFactory
{
    private PauseGate? _pending;

    /// <summary>
    /// Arms the next call to <see cref="GetPartitionedStorageAsync"/> to pause until the returned
    /// gate's <see cref="PauseGate.Release"/> is called.
    /// </summary>
    public PauseGate ArmNextCall()
    {
        var gate = new PauseGate();
        Interlocked.Exchange(ref _pending, gate);
        return gate;
    }

    public async Task<IPartitionedStorage> GetPartitionedStorageAsync(DataCategoryName dataCategory, Ct ct)
    {
        var gate = Interlocked.Exchange(ref _pending, null);
        if (gate is not null)
        {
            gate.MarkReached();
            await gate.ReleaseTask.WaitAsync(ct);
        }

        return await inner.GetPartitionedStorageAsync(dataCategory, ct);
    }
}

/// <summary>
/// Controls one armed pause on <see cref="PausingPartitionedStorageFactory"/>: <see cref="Reached"/>
/// completes once the paused call is in flight, and <see cref="Release"/> lets it proceed.
/// </summary>
internal sealed class PauseGate
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once the armed call has arrived and is waiting on <see cref="Release"/>.</summary>
    public Task Reached => _reached.Task;

    internal Task ReleaseTask => _release.Task;

    internal void MarkReached() => _reached.TrySetResult();

    /// <summary>Lets the paused call proceed.</summary>
    public void Release() => _release.TrySetResult();
}
