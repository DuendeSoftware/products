// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Models;

namespace Duende.Spaces;

/// <summary>
/// Provides administrative operations for managing spaces.
/// </summary>
public interface ISpaceAdmin
{
    /// <summary>
    /// Creates a new space.
    /// </summary>
    /// <param name="space">The space to create.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The space ID and version on success, or validation/conflict errors.</returns>
    Task<SaveResult<SpaceId>> CreateAsync(CreateSpace space, Ct ct);

    /// <summary>
    /// Gets a space by its storage identifier.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<GetResult<SpaceConfiguration>> GetAsync(SpaceId id, Ct ct);

    /// <summary>
    /// Updates an existing space. Use <see cref="SpaceConfiguration.ToUpdate"/> on a space obtained
    /// from <see cref="GetAsync"/> to get a mutable model, modify it, and pass it here.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="space">The updated space configuration.</param>
    /// <param name="expectedVersion">Expected version for optimistic concurrency.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<SpaceId>> UpdateAsync(SpaceId id, UpdateSpace space, DataVersion expectedVersion, Ct ct);

    /// <summary>
    /// Logically deletes the space with the specified ID.
    /// </summary>
    /// <param name="id">The storage identifier of the space to delete.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<SpaceId>> DeleteAsync(SpaceId id, Ct ct);

    /// <summary>
    /// Restores a previously deleted space, making it active again.
    /// Calling this on a space that is already active is a no-op success: no write occurs
    /// and the same version is returned.
    /// Always succeeds in restoring the space: a stored value that no longer fits the current
    /// schema is left out (logged as a warning, never thrown as an error), and a required
    /// attribute that is left out, or that became required after the deletion, is not checked.
    /// The space can be restored incomplete; a later update must supply any missing required
    /// value and does enforce it.
    /// </summary>
    /// <remarks>
    /// Fails with one <see cref="StorageError"/> per conflict when any of the space's
    /// remembered unique extended attribute values are currently claimed by another space
    /// (code <c>eav_conflict</c>, one entry per conflicting value, enumeration is exhaustive).
    /// Fails with a <see cref="StorageError"/> of code <c>not_found</c> when the space was
    /// never created, or was already purged.
    /// </remarks>
    /// <param name="id">The storage identifier of the space to restore.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <seealso cref="DeleteAsync"/>
    Task<SaveResult<SpaceId>> UndeleteAsync(SpaceId id, Ct ct);

    /// <summary>
    /// Permanently purges a previously deleted space. This first purges all data in the
    /// space's storage pool, then removes the space record itself. The space must have
    /// been logically deleted via <see cref="DeleteAsync"/> before it can be purged.
    /// This operation is irreversible.
    /// </summary>
    /// <param name="id">The storage identifier of the space to purge.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<SpaceId>> PurgeAsync(SpaceId id, Ct ct);

    /// <summary>
    /// Queries spaces with optional filtering, sorting, and pagination. The filter is either a
    /// <see cref="SpaceFilter"/> or a search expression over the fields in <see cref="SpaceQueryFields"/>
    /// and the queryable extended attributes of the space schema. The sort is one
    /// <see cref="SpaceSortField"/> (including <see cref="SpaceSortField.Created"/>/<see cref="SpaceSortField.LastUpdated"/>)
    /// or one queryable, single-valued extended attribute.
    /// </summary>
    /// <param name="request">The query request with filter, sort, and pagination options.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="Duende.IdentityServer.Models.InvalidQueryException">The filter expression or sort can't be applied.</exception>
    Task<QueryResult<SpaceListItem>> QueryAsync(QueryRequest<SpaceFilter, SpaceSortField> request, Ct ct);

    /// <summary>
    /// Gets the space that holds <paramref name="value"/> for a unique extended attribute of the space
    /// schema.
    /// </summary>
    /// <param name="code">The code of an attribute the space schema marks unique.</param>
    /// <param name="value">The attribute value, of the attribute's type.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The space, or not found when no space holds the value or the attribute isn't unique.</returns>
    Task<GetResult<SpaceConfiguration>> GetByAttributeAsync(Duende.IdentityServer.DataExtensions.AttributeCode code, object value, Ct ct);
}
