// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying;

namespace Duende.IdentityServer.Internal;

/// <summary>
/// Carries the <c>created_at</c>/<c>last_updated_at</c> times of one entity, as read from Storage, to the
/// list item or read model an admin returns.
/// </summary>
/// <param name="Created">When the entity was first saved.</param>
/// <param name="LastUpdated">The time of the last successful save of the entity.</param>
internal readonly record struct EntityTimestamps(DateTimeOffset Created, DateTimeOffset LastUpdated)
{
    /// <summary>
    /// Builds an <see cref="EntityTimestamps"/> from a query result's <see cref="MetadataEnvelope"/>.
    /// </summary>
    /// <param name="envelope">The envelope returned by <c>QueryAsync</c>/<c>QueryLinksAsync</c>.</param>
    public static EntityTimestamps From(MetadataEnvelope envelope) =>
        new(envelope.CreatedAt, envelope.LastUpdatedAt);

    /// <summary>
    /// Builds an <see cref="EntityTimestamps"/> from the result of a Get operation.
    /// </summary>
    /// <param name="result">The result returned by <c>TryReadAsync</c>.</param>
    /// <exception cref="InvalidOperationException"><paramref name="result"/> is not found.</exception>
    public static EntityTimestamps From(StoreGetResult result)
    {
        if (!result.Found)
        {
            throw new InvalidOperationException("Can't read the timestamps of a Get result that was not found.");
        }

        return new EntityTimestamps(result.CreatedAt, result.LastUpdatedAt);
    }
}
