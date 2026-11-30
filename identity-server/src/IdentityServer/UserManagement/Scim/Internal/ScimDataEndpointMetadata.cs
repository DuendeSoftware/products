// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Scim.Internal;

/// <summary>
/// Marks SCIM data endpoints (Users, Groups, Bulk) whose rejected authorization
/// results are answered with a SCIM error body.
/// </summary>
internal sealed class ScimDataEndpointMetadata
{
    internal static readonly ScimDataEndpointMetadata Instance = new();

    private ScimDataEndpointMetadata()
    {
    }
}
