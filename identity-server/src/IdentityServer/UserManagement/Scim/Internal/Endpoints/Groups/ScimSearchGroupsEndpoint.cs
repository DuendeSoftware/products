// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Models;
using Duende.Spaces;
using Duende.UserManagement.Internal.Services;
using Duende.UserManagement.Membership;
using Duende.UserManagement.Scim.Internal.Endpoints.Users;
using Duende.UserManagement.Scim.Internal.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using FilterParseException = Duende.Storage.Internal.Querying.FilterParseException;

namespace Duende.UserManagement.Scim.Internal.Endpoints.Groups;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class ScimSearchGroupsEndpoint(
    IGroupAdmin groupAdmin,
    IMembershipAdmin membershipAdmin,
    IServerUrls serverUrls,
    IOptions<ScimEndpointOptions> scimOptions,
    IOptions<ScimOptions> options,
    ScimCapabilityResolver capabilities,
    ScimCursorProtector cursorProtector,
    ILogger<ScimSearchGroupsEndpoint> logger,
    ISpaceContextAccessor? spaceContextAccessor = null)
{
    internal async Task<IResult> HandleAsync(
        ScimSearchRequest? body,
        HttpContext context,
        Ct ct)
    {
        var filter = body?.Filter;
        if (!ScimEndpointHelpers.TryParseSortDirection(body?.SortOrder, out var sortDirection))
        {
            logger.ScimSortOrderNotSupported(LogLevel.Information, ScimConstants.ResourceTypes.Group, body?.SortOrder);
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidValue, ScimEndpointHelpers.UnsupportedSortOrderDetail(body?.SortOrder));
        }
        var baseUrl = serverUrls.BaseUrl;
        var attributeSet = ScimEndpointHelpers.ParseAttributeSet(body?.Attributes, ScimConstants.GroupSchemaUrn);
        var excludedAttributeSet = ScimEndpointHelpers.ParseAttributeSet(body?.ExcludedAttributes, ScimConstants.GroupSchemaUrn);
        var countIsValid = ScimEndpointHelpers.TryParseCount(body?.Count, out var parsedCount);
        var pagination = new ScimPagination(capabilities, cursorProtector, options.Value.CursorTimeout, spaceContextAccessor);
        var paginationResult = pagination.Prepare<ScimGroupResource>(
            context, ScimConstants.ResourceTypes.Groups,
            body?.HasCursor == true, body?.HasStartIndex == true, body?.StartIndex,
            countIsValid, parsedCount, body?.Cursor,
            filter, body?.SortBy, body?.SortOrder, attributeSet, excludedAttributeSet);
        if (paginationResult is not null)
        {
            return paginationResult;
        }

        Duende.IdentityServer.Models.FilterBy<GroupFilter>? groupFilter = null;
        if (!string.IsNullOrWhiteSpace(filter))
        {
            if (!SearchExpression.TryCreate(filter, out var searchExpression))
            {
                return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidFilter,
                    "Invalid filter expression.");
            }

            groupFilter = searchExpression;
        }

        if (!ScimGroupSortHelper.TryMapSortBy(body?.SortBy, sortDirection, out var sort))
        {
            var detail = ScimGroupSortHelper.UnsupportedSortByDetail(body?.SortBy);
            logger.ScimSortAttributeNotSupported(LogLevel.Information, ScimConstants.ResourceTypes.Group, detail);
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidValue, detail);
        }

        var page = pagination.CountIsZero
            ? DataRange.FromOffset(0, 1)
            : pagination.CursorMode
                ? DataRange.FromContinuationToken(
                    Duende.IdentityServer.Models.ContinuationToken.CreateOrDefault(pagination.StorageCursor) ??
                    Duende.IdentityServer.Models.ContinuationToken.Beginning,
                    pagination.PageSize)
                : DataRange.FromOffset(pagination.StartIndex - 1, pagination.PageSize);

        QueryResult<GroupListItem> queryResult;
        try
        {
            queryResult = await groupAdmin.QueryAsync(
                new QueryRequest<GroupFilter, GroupSortField> { Filter = groupFilter, Sort = sort, Range = page },
                ct);
        }
        catch (Duende.IdentityServer.Models.InvalidContinuationTokenException)
        {
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidCursor, "The cursor is invalid.");
        }
        catch (Duende.IdentityServer.Models.InvalidQueryException ex)
        {
            if (ex.InnerException is FilterParseException inner)
            {
                var detail = $"Invalid filter expression: {inner.Message}";
                ScimDiagnosticsFilter.LogFilterParseFailure(context, logger, ScimConstants.ResourceTypes.Group, inner, detail);
                return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidFilter, detail);
            }

            ScimDiagnosticsFilter.LogFilterParseFailure(context, logger, ScimConstants.ResourceTypes.Group, ex, ex.Message);
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidFilter, ex.Message);
        }

        // Members are excluded from search responses by default.
        // Include them only when explicitly requested via the attributes parameter,
        // and do not load them when explicitly excluded via excludedAttributes.
        var membersExcluded = excludedAttributeSet?.Contains(ScimConstants.Attributes.Members) == true;
        var includeMembers = !membersExcluded && attributeSet?.Contains(ScimConstants.Attributes.Members) == true;

        var routePrefix = scimOptions.Value.GroupsRoute;
        var resources = new List<ScimGroupResource>(pagination.CountIsZero ? 0 : queryResult.Results.Count);
        if (!pagination.CountIsZero)
        {
            foreach (var item in queryResult.Results)
            {
                IReadOnlyList<ScimGroupMember>? members = null;
                if (includeMembers)
                {
                    var fetched = await ScimGroupMemberHelper.FetchMembersWithTruncationAsync(
                        membershipAdmin, item.Id, options.Value.MaxGroupMembersInResponse,
                        baseUrl, scimOptions.Value.Route, logger, ct);
                    members = fetched.Count > 0 ? fetched : null;
                }

                resources.Add(ScimGroupAttributeProjection.Apply(
                    ScimGroupMapper.MapToResource(item, members, baseUrl, routePrefix),
                    attributeSet, excludedAttributeSet));
            }
        }

        return pagination.CreateResponse(
            resources, queryResult.TotalCount,
            pagination.CursorMode && !pagination.CountIsZero
                ? ScimPagination.GetContinuationToken(
                    queryResult.ResultsToken, queryResult.HasNextResults, "next")
                : null,
            pagination.CursorMode && !pagination.CountIsZero
                ? ScimPagination.GetContinuationToken(
                    queryResult.PreviousToken, queryResult.HasPreviousResults, "previous")
                : null);
    }
}
