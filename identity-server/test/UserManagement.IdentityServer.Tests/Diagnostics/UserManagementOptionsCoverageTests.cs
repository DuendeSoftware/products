// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Reflection;
using Duende.UserManagement.Authentication;
using Duende.UserManagement.Authentication.Passkeys;
using Duende.UserManagement.Authentication.Passwords;
using Duende.UserManagement.Authentication.RecoveryCodes;
using Duende.UserManagement.Authentication.Totp;
using Duende.UserManagement.Scim;

namespace IdentityServer8.UnitTests.Diagnostics;

/// <summary>
/// Walks every public property of <see cref="UserAuthenticationOptions"/> (recursively, through its nested
/// option types), <see cref="ScimOptions"/> and <see cref="ScimEndpointOptions"/>, and fails when a property is
/// neither in <see cref="ReportedProperties"/> (what <c>UserManagementDiagnosticEntry</c> actually writes, by
/// JSON name) nor in <see cref="LeftOutProperties"/> (with a reason). Keeps the diagnostic summary's options
/// coverage honest as these option types grow.
/// </summary>
public sealed class UserManagementOptionsCoverageTests
{
    // Option types whose own properties are recursed into instead of being treated as a single property of
    // their declaring type (UserAuthenticationOptions.Totp, for example, is a container, not a leaf value).
    private static readonly IReadOnlyCollection<Type> ContainerTypes =
    [
        typeof(TotpOptions),
        typeof(StorageOptions),
        typeof(PasskeyOptions),
        typeof(PasswordOptions),
        typeof(RecoveryCodeOptions),
        typeof(AuthenticationThrottlingOptions),
    ];

