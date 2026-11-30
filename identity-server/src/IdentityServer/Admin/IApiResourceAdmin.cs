// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin.ApiResources;

using Duende.IdentityServer.Models;

namespace Duende.IdentityServer.Admin;

/// <summary>
/// Provides administrative operations for managing API resources.
/// </summary>
public interface IApiResourceAdmin
{
    /// <summary>
    /// Creates a new API resource.
    /// </summary>
    /// <param name="resource">The API resource definition.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The storage ID and version on success, or validation/conflict errors.</returns>
    Task<SaveResult<ApiResourceId>> CreateAsync(CreateApiResource resource, Ct ct);

    /// <summary>
    /// Gets an API resource by its storage identifier.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<GetResult<ApiResourceConfiguration>> GetAsync(ApiResourceId id, Ct ct);

    /// <summary>
    /// Gets an API resource by its unique name.
    /// </summary>
    /// <param name="name">The resource name.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<GetResult<ApiResourceConfiguration>> GetByNameAsync(string name, Ct ct);

    /// <summary>
    /// Gets the API resource that holds <paramref name="value"/> for a unique extended attribute of the API
    /// resource schema.
    /// </summary>
    /// <param name="code">The code of an attribute the API resource schema marks unique.</param>
    /// <param name="value">The attribute value, of the attribute's type.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The API resource, or not found when no API resource holds the value or the attribute isn't unique.</returns>
    Task<GetResult<ApiResourceConfiguration>> GetByAttributeAsync(DataExtensions.AttributeCode code, object value, Ct ct);

    /// <summary>
    /// Updates an existing API resource. Secret metadata cannot be updated.
    /// To add or change secret values, use <see cref="CreateSecretAsync"/> and <see cref="DeleteSecretAsync"/>.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="resource">The updated API resource definition.</param>
    /// <param name="expectedVersion">Expected version for optimistic concurrency.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<ApiResourceId>> UpdateAsync(ApiResourceId id, UpdateApiResource resource, DataVersion expectedVersion, Ct ct);

    /// <summary>
    /// Deletes an API resource.
    /// </summary>
    /// <param name="id">The storage identifier of the API resource to delete.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<ApiResourceId>> DeleteAsync(ApiResourceId id, Ct ct);

    /// <summary>
    /// Queries API resources with optional filtering, sorting, and pagination. The filter is either an
    /// <see cref="ApiResourceFilter"/> or a search expression over the fields in
    /// <see cref="ApiResourceQueryFields"/> and the queryable extended attributes of the API resource
    /// schema. The sort is one <see cref="ApiResourceSortField"/> (including
    /// <see cref="ApiResourceSortField.Created"/>/<see cref="ApiResourceSortField.LastUpdated"/>) or one
    /// queryable, single-valued extended attribute. The scope-relationship filter
    /// (<see cref="ApiResourceFilter.Scope"/>) is only available through the typed filter.
    /// </summary>
    /// <param name="request">The query request with filter, sort, and pagination options.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="Models.InvalidQueryException">The filter expression or sort can't be applied.</exception>
    Task<QueryResult<ApiResourceListItem>> QueryAsync(QueryRequest<ApiResourceFilter, ApiResourceSortField> request, Ct ct);

    /// <summary>
    /// Creates a new secret for an API resource. <c>SharedSecret</c> and custom secret types are hashed before
    /// storage; the built-in types <see cref="IdentityServerConstants.SecretTypes.X509CertificateThumbprint"/>,
    /// <see cref="IdentityServerConstants.SecretTypes.X509CertificateName"/>,
    /// <see cref="IdentityServerConstants.SecretTypes.X509CertificateBase64"/>, and
    /// <see cref="IdentityServerConstants.SecretTypes.JsonWebKey"/> are stored verbatim.
    /// Secret metadata cannot be updated. To change a secret, delete it and create a new one.
    /// </summary>
    /// <param name="apiResourceId">The storage ID of the API resource.</param>
    /// <param name="secret">The secret to create. See <see cref="CreateApiResourceSecret"/> for the storage policy.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The new secret's storage <see cref="ApiResourceSecretId"/> on success, or errors on failure.</returns>
    Task<SaveResult<ApiResourceSecretId>> CreateSecretAsync(ApiResourceId apiResourceId, CreateApiResourceSecret secret, Ct ct);

    /// <summary>
    /// Deletes a secret from an API resource.
    /// </summary>
    /// <param name="apiResourceId">The storage ID of the API resource.</param>
    /// <param name="secretId">The storage ID of the secret to delete.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<ApiResourceSecretId>> DeleteSecretAsync(ApiResourceId apiResourceId, ApiResourceSecretId secretId, Ct ct);
}
