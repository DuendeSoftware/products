// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;

namespace Duende.UserManagement.Profiles;

/// <summary>
/// Provides administrative operations for managing user profiles, including creation, retrieval, and querying.
/// </summary>
public interface IUserProfileAdmin
{
    /// <summary>
    /// Creates a new user profile with the given subject identifier and attributes.
    /// </summary>
    /// <param name="subjectId">The subject identifier of the user to create.</param>
    /// <param name="attributes">The attribute values to store on the new profile, validated against the current schema.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>
    /// A result containing the created subject ID with its version on success,
    /// or an error if creation failed (e.g., the subject already exists, validation failed, or a unique attribute value is already in use).
    /// </returns>
    Task<SaveResult<UserSubjectId>> CreateAsync(UserSubjectId subjectId, AttributeValueCollection attributes, Ct ct);

    /// <summary>
    /// Gets a user profile by subject identifier.
    /// </summary>
    /// <param name="subjectId">The subject identifier to look up.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>
    /// A result containing the profile if found, or a not found result.
    /// </returns>
    Task<GetResult<UserProfile>> GetAsync(UserSubjectId subjectId, Ct ct);

    /// <summary>
    /// Updates an existing user profile.
    /// </summary>
    /// <param name="subjectId">The subject identifier of the user to update.</param>
    /// <param name="attributes">The attribute values to store on the profile, validated against the current schema.</param>
    /// <param name="expectedVersion">The expected version for optimistic concurrency.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>
    /// A result containing the updated subject ID with its new version on success,
    /// or an error if update failed (e.g., version conflict, not found, validation failed, or a unique attribute value is already in use).
    /// </returns>
    Task<SaveResult<UserSubjectId>> UpdateAsync(UserSubjectId subjectId, AttributeValueCollection attributes, DataVersion expectedVersion, Ct ct);

    /// <summary>
    /// Gets the user profile that holds <paramref name="value"/> for a unique extended attribute of the
    /// user profile schema.
    /// </summary>
    /// <param name="code">The code of an attribute the user profile schema marks unique.</param>
    /// <param name="value">The attribute value, of the attribute's type.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The profile, or not found when no profile holds the value or the attribute isn't unique.</returns>
    Task<GetResult<UserProfile>> GetByAttributeAsync(AttributeCode code, object value, Ct ct);

    /// <summary>
    /// Queries user profiles using the specified query request, returning full profile data. The filter is
    /// either a <see cref="UserProfileFilter"/> or a search expression over the fields in
    /// <see cref="UserProfileQueryFields"/> and the queryable extended attributes of the current user
    /// profile schema. The sort is one <see cref="UserProfileSortField"/> (including
    /// <see cref="UserProfileSortField.Created"/>/<see cref="UserProfileSortField.LastUpdated"/>) or one
    /// queryable, single-valued extended attribute.
    /// </summary>
    /// <param name="request">The query parameters including filters, sorting, and pagination.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>A paged result of matching <see cref="UserProfile"/> records.</returns>
    /// <exception cref="InvalidQueryException">The filter expression or sort can't be applied.</exception>
    Task<QueryResult<UserProfile>> QueryAsync(
        QueryRequest<UserProfileFilter, UserProfileSortField> request,
        Ct ct);

    /// <summary>
    /// Queries user profiles using the specified query request, returning only the specified attributes.
    /// </summary>
    /// <param name="request">The query parameters including filters, sorting, and pagination.</param>
    /// <param name="attributes">The set of attribute codes to include in the projection.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>A paged result of <see cref="UserProfileAttributeProjection"/> records containing only the requested attributes.</returns>
    /// <exception cref="InvalidQueryException">The filter expression or sort can't be applied.</exception>
    Task<QueryResult<UserProfileAttributeProjection>> QueryAsync(
        QueryRequest<UserProfileFilter, UserProfileSortField> request,
        HashSet<AttributeCode> attributes,
        Ct ct);

    /// <summary>
    /// Retrieves the current attribute schema for user profiles.
    /// </summary>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The read-only attribute schema.</returns>
    Task<IReadOnlyAttributeSchema> GetSchemaAsync(Ct ct);
}
