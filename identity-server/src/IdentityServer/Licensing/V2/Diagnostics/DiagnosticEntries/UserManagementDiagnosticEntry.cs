// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.UserManagement;
using Duende.Private.Licencing.V2;
using Duende.UserManagement;
using Duende.UserManagement.Authentication;
using Duende.UserManagement.Authentication.Internal;
using Duende.UserManagement.Authentication.Internal.Passkeys;
using Duende.UserManagement.Authentication.Otp;
using Duende.UserManagement.Authentication.Otp.Internal;
using Duende.UserManagement.Authentication.Passkeys;
using Duende.UserManagement.Authentication.Passkeys.Internal;
using Duende.UserManagement.Authentication.Passwords;
using Duende.UserManagement.Import;
using Duende.UserManagement.Import.Internal;
using Duende.UserManagement.Internal;
using Duende.UserManagement.Scim;
using Duende.UserManagement.Scim.Internal;
using Microsoft.Extensions.Options;

namespace Duende.IdentityServer.Licensing.V2.Diagnostics.DiagnosticEntries;

/// <summary>
/// Writes the <c>UserManagement</c> section of the diagnostic summary: the licensed User Management features
/// used, the last known user count, the effective authentication/SCIM configuration (explicit fields only,
/// never option objects wholesale), and non-default implementations of User Management's replaceable services.
/// Never reports user names, e-mails, profile values, SMTP OTP dispatcher settings or SCIM OAuth settings.
/// </summary>
internal class UserManagementDiagnosticEntry(
    LicenseUsageTracker licenseUsageTracker,
    ServiceRegistrationInspector serviceRegistrationInspector,
    IOptions<UserAuthenticationOptions> authenticationOptions,
    IOptions<ScimOptions> scimOptions,
    IOptions<ScimEndpointOptions> scimEndpointOptions) : IDiagnosticEntry
{
    // SKU ids reported under UserManagement, in stable (SKU id) order. Excludes UM_001 (quantized user
    // count, reported separately as UserCount), UM_009/014/015/016 (no caller yet), and every
    // IdentityServer/Spaces SKU. See UserManagementSkuClassificationTests for the full UM-* id coverage.
    internal static readonly IReadOnlyList<string> ReportableSkuIds =
    [
        SkuIds.UM_002,
        SkuIds.UM_003,
        SkuIds.UM_004,
        SkuIds.UM_005,
        SkuIds.UM_006,
        SkuIds.UM_007,
        SkuIds.UM_008,
        SkuIds.UM_010,
        SkuIds.UM_011,
        SkuIds.UM_012,
        SkuIds.UM_013,
        SkuIds.PLT_013,
    ];

    // UM-* SKU ids that are intentionally not reported under UserManagement: UM_001 is the quantized user
    // count, reported separately as UserCount; UM_009/014/015/016 have no caller yet (see
    // UserManagementLicenseValidator).
    internal static readonly IReadOnlyList<string> ExcludedUmSkuIds =
    [
        SkuIds.UM_001,
        SkuIds.UM_009,
        SkuIds.UM_014,
        SkuIds.UM_015,
        SkuIds.UM_016,
    ];

    private static readonly IReadOnlyCollection<Type> DefaultProfileServices =
        [typeof(DefaultProfileService), typeof(UserManagementProfileService)];

    private static readonly IReadOnlyCollection<Type> DefaultPasskeySignInHandlers =
    [
        typeof(IdentityServerPasskeySignInHandler), typeof(DefaultPasskeySignInHandler)
    ];

    private static readonly IReadOnlyCollection<Type> DefaultAuthenticationAttemptPolicies =
        [typeof(DefaultAuthenticationAttemptPolicy)];

    private static readonly IReadOnlyCollection<Type> DefaultOtpDispatchers = BuiltInOtpDispatchers.Types;

    private static readonly IReadOnlyCollection<Type> DefaultUserAdmins = [typeof(UserAdmin)];

    private static readonly IReadOnlyCollection<Type> DefaultUserSelfServices = [typeof(UserSelfService)];

    private static readonly IReadOnlyCollection<Type> DefaultUserImportConflictResolvers =
        [typeof(DefaultUserImportConflictResolver)];

    private static readonly IReadOnlyCollection<Type> DefaultScimSchemaMappers = [typeof(DefaultScimSchemaMapper)];

    // ISecondFactorPasskeyAuthenticationResolver has no built-in default: any registration is custom.
    private static readonly IReadOnlyCollection<Type> DefaultSecondFactorPasskeyAuthenticationResolvers = [];

    private static readonly IReadOnlyCollection<Type> DefaultSchemaStores =
        [typeof(InMemorySchemaStore), typeof(Duende.IdentityServer.DataExtensions.Internal.StorageSchemaStore)];

    private static readonly IReadOnlyCollection<Type> DefaultPasskeyCeremonies = [typeof(PasskeyCeremonies)];

    // IEmailContentFactory is only registered when UseSmtpOtpDispatcher turns on SMTP dispatching, which also
    // registers the built-in EmailContentFactory; a host that does so without replacing it is still a default
    // host and reports nothing. A host that never calls UseSmtpOtpDispatcher has no registration at all
    // (GetEffective returns null, so nothing is reported regardless of this list).
    private static readonly IReadOnlyCollection<Type> DefaultEmailContentFactories = [typeof(EmailContentFactory)];

    public Task WriteAsync(DiagnosticContext context, Utf8JsonWriter writer)
    {
        writer.WriteStartObject("UserManagement");

        WriteFeaturesUsed(writer);
        WriteUserCount(writer);
        WriteConfiguration(writer);
        WriteCustomImplementations(writer);

        writer.WriteEndObject();

        return Task.CompletedTask;
    }

    private void WriteFeaturesUsed(Utf8JsonWriter writer)
    {
        writer.WriteStartArray("FeaturesUsed");

        foreach (var skuId in ReportableSkuIds)
        {
            if (!licenseUsageTracker.FeatureSkusUsed.Contains(skuId))
            {
                continue;
            }

            writer.WriteStartObject();
            writer.WriteString("Sku", skuId);
            writer.WriteString("Name", Skus.Get(skuId)?.Name);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private void WriteUserCount(Utf8JsonWriter writer)
    {
        writer.WriteStartObject("UserCount");

        if (licenseUsageTracker.UserCount is { } count)
        {
            writer.WriteNumber("Count", count.Count);
            writer.WriteString("CountedAt", count.CountedAt);
        }
        else
        {
            writer.WriteNull("Count");
            writer.WriteNull("CountedAt");
        }

        writer.WriteEndObject();
    }

    private void WriteConfiguration(Utf8JsonWriter writer)
    {
        writer.WriteStartObject("Configuration");

        WriteAuthentication(writer, authenticationOptions.Value);
        WriteOtpDispatcher(writer);
        WriteRegistered(writer);
        WriteScim(writer);

        writer.WriteEndObject();
    }

    private static void WriteAuthentication(Utf8JsonWriter writer, UserAuthenticationOptions options)
    {
        writer.WriteStartObject("Authentication");

        writer.WriteStartObject("Passwords");
        writer.WriteNumber("MinLength", options.Passwords.MinLength);
        writer.WriteNumber("MaxLength", options.Passwords.MaxLength);
        writer.WriteNumber("MinLower", options.Passwords.MinLower);
        writer.WriteNumber("MinUpper", options.Passwords.MinUpper);
        writer.WriteNumber("MinDigits", options.Passwords.MinDigits);
        writer.WriteNumber("MinSymbols", options.Passwords.MinSymbols);
        writer.WriteString("PreferredHashAlgorithm", options.Passwords.PreferredHashAlgorithm);
        writer.WriteNumber("HistoryCount", options.Passwords.HistoryCount);
        if (options.Passwords.MaxAgeDays is { } maxAgeDays)
        {
            writer.WriteNumber("MaxAgeDays", maxAgeDays);
        }
        else
        {
            writer.WriteNull("MaxAgeDays");
        }
        writer.WriteEndObject();

        writer.WriteStartObject("Passkeys");
        writer.WriteBoolean("RelyingPartyNameSet", !string.IsNullOrWhiteSpace(options.Passkeys.RelyingPartyName));
        writer.WriteBoolean("ServerDomainSet", !string.IsNullOrWhiteSpace(options.Passkeys.ServerDomain));
        writer.WriteStartArray("AllowedOrigins");
        foreach (var origin in options.Passkeys.AllowedOrigins ?? [])
        {
            if (TryGetSchemeHostPort(origin, out var normalized))
            {
                writer.WriteStringValue(normalized);
            }
        }
        writer.WriteEndArray();
        writer.WriteString("UserVerificationRequirement", options.Passkeys.UserVerificationRequirement);
        writer.WriteString("AttestationConveyancePreference", options.Passkeys.AttestationConveyancePreference);
        writer.WriteString("AuthenticatorAttachment", options.Passkeys.AuthenticatorAttachment);
        writer.WriteString("ResidentKeyRequirement", options.Passkeys.ResidentKeyRequirement);
        writer.WriteStartArray("SupportedAlgorithms");
        foreach (var algorithm in options.Passkeys.SupportedAlgorithms)
        {
            writer.WriteNumberValue(algorithm);
        }
        writer.WriteEndArray();
        writer.WriteNumber("ChallengeSize", options.Passkeys.ChallengeSize);
        writer.WriteString("ChallengeTimeout", options.Passkeys.ChallengeTimeout.ToString());
        writer.WriteEndObject();

        writer.WriteStartObject("Totp");
        writer.WriteBoolean("ProtectKeys", options.Totp.Storage.ProtectKeys);
        writer.WriteEndObject();

        writer.WriteStartObject("RecoveryCodes");
        writer.WriteBoolean("Enabled", options.RecoveryCodes.Enabled);
        writer.WriteNumber("Count", options.RecoveryCodes.Count);
        writer.WriteEndObject();

        writer.WriteStartObject("Throttling");
        writer.WriteNumber("MaxFailedAttempts", options.Throttling.MaxFailedAttempts);
        writer.WriteString("FailureWindow", options.Throttling.FailureWindow.ToString());
        writer.WriteString("ThrottleDuration", options.Throttling.ThrottleDuration.ToString());
        writer.WriteNumber("MaxAttemptsPerWindow", options.Throttling.MaxAttemptsPerWindow);
        writer.WriteString("VelocityWindow", options.Throttling.VelocityWindow.ToString());
        writer.WriteString("VelocityThrottleDuration", options.Throttling.VelocityThrottleDuration.ToString());
        if (options.Throttling.EscalatingThrottleDurations is { } durations)
        {
            writer.WriteStartArray("EscalatingThrottleDurations");
            foreach (var duration in durations)
            {
                writer.WriteStringValue(duration.ToString());
            }
            writer.WriteEndArray();
        }
        else
        {
            writer.WriteNull("EscalatingThrottleDurations");
        }
        writer.WriteEndObject();

        writer.WriteEndObject();
    }

    // Writes only scheme://host[:port], dropping user-info, path, query and fragment (which could carry
    // tokens or other sensitive values a host accidentally put in an allowed origin). Unparsable origins
    // are skipped rather than written raw.
    private static bool TryGetSchemeHostPort(string origin, out string normalized)
    {
        if (Uri.TryCreate(origin, UriKind.Absolute, out var uri))
        {
            normalized = uri.IsDefaultPort
                ? $"{uri.Scheme}://{uri.Host}"
                : $"{uri.Scheme}://{uri.Host}:{uri.Port}";
            return true;
        }

        normalized = "";
        return false;
    }

    private void WriteOtpDispatcher(Utf8JsonWriter writer)
    {
        var registrations = serviceRegistrationInspector.GetAll(typeof(IOtpDispatcher));

        writer.WriteStartObject("OtpDispatcher");

        writer.WriteStartArray("Dispatchers");
        foreach (var registered in registrations)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("Type");
            ServiceRegistrationInspector.WriteType(writer, registered.ImplementationType);
            writer.WriteBoolean("BuiltIn", IsBuiltInOtpDispatcher(registered));
            writer.WriteEndObject();
        }
        writer.WriteEndArray();

        // Multiple dispatchers can be active together (OtpSender picks, per address, the last one whose
        // CanDispatch(address) is true), so this is true only when every registered dispatcher only logs.
        var logsCodesOnly = registrations.Count > 0 &&
            registrations.All(r => !r.IsFactory && r.ImplementationType == typeof(LogOtpDispatcher));
        writer.WriteBoolean("LogsCodesOnly", logsCodesOnly);

        writer.WriteEndObject();
    }

    private static bool IsBuiltInOtpDispatcher(ServiceRegistrationInspector.RegisteredService registered) =>
        !registered.IsFactory && registered.ImplementationType is not null &&
        DefaultOtpDispatchers.Contains(registered.ImplementationType);

    private void WriteRegistered(Utf8JsonWriter writer)
    {
        writer.WriteStartObject("Registered");

        WriteAllRegistrations(writer, nameof(IPasswordValidator), typeof(IPasswordValidator));
        WriteAllRegistrations(writer, nameof(IPasswordHashAlgorithm), typeof(IPasswordHashAlgorithm));
        WriteAllRegistrations(writer, nameof(IAttestationTrustPolicy), typeof(IAttestationTrustPolicy));
        WriteSignatureVerifiers(writer);
        WriteAllRegistrations(writer, nameof(IAttestationFormatValidator), typeof(IAttestationFormatValidator));

        writer.WriteEndObject();
    }

    private void WriteAllRegistrations(Utf8JsonWriter writer, string propertyName, Type serviceType)
    {
        writer.WriteStartArray(propertyName);

        foreach (var registered in serviceRegistrationInspector.GetAll(serviceType))
        {
            ServiceRegistrationInspector.WriteType(writer, registered.ImplementationType);
        }

        writer.WriteEndArray();
    }

    // The built-in ISignatureVerifier instances are not registered one by one as ISignatureVerifier; they
    // live inside a single BuiltInSignatureVerifiers instance (see UserAuthenticationModule), read here from
    // the descriptor's ImplementationInstance without resolving services. Directly registered
    // ISignatureVerifier services (application-added) are listed alongside them.
    private void WriteSignatureVerifiers(Utf8JsonWriter writer)
    {
        writer.WriteStartArray(nameof(ISignatureVerifier));

        var builtIn = serviceRegistrationInspector.GetInstance<BuiltInSignatureVerifiers>(typeof(BuiltInSignatureVerifiers));
        if (builtIn is not null)
        {
            foreach (var verifier in builtIn.Verifiers)
            {
                ServiceRegistrationInspector.WriteType(writer, verifier.GetType());
            }
        }

        foreach (var registered in serviceRegistrationInspector.GetAll(typeof(ISignatureVerifier)))
        {
            ServiceRegistrationInspector.WriteType(writer, registered.ImplementationType);
        }

        writer.WriteEndArray();
    }

    private void WriteScim(Utf8JsonWriter writer)
    {
        var enabled = serviceRegistrationInspector.GetAll(typeof(ScimEnabledMarker)).Count > 0;

        writer.WriteStartObject("Scim");
        writer.WriteBoolean("Enabled", enabled);

        if (enabled)
        {
            var scim = scimOptions.Value;
            // Effective capability replicates ScimCapabilityResolver's auto-detection (explicit option value,
            // falling back to whether the relevant admin service is registered) via descriptor inspection only,
            // so resolving no scoped services is needed here.
            writer.WriteBoolean("ChangePassword", ScimCapabilityResolver.Resolve(scim.ChangePassword, () => serviceRegistrationInspector.GetAll(typeof(IPasswordAuthenticator)).Count > 0));
            writer.WriteNumber("MaxResults", scim.MaxResults);
            writer.WriteString("CursorTimeout", scim.CursorTimeout.ToString());
            writer.WriteNumber("MaxGroupMembersInResponse", scim.MaxGroupMembersInResponse);
            writer.WriteNumber("MaxBulkOperations", scim.MaxBulkOperations);
            writer.WriteNumber("MaxBulkPayloadSize", scim.MaxBulkPayloadSize);

            var endpoints = scimEndpointOptions.Value;
            writer.WriteString("Route", endpoints.Route);
            writer.WriteString("GroupsRoute", endpoints.GroupsRoute);
            writer.WriteString("MetadataRoute", endpoints.MetadataRoute);
            writer.WriteString("BulkRoute", endpoints.BulkRoute);
        }

        writer.WriteEndObject();
    }

    private void WriteCustomImplementations(Utf8JsonWriter writer)
    {
        writer.WriteStartArray("CustomImplementations");

        WriteCustomImplementation(writer, "IProfileService", typeof(IProfileService), DefaultProfileServices);
        WriteCustomImplementation(writer, "IPasskeySignInHandler", typeof(IPasskeySignInHandler), DefaultPasskeySignInHandlers);
        WriteCustomImplementation(writer, "IAuthenticationAttemptPolicy", typeof(IAuthenticationAttemptPolicy), DefaultAuthenticationAttemptPolicies);
        WriteCustomOtpDispatchers(writer);
        WriteCustomImplementation(writer, "IUserAdmin", typeof(IUserAdmin), DefaultUserAdmins);
        WriteCustomImplementation(writer, "IUserSelfService", typeof(IUserSelfService), DefaultUserSelfServices);
        WriteCustomImplementation(writer, "IUserImportConflictResolver", typeof(IUserImportConflictResolver), DefaultUserImportConflictResolvers);
        WriteCustomImplementation(writer, "IScimSchemaMapper", typeof(IScimSchemaMapper), DefaultScimSchemaMappers);
        WriteCustomImplementation(writer, "ISecondFactorPasskeyAuthenticationResolver", typeof(ISecondFactorPasskeyAuthenticationResolver), DefaultSecondFactorPasskeyAuthenticationResolvers);
        WriteCustomImplementation(writer, "ISchemaStore", typeof(ISchemaStore), DefaultSchemaStores);
        WriteCustomImplementation(writer, "IPasskeyCeremonies", typeof(IPasskeyCeremonies), DefaultPasskeyCeremonies);
        WriteCustomImplementation(writer, "IEmailContentFactory", typeof(IEmailContentFactory), DefaultEmailContentFactories);

        writer.WriteEndArray();
    }

    // Reports every non-built-in IOtpDispatcher registration, not only the effective one: unlike other
    // replaceable services, multiple dispatchers stay active together (see WriteOtpDispatcher).
    private void WriteCustomOtpDispatchers(Utf8JsonWriter writer)
    {
        foreach (var registered in serviceRegistrationInspector.GetAll(typeof(IOtpDispatcher)))
        {
            if (IsBuiltInOtpDispatcher(registered))
            {
                continue;
            }

            writer.WriteStartObject();
            writer.WriteString("Service", "IOtpDispatcher");
            writer.WritePropertyName("Implementation");
            ServiceRegistrationInspector.WriteType(writer, registered.ImplementationType);
            writer.WriteEndObject();
        }
    }

    private void WriteCustomImplementation(Utf8JsonWriter writer, string serviceName, Type serviceType, IReadOnlyCollection<Type> defaults)
    {
        var effective = serviceRegistrationInspector.GetEffective(serviceType, defaults);

        if (effective is not { IsCustom: true })
        {
            return;
        }

        writer.WriteStartObject();
        writer.WriteString("Service", serviceName);
        writer.WritePropertyName("Implementation");
        ServiceRegistrationInspector.WriteType(writer, effective.ImplementationType);
        writer.WriteEndObject();
    }
}
