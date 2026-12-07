// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.Licensing.V2.Diagnostics.DiagnosticEntries;

namespace IdentityServer8.UnitTests.Diagnostics;

/// <summary>
/// Classifies every public interface in <c>Duende.UserManagement*</c> namespaces as either reported by
/// <c>UserManagementDiagnosticEntry</c> (in its <c>Registered</c> or <c>CustomImplementations</c> sections) or
/// explicitly left out on purpose, with a reason. An interface counts as an extension point (reported in
/// CustomImplementations) only if IdentityServer's own code calls it, so that a host's replacement changes
/// product behavior; interfaces only host code calls are host-facing APIs and are left out. Mirrors
/// <c>RegisteredImplementationsDiagnosticEntryTests.Should_Track_All_Public_Interfaces</c> but for the
/// User Management surface, so a new interface cannot slip past both the entry and this test unnoticed.
/// </summary>
public sealed class UserManagementInterfaceClassificationTests
{
    // Reported under UserManagementDiagnosticEntry.Registered (nameof(IPasswordValidator) etc.) or
    // .CustomImplementations ("IProfileService" etc., matched here by interface type for the UserManagement
    // ones). Kept as literal type list, not reflection over the entry, because the entry does not expose its
    // reported-interface set for test introspection (nor should it, to avoid new public/internal surface for
    // this alone); reasons are in UserManagementDiagnosticEntry.cs next to each WriteCustomImplementation /
    // WriteAllRegistrations call.
    private static readonly IReadOnlyCollection<Type> Reported =
    [
        typeof(Duende.UserManagement.Authentication.Passwords.IPasswordValidator),
        typeof(Duende.UserManagement.Authentication.Passwords.IPasswordHashAlgorithm),
        typeof(Duende.UserManagement.Authentication.Passkeys.IAttestationTrustPolicy),
        typeof(Duende.UserManagement.Authentication.Passkeys.ISignatureVerifier),
        typeof(Duende.UserManagement.Authentication.Passkeys.IAttestationFormatValidator),
        typeof(Duende.UserManagement.Authentication.Passkeys.IPasskeySignInHandler),
        typeof(Duende.UserManagement.Authentication.IAuthenticationAttemptPolicy),
        typeof(Duende.UserManagement.Authentication.Otp.IOtpDispatcher),
        typeof(Duende.UserManagement.IUserAdmin),
        typeof(Duende.UserManagement.IUserSelfService),
        typeof(Duende.UserManagement.Import.IUserImportConflictResolver),
        typeof(Duende.UserManagement.Scim.IScimSchemaMapper),
        typeof(Duende.UserManagement.Authentication.Passkeys.ISecondFactorPasskeyAuthenticationResolver),
        typeof(Duende.UserManagement.Authentication.Passkeys.IPasskeyCeremonies),
        typeof(Duende.UserManagement.Authentication.Otp.IEmailContentFactory),
    ];

    // Public Duende.UserManagement* interfaces that are not extension points reported in the diagnostic
    // summary, with the reason each is left out.
    private static readonly IReadOnlyDictionary<Type, string> LeftOut = new Dictionary<Type, string>
    {
        [typeof(Duende.UserManagement.ISubjectId)] = "a value type marker for subject ids, not a replaceable service",
        [typeof(Duende.UserManagement.IUserManagementBuilder)] = "a host-side configuration builder, not a runtime service",
        [typeof(Duende.UserManagement.Authentication.External.IExternalAuthenticator)] = "host-facing API: nothing in IdentityServer calls it, only the host's own sign-in pages/callback, so replacing it changes no product behavior; it also enforces the external IdP linking license check",
        [typeof(Duende.UserManagement.Membership.IMembershipAdmin)] = "orchestrates role and group assignment for memberships (direct and transitive role lookups, group membership) over the role, group and membership repositories; hosts customize storage, not this service",
        [typeof(Duende.UserManagement.Membership.IGroupAdmin)] = "orchestrates group CRUD and querying over the group repository; hosts customize storage, not this service",
        [typeof(Duende.UserManagement.Membership.IRoleAdmin)] = "orchestrates role CRUD and querying over the role repository; hosts customize storage, not this service",
        [typeof(Duende.UserManagement.Authentication.IUserAuthenticatorsSelfService)] = "a self-service facade over core services, not an extension point",
        [typeof(Duende.UserManagement.Authentication.IUserAuthenticationBuilder)] = "a host-side configuration builder, not a runtime service",
        [typeof(Duende.UserManagement.Authentication.IUserAuthenticatorsAdmin)] = "an admin facade over core services, not an extension point",
        [typeof(Duende.UserManagement.Authentication.Otp.IOtpSender)] = "core OTP send orchestration, not a replaceable extension point (its dispatchers are what's reported)",
        [typeof(Duende.UserManagement.Authentication.Passwords.IPasswordAuthenticator)] = "used only to auto-detect the SCIM ChangePassword capability; the capability, not this service, is reported",
        [typeof(Duende.UserManagement.Import.IUserImporter)] = "orchestrates bulk user import, writing each record's profile, authenticators and membership via the respective repositories and delegating conflict handling to IUserImportConflictResolver; hosts customize storage and conflict resolution, not this service",
        [typeof(Duende.UserManagement.Profiles.IUserProfileSelfService)] = "a self-service facade over core services, not an extension point",
        [typeof(Duende.UserManagement.Profiles.IUserProfileAdmin)] = "orchestrates user profile creation, retrieval and querying over the profile repository; hosts customize storage, not this service",
        [typeof(Duende.UserManagement.Authentication.Otp.IOtpAuthenticator)] = "host-facing API: nothing in IdentityServer calls it, only the host's own sign-in pages/callback, so replacing it changes no product behavior",
        [typeof(Duende.UserManagement.Authentication.Totp.ITotpAuthenticator)] = "host-facing API: nothing in IdentityServer calls it, only the host's own sign-in pages/callback, so replacing it changes no product behavior",
        [typeof(Duende.UserManagement.Authentication.RecoveryCodes.IRecoveryCodeAuthenticator)] = "host-facing API: nothing in IdentityServer calls it, only the host's own sign-in pages/callback, so replacing it changes no product behavior",
    };

    [Fact]
    public void Every_public_user_management_interface_is_reported_or_explicitly_left_out()
    {
        var interfaces = typeof(UserManagementDiagnosticEntry).Assembly.GetExportedTypes()
            .Where(type => type.IsInterface && type.IsPublic && type.Namespace != null
                           && type.Namespace.StartsWith("Duende.UserManagement", StringComparison.Ordinal))
            .Distinct()
            .ToList();

        var uncovered = interfaces.Where(i => !Reported.Contains(i) && !LeftOut.ContainsKey(i)).ToList();
        uncovered.ShouldBeEmpty();

        var doubleCounted = Reported.Where(LeftOut.ContainsKey).ToList();
        doubleCounted.ShouldBeEmpty();
    }
}
