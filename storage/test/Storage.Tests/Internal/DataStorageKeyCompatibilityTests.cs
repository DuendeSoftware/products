// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

namespace Duende.Storage.Internal;

/// <summary>
/// Pins the current JSON encoding and deterministic hashing of <see cref="DataStorageKey"/> for a set of
/// representative key shapes, so a later change to how keys are folded (for example, declared case
/// sensitivity) can be shown not to change the hash of unaffected keys.
///
/// The expected literals below were captured from the current (unchanged) production code; they must never
/// be computed via the same production function they're pinning.
/// </summary>
public sealed class DataStorageKeyCompatibilityTests
{
    private enum CompatKeys
    {
        OneProp = 1,
        TwoProp = 2,
        Nullable = 3,
        UpperFolded = 4,
        LowerFolded = 5,
        GuidKey = 6,
    }

    private sealed record OnePropertyKeyDsk(string Value) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(CompatKeys.OneProp, 1);
    }

    private sealed record TwoPropertyKeyDsk(string First, string Second) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(CompatKeys.TwoProp, 1);
    }

    private sealed record NullablePropertyKeyDsk(string Name, string? Extra) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(CompatKeys.Nullable, 1);
    }

    /// <summary>
    /// Hand-folds its properties to uppercase in a static factory, the way IdentityServer's
    /// SpaceMatchPatternDskV1 folds Origin/Path, except uppercasing instead of lowercasing.
    /// </summary>
    private sealed record UpperFoldedKeyDsk(string? Origin, string Path) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(CompatKeys.UpperFolded, 1);

        public static UpperFoldedKeyDsk Create(string? origin, string path) =>
            new(origin?.ToUpperInvariant(), path.ToUpperInvariant());
    }

    /// <summary>
    /// Hand-folds its properties to lowercase in a static factory, matching IdentityServer's
    /// SpaceMatchPatternDskV1 shape (nullable Origin, non-nullable Path).
    /// </summary>
    private sealed record LowerFoldedKeyDsk(string? Origin, string Path) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(CompatKeys.LowerFolded, 1);

        public static LowerFoldedKeyDsk Create(string? origin, string path) =>
            new(origin?.ToLowerInvariant(), path.ToLowerInvariant());
    }

    private sealed record GuidKeyDsk(Guid Value) : IGuidDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(CompatKeys.GuidKey, 1);
    }

    [Fact]
    public void one_property_key_hash_and_json_are_pinned()
    {
        var key = DataStorageKey.Create(new OnePropertyKeyDsk("Alice"));

        key.Value.ShouldBe(Guid.Parse("5a569110-b61a-9fc6-68fc-cd300986b81f"));
        key.KeyJsonValue.ShouldBe("{\"Value\":\"Alice\"}");
    }

    [Fact]
    public void two_property_key_hash_and_json_are_pinned()
    {
        var key = DataStorageKey.Create(new TwoPropertyKeyDsk("Alice", "Bob"));

        key.Value.ShouldBe(Guid.Parse("4329b215-2cc8-318a-53f2-9d365f1b12cc"));
        key.KeyJsonValue.ShouldBe("{\"First\":\"Alice\",\"Second\":\"Bob\"}");
    }

    [Fact]
    public void nullable_property_key_hash_and_json_are_pinned_when_non_null()
    {
        var key = DataStorageKey.Create(new NullablePropertyKeyDsk("Alice", "Extra"));

        key.Value.ShouldBe(Guid.Parse("d4eb87e2-f14d-a91b-c647-d440246244c1"));
        key.KeyJsonValue.ShouldBe("{\"Name\":\"Alice\",\"Extra\":\"Extra\"}");
    }

    [Fact]
    public void nullable_property_key_hash_and_json_are_pinned_when_null()
    {
        var key = DataStorageKey.Create(new NullablePropertyKeyDsk("Alice", null));

        key.Value.ShouldBe(Guid.Parse("1c6ea1ad-0624-004c-7dca-325268e220e5"));
        key.KeyJsonValue.ShouldBe("{\"Name\":\"Alice\",\"Extra\":null}");
    }

    [Fact]
    public void upper_folded_key_hash_and_json_are_pinned_for_mixed_case_and_non_ascii()
    {
        var key = DataStorageKey.Create(UpperFoldedKeyDsk.Create("https://App.Example.com", "/straße/Ärger"));

        key.Value.ShouldBe(Guid.Parse("c1a19311-bc9b-1eba-fbc3-23bd6a2215ba"));
        key.KeyJsonValue.ShouldBe("{\"Origin\":\"HTTPS://APP.EXAMPLE.COM\",\"Path\":\"/STRA\\u00DFE/\\u00C4RGER\"}");
    }

    [Fact]
    public void lower_folded_key_hash_and_json_are_pinned_for_mixed_case_and_non_ascii()
    {
        var key = DataStorageKey.Create(LowerFoldedKeyDsk.Create("https://App.Example.com", "/Straße/ÄRGER"));

        key.Value.ShouldBe(Guid.Parse("b6014fbf-8d9d-cfa7-1260-4f03b112ef80"));
        key.KeyJsonValue.ShouldBe("{\"Origin\":\"https://app.example.com\",\"Path\":\"/stra\\u00DFe/\\u00E4rger\"}");
    }

    [Fact]
    public void key_with_json_escaping_relevant_characters_hash_and_json_are_pinned()
    {
        var key = DataStorageKey.Create(new OnePropertyKeyDsk("a\"b<c+d"));

        key.Value.ShouldBe(Guid.Parse("a5a3f555-35ac-31f9-abc7-39319433432b"));
        key.KeyJsonValue.ShouldBe("{\"Value\":\"a\\u0022b\\u003Cc\\u002Bd\"}");
    }

    [Fact]
    public void guid_key_passes_through_unchanged()
    {
        var guid = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");

        var key = DataStorageKey.Create(new GuidKeyDsk(guid));

        key.Value.ShouldBe(guid);
        key.KeyJsonValue.ShouldBeNull();
    }
}
