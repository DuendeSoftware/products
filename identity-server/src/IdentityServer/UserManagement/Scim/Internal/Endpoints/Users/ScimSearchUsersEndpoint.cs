// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage.Internal.Pagination;
using Duende.Storage.Internal.Querying;
using Duende.Spaces;
using Duende.UserManagement.Internal.Services;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Profiles.Internal.Storage;
using Duende.UserManagement.Scim.Internal.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Duende.UserManagement.Scim.Internal.Endpoints.Users;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class ScimSearchUsersEndpoint(
    UserProfileReader profileReader,
    IServerUrls serverUrls,
    IOptions<ScimEndpointOptions> scimOptions,
    IOptions<ScimOptions> options,
    ScimCapabilityResolver capabilities,
    ScimCursorProtector cursorProtector,
    ILogger<ScimSearchUsersEndpoint> logger,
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
            logger.ScimSortOrderNotSupported(LogLevel.Information, ScimConstants.ResourceTypes.User, body?.SortOrder);
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidValue, ScimEndpointHelpers.UnsupportedSortOrderDetail(body?.SortOrder));
        }
        var baseUrl = serverUrls.BaseUrl;

        var attributeSet = ScimEndpointHelpers.ParseAttributeSet(body?.Attributes, ScimConstants.UserSchemaUrn);
        var excludedAttributeSet = ScimEndpointHelpers.ParseAttributeSet(body?.ExcludedAttributes, ScimConstants.UserSchemaUrn);
        var countIsValid = ScimEndpointHelpers.TryParseCount(body?.Count, out var parsedCount);
        var pagination = new ScimPagination(capabilities, cursorProtector, options.Value.CursorTimeout, spaceContextAccessor);
        var paginationResult = pagination.Prepare<ScimUserResource>(
            context, ScimConstants.ResourceTypes.Users,
            body?.HasCursor == true, body?.HasStartIndex == true, body?.StartIndex,
            countIsValid, parsedCount, body?.Cursor,
            filter, body?.SortBy, body?.SortOrder, attributeSet, excludedAttributeSet);
        if (paginationResult is not null)
        {
            return paginationResult;
        }

        UserProfileListItem[] items;
        int? totalCount;
        string? nextToken;
        string? previousToken;
        try
        {
            var dataRange = pagination.CountIsZero
                ? DataRange.FromOffset(0, 1)
                : pagination.CursorMode
                    ? DataRange.FromContinuationToken(
                        Duende.Storage.Internal.Pagination.ContinuationToken.CreateOrDefault(pagination.StorageCursor) ??
                        Duende.Storage.Internal.Pagination.ContinuationToken.Beginning,
                        pagination.PageSize)
                    : DataRange.FromOffset(pagination.StartIndex - 1, pagination.PageSize);
            var queryResult = await profileReader.QueryAsync(filter, body?.SortBy, sortDirection, dataRange, ct);
            items = pagination.CountIsZero ? [] : [.. queryResult.Items];
            totalCount = queryResult.TotalCount;
            nextToken = pagination.CursorMode && !pagination.CountIsZero
                ? ScimPagination.GetContinuationToken(queryResult.NextToken?.Value, queryResult.HasMoreData, "next")
                : null;
            previousToken = pagination.CursorMode && !pagination.CountIsZero
                ? ScimPagination.GetContinuationToken(
                    queryResult.PreviousToken?.Value, queryResult.HasPreviousData, "previous")
                : null;
        }
        catch (Duende.Storage.Internal.Pagination.InvalidContinuationTokenException)
        {
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidCursor, "The cursor is invalid.");
        }
        catch (FilterParseException ex)
        {
            var detail = $"Invalid filter expression: {ex.Message}";
            ScimDiagnosticsFilter.LogFilterParseFailure(context, logger, ScimConstants.ResourceTypes.User, ex, detail);
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidFilter, detail);
        }
        catch (UnsupportedSortAttributeException ex)
        {
            logger.ScimSortAttributeNotSupported(LogLevel.Information, ScimConstants.ResourceTypes.User, ex.Message);
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidValue, ex.Message);
        }
        catch (Duende.IdentityServer.Models.InvalidQueryException ex)
        {
            ScimDiagnosticsFilter.LogFilterParseFailure(context, logger, ScimConstants.ResourceTypes.User, ex, ex.Message);
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidFilter, ex.Message);
        }
        catch (NotSupportedException ex)
        {
            ScimDiagnosticsFilter.LogFilterParseFailure(context, logger, ScimConstants.ResourceTypes.User, ex, ex.Message);
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidFilter, ex.Message);
        }

        var resources = items
            .Select(item =>
            {
                var resource = ScimUserMapper.MapToResource(item, baseUrl, scimOptions.Value.Route);
                return ScimAttributeProjection.Apply(resource, attributeSet, excludedAttributeSet);
            })
            .ToList();

        return pagination.CreateResponse(resources, totalCount, nextToken, previousToken);
    }
}
