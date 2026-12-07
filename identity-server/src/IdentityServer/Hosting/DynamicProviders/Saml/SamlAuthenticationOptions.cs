// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Microsoft.AspNetCore.Authentication;

namespace Duende.IdentityServer.Hosting.DynamicProviders;

/// <summary>
/// Public options type for SAML dynamic provider configuration. Enables customers
/// to use <c>ConfigureAuthenticationOptions&lt;SamlAuthenticationOptions, SamlProvider&gt;</c>
/// to customize SAML provider behavior per-scheme, matching the OIDC pattern with
/// <c>ConfigureAuthenticationOptions&lt;OpenIdConnectOptions, OidcProvider&gt;</c>.
/// </summary>
public class SamlAuthenticationOptions : AuthenticationSchemeOptions
{
    /// <summary>
    /// The SP entity ID for this provider. When set, overrides the value from
    /// <see cref="Models.SamlProvider.SpEntityId"/> or the IdentityServer issuer default.
    /// </summary>
    public string? SpEntityId { get; set; }

    /// <summary>Overrides the stored authentication context class URI for this scheme. Null inherits the stored value.</summary>
    public string? RequestedAuthnContextClassRef { get; set; }

    /// <summary>Overrides the stored authentication context comparison for this scheme. Null inherits the stored value.</summary>
    public Models.SamlAuthnContextComparison? RequestedAuthnContextComparison { get; set; }

    /// <summary>
    /// The outbound signing algorithm for requests to this provider.
    /// When set, overrides the value from <see cref="Models.SamlProvider.OutboundSigningAlgorithm"/>.
    /// </summary>
    public string? OutboundSigningAlgorithm { get; set; }

    /// <summary>
    /// Whether assertions from this provider must be signed.
    /// Null means use the value from <see cref="Models.SamlProvider"/>.
    /// </summary>
    public bool? WantAssertionsSigned { get; set; }

    /// <summary>
    /// Authentication scheme to sign in with after SAML authentication completes.
    /// When set, overrides the value from <see cref="Configuration.DynamicProviderOptions.SignInScheme"/>.
    /// </summary>
    public string? SignInScheme { get; set; }

    /// <summary>
    /// Authentication scheme to sign out with when a logout request is received.
    /// When set, overrides the value from <see cref="Configuration.DynamicProviderOptions.SignOutScheme"/>.
    /// </summary>
    public string? SignOutScheme { get; set; }

    /// <summary>
    /// Whether to allow unsolicited (IdP-initiated) authentication responses.
    /// Null means use the value from <see cref="Models.SamlProvider"/>.
    /// </summary>
    public bool? AllowUnsolicitedAuthnResponse { get; set; }

    /// <summary>
    /// The URL to redirect to after processing an unsolicited (IdP-initiated)
    /// authentication response.
    /// When set, overrides the value from <see cref="Models.SamlProvider.IdpInitiatedCallbackUrl"/>.
    /// </summary>
    public string? IdpInitiatedCallbackUrl { get; set; }

    /// <summary>
    /// Maximum length (in bytes) of SAML RelayState that will be persisted
    /// in authentication properties. Null means use the value from <see cref="Models.SamlProvider"/>.
    /// </summary>
    public int? MaxRelayStateLength { get; set; }

    /// <summary>
    /// Maximum element nesting depth of an inbound SAML message from this provider.
    /// The root is depth 0; text, comments and attributes do not add element depth.
    /// Null uses the default of 32.
    /// </summary>
    public int? MaxXmlNestingDepth { get; set; }

    /// <summary>
    /// The AuthnRequest signing behavior for this provider.
    /// Null means use the value from <see cref="Models.SamlProvider"/>.
    /// This callback overrides the signing policy only; selecting
    /// <see cref="Models.AuthnRequestSigningBehavior.Always"/> requires that the
    /// stored <see cref="Models.SamlProvider"/> also has
    /// <see cref="Models.SamlProvider.SpSigningCertificateBase64"/> configured, since
    /// the certificate itself cannot be supplied via this callback.
    /// </summary>
    public Models.AuthnRequestSigningBehavior? AuthnRequestSigningBehavior { get; set; }
}
