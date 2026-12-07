// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.UserManagement.Authentication.Passwords;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Duende.UserManagement.Scim.Internal;

/// <summary>
/// Resolves SCIM capabilities by merging explicit option overrides with
/// auto-detection from DI service registrations.
/// </summary>
internal sealed class ScimCapabilityResolver
{
    private readonly IServiceProvider _services;
    private readonly ScimOptions _options;

    public ScimCapabilityResolver(IServiceProvider services, IOptions<ScimOptions> options)
    {
        _services = services;
        _options = options.Value;
    }

    /// <summary>Whether the SCIM changePassword capability is supported.</summary>
    public bool ChangePasswordSupported =>
        Resolve(_options.ChangePassword, () => _services.GetService<IPasswordAuthenticator>() is not null);

    /// <summary>
    /// The capability auto-detection rule shared with <see cref="Duende.IdentityServer.Licensing.V2.Diagnostics.DiagnosticEntries.UserManagementDiagnosticEntry"/>:
    /// an explicit option value always wins; otherwise the capability is on exactly when the relevant
    /// admin service is registered. <paramref name="autoDetect"/> is only invoked when <paramref name="explicitValue"/> is null.
    /// </summary>
    internal static bool Resolve(bool? explicitValue, Func<bool> autoDetect) => explicitValue ?? autoDetect();

    /// <summary>Maximum number of resources returned in a single list response.</summary>
    public int MaxResults => _options.MaxResults;

    /// <summary>Maximum page size used by both pagination methods.</summary>
    public int MaxPageSize => Math.Min(_options.MaxResults, 200);

    /// <summary>Default page size used by both pagination methods.</summary>
    public int DefaultPageSize => Math.Min(20, MaxPageSize);

    /// <summary>Cursor lifetime in whole seconds for discovery metadata.</summary>
    public int CursorTimeoutSeconds => GetCursorTimeoutSeconds(_options.CursorTimeout);

    internal static int GetCursorTimeoutSeconds(TimeSpan timeout) => (int)Math.Ceiling(timeout.TotalSeconds);

    /// <summary>Maximum number of operations allowed in a single bulk request.</summary>
    public int MaxBulkOperations => _options.MaxBulkOperations;

    /// <summary>Maximum payload size in bytes for a single bulk request.</summary>
    public int MaxBulkPayloadSize => _options.MaxBulkPayloadSize;
}
