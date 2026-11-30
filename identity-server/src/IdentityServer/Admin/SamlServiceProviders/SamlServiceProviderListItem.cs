// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.IdentityServer.Admin.SamlServiceProviders;

/// <summary>
/// Summary representation for list/query operations.
/// </summary>
public sealed record SamlServiceProviderListItem
{
    /// <summary>Storage identifier.</summary>
    public required SamlServiceProviderId Id { get; init; }

    /// <summary>SAML entity ID.</summary>
    public required string EntityId { get; init; }

    /// <summary>Display name.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Whether the Service Provider is enabled.</summary>
    public bool Enabled { get; init; }

    /// <summary>Description.</summary>
    public string? Description { get; init; }

    /// <summary>Number of configured certificates.</summary>
    public int CertificateCount { get; init; }

    /// <summary>Number of configured scopes.</summary>
    public int AllowedScopeCount { get; init; }

    /// <summary>When the SAML service provider was first saved.</summary>
    public required DateTimeOffset Created { get; init; }

    /// <summary>The time of the last successful save of the SAML service provider, whether or not any value changed.</summary>
    public required DateTimeOffset LastUpdated { get; init; }
}
