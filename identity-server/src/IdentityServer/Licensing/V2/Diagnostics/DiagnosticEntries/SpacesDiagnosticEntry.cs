// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Text.Json;
using Duende.Private.Licencing.V2;
using Duende.Spaces;
using Duende.Spaces.Internal;
using Microsoft.Extensions.Options;

namespace Duende.IdentityServer.Licensing.V2.Diagnostics.DiagnosticEntries;

/// <summary>
/// Writes the <c>Spaces</c> section of the diagnostic summary: whether Spaces is used, the last known
/// active space count, the effective <see cref="SpacesOptions"/>, and a non-default <see cref="ISpaceStore"/>
/// implementation if one is registered. Never reports space names or ids. <see cref="ISpaceStore"/> is the
/// only Spaces interface that is an extension point; see <c>SpacesInterfaceClassificationTests</c> for which
/// others are intentionally left out and why.
/// </summary>
internal class SpacesDiagnosticEntry(
    LicenseUsageTracker licenseUsageTracker,
    ServiceRegistrationInspector serviceRegistrationInspector,
    IOptions<SpacesOptions> options) : IDiagnosticEntry
{
    private static readonly IReadOnlyCollection<Type> DefaultSpaceStores = [typeof(SpaceStore)];

    public Task WriteAsync(DiagnosticContext context, Utf8JsonWriter writer)
    {
        writer.WriteStartObject("Spaces");

        var used = licenseUsageTracker.FeatureSkusUsed.Contains(SkuIds.PLT_024);
        writer.WriteBoolean("Used", used);

        if (used)
        {
            writer.WriteStartObject("Feature");
            writer.WriteString("Sku", SkuIds.PLT_024);
            writer.WriteString("Name", Skus.Get(SkuIds.PLT_024)?.Name);
            writer.WriteEndObject();
        }

        var activeSpaceCount = licenseUsageTracker.ActiveSpaceCount;
        writer.WriteStartObject("ActiveSpaceCount");
        if (activeSpaceCount is { } count)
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

        WriteOptions(writer, options.Value);
        WriteCustomSpaceStore(writer);

        writer.WriteEndObject();

        return Task.CompletedTask;
    }

    private static void WriteOptions(Utf8JsonWriter writer, SpacesOptions spacesOptions)
    {
        writer.WriteStartObject("Options");
        writer.WriteString("SpacePathPrefix", spacesOptions.SpacePathPrefix?.ToString());
        writer.WriteString("LocalCacheExpiration", spacesOptions.LocalCacheExpiration.ToString());
        writer.WriteString("Expiration", spacesOptions.Expiration.ToString());
        writer.WriteBoolean("FallbackToDefault", spacesOptions.FallbackToDefault);
        writer.WriteBoolean("PartitionDataProtection", spacesOptions.PartitionDataProtection);
        writer.WriteBoolean("AllowSharedIssuerUri", spacesOptions.AllowSharedIssuerUri);
        writer.WriteEndObject();
    }

    private void WriteCustomSpaceStore(Utf8JsonWriter writer)
    {
        var effective = serviceRegistrationInspector.GetEffective(typeof(ISpaceStore), DefaultSpaceStores);

        writer.WritePropertyName("CustomSpaceStore");
        if (effective is { IsCustom: true })
        {
            ServiceRegistrationInspector.WriteType(writer, effective.ImplementationType);
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}
