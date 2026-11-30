// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin.SamlServiceProviders;
using Duende.IdentityServer.Models;

namespace Duende.IdentityServer.Admin;

/// <summary>
/// Provides administrative operations for managing SAML Service Providers.
/// </summary>
public interface ISamlServiceProviderAdmin
{
    /// <summary>
    /// Creates a new SAML Service Provider.
    /// </summary>
    /// <param name="serviceProvider">The Service Provider definition.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The storage ID and version on success, or validation/conflict errors.</returns>
    Task<SaveResult<SamlServiceProviderId>> CreateAsync(CreateSamlServiceProvider serviceProvider, Ct ct);

    /// <summary>
    /// Gets a SAML Service Provider by its storage identifier.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<GetResult<SamlServiceProviderConfiguration>> GetAsync(SamlServiceProviderId id, Ct ct);

    /// <summary>
    /// Gets a SAML Service Provider by its SAML entity ID.
    /// </summary>
    /// <param name="entityId">The SAML entity ID.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<GetResult<SamlServiceProviderConfiguration>> GetByEntityIdAsync(string entityId, Ct ct);

    /// <summary>
    /// Gets the SAML service provider that holds <paramref name="value"/> for a unique extended attribute of
    /// the SAML service provider schema.
    /// </summary>
    /// <param name="code">The code of an attribute the SAML service provider schema marks unique.</param>
    /// <param name="value">The attribute value, of the attribute's type.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The SAML service provider, or not found when none holds the value or the attribute isn't unique.</returns>
    Task<GetResult<SamlServiceProviderConfiguration>> GetByAttributeAsync(DataExtensions.AttributeCode code, object value, Ct ct);

    /// <summary>
    /// Updates an existing SAML Service Provider.
    /// Certificates are managed inline -- the full list is replaced on update.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="serviceProvider">The updated Service Provider definition.</param>
    /// <param name="expectedVersion">Expected version for optimistic concurrency.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<SamlServiceProviderId>> UpdateAsync(SamlServiceProviderId id, UpdateSamlServiceProvider serviceProvider, DataVersion expectedVersion, Ct ct);

    /// <summary>
    /// Deletes a SAML Service Provider.
    /// </summary>
    /// <param name="id">The storage identifier of the Service Provider to delete.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<SamlServiceProviderId>> DeleteAsync(SamlServiceProviderId id, Ct ct);

    /// <summary>
    /// Queries SAML Service Providers with optional filtering, sorting, and pagination. The filter is
    /// either a <see cref="SamlServiceProviderFilter"/> or a search expression over the fields in
    /// <see cref="SamlServiceProviderQueryFields"/> and the queryable extended attributes of the SAML
    /// service provider schema. The sort is one <see cref="SamlServiceProviderSortField"/> (including
    /// <see cref="SamlServiceProviderSortField.Created"/>/<see cref="SamlServiceProviderSortField.LastUpdated"/>)
    /// or one queryable, single-valued extended attribute.
    /// </summary>
    /// <param name="request">The query request with filter, sort, and pagination options.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="Models.InvalidQueryException">The filter expression or sort can't be applied.</exception>
    Task<QueryResult<SamlServiceProviderListItem>> QueryAsync(QueryRequest<SamlServiceProviderFilter, SamlServiceProviderSortField> request, Ct ct);
}
