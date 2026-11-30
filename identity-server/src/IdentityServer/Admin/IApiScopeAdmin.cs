// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin.ApiScopes;

using Duende.IdentityServer.Models;

namespace Duende.IdentityServer.Admin;

/// <summary>
/// Provides administrative operations for managing API scopes.
/// </summary>
public interface IApiScopeAdmin
{
    /// <summary>
    /// Creates a new API scope.
    /// </summary>
    /// <param name="scope">The API scope definition.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The storage ID and version on success, or validation/conflict errors.</returns>
    Task<SaveResult<ApiScopeId>> CreateAsync(CreateApiScope scope, Ct ct);

    /// <summary>
    /// Gets an API scope by its storage identifier.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<GetResult<ApiScopeConfiguration>> GetAsync(ApiScopeId id, Ct ct);

    /// <summary>
    /// Gets an API scope by its unique name.
    /// </summary>
    /// <param name="name">The scope name.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<GetResult<ApiScopeConfiguration>> GetByNameAsync(string name, Ct ct);

    /// <summary>
    /// Gets the API scope that holds <paramref name="value"/> for a unique extended attribute of the API
    /// scope schema.
    /// </summary>
    /// <param name="code">The code of an attribute the API scope schema marks unique.</param>
    /// <param name="value">The attribute value, of the attribute's type.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The API scope, or not found when no API scope holds the value or the attribute isn't unique.</returns>
    Task<GetResult<ApiScopeConfiguration>> GetByAttributeAsync(DataExtensions.AttributeCode code, object value, Ct ct);

    /// <summary>
    /// Updates an existing API scope.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="scope">The updated API scope definition.</param>
    /// <param name="expectedVersion">Expected version for optimistic concurrency.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<ApiScopeId>> UpdateAsync(ApiScopeId id, UpdateApiScope scope, DataVersion expectedVersion, Ct ct);

    /// <summary>
    /// Deletes an API scope.
    /// </summary>
    /// <param name="id">The storage identifier of the API scope to delete.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<ApiScopeId>> DeleteAsync(ApiScopeId id, Ct ct);

    /// <summary>
    /// Queries API scopes with optional filtering, sorting, and pagination. The filter is either an
    /// <see cref="ApiScopeFilter"/> or a search expression over the fields in <see cref="ApiScopeQueryFields"/>
    /// and the queryable extended attributes of the API scope schema. The sort is one
    /// <see cref="ApiScopeSortField"/> (including <see cref="ApiScopeSortField.Created"/>/
    /// <see cref="ApiScopeSortField.LastUpdated"/>) or one queryable, single-valued extended attribute.
    /// </summary>
    /// <param name="request">The query request with filter, sort, and pagination options.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="InvalidQueryException">The filter expression or sort can't be applied.</exception>
    Task<QueryResult<ApiScopeListItem>> QueryAsync(QueryRequest<ApiScopeFilter, ApiScopeSortField> request, Ct ct);
}
