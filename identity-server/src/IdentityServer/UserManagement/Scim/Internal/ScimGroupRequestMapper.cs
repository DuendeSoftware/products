// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Duende.UserManagement.Membership;
using Duende.UserManagement.Scim.Internal.Endpoints.Groups;

namespace Duende.UserManagement.Scim.Internal;

/// <summary>
/// Maps SCIM Group request bodies to domain objects.
/// </summary>
internal static class ScimGroupRequestMapper
{
    /// <summary>
    /// Result of mapping a SCIM group request to domain objects.
    /// </summary>
    internal sealed class MappingResult
    {
        private MappingResult() { }

        internal bool IsSuccess { get; private set; }
        internal string? ErrorDetail { get; private set; }
        internal string? ErrorScimType { get; private set; }
        internal GroupName? GroupName { get; private set; }
        internal GroupExternalId? ExternalId { get; private set; }
        internal IReadOnlyList<string>? MemberIds { get; private set; }

        internal static MappingResult Success(GroupName groupName, GroupExternalId? externalId, IReadOnlyList<string>? memberIds) =>
            new() { IsSuccess = true, GroupName = groupName, ExternalId = externalId, MemberIds = memberIds };

        internal static MappingResult Failure(string detail) =>
            new() { IsSuccess = false, ErrorDetail = detail };

        internal static MappingResult Failure(string detail, string scimType) =>
            new() { IsSuccess = false, ErrorDetail = detail, ErrorScimType = scimType };
    }

    /// <summary>
    /// Maps a <see cref="ScimGroupRequest"/> to domain objects.
    /// Returns an error result if <c>displayName</c> is missing or invalid.
    /// </summary>
    internal static MappingResult Map(ScimGroupRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.DisplayName))
        {
            return MappingResult.Failure(
                "The 'displayName' attribute is required.",
                ScimConstants.ErrorTypes.InvalidValue);
        }

        if (!GroupName.TryCreate(request.DisplayName, out var groupName))
        {
            return MappingResult.Failure(
                $"The 'displayName' value '{request.DisplayName}' is not valid. " +
                "It must not exceed the maximum allowed length.",
                ScimConstants.ErrorTypes.InvalidValue);
        }

        GroupExternalId? externalId = null;
        if (request.ExternalId is { ValueKind: not JsonValueKind.Null } externalIdElement)
        {
            if (!TryParseExternalId(externalIdElement, out externalId, out var externalIdError))
            {
                return MappingResult.Failure(externalIdError, ScimConstants.ErrorTypes.InvalidValue);
            }
        }

        var memberIds = request.Members
            ?.Where(m => !string.IsNullOrWhiteSpace(m.Value))
            .Select(m => m.Value!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return MappingResult.Success(groupName.Value, externalId, memberIds is { Count: > 0 } ? memberIds : null);
    }

    /// <summary>
    /// Parses a JSON <c>externalId</c> value. Fails with a detail message built from the
    /// <see cref="GroupExternalId"/> validation errors when the value is not a valid string.
    /// </summary>
    internal static bool TryParseExternalId(
        JsonElement value,
        [NotNullWhen(true)] out GroupExternalId? externalId,
        [NotNullWhen(false)] out string? error)
    {
        externalId = null;
        error = null;

        if (value.ValueKind != JsonValueKind.String)
        {
            error = "externalId must be a string.";
            return false;
        }

        string? raw;
        try
        {
            raw = value.GetString();
        }
        catch (InvalidOperationException)
        {
            error = "externalId must be a valid string.";
            return false;
        }

        if (!GroupExternalId.TryCreate(raw, out externalId, out var errors))
        {
            error = $"The 'externalId' value is not valid: {string.Join(" ", errors)}";
            return false;
        }

        return true;
    }
}
