// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text.Json;
using Duende.Private.Licencing.V2;

namespace Duende.IdentityServer.Licensing.V2.Diagnostics.DiagnosticEntries;

internal class LicenseUsageDiagnosticEntry(LicenseUsageTracker licenseUsageTracker) : IDiagnosticEntry
{
    public Task WriteAsync(DiagnosticContext context, Utf8JsonWriter writer)
    {
        writer.WriteStartObject("LicenseUsageSummary");

        var licenseUsageSummary = licenseUsageTracker.GetSummary();

        writer.WriteNumber("ClientsUsedCount", licenseUsageSummary.ClientsUsed.Count);

        writer.WriteStartArray("IssuersUsed");
        foreach (var issuer in licenseUsageSummary.IssuersUsed)
        {
            writer.WriteStringValue(issuer);
        }
        writer.WriteEndArray();

        writer.WriteStartArray("FeaturesUsed");
        foreach (var feature in licenseUsageSummary.FeaturesUsed)
        {
            writer.WriteStringValue(feature);
        }
        writer.WriteEndArray();

        writer.WriteStartArray("FeatureSkusUsed");
        foreach (var skuId in licenseUsageTracker.FeatureSkusUsed.Where(s => Skus.Get(s) is not null).OrderBy(s => s, StringComparer.Ordinal))
        {
            writer.WriteStringValue(skuId);
        }
        writer.WriteEndArray();

        writer.WriteStartArray("EntitledSkus");
        foreach (var sku in licenseUsageSummary.EntitledSkus)
        {
            writer.WriteStringValue(sku);
        }
        writer.WriteEndArray();

        writer.WriteStartArray("EntitledSkuIds");
        foreach (var skuId in licenseUsageTracker.EntitledSkuIds.Where(s => Skus.Get(s) is not null))
        {
            writer.WriteStringValue(skuId);
        }
        writer.WriteEndArray();

        writer.WriteEndObject();

        return Task.CompletedTask;
    }
}
