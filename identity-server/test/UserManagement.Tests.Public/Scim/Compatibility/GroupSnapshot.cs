// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

namespace Duende.Platform.UserManagement.Scim.Compatibility;

internal sealed record GroupSnapshot(string Name, string? ExternalId, string MemberIds)
{
    public static string Members(params IEnumerable<string> ids) => string.Join(',', ids.Order(StringComparer.Ordinal));
}
