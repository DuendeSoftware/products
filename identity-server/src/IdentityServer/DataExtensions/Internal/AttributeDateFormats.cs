// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using System.Globalization;

namespace Duende.IdentityServer.DataExtensions.Internal;

/// <summary>
/// The single text format for Date and DateTime attribute values, shared by the storage writer and reader,
/// SCIM output, claims and runtime Properties. A DateTime value always carries an explicit offset; reading
/// a stored value without one is always rejected, because nothing this helper writes can produce one.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption,
/// and is not subject to semantic versioning rules.
/// </remarks>
internal static class AttributeDateFormats
{
    private const string DateFormat = "yyyy-MM-dd";
    private const string DateTimeFormat = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz";
    private const string LegacyTopLevelDateFormat = "MM/dd/yyyy";
    private const string LegacyTopLevelDateTimeFormat = "MM/dd/yyyy HH:mm:ss zzz";

    // Accepts a fraction of 0 to 7 digits (the 'F' specifiers are optional on parse) and either an explicit
    // offset or a literal 'Z'. This reads the old top-level "O" text (7-digit fraction), the text
    // System.Text.Json already writes for nested values, and the new canonical text. Parsed with
    // DateTimeStyles.AssumeUniversal so the literal 'Z' pattern (which carries no offset of its own)
    // resolves to a zero offset instead of the server's local offset; the explicit-offset pattern is
    // unaffected, since AssumeUniversal only applies when the parsed text supplies no offset.
    private static readonly string[] StoredDateTimeFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
    ];

    private static readonly string[] InputDateTimeOffsetFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
    ];

    private static readonly string[] InputDateTimeNoOffsetFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF",
    ];

    /// <summary>The canonical text for a Date value: <c>yyyy-MM-dd</c>.</summary>
    public static string Format(DateOnly value) => value.ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// The canonical text for a DateTime value: ISO 8601 with the fraction trimmed of trailing zeros (and
    /// left out entirely when it is zero) and the value's own offset always explicit.
    /// </summary>
    public static string Format(DateTimeOffset value) => value.ToString(DateTimeFormat, CultureInfo.InvariantCulture);

    /// <summary>Parses a stored Date value. Accepts only <c>yyyy-MM-dd</c>.</summary>
    public static bool TryParseDate(string text, out DateOnly value) =>
        DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    /// <summary>
    /// Parses a stored DateTime value. Accepts <c>yyyy-MM-dd'T'HH:mm:ss</c> with an optional fraction of 1 to
    /// 7 digits and either an explicit offset or a literal <c>Z</c>. A value without an offset is rejected.
    /// </summary>
    public static bool TryParseDateTime(string text, out DateTimeOffset value) =>
        DateTimeOffset.TryParseExact(text, StoredDateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out value);

    /// <summary>Parses the User Management 1.0.0 legacy top-level Date text, <c>MM/dd/yyyy</c>.</summary>
    public static bool TryParseLegacyTopLevelDate(string text, out DateOnly value) =>
        DateOnly.TryParseExact(text, LegacyTopLevelDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    /// <summary>Parses the User Management 1.0.0 legacy top-level DateTime text, <c>MM/dd/yyyy HH:mm:ss zzz</c>.</summary>
    public static bool TryParseLegacyTopLevelDateTime(string text, out DateTimeOffset value) =>
        DateTimeOffset.TryParseExact(text, LegacyTopLevelDateTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    /// <summary>
    /// Parses a DateTime value from input (a SCIM request body or a string lookup value), following
    /// xsd:dateTime (RFC 7643 section 2.3.5): an explicit offset (<c>zzz</c> or a literal <c>Z</c>) is used
    /// as given; a value with no offset is interpreted as UTC, never the server's local offset. Never use
    /// this for stored values: a stored DateTime without an offset is always rejected, since nothing this
    /// helper writes can produce one.
    /// </summary>
    /// <remarks>
    /// xsd:dateTime places no limit on the number of fractional digits. A fraction of 8 or more digits is
    /// rounded to 7 digits (the server's 100-nanosecond tick resolution), half away from zero, so a value
    /// like <c>.123456789</c> parses the same way main round-trips it: <c>.1234568</c>. Rounding that would
    /// carry into the next second is applied by adding one tick to the exactly-parsed 7-digit value, which
    /// lets <see cref="DateTimeOffset"/> itself carry the second, minute, hour, day, month or year forward.
    /// </remarks>
    public static bool TryParseInputDateTime(string text, out DateTimeOffset value)
    {
        const int secondsEndIndex = 19; // "yyyy-MM-ddTHH:mm:ss".Length

        if (text.Length <= secondsEndIndex || text[secondsEndIndex] != '.')
        {
            return TryParseInputDateTimeExact(text, out value);
        }

        var afterDot = text.AsSpan(secondsEndIndex + 1);
        var digitCount = 0;
        while (digitCount < afterDot.Length && afterDot[digitCount] is >= '0' and <= '9')
        {
            digitCount++;
        }

        if (digitCount <= 7)
        {
            return TryParseInputDateTimeExact(text, out value);
        }

        var fractionDigits = afterDot[..digitCount];
        var offsetPart = afterDot[digitCount..];
        var roundUp = fractionDigits[7] >= '5';
        var normalizedText = string.Concat(text.AsSpan(0, secondsEndIndex + 1), fractionDigits[..7], offsetPart);

        if (!TryParseInputDateTimeExact(normalizedText, out value))
        {
            return false;
        }

        if (roundUp)
        {
            if (value.Ticks == DateTime.MaxValue.Ticks || value.UtcTicks == DateTime.MaxValue.Ticks)
            {
                value = default;
                return false;
            }

            value = value.AddTicks(1);
        }

        return true;
    }

    private static bool TryParseInputDateTimeExact(ReadOnlySpan<char> text, out DateTimeOffset value)
    {
        if (DateTimeOffset.TryParseExact(text, InputDateTimeOffsetFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out value))
        {
            return true;
        }

        return DateTimeOffset.TryParseExact(
            text,
            InputDateTimeNoOffsetFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out value);
    }

    /// <summary>
    /// The runtime <c>Properties</c> text for a converted scalar value, invariant culture: <c>"true"</c>/<c>"false"</c>
    /// for a boolean, invariant digits for an integer or decimal (keeping a decimal's stored scale), a string
    /// as is, and the formats above for Date and DateTime.
    /// </summary>
    public static string FormatInvariant(object value) =>
        value switch
        {
            bool b => b ? "true" : "false",
            int i => i.ToString(CultureInfo.InvariantCulture),
            decimal d => d.ToString(CultureInfo.InvariantCulture),
            string s => s,
            DateOnly date => Format(date),
            DateTimeOffset dateTime => Format(dateTime),
            _ => throw new ArgumentException($"Unsupported scalar value type: {value.GetType()}.", nameof(value))
        };
}