    // (declaring type, property name) -> the JSON name UserManagementDiagnosticEntry writes it under.
    // Most properties are reported under their own name; a few are renamed (see RelyingPartyName/ServerDomain,
    // reported as "<Name>Set" to avoid leaking the configured value itself).
    private static readonly IReadOnlyDictionary<(Type Type, string Property), string> ReportedProperties =
        new Dictionary<(Type, string), string>
        {
            [(typeof(PasswordOptions), nameof(PasswordOptions.MinLength))] = "MinLength",
            [(typeof(PasswordOptions), nameof(PasswordOptions.MaxLength))] = "MaxLength",
            [(typeof(PasswordOptions), nameof(PasswordOptions.MinLower))] = "MinLower",
            [(typeof(PasswordOptions), nameof(PasswordOptions.MinUpper))] = "MinUpper",
            [(typeof(PasswordOptions), nameof(PasswordOptions.MinDigits))] = "MinDigits",
            [(typeof(PasswordOptions), nameof(PasswordOptions.MinSymbols))] = "MinSymbols",
            [(typeof(PasswordOptions), nameof(PasswordOptions.PreferredHashAlgorithm))] = "PreferredHashAlgorithm",
            [(typeof(PasswordOptions), nameof(PasswordOptions.HistoryCount))] = "HistoryCount",
            [(typeof(PasswordOptions), nameof(PasswordOptions.MaxAgeDays))] = "MaxAgeDays",

            [(typeof(PasskeyOptions), nameof(PasskeyOptions.RelyingPartyName))] = "RelyingPartyNameSet",
            [(typeof(PasskeyOptions), nameof(PasskeyOptions.ServerDomain))] = "ServerDomainSet",
            [(typeof(PasskeyOptions), nameof(PasskeyOptions.AllowedOrigins))] = "AllowedOrigins",
            [(typeof(PasskeyOptions), nameof(PasskeyOptions.UserVerificationRequirement))] = "UserVerificationRequirement",
            [(typeof(PasskeyOptions), nameof(PasskeyOptions.AttestationConveyancePreference))] = "AttestationConveyancePreference",
            [(typeof(PasskeyOptions), nameof(PasskeyOptions.AuthenticatorAttachment))] = "AuthenticatorAttachment",
            [(typeof(PasskeyOptions), nameof(PasskeyOptions.ResidentKeyRequirement))] = "ResidentKeyRequirement",
            [(typeof(PasskeyOptions), nameof(PasskeyOptions.SupportedAlgorithms))] = "SupportedAlgorithms",
            [(typeof(PasskeyOptions), nameof(PasskeyOptions.ChallengeSize))] = "ChallengeSize",
            [(typeof(PasskeyOptions), nameof(PasskeyOptions.ChallengeTimeout))] = "ChallengeTimeout",

            [(typeof(StorageOptions), nameof(StorageOptions.ProtectKeys))] = "ProtectKeys",

            [(typeof(RecoveryCodeOptions), nameof(RecoveryCodeOptions.Enabled))] = "Enabled",
            [(typeof(RecoveryCodeOptions), nameof(RecoveryCodeOptions.Count))] = "Count",

            [(typeof(AuthenticationThrottlingOptions), nameof(AuthenticationThrottlingOptions.MaxFailedAttempts))] = "MaxFailedAttempts",
            [(typeof(AuthenticationThrottlingOptions), nameof(AuthenticationThrottlingOptions.FailureWindow))] = "FailureWindow",
            [(typeof(AuthenticationThrottlingOptions), nameof(AuthenticationThrottlingOptions.ThrottleDuration))] = "ThrottleDuration",
            [(typeof(AuthenticationThrottlingOptions), nameof(AuthenticationThrottlingOptions.MaxAttemptsPerWindow))] = "MaxAttemptsPerWindow",
            [(typeof(AuthenticationThrottlingOptions), nameof(AuthenticationThrottlingOptions.VelocityWindow))] = "VelocityWindow",
            [(typeof(AuthenticationThrottlingOptions), nameof(AuthenticationThrottlingOptions.VelocityThrottleDuration))] = "VelocityThrottleDuration",
            [(typeof(AuthenticationThrottlingOptions), nameof(AuthenticationThrottlingOptions.EscalatingThrottleDurations))] = "EscalatingThrottleDurations",

            [(typeof(ScimOptions), nameof(ScimOptions.ChangePassword))] = "ChangePassword",
            [(typeof(ScimOptions), nameof(ScimOptions.MaxResults))] = "MaxResults",
            [(typeof(ScimOptions), nameof(ScimOptions.CursorTimeout))] = "CursorTimeout",
            [(typeof(ScimOptions), nameof(ScimOptions.MaxGroupMembersInResponse))] = "MaxGroupMembersInResponse",
            [(typeof(ScimOptions), nameof(ScimOptions.MaxBulkOperations))] = "MaxBulkOperations",
            [(typeof(ScimOptions), nameof(ScimOptions.MaxBulkPayloadSize))] = "MaxBulkPayloadSize",

            [(typeof(ScimEndpointOptions), nameof(ScimEndpointOptions.Route))] = "Route",
            [(typeof(ScimEndpointOptions), nameof(ScimEndpointOptions.GroupsRoute))] = "GroupsRoute",
            [(typeof(ScimEndpointOptions), nameof(ScimEndpointOptions.MetadataRoute))] = "MetadataRoute",
            [(typeof(ScimEndpointOptions), nameof(ScimEndpointOptions.BulkRoute))] = "BulkRoute",
        };

    // (declaring type, property name) -> why it is never written to the diagnostic summary.
    private static readonly IReadOnlyDictionary<(Type Type, string Property), string> LeftOutProperties =
        new Dictionary<(Type, string), string>();

    [Fact]
    public void Every_user_authentication_option_is_reported_or_explicitly_left_out() =>
        AssertAllCovered(typeof(UserAuthenticationOptions));

    [Fact]
    public void Every_scim_option_is_reported_or_explicitly_left_out()
    {
        AssertAllCovered(typeof(ScimOptions));
        AssertAllCovered(typeof(ScimEndpointOptions));
    }

    private static void AssertAllCovered(Type root)
    {
        var uncovered = WalkLeafProperties(root)
            .Where(leaf => !ReportedProperties.ContainsKey((leaf.Type, leaf.Property.Name))
                           && !LeftOutProperties.ContainsKey((leaf.Type, leaf.Property.Name)))
            .Select(leaf => $"{leaf.Type.Name}.{leaf.Property.Name}")
            .ToList();

        uncovered.ShouldBeEmpty();
    }

    private static IEnumerable<(Type Type, PropertyInfo Property)> WalkLeafProperties(Type type)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (ContainerTypes.Contains(property.PropertyType))
            {
                foreach (var nested in WalkLeafProperties(property.PropertyType))
                {
                    yield return nested;
                }
            }
            else
            {
                yield return (type, property);
            }
        }
    }
}
