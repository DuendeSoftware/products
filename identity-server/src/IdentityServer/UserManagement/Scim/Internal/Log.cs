// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.UserManagement.Internal;
using Microsoft.Extensions.Logging;

namespace Duende.UserManagement.Scim.Internal;

internal static partial class Log
{
    // ── User CRUD ────────────────────────────────────────────────────────────

    [LoggerMessage(Message = $"SCIM create user validation failed for userName '{{{Parameters.UserName}}}': {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimCreateUserValidationFailed(this ILogger logger, LogLevel level, string userName, string scimDetail);

    [LoggerMessage(Message = $"SCIM create user conflict for userName '{{{Parameters.UserName}}}': {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimCreateUserConflict(this ILogger logger, LogLevel level, string userName, string scimDetail);

    [LoggerMessage(Message = $"SCIM get user {{{LogParameters.SubjectId}}}: not found")]
    internal static partial void ScimGetUserNotFound(this ILogger logger, LogLevel level, string subjectId);

    [LoggerMessage(Message = $"SCIM replace user {{{LogParameters.SubjectId}}}: not found")]
    internal static partial void ScimReplaceUserNotFound(this ILogger logger, LogLevel level, string subjectId);

    [LoggerMessage(Message = $"SCIM replace user {{{LogParameters.SubjectId}}}: precondition failed (ETag mismatch)")]
    internal static partial void ScimReplaceUserPreconditionFailed(this ILogger logger, LogLevel level, string subjectId);

    [LoggerMessage(Message = $"SCIM replace user {{{LogParameters.SubjectId}}}: validation failed for userName '{{{Parameters.UserName}}}': {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimReplaceUserValidationFailed(this ILogger logger, LogLevel level, string subjectId, string userName, string scimDetail);

    [LoggerMessage(Message = $"SCIM replace user {{{LogParameters.SubjectId}}}: conflict for userName '{{{Parameters.UserName}}}': {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimReplaceUserConflict(this ILogger logger, LogLevel level, string subjectId, string userName, string scimDetail);

    [LoggerMessage(Message = $"SCIM replace user {{{LogParameters.SubjectId}}} succeeded")]
    internal static partial void ScimReplaceUserSucceeded(this ILogger logger, LogLevel level, string subjectId);

    [LoggerMessage(Message = $"SCIM patch user {{{LogParameters.SubjectId}}}: not found")]
    internal static partial void ScimPatchUserNotFound(this ILogger logger, LogLevel level, string subjectId);

    [LoggerMessage(Message = $"SCIM patch user {{{LogParameters.SubjectId}}}: precondition failed (ETag mismatch)")]
    internal static partial void ScimPatchUserPreconditionFailed(this ILogger logger, LogLevel level, string subjectId);

    [LoggerMessage(Message = $"SCIM patch user {{{LogParameters.SubjectId}}}: validation failed: {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimPatchUserValidationFailed(this ILogger logger, LogLevel level, string subjectId, string scimDetail);

    [LoggerMessage(Message = $"SCIM patch user {{{LogParameters.SubjectId}}} succeeded")]
    internal static partial void ScimPatchUserSucceeded(this ILogger logger, LogLevel level, string subjectId);

    [LoggerMessage(Message = $"SCIM delete user {{{LogParameters.SubjectId}}}: not found")]
    internal static partial void ScimDeleteUserNotFound(this ILogger logger, LogLevel level, string subjectId);

    [LoggerMessage(Message = $"SCIM delete user {{{LogParameters.SubjectId}}}: precondition failed (ETag mismatch)")]
    internal static partial void ScimDeleteUserPreconditionFailed(this ILogger logger, LogLevel level, string subjectId);

    [LoggerMessage(Message = $"SCIM delete user {{{LogParameters.SubjectId}}} succeeded")]
    internal static partial void ScimDeleteUserSucceeded(this ILogger logger, LogLevel level, string subjectId);

    [LoggerMessage(Message = $"SCIM create user succeeded: subject {{{LogParameters.SubjectId}}}")]
    internal static partial void ScimCreateUserSucceeded(this ILogger logger, LogLevel level, string subjectId);

    // ── Group CRUD ───────────────────────────────────────────────────────────

    [LoggerMessage(Message = $"SCIM create group validation failed: {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimCreateGroupValidationFailed(this ILogger logger, LogLevel level, string scimDetail);

    [LoggerMessage(Message = $"SCIM get group {{{LogParameters.GroupId}}}: not found")]
    internal static partial void ScimGetGroupNotFound(this ILogger logger, LogLevel level, string groupId);

    [LoggerMessage(Message = $"SCIM replace group {{{LogParameters.GroupId}}}: not found")]
    internal static partial void ScimReplaceGroupNotFound(this ILogger logger, LogLevel level, string groupId);

    [LoggerMessage(Message = $"SCIM replace group {{{LogParameters.GroupId}}}: precondition failed (ETag mismatch)")]
    internal static partial void ScimReplaceGroupPreconditionFailed(this ILogger logger, LogLevel level, string groupId);

    [LoggerMessage(Message = $"SCIM replace group {{{LogParameters.GroupId}}}: validation failed: {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimReplaceGroupValidationFailed(this ILogger logger, LogLevel level, string groupId, string scimDetail);

    [LoggerMessage(Message = $"SCIM replace group {{{LogParameters.GroupId}}} succeeded")]
    internal static partial void ScimReplaceGroupSucceeded(this ILogger logger, LogLevel level, string groupId);

    [LoggerMessage(Message = $"SCIM patch group {{{LogParameters.GroupId}}}: not found")]
    internal static partial void ScimPatchGroupNotFound(this ILogger logger, LogLevel level, string groupId);

    [LoggerMessage(Message = $"SCIM patch group {{{LogParameters.GroupId}}}: precondition failed (ETag mismatch)")]
    internal static partial void ScimPatchGroupPreconditionFailed(this ILogger logger, LogLevel level, string groupId);

    [LoggerMessage(Message = $"SCIM patch group {{{LogParameters.GroupId}}}: validation failed: {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimPatchGroupValidationFailed(this ILogger logger, LogLevel level, string groupId, string scimDetail);

    [LoggerMessage(Message = $"SCIM patch group {{{LogParameters.GroupId}}} succeeded")]
    internal static partial void ScimPatchGroupSucceeded(this ILogger logger, LogLevel level, string groupId);

    [LoggerMessage(Message = $"SCIM delete group {{{LogParameters.GroupId}}}: not found")]
    internal static partial void ScimDeleteGroupNotFound(this ILogger logger, LogLevel level, string groupId);

    [LoggerMessage(Message = $"SCIM delete group {{{LogParameters.GroupId}}}: precondition failed (ETag mismatch)")]
    internal static partial void ScimDeleteGroupPreconditionFailed(this ILogger logger, LogLevel level, string groupId);

    [LoggerMessage(Message = $"SCIM delete group {{{LogParameters.GroupId}}} succeeded")]
    internal static partial void ScimDeleteGroupSucceeded(this ILogger logger, LogLevel level, string groupId);

    [LoggerMessage(Message = $"SCIM create group succeeded: group {{{LogParameters.GroupId}}}")]
    internal static partial void ScimCreateGroupSucceeded(this ILogger logger, LogLevel level, string groupId);

    // ── Filter and sort ──────────────────────────────────────────────────────

    [LoggerMessage(Message = $"SCIM filter parse failure for resource type '{{{Parameters.ResourceType}}}' ({{{Parameters.ExceptionType}}}): {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimFilterParseFailure(this ILogger logger, LogLevel level, string resourceType, string exceptionType, string scimDetail);

    [LoggerMessage(Message = $"SCIM filter for resource type '{{{Parameters.ResourceType}}}': {{{Parameters.ScimFilter}}}")]
    internal static partial void ScimFilterText(this ILogger logger, LogLevel level, string resourceType, string scimFilter);

    [LoggerMessage(Message = $"SCIM sort attribute not supported for resource type '{{{Parameters.ResourceType}}}': {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimSortAttributeNotSupported(this ILogger logger, LogLevel level, string resourceType, string scimDetail);

    [LoggerMessage(Message = $"SCIM sortOrder '{{{Parameters.ScimSortOrder}}}' not supported for resource type '{{{Parameters.ResourceType}}}'")]
    internal static partial void ScimSortOrderNotSupported(this ILogger logger, LogLevel level, string resourceType, string? scimSortOrder);

    // ── Bulk operations ──────────────────────────────────────────────────────

    [LoggerMessage(Message = $"SCIM bulk routing operation {{{Parameters.OperationIndex}}}: {{{Parameters.Method}}} {{{Parameters.Path}}}")]
    internal static partial void ScimBulkOperationRouting(this ILogger logger, LogLevel level, int operationIndex, string method, string path);

    [LoggerMessage(Message = $"SCIM bulk resolved bulkId '{{{Parameters.BulkId}}}' to resource '{{{Parameters.ResourceId}}}'")]
    internal static partial void ScimBulkIdResolved(this ILogger logger, LogLevel level, string bulkId, string resourceId);

    [LoggerMessage(Message = $"SCIM bulk failOnErrors threshold reached ({{{Parameters.ErrorCount}}} errors); skipping remaining operations")]
    internal static partial void ScimBulkFailOnErrorsThresholdHit(this ILogger logger, LogLevel level, int errorCount);

    [LoggerMessage(Message = $"SCIM bulk operation completed: {{{Parameters.OperationCount}}} operations, {{{Parameters.ErrorCount}}} errors")]
    internal static partial void ScimBulkCompleted(this ILogger logger, LogLevel level, int operationCount, int errorCount);

    [LoggerMessage(EventId = 1, Message = $"Unhandled exception processing bulk operation {{{Parameters.Method}}} {{{Parameters.Path}}}")]
    internal static partial void ScimBulkOperationError(this ILogger logger, LogLevel level, string method, string path, Exception ex);

    [LoggerMessage(EventId = 2, Message = "SCIM create user: repository store operation failed")]
    internal static partial void ScimCreateUserRepositoryFailed(this ILogger logger, LogLevel level);

    [LoggerMessage(EventId = 3, Message = $"SCIM update user {{{LogParameters.SubjectId}}}: repository store operation failed")]
    internal static partial void ScimUpdateUserRepositoryFailed(this ILogger logger, LogLevel level, string subjectId);

    [LoggerMessage(EventId = 4, Message = $"SCIM bulk operation {{{Parameters.OperationIndex}}} {{{Parameters.Method}}} {{{Parameters.Path}}} (bulkId '{{{Parameters.BulkId}}}') failed with SCIM error type '{{{Parameters.ScimType}}}': {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimBulkOperationErrorStatus(
        this ILogger logger,
        LogLevel level,
        int operationIndex,
        string method,
        string path,
        string? bulkId,
        string? scimType,
        string scimDetail);

    [LoggerMessage(Message = $"SCIM scope authorization failed; required scopes: {{{Parameters.RequiredScopes}}}; token scopes: {{{Parameters.TokenScopes}}}")]
    internal static partial void ScimScopeAuthorizationFailed(
        this ILogger logger,
        LogLevel level,
        string requiredScopes,
        string tokenScopes);

    [LoggerMessage(Message = $"SCIM {{{Parameters.Operation}}} operations use custom authorization policy '{{{Parameters.PolicyName}}}' instead of the built-in policy. Its authentication scheme selection and scope requirements replace the defaults; credential validation depends on the selected or default scheme.")]
    internal static partial void ScimCustomAuthorizationPolicy(this ILogger logger, LogLevel level, string operation, string policyName);

    [LoggerMessage(Message = $"SCIM request contains undefined attributes: {{{Parameters.ScimAttributes}}}")]
    internal static partial void ScimUndefinedAttributes(this ILogger logger, LogLevel level, string scimAttributes);

    // ── Metadata endpoints ───────────────────────────────────────────────────

    [LoggerMessage(Message = "SCIM ServiceProviderConfig accessed")]
    internal static partial void ScimServiceProviderConfigAccessed(this ILogger logger, LogLevel level);

    [LoggerMessage(Message = "SCIM Schemas endpoint accessed")]
    internal static partial void ScimSchemasAccessed(this ILogger logger, LogLevel level);

    [LoggerMessage(Message = "SCIM ResourceTypes endpoint accessed")]
    internal static partial void ScimResourceTypesAccessed(this ILogger logger, LogLevel level);

    // ── Content-type filter ──────────────────────────────────────────────────

    [LoggerMessage(Message = $"SCIM request rejected: unsupported content type '{{{Parameters.ContentType}}}'")]
    internal static partial void ScimContentTypeRejected(this ILogger logger, LogLevel level, string contentType);

    // ── Request diagnostics ──────────────────────────────────────────────────

    [LoggerMessage(Message = $"SCIM request {{{Parameters.Method}}} {{{Parameters.PathBase}}}{{{Parameters.Path}}} from client '{{{Parameters.ClientId}}}' in space '{{{Parameters.SpaceId}}}': {{{Parameters.RequestBody}}}")]
    internal static partial void ScimRequestReceived(this ILogger logger, LogLevel level, string method, string pathBase, string path, string? clientId, string spaceId, string requestBody);

    [LoggerMessage(Message = $"SCIM request values for {{{Parameters.Method}}} {{{Parameters.PathBase}}}{{{Parameters.Path}}} from client '{{{Parameters.ClientId}}}' in space '{{{Parameters.SpaceId}}}': {{{Parameters.RequestBody}}}")]
    internal static partial void ScimRequestBodyValues(this ILogger logger, LogLevel level, string method, string pathBase, string path, string? clientId, string spaceId, string requestBody);

    [LoggerMessage(Message = "SCIM request body could not be captured for diagnostics")]
    internal static partial void ScimRequestBodyCaptureFailed(this ILogger logger, LogLevel level, Exception exception);

    [LoggerMessage(Message = $"ASP.NET Core rejected SCIM request with status {{{Parameters.StatusCode}}} ({{{Parameters.ExceptionType}}})")]
    internal static partial void ScimRequestRejected(this ILogger logger, LogLevel level, int statusCode, string exceptionType);

    [LoggerMessage(Message = $"SCIM request {{{Parameters.Method}}} {{{Parameters.PathBase}}}{{{Parameters.Path}}} from client '{{{Parameters.ClientId}}}' in space '{{{Parameters.SpaceId}}}' failed with status {{{Parameters.StatusCode}}} ({{{Parameters.ScimType}}}): {{{Parameters.ScimDetail}}}")]
    internal static partial void ScimRequestFailed(this ILogger logger, LogLevel level, string method, string pathBase, string path, string? clientId, string spaceId, int statusCode, string? scimType, string? scimDetail);

    // ── Attribute mapping ────────────────────────────────────────────────────

    [LoggerMessage(Message = $"SCIM attribute '{{{Parameters.ScimAttribute}}}' mapped to profile attribute '{{{Parameters.ProfileAttribute}}}'")]
    internal static partial void ScimAttributeMapped(this ILogger logger, LogLevel level, string scimAttribute, AttributeCode profileAttribute);

    [LoggerMessage(Message = $"SCIM attribute '{{{Parameters.ScimAttribute}}}' ignored: {{{Parameters.Reason}}}")]
    internal static partial void ScimAttributeIgnored(this ILogger logger, LogLevel level, string scimAttribute, string reason);

    [LoggerMessage(Message = $"SCIM patch user {{{LogParameters.SubjectId}}}: processed '{{{Parameters.PatchOp}}}' for '{{{Parameters.ScimAttribute}}}'")]
    internal static partial void ScimPatchUserOperationProcessed(this ILogger logger, LogLevel level, string subjectId, string? patchOp, string scimAttribute);

    // ── Local parameter names ────────────────────────────────────────────────

    private static class Parameters
    {
        internal const string PathBase = nameof(PathBase);
        internal const string ClientId = nameof(ClientId);
        internal const string RequestBody = nameof(RequestBody);
        internal const string StatusCode = nameof(StatusCode);
        internal const string ScimType = nameof(ScimType);
        internal const string ScimAttribute = nameof(ScimAttribute);
        internal const string ProfileAttribute = nameof(ProfileAttribute);
        internal const string Reason = nameof(Reason);
        internal const string PatchOp = nameof(PatchOp);
        internal const string ScimDetail = nameof(ScimDetail);
        internal const string ResourceType = nameof(ResourceType);
        internal const string OperationCount = nameof(OperationCount);
        internal const string OperationIndex = nameof(OperationIndex);
        internal const string Operation = nameof(Operation);
        internal const string PolicyName = nameof(PolicyName);
        internal const string Method = nameof(Method);
        internal const string Path = nameof(Path);
        internal const string SpaceId = nameof(SpaceId);
        internal const string BulkId = nameof(BulkId);
        internal const string ResourceId = nameof(ResourceId);
        internal const string ErrorCount = nameof(ErrorCount);
        internal const string ContentType = nameof(ContentType);
        internal const string RequiredScopes = nameof(RequiredScopes);
        internal const string TokenScopes = nameof(TokenScopes);
        internal const string ScimAttributes = nameof(ScimAttributes);
        internal const string ExceptionType = nameof(ExceptionType);
        internal const string ScimFilter = nameof(ScimFilter);
        internal const string ScimSortOrder = nameof(ScimSortOrder);
        internal const string UserName = nameof(UserName);
    }
}
