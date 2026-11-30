// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;

namespace Duende.Storage.Internal;

public sealed class DataStorageKeyCaseInsensitiveTests
{
    private enum TestKeys
    {
        PlainTwoProp = 100,
        UpperOneMarked = 101,
        UpperNullableMarked = 103,
        NonStringMarked = 104,
        MixedMarkedAndRaw = 105,
        GuidKey = 106,
        EscapingAndNonAscii = 107,
    }

    private sealed record PlainTwoPropDsk(string First, string Second) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(TestKeys.PlainTwoProp, 1);
    }

    private sealed record UpperMarkedDsk([property: CaseInsensitive] string Name) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(TestKeys.UpperOneMarked, 1);
    }

    private sealed record UpperNullableMarkedDsk([property: CaseInsensitive] string? Name) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(TestKeys.UpperNullableMarked, 1);
    }

    private sealed record NonStringMarkedDsk([property: CaseInsensitive] int Name) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(TestKeys.NonStringMarked, 1);
    }

    /// <summary>
    /// One property folded uppercase, the other left raw/case-sensitive, matching how IdentityServer's
    /// SpaceMatchPatternDskV1 folds Origin/Path but other key types leave some properties unmarked.
    /// </summary>
    private sealed record MixedMarkedAndRawDsk([property: CaseInsensitive] string Folded, string Raw) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(TestKeys.MixedMarkedAndRaw, 1);
    }

    private sealed record GuidKeyDsk(Guid Value) : IGuidDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(TestKeys.GuidKey, 1);
    }

    private sealed record EscapingAndNonAsciiMarkedDsk([property: CaseInsensitive] string Value) : IDataStorageKey
    {
        public static DataStorageKeyVersion DskVersion { get; } = new(TestKeys.EscapingAndNonAscii, 1);
    }

    [Fact]
    public void unmarked_record_is_byte_identical_to_default_json_serializer()
    {
        var dsk = new PlainTwoPropDsk("Alice", "Bob");

        var key = DataStorageKey.Create(dsk);

        key.KeyJsonValue.ShouldBe(JsonSerializer.Serialize(dsk));
    }

    [Fact]
    public void marked_property_with_mixed_case_folds_to_upper_matching_hand_folded_record()
    {
        var marked = DataStorageKey.Create(new UpperMarkedDsk("MiXeD-Case"));
        var handFolded = DataStorageKey.Create(new UpperMarkedDsk("MIXED-CASE"));

        marked.KeyJsonValue.ShouldBe(handFolded.KeyJsonValue);
        marked.Value.ShouldBe(handFolded.Value);
        marked.KeyJsonValue.ShouldBe("{\"Name\":\"MIXED-CASE\"}");
    }

    [Fact]
    public void unmarked_property_in_same_record_as_a_marked_one_stays_raw()
    {
        var key = DataStorageKey.Create(new MixedMarkedAndRawDsk("MiXeD", "MiXeD"));

        key.KeyJsonValue.ShouldBe("{\"Folded\":\"MIXED\",\"Raw\":\"MiXeD\"}");
    }

    [Fact]
    public void nullable_marked_property_null_serializes_as_null()
    {
        var key = DataStorageKey.Create(new UpperNullableMarkedDsk(null));

        key.KeyJsonValue.ShouldBe("{\"Name\":null}");
        key.Value.ShouldBe(DeterministicGuidGenerator.Create("{\"Name\":null}"));
    }

    [Fact]
    public void nullable_marked_property_non_null_is_folded()
    {
        var key = DataStorageKey.Create(new UpperNullableMarkedDsk("MiXeD"));

        key.KeyJsonValue.ShouldBe("{\"Name\":\"MIXED\"}");
    }

    [Fact]
    public void already_folded_input_gives_same_hash_and_json_as_today()
    {
        var alreadyUpper = DataStorageKey.Create(new UpperMarkedDsk("ALREADY-UPPER"));
        var expectedJson = "{\"Name\":\"ALREADY-UPPER\"}";

        alreadyUpper.KeyJsonValue.ShouldBe(expectedJson);
        alreadyUpper.Value.ShouldBe(DeterministicGuidGenerator.Create(expectedJson));
    }

    [Fact]
    public void folding_is_idempotent()
    {
        var once = DataStorageKey.Create(new UpperMarkedDsk("MiXeD"));
        var twiceFoldedInput = DataStorageKey.Create(new UpperMarkedDsk("MIXED"));

        once.Value.ShouldBe(twiceFoldedInput.Value);
        once.KeyJsonValue.ShouldBe(twiceFoldedInput.KeyJsonValue);
    }

    [Fact]
    public void non_string_property_marked_case_insensitive_throws() =>
        Should.Throw<InvalidOperationException>(() => DataStorageKey.Create(new NonStringMarkedDsk(42)));

    [Fact]
    public void guid_keys_are_unaffected()
    {
        var guid = Guid.Parse("11111111-1111-1111-1111-111111111111");

        var key = DataStorageKey.Create(new GuidKeyDsk(guid));

        key.Value.ShouldBe(guid);
        key.KeyJsonValue.ShouldBeNull();
    }

    // --- Escaping-relevant and non-ASCII characters: expected JSON captured from the current implementation
    // once (not computed by calling the folding/serialization code under test), then hard-coded below. ---

    [Theory]
    [InlineData("a\"b", "{\"Value\":\"A\\u0022B\"}")]
    [InlineData("<c>", "{\"Value\":\"\\u003CC\\u003E\"}")]
    [InlineData("a+b", "{\"Value\":\"A\\u002BB\"}")]
    [InlineData(@"a\b", "{\"Value\":\"A\\\\B\"}")]
    [InlineData("straße", "{\"Value\":\"STRA\\u00DFE\"}")]
    [InlineData("Ärger", "{\"Value\":\"\\u00C4RGER\"}")]
    public void marked_property_with_escaping_relevant_or_non_ascii_characters_folds_to_the_captured_json(string input, string expectedJson)
    {
        var key = DataStorageKey.Create(new EscapingAndNonAsciiMarkedDsk(input));

        key.KeyJsonValue.ShouldBe(expectedJson);
        key.Value.ShouldBe(DeterministicGuidGenerator.Create(expectedJson));
    }

    [Fact]
    public void folding_is_culture_invariant_even_under_turkish_culture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");

            // Under tr-TR, "i".ToUpper(CultureInfo.CurrentCulture) yields the Turkish dotted capital I
            // (U+0130), not plain "I". Folding must use the invariant culture regardless of the current one.
            var key = DataStorageKey.Create(new UpperMarkedDsk("istanbul"));

            key.KeyJsonValue.ShouldBe("{\"Name\":\"ISTANBUL\"}");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void reading_a_marked_property_preserves_the_raw_json_value_without_folding()
    {
        // Deliberately not pre-folded, to simulate reading data written by an older/different serializer.
        // The converter must fold on write only; it must not re-fold on read.
        const string json = """{"Name":"MixedCase"}""";

        var record = JsonSerializer.Deserialize<UpperMarkedDsk>(json)!;

        record.Name.ShouldBe("MixedCase");
    }
}
