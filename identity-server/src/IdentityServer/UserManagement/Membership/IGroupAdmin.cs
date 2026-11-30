// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Models;

namespace Duende.UserManagement.Membership;

/// <summary>
/// Provides administrative operations for groups.
/// </summary>
public interface IGroupAdmin
{
    /// <summary>
    /// Creates a new group.
    /// </summary>
    /// <param name="group">The group to create.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// A result containing the created group ID with its version on success,
    /// or an error if creation failed (e.g., group name already exists, or validation failed).
    /// </returns>
    Task<SaveResult<GroupId>> CreateAsync(CreateGroup group, Ct ct);

    /// <summary>
    /// Gets a group by its unique identifier.
    /// </summary>
    /// <param name="id">The unique identifier of the group.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// A result containing the group if found, or a not found result.
    /// </returns>
    Task<GetResult<GroupConfiguration>> GetAsync(GroupId id, Ct ct);

    /// <summary>
    /// Updates an existing group. This is a full replacement: a <see langword="null"/> description or
    /// external ID on <paramref name="group"/> clears the stored value.
    /// </summary>
    /// <param name="id">The unique identifier of the group to update.</param>
    /// <param name="group">The group with updated values.</param>
    /// <param name="expectedVersion">The expected version for optimistic concurrency.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// A result containing the updated group ID with its new version on success,
    /// or an error if update failed (e.g., version conflict, not found, or validation failed).
    /// </returns>
    Task<SaveResult<GroupId>> UpdateAsync(GroupId id, UpdateGroup group, DataVersion expectedVersion, Ct ct);

    /// <summary>
    /// Deletes a group by its unique identifier.
    /// </summary>
    /// <param name="id">The unique identifier of the group to delete.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// A success result if deleted, or an error if deletion failed.
    /// </returns>
    Task<SaveResult<GroupId>> DeleteAsync(GroupId id, Ct ct);

    /// <summary>
    /// Queries groups with optional filtering, sorting, and pagination. The filter is either a
    /// <see cref="GroupFilter"/> or a search expression over the fields in <see cref="GroupQueryFields"/>.
    /// Groups have no extended attributes, so the sort is one <see cref="GroupSortField"/> (including
    /// <see cref="GroupSortField.Created"/>/<see cref="GroupSortField.LastUpdated"/>).
    /// </summary>
    /// <param name="request">The query request.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// A paged list of group summaries matching the criteria.
    /// </returns>
    /// <exception cref="Duende.IdentityServer.Models.InvalidQueryException">The filter expression or sort can't be applied.</exception>
    Task<QueryResult<GroupListItem>> QueryAsync(
        QueryRequest<GroupFilter, GroupSortField> request,
        Ct ct);
}
