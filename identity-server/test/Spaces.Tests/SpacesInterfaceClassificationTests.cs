// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

namespace Duende.Spaces;

/// <summary>
/// Classifies every public interface in <c>Duende.Spaces*</c> namespaces: <see cref="ISpaceStore"/> is the
/// only one that is an extension point, reported (when replaced) under <c>SpacesDiagnosticEntry.CustomSpaceStore</c>.
/// Everything else is left out on purpose because it is not meant to be replaced by hosts (see
/// <c>Duende.Spaces.ISpaceStore</c> for the extension point contract).
/// </summary>
public sealed class SpacesInterfaceClassificationTests
{
    private static readonly IReadOnlyCollection<Type> Reported = [typeof(ISpaceStore)];

    private static readonly IReadOnlyDictionary<Type, string> LeftOut = new Dictionary<Type, string>
    {
        [typeof(ISpaceAdmin)] = "not an extension point; hosts manage spaces through the admin API, not by replacing this service",
        [typeof(ISpaceContextAccessor)] = "not an extension point; an internal accessor for the resolved space",
        [typeof(IHybridCacheFactory)] = "not an extension point; internal cache plumbing",
        [typeof(IUnpartitionedDataProtectionSource)] = "not an extension point; internal data-protection plumbing",
    };

    [Fact]
    public void Every_public_spaces_interface_is_reported_or_explicitly_left_out()
    {
        var interfaces = AppDomain.CurrentDomain.GetAssemblies()
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type.IsInterface && type.IsPublic && type.Namespace != null
                           && type.Namespace.StartsWith("Duende.Spaces", StringComparison.Ordinal))
            .Distinct()
            .ToList();

        var uncovered = interfaces.Where(i => !Reported.Contains(i) && !LeftOut.ContainsKey(i)).ToList();
        uncovered.ShouldBeEmpty();

        var doubleCounted = Reported.Where(LeftOut.ContainsKey).ToList();
        doubleCounted.ShouldBeEmpty();
    }
}
