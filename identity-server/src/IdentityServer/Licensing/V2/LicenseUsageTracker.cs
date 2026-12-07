// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Collections.Concurrent;
using Duende.Private.Licencing.V2;
using Microsoft.Extensions.Logging.Abstractions;

namespace Duende.IdentityServer.Licensing.V2;

internal class LicenseUsageTracker(V2License? license, TimeProvider timeProvider)
{
    /// <summary>
    /// Creates an unconfigured tracker for testing purposes.
    /// </summary>
    internal static LicenseUsageTracker CreateForTests() =>
        new(new V2LicenseAccessor(static () => null, NullLogger<V2LicenseAccessor>.Instance).Current, TimeProvider.System);

    /// <summary>
    /// Creates a tracker with no <see cref="V2License"/> available for optional dependency
    /// injection, used where only a <c>LicenseValidator</c> (which hides its own license) is
    /// registered. Entitled SKU ids report as empty in that case.
    /// </summary>
    public LicenseUsageTracker(TimeProvider timeProvider)
        : this(null, timeProvider)
    {
    }

    private readonly ConcurrentHashSet<string> _featuresUsed = new();
    private readonly ConcurrentHashSet<string> _clientsUsed = new();
    private readonly ConcurrentHashSet<string> _issuersUsed = new();
    private CountSnapshot? _userCount;
    private CountSnapshot? _activeSpaceCount;

    public void DPoPUsed() => _featuresUsed.Add(SkuIds.PTC_006);

    public void ResourceIsolationUsed() => _featuresUsed.Add(SkuIds.IS_001);

    public void CibaUsed() => _featuresUsed.Add(SkuIds.PTC_022);

    public void ParUsed() => _featuresUsed.Add(SkuIds.PTC_004);

    public void DynamicProvidersUsed() => _featuresUsed.Add(SkuIds.PLT_005);

    public void ServerSideSessionsUsed() => _featuresUsed.Add(SkuIds.PLT_021);

    public void KeyManagementUsed() => _featuresUsed.Add(SkuIds.PLT_004);

    public void ResourceIndicatorUsed(string? resourceIndicator)
    {
        if (!string.IsNullOrWhiteSpace(resourceIndicator))
        {
            _featuresUsed.Add(SkuIds.IS_001);
        }
    }

    public void ResourceIndicatorsUsed(IEnumerable<string> resourceIndicators)
    {
        if (resourceIndicators?.Any() == true)
        {
            _featuresUsed.Add(SkuIds.IS_001);
        }
    }

    public void ClientUsed(string clientId) => _clientsUsed.Add(clientId);

    public void IssuerUsed(string issuer) => _issuersUsed.Add(issuer);

    /// <summary>
    /// Records that the feature identified by <paramref name="skuId"/> was used. Never throws and is
    /// allocation-free once the SKU has already been recorded.
    /// </summary>
    public void FeatureUsed(string skuId) => _featuresUsed.Add(skuId);

    /// <summary>
    /// The raw SKU ids of every feature recorded with <see cref="FeatureUsed"/> (and the other
    /// feature-specific <c>*Used</c> methods on this tracker).
    /// </summary>
    public IReadOnlyCollection<string> FeatureSkusUsed => _featuresUsed.Values;

    /// <summary>
    /// Records the last known user count.
    /// </summary>
    public void RecordUserCount(long count) =>
        Volatile.Write(ref _userCount, new CountSnapshot(count, timeProvider.GetUtcNow()));

    /// <summary>
    /// Records the last known active space count.
    /// </summary>
    public void RecordActiveSpaceCount(long count) =>
        Volatile.Write(ref _activeSpaceCount, new CountSnapshot(count, timeProvider.GetUtcNow()));

    /// <summary>
    /// The last recorded user count, or <see langword="null"/> before the first count.
    /// </summary>
    public CountSnapshot? UserCount => Volatile.Read(ref _userCount);

    /// <summary>
    /// The last recorded active space count, or <see langword="null"/> before the first count.
    /// </summary>
    public CountSnapshot? ActiveSpaceCount => Volatile.Read(ref _activeSpaceCount);

    /// <summary>
    /// The raw SKU ids entitled by the configured license, used alongside <see cref="FeatureSkusUsed"/>
    /// by the license usage diagnostic section. Does not change <see cref="LicenseUsageSummary"/>, which
    /// keeps reporting entitled SKU names only.
    /// </summary>
    public IReadOnlyCollection<string> EntitledSkuIds => license is { IsConfigured: true }
        ? license.Entitlements.Select(e => e.SkuId).ToList().AsReadOnly()
        : (IReadOnlyCollection<string>)[];

    public LicenseUsageSummary GetSummary()
    {
        var entitledSkus = license is { IsConfigured: true }
            ? license.Entitlements.Select(e => Skus.Get(e.SkuId)?.Name).OfType<string>().ToList().AsReadOnly()
            : (IReadOnlyCollection<string>)[];
        var featuresUsed = _featuresUsed.Values.Select(f => Skus.Get(f)?.Name).OfType<string>().ToList().AsReadOnly();
        return new LicenseUsageSummary(entitledSkus, _clientsUsed.Values, _issuersUsed.Values, featuresUsed);
    }

    /// <summary>
    /// An immutable count with the time it was recorded.
    /// </summary>
    public sealed record CountSnapshot(long Count, DateTimeOffset CountedAt);

    private class ConcurrentHashSet<T> where T : notnull
    {
        private readonly ConcurrentDictionary<T, byte> _dictionary = new();

        // We check if the dictionary contains the key first, because it
        // performs better given our workload. Typically, these sets will contain
        // a small number of elements, and won't change much over time (e.g.,
        // the first time we try to use DPoP, that gets added, and then all
        // subsequent requests with a proof don't need to do anything here).
        // ConcurrentDictionary's ContainsKey method is lock free, while TryAdd
        // always acquires a lock, so in the (by far more common) steady state,
        // the ContainsKey check is much faster.
        public bool Add(T item) => _dictionary.ContainsKey(item) ? false : _dictionary.TryAdd(item, 0);

        public IReadOnlyCollection<T> Values => _dictionary.Keys.ToList().AsReadOnly();
    }
}
