// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin.IdentityProviders;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;

namespace Duende.IdentityServer.Admin;

/// <summary>
/// Provides administrative operations for managing external identity providers.
/// </summary>
public interface IIdentityProviderAdmin
{
    /// <summary>
    /// Creates a new identity provider.
    /// </summary>
    /// <param name="provider">The identity provider definition.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The storage ID and version on success, or validation/conflict errors.</returns>
    Task<SaveResult<IdentityProviderId>> CreateAsync(CreateIdentityProvider provider, Ct ct);

    /// <summary>
    /// Gets an identity provider by its storage identifier.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<GetResult<IdentityProviderConfiguration>> GetAsync(IdentityProviderId id, Ct ct);

    /// <summary>
    /// Gets an identity provider by its authentication scheme name.
    /// </summary>
    /// <param name="scheme">The authentication scheme name.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<GetResult<IdentityProviderConfiguration>> GetBySchemeAsync(string scheme, Ct ct);

    /// <summary>
    /// Gets the identity provider of the type identified by <paramref name="schemaId"/> that holds
    /// <paramref name="value"/> for a unique extended attribute of that type's schema.
    /// </summary>
    /// <param name="schemaId">
    /// The identity provider schema, e.g. <c>SchemaId.OidcIdentityProvider</c> or
    /// <c>SchemaId.SamlIdentityProvider</c>, or, for a custom provider type,
    /// <c>SchemaId.BuildIdentityProviderId(type)</c>.
    /// </param>
    /// <param name="code">The code of an attribute the provider type's schema marks unique.</param>
    /// <param name="value">The attribute value, of the attribute's type.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The identity provider, or not found when none holds the value or the attribute isn't unique.</returns>
    /// <exception cref="ArgumentException"><paramref name="schemaId"/> isn't an identity provider schema.</exception>
    Task<GetResult<IdentityProviderConfiguration>> GetByAttributeAsync(SchemaId schemaId, AttributeCode code, object value, Ct ct);

    /// <summary>
    /// Updates an existing identity provider.
    /// </summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="provider">The updated identity provider definition.</param>
    /// <param name="expectedVersion">Expected version for optimistic concurrency.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<IdentityProviderId>> UpdateAsync(IdentityProviderId id, UpdateIdentityProvider provider, DataVersion expectedVersion, Ct ct);

    /// <summary>
    /// Deletes an identity provider.
    /// </summary>
    /// <param name="id">The storage identifier of the identity provider to delete.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<SaveResult<IdentityProviderId>> DeleteAsync(IdentityProviderId id, Ct ct);

    /// <summary>
    /// Queries identity providers with optional filtering, sorting, and pagination. The filter is either
    /// an <see cref="IdentityProviderFilter"/> or a search expression over the fields in
    /// <see cref="IdentityProviderQueryFields"/>; extended attributes can't be used because the schema
    /// depends on the provider's type — use the <see cref="QueryAsync(SchemaId, QueryRequest{IdentityProviderFilter, IdentityProviderSortField}, Ct)"/>
    /// overload for that. The sort is one <see cref="IdentityProviderSortField"/>
    /// (including <see cref="IdentityProviderSortField.Created"/>/<see cref="IdentityProviderSortField.LastUpdated"/>);
    /// an attribute sort fails the same way.
    /// </summary>
    /// <param name="request">The query request with filter, sort, and pagination options.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="Models.InvalidQueryException">The filter expression or sort names an extended attribute.</exception>
    Task<QueryResult<IdentityProviderListItem>> QueryAsync(QueryRequest<IdentityProviderFilter, IdentityProviderSortField> request, Ct ct);

    /// <summary>
    /// Queries identity providers of the type identified by <paramref name="schemaId"/> with optional
    /// filtering, sorting, and pagination. Restricts the result to that type, and the filter expression or
    /// sort may use the queryable extended attributes of that type's schema in addition to
    /// <see cref="IdentityProviderQueryFields"/>. The provider type doesn't need a registered schema: when
    /// it has none, only built-in fields can be used.
    /// </summary>
    /// <param name="schemaId">
    /// The identity provider schema, e.g. <c>SchemaId.OidcIdentityProvider</c> or
    /// <c>SchemaId.SamlIdentityProvider</c>, or, for a custom provider type,
    /// <c>SchemaId.BuildIdentityProviderId(type)</c>.
    /// </param>
    /// <param name="request">The query request with filter, sort, and pagination options.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="ArgumentException"><paramref name="schemaId"/> isn't an identity provider schema.</exception>
    /// <exception cref="Models.InvalidQueryException">The filter expression or sort can't be applied.</exception>
    Task<QueryResult<IdentityProviderListItem>> QueryAsync(SchemaId schemaId, QueryRequest<IdentityProviderFilter, IdentityProviderSortField> request, Ct ct);
}
