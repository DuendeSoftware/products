// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using System.Globalization;
using System.Text.Json.Serialization;
using Duende.Storage.Internal;

namespace Duende.IdentityServer.DataExtensions.Internal.Storage;

/// <summary>
/// Represents a version 2 data storage key for an attribute value, keyed by attribute code and value.
/// </summary>
/// <remarks>
/// This key honors the attribute definition's <c>Casing</c> setting: a string value for an attribute
/// that is not case-exact (<see cref="AttributeCasing.Sensitive"/>) is folded to invariant uppercase
/// (via <see cref="CaseInsensitiveAttribute"/>) before the key is serialized and hashed, so two values
/// that differ only by case collide as a uniqueness conflict and a lookup finds the entity regardless
/// of the casing used. A string value for a case-exact attribute, and any non-string scalar value, is
/// kept as written. The attribute name is always folded to invariant uppercase, like attribute codes,
/// which compare ignoring case, so a change to only the casing of the name in the schema keeps
/// existing values found and unique.
/// This type replaces <see cref="AttributeValueDskV1"/>, which stored unique attribute values exactly
/// as written regardless of the attribute's casing setting. Lookups and new writes use only V2: a record that still
/// has only a V1 key is not found by a lookup by value and its V1 key does not prevent duplicates, until the record
/// is saved again and its key set is replaced with V2 keys.
/// A non-string scalar value is written in one canonical, unambiguous form per type, not the value's default
/// <see cref="object.ToString()"/>, so two values that mean the same thing produce the same key: a
/// <see cref="decimal"/> is normalized to its smallest scale (1m, 1.0m and 1.00m all key as "1"), and a
/// <see cref="DateTimeOffset"/> is converted to UTC and formatted with the round-trip ("O") specifier, so the
/// same instant keys identically regardless of its original offset, and instants less than a second apart
/// (indistinguishable at the default format's whole-second precision) key differently.
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
internal sealed record AttributeValueDskV2 : IDataStorageKey
{
    private AttributeValueDskV2(string name, string? value, string? caseInsensitiveValue, string? scope)
    {
        Name = name;
        Value = value;
        CaseInsensitiveValue = caseInsensitiveValue;
        Scope = scope;
    }

    /// <summary>Gets the data storage key version descriptor.</summary>
    public static DataStorageKeyVersion DskVersion { get; } =
        new(new DataStorageKeyType(1u, "Attribute"), 2);

    /// <summary>
    /// Gets the attribute name (code), folded to invariant uppercase so the key doesn't depend on the
    /// casing of the attribute's name in the schema.
    /// </summary>
    [CaseInsensitive]
    public string Name { get; }

    /// <summary>
    /// Gets the attribute value as an invariant string, as written. Populated only when the value is not a
    /// string, or the attribute is case-exact; <see langword="null"/> otherwise.
    /// </summary>
    public string? Value { get; }

    /// <summary>
    /// Gets the attribute value folded to invariant uppercase. Populated only when the value is a string
    /// and the attribute is not case-exact; <see langword="null"/> otherwise.
    /// </summary>
    [CaseInsensitive]
    public string? CaseInsensitiveValue { get; }

    /// <summary>
    /// Gets an optional scope that keeps this unique key apart from keys of the same name and value in a
    /// different scope. <see langword="null"/> for every key except identity providers, whose unique
    /// attribute keys are scoped per provider type (case-insensitive) so two providers of different types
    /// may hold the same unique attribute value. Omitted from serialization when <see langword="null"/>, so
    /// the keys of every other entity stay byte-identical to before this property existed.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Scope { get; }

    /// <summary>
    /// Creates a key from an attribute code and value.
    /// </summary>
    /// <param name="code">The attribute code.</param>
    /// <param name="value">The attribute value.</param>
    /// <param name="caseExact">
    /// Whether the attribute's definition is case-exact. Only meaningful when <paramref name="value"/> is
    /// a string.
    /// </param>
    /// <param name="scope">An optional scope; see <see cref="Scope"/>.</param>
    /// <returns>A new data storage key.</returns>
    public static AttributeValueDskV2 Create(AttributeCode code, object value, bool caseExact, string? scope = null) =>
        Create(code.Value, value, caseExact, scope);

    /// <summary>
    /// Formats an attribute value the same way this key formats it, for use in messages that reference the
    /// value as originally written (never folded).
    /// </summary>
    /// <param name="value">The attribute value.</param>
    /// <returns>The value as an invariant string.</returns>
    public static string FormatValue(object value) => ToInvariantString(value);

    private static AttributeValueDskV2 Create(string name, object value, bool caseExact, string? scope)
    {
        var invariant = ToInvariantString(value);
        var normalizedScope = scope?.ToUpperInvariant();
        return value is string && !caseExact
            ? new AttributeValueDskV2(name, value: null, caseInsensitiveValue: invariant, scope: normalizedScope)
            : new AttributeValueDskV2(name, value: invariant, caseInsensitiveValue: null, scope: normalizedScope);
    }

    private static string ToInvariantString(object value) =>
        value switch
        {
            decimal decimalValue => FormatDecimal(decimalValue),
            DateTimeOffset dateTimeOffsetValue => FormatDateTimeOffset(dateTimeOffsetValue),
            DateOnly dateOnlyValue => dateOnlyValue.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString()!
        };

    // Normalizes a decimal to the smallest scale that represents the same number, so values that differ
    // only by trailing zeros (1m, 1.0m, 1.00m) format identically. Dividing by a 1 with many trailing
    // zeros after the decimal point is the standard trick to make the CLR pick that minimal scale; the
    // sentinel comparison folds negative zero to positive zero.
    private static string FormatDecimal(decimal value)
    {
        var normalized = value / 1.000000000000000000000000000000000m;
        if (normalized == decimal.Zero)
        {
            normalized = decimal.Zero;
        }

        return normalized.ToString("G29", CultureInfo.InvariantCulture);
    }

    // Converts to UTC and formats with the round-trip ("O") format, so the same instant expressed with a
    // different offset formats identically, and two instants less than a second apart still format
    // differently (7 fractional digits, unlike the default format's whole seconds).
    private static string FormatDateTimeOffset(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
