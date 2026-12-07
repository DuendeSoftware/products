// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Internal.Saml.Sp.Protocol;
using Duende.IdentityServer.Models;

namespace Duende.IdentityServer.Internal.Saml.Sp;

/// <summary>
/// Validates and maps RequestedAuthnContext settings shared by static and dynamic SAML providers.
/// </summary>
internal static class RequestedAuthnContextMapper
{
    private const int MaxClassRefLength = 500;

    public static string? Validate(string? classRef, string? comparison, string scheme)
    {
        if (ValidateComparison(comparison, scheme) is { } comparisonError)
        {
            return comparisonError;
        }

        if (classRef is null)
        {
            return comparison is null ? null :
                $"RequestedAuthnContextComparison requires RequestedAuthnContextClassRef for scheme '{scheme}'.";
        }

        if (classRef.Length > MaxClassRefLength)
        {
            return $"RequestedAuthnContextClassRef must be {MaxClassRefLength} characters or fewer for scheme '{scheme}'.";
        }

        return Uri.IsWellFormedUriString(classRef, UriKind.Absolute) ? null :
            $"RequestedAuthnContextClassRef must be an absolute URI for scheme '{scheme}'.";
    }

    public static string? ValidateComparison(string? comparison, string scheme) =>
        comparison is not null && !Enum.IsDefined(typeof(SamlAuthnContextComparison), comparison)
            ? $"RequestedAuthnContextComparison is invalid for scheme '{scheme}'."
            : null;

    public static Saml2RequestedAuthnContext? Map(string? classRef, SamlAuthnContextComparison? comparison, string scheme)
    {
        if (Validate(classRef, comparison?.ToString(), scheme) is { } error)
        {
            throw new InvalidOperationException(error);
        }

        if (classRef is null)
        {
            return null;
        }

        var comparisonType = comparison switch
        {
            null or SamlAuthnContextComparison.Exact => AuthnContextComparisonType.Exact,
            SamlAuthnContextComparison.Minimum => AuthnContextComparisonType.Minimum,
            SamlAuthnContextComparison.Maximum => AuthnContextComparisonType.Maximum,
            SamlAuthnContextComparison.Better => AuthnContextComparisonType.Better,
            _ => throw new InvalidOperationException(
                $"Unsupported RequestedAuthnContextComparison for scheme '{scheme}'.")
        };

        return new(new Uri(classRef), comparisonType);
    }
}
