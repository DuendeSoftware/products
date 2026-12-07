// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Authentication.Otp.Internal;

/// <summary>
/// The <see cref="IOtpDispatcher"/> implementations that ship with User Management (registered by
/// <c>UserAuthenticationModule</c> and <c>UseSmtpOtpDispatcher</c>), shared by anything that needs to tell a
/// built-in dispatcher apart from a host-supplied one, such as
/// <see cref="Duende.IdentityServer.Licensing.V2.Diagnostics.DiagnosticEntries.UserManagementDiagnosticEntry"/>.
/// </summary>
internal static class BuiltInOtpDispatchers
{
    public static readonly IReadOnlyCollection<Type> Types = [typeof(LogOtpDispatcher), typeof(SmtpOtpDispatcher)];
}
