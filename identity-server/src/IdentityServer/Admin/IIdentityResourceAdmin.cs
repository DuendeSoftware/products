// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin.IdentityResources;

using Duende.IdentityServer.Models;

namespace Duende.IdentityServer.Admin;

/// <summary>
/// Provides administrative operations for managing identity resources.
/// </summary>
public interface IIdentityResourceAdmin
{
    /// <summary>
    /// Creates a new identity resource.
    /// </summary>
    /// <param name="resource">The identity resource definition.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The storage ID and version on success, or validation/conflict errors.</returns>
    Task<SaveResult<IdentityResourceId>> CreateAsync(CreateIdentityResource resource, Ct ct);

    /// <summary>
    /// Gets an identity resource by its storage identifier.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<GetResult<IdentityResourceConfiguration>> GetAsync(IdentityResourceId id, Ct ct);

    /// <summary>
    /// Gets an identity resource by its unique name.
    /// </summary>
    /// <param name="name">The resource name.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<GetResult<IdentityResourceConfiguration>> GetByNameAsync(string name, Ct ct);

    /// <summary>
    /// Gets the identity resource that holds <paramref name="value"/> for a unique extended attribute of the
    /// identity resource schema.
    /// </summary>
    /// <param name="code">The code of an attribute the identity resource schema marks unique.</param>
    /// <param name="value">The attribute value, of the attribute's type.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The identity resource, or not found when no identity resource holds the value or the attribute isn't unique.</returns>
    Task<GetResult<IdentityResourceConfiguration>> GetByAttributeAsync(DataExtensions.AttributeCode code, object value, Ct ct);

    /// <summary>
    /// Updates an existing identity resource.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="resource">The updated identity resource definition.</param>
    /// <param name="expectedVersion">Expected version for optimistic concurrency.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<IdentityResourceId>> UpdateAsync(IdentityResourceId id, UpdateIdentityResource resource, DataVersion expectedVersion, Ct ct);

    /// <summary>
    /// Deletes an identity resource.
    /// </summary>
    /// <param name="id">The storage identifier of the identity resource to delete.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<IdentityResourceId>> DeleteAsync(IdentityResourceId id, Ct ct);

    /// <summary>
    /// Queries identity resources with optional filtering, sorting, and pagination. The filter is either an
    /// <see cref="IdentityResourceFilter"/> or a search expression over the fields in
    /// <see cref="IdentityResourceQueryFields"/> and the queryable extended attributes of the identity
    /// resource schema. The sort is one <see cref="IdentityResourceSortField"/> (including
    /// <see cref="IdentityResourceSortField.Created"/>/<see cref="IdentityResourceSortField.LastUpdated"/>)
    /// or one queryable, single-valued extended attribute.
    /// </summary>
    /// <param name="request">The query request with filter, sort, and pagination options.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="InvalidQueryException">The filter expression or sort can't be applied.</exception>
    Task<QueryResult<IdentityResourceListItem>> QueryAsync(QueryRequest<IdentityResourceFilter, IdentityResourceSortField> request, Ct ct);
}
