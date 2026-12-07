// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Reflection;

namespace Duende.Spaces;

/// <summary>
/// Walks every public property of <see cref="SpacesOptions"/> and fails when one is neither in
/// <see cref="ReportedProperties"/> (what <c>SpacesDiagnosticEntry</c> actually writes, by JSON name) nor in
/// a "left out on purpose" list with a reason. Keeps the diagnostic summary's options coverage honest as
/// <see cref="SpacesOptions"/> grows.
/// </summary>
public sealed class SpacesOptionsCoverageTests
{
    private static readonly IReadOnlyDictionary<string, string> ReportedProperties = new Dictionary<string, string>
    {
        [nameof(SpacesOptions.SpacePathPrefix)] = "SpacePathPrefix",
        [nameof(SpacesOptions.LocalCacheExpiration)] = "LocalCacheExpiration",
        [nameof(SpacesOptions.Expiration)] = "Expiration",
        [nameof(SpacesOptions.FallbackToDefault)] = "FallbackToDefault",
        [nameof(SpacesOptions.PartitionDataProtection)] = "PartitionDataProtection",
        [nameof(SpacesOptions.AllowSharedIssuerUri)] = "AllowSharedIssuerUri",
    };

    // Properties intentionally never written to the diagnostic summary, with a reason. Empty today: every
    // public SpacesOptions property is reported.
    private static readonly IReadOnlyDictionary<string, string> LeftOutProperties = new Dictionary<string, string>();

    [Fact]
    public void Every_spaces_option_is_reported_or_explicitly_left_out()
    {
        var uncovered = typeof(SpacesOptions)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .Where(name => !ReportedProperties.ContainsKey(name) && !LeftOutProperties.ContainsKey(name))
            .ToList();

        uncovered.ShouldBeEmpty();
    }
}
