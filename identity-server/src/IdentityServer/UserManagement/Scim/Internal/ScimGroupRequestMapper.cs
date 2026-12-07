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

    // Read-only or reserved attributes that a client may send; they are ignored.
    private static readonly HashSet<string> ReservedTopLevelFields =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ScimConstants.Attributes.Schemas, ScimConstants.Attributes.Id, ScimConstants.Attributes.Meta
        };

    // Allowed member sub-attribute names for POST, PUT and PATCH.
    private static readonly HashSet<string> MemberSubAttributes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ScimConstants.Attributes.Value,
            ScimConstants.Attributes.Ref,
            ScimConstants.Attributes.Display,
            ScimConstants.Attributes.Type
        };

    internal static bool IsKnownMemberSubAttribute(string name) => MemberSubAttributes.Contains(name);

    internal const string InvalidMembersDetail = "members value must be an array of objects with a 'value' property.";

    private static string UnknownMemberSubAttributeDetail(string name) =>
        $"Sub-attribute '{name}' is not defined for 'members'.";

    internal static ScimOperationResult UnknownMemberSubAttributeError(string name) =>
        ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, UnknownMemberSubAttributeDetail(name));

    /// <summary>
    /// Maps a <see cref="ScimGroupRequest"/> to domain objects.
    /// Returns an error result if <c>displayName</c> is missing or invalid.
    /// </summary>
    internal static MappingResult Map(ScimGroupRequest request)
    {
        var unknownAttribute = request.AdditionalAttributes?.Keys.FirstOrDefault(k => !ReservedTopLevelFields.Contains(k));
        if (unknownAttribute is not null)
        {
            return MappingResult.Failure(
                $"Attribute '{unknownAttribute}' is not defined in the schema.",
                ScimConstants.ErrorTypes.InvalidValue);
        }

        if (request.Members?.Any(m => m is null) == true)
        {
            return MappingResult.Failure(InvalidMembersDetail, ScimConstants.ErrorTypes.InvalidValue);
        }

        var unknownSubAttribute = request.Members?
            .SelectMany(m => m.AdditionalAttributes?.Keys ?? Enumerable.Empty<string>())
            .FirstOrDefault(k => !IsKnownMemberSubAttribute(k));
        if (unknownSubAttribute is not null)
        {
            return MappingResult.Failure(
                UnknownMemberSubAttributeDetail(unknownSubAttribute),
                ScimConstants.ErrorTypes.InvalidValue);
        }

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
