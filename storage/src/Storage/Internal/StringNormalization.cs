// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;

namespace Duende.Storage.Internal;

/// <summary>
/// The single place in Storage that folds a string's casing for case-insensitive comparison, used by
/// <see cref="CaseInsensitiveAttribute"/>-marked <see cref="IDataStorageKey"/> properties and by
/// search-field helpers (field-path identity, values, and value hashes).
/// </summary>
/// <remarks>
/// This is also the single place that enforces the "searchable string" rule: every string that flows
/// through <see cref="Value"/>/<see cref="ValueHash"/> — both written values (<c>SearchFieldValue</c> and
/// <c>SearchFieldsBuilder</c>) and query values (the <c>StringField</c>/<c>ExactMatchField</c>/
/// <c>StringArrayField</c> helpers and <see cref="Filtering.FilterTranslator"/>) — must be well-formed
/// UTF-16 (no lone surrogates) and must not contain U+0000. Written values are additionally bounded by
/// <see cref="SearchFieldValueLimits.MaxStringValueLength"/>; query values (Equals/Contains/StartsWith/
/// EndsWith/In literals) are not length-limited here, because a pattern longer than the limit simply can
/// never match an indexed value — that's a correct (if always-empty) result, not an error, and the filter
/// string itself is already bounded by <see cref="Querying.SearchExpression.MaxLength"/>.
/// </remarks>
internal static class StringNormalization
{
    /// <summary>
    /// The separator used to distinguish a case-sensitive field's path id from its case-insensitive counterpart.
    /// U+001F (Unit Separator) cannot appear in a field path, so it cannot collide with a real path segment.
    /// </summary>
    private const string SensitiveFieldPathSuffix = "\u001Fcs";

    /// <summary>
    /// Folds <paramref name="value"/> to uppercase, using culture-invariant casing (not current-culture, which
    /// would make the result depend on the running machine's locale).
    /// </summary>
    public static string Fold(string value) => value.ToUpperInvariant();

    /// <summary>
    /// Computes the deterministic GUID that identifies a search field's path, taking its declared
    /// <see cref="StringCasing"/> into account so a case-sensitive field never collides with the
    /// case-insensitive field of the same path.
    /// </summary>
    /// <param name="path">The field path (already uppercased, as stored on <see cref="Field.Path"/>).</param>
    /// <param name="casing">The field's declared casing.</param>
    public static Guid FieldPathId(string path, StringCasing casing)
    {
        var upperPath = UpperPath(path);
        return casing switch
        {
            StringCasing.Insensitive => DeterministicGuidGenerator.Create(upperPath),
            StringCasing.Sensitive => DeterministicGuidGenerator.Create(upperPath + SensitiveFieldPathSuffix),
            _ => throw new ArgumentOutOfRangeException(nameof(casing), casing, "Unknown string casing."),
        };
    }

    /// <summary>
    /// Uppercases a field path for display and field-path identity (<see cref="FieldPathId"/>), using
    /// culture-invariant casing. Field paths are always uppercased, regardless of a field's <see cref="StringCasing"/>
    /// — only the field's values are affected by casing.
    /// </summary>
    public static string UpperPath(string path) => path.ToUpperInvariant();


    /// <summary>
    /// Normalizes <paramref name="value"/> for storage or comparison, according to <paramref name="casing"/>:
    /// uppercased for <see cref="StringCasing.Insensitive"/>, unchanged for <see cref="StringCasing.Sensitive"/>.
    /// Validates <paramref name="value"/> as a searchable string first — see the type-level remarks.
    /// </summary>
    /// <param name="value">The value to normalize.</param>
    /// <param name="casing">The casing to normalize with.</param>
    /// <param name="enforceWriteLimits">
    /// <see langword="true"/> for a value that will be written (indexed), which also enforces
    /// <see cref="SearchFieldValueLimits.MaxStringValueLength"/>; <see langword="false"/> (the default) for a
    /// query value, which is only checked for well-formedness and the absence of U+0000.
    /// </param>
    public static string Value(string value, StringCasing casing, bool enforceWriteLimits = false)
    {
        ValidateSearchableString(value, enforceWriteLimits);

        return casing switch
        {
            StringCasing.Insensitive => value.ToUpperInvariant(),
            StringCasing.Sensitive => value,
            _ => throw new ArgumentOutOfRangeException(nameof(casing), casing, "Unknown string casing."),
        };
    }

    /// <summary>
    /// Computes the deterministic hash of <paramref name="value"/> as normalized by <paramref name="casing"/>.
    /// Validates <paramref name="value"/> as a searchable string first — see <see cref="Value"/>.
    /// </summary>
    /// <param name="value">The value to hash.</param>
    /// <param name="casing">The casing to normalize with before hashing.</param>
    /// <param name="enforceWriteLimits">See <see cref="Value"/>.</param>
    public static Guid ValueHash(string value, StringCasing casing, bool enforceWriteLimits = false) =>
        DeterministicGuidGenerator.Create(Value(value, casing, enforceWriteLimits));

    /// <summary>
    /// Validates that <paramref name="value"/> is a well-formed searchable string: well-formed UTF-16 (no
    /// lone surrogates) and free of U+0000. When <paramref name="enforceWriteLimits"/> is <see langword="true"/>,
    /// also enforces <see cref="SearchFieldValueLimits.MaxStringValueLength"/>.
    /// </summary>
    private static void ValidateSearchableString(string value, bool enforceWriteLimits)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!TryValidateSearchableString(value, out var reason))
        {
            throw new ArgumentException(reason, nameof(value));
        }

        if (enforceWriteLimits && value.Length > SearchFieldValueLimits.MaxStringValueLength)
        {
            throw new ArgumentException(
                $"String value cannot exceed {SearchFieldValueLimits.MaxStringValueLength} characters (was {value.Length}).",
                nameof(value));
        }
    }

    /// <summary>
    /// Non-throwing check for the same "searchable string" rule <see cref="Value"/> enforces (well-formed
    /// UTF-16, no U+0000), without the write-only length limit. For callers that need to turn an invalid
    /// filter literal into their own exception type (e.g. <see cref="Filtering.FilterTranslator"/> raising
    /// <c>FilterParseException</c>) instead of letting <see cref="Value"/>'s <see cref="ArgumentException"/>
    /// escape.
    /// </summary>
    /// <param name="value">The value to validate.</param>
    /// <param name="reason">When invalid, a human-readable reason; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="value"/> is a valid searchable string.</returns>
    public static bool TryValidateSearchableString(string value, out string? reason)
    {
        if (!IsWellFormedUtf16(value))
        {
            reason = "String value is not well-formed UTF-16: it contains an unpaired surrogate code unit.";
            return false;
        }

        if (value.Contains('\0', StringComparison.Ordinal))
        {
            reason = "String value cannot contain a null character (U+0000).";
            return false;
        }

        reason = null;
        return true;
    }

    /// <summary>
    /// Checks whether every surrogate code unit in <paramref name="value"/> is part of a valid surrogate
    /// pair, i.e. the string contains no lone high or low surrogate.
    /// </summary>
    private static bool IsWellFormedUtf16(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                {
                    return false;
                }

                i++;
            }
            else if (char.IsLowSurrogate(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Computes the smallest well-formed string that sorts strictly after every string starting with
    /// <paramref name="prefix"/>, under Unicode scalar-value order (byte comparison of valid UTF-8 preserves
    /// code point order, so this also holds for PostgreSQL's "C" collation). Returns <see langword="null"/>
    /// when <paramref name="prefix"/> is empty (no useful bound — it matches everything) or its last code
    /// point is already the maximum Unicode scalar value U+10FFFF (no same-length string sorts after it).
    /// Safe by construction: for any string starting with <paramref name="prefix"/>, the two strings are
    /// equal up to the last code point, where the candidate has <paramref name="prefix"/>'s value and the
    /// bound has that value + 1 (skipping the surrogate gap U+D800–U+DFFF, which is not a valid scalar
    /// value), so the candidate always compares less than the bound regardless of what follows.
    /// </summary>
    /// <param name="prefix">
    /// The prefix to compute the bound for. Must be well-formed UTF-16 — callers get this for free by
    /// routing the prefix through <see cref="Value"/> first.
    /// </param>
    public static string? PrefixUpperBound(string prefix)
    {
        if (string.IsNullOrEmpty(prefix))
        {
            return null;
        }

        var codePoints = new List<int>();
        for (var i = 0; i < prefix.Length;)
        {
            var codePoint = char.ConvertToUtf32(prefix, i);
            codePoints.Add(codePoint);
            i += char.IsSurrogatePair(prefix, i) ? 2 : 1;
        }

        var lastIndex = codePoints.Count - 1;
        var lastCodePoint = codePoints[lastIndex];
        if (lastCodePoint >= 0x10FFFF)
        {
            return null;
        }

        lastCodePoint++;
        if (lastCodePoint == 0xD800)
        {
            // U+D800..U+DFFF are surrogate code points, not valid Unicode scalar values on their own —
            // skip straight to the next valid scalar value after the gap.
            lastCodePoint = 0xE000;
        }

        codePoints[lastIndex] = lastCodePoint;

        var sb = new StringBuilder();
        foreach (var codePoint in codePoints)
        {
            _ = sb.Append(char.ConvertFromUtf32(codePoint));
        }

        return sb.ToString();
    }
}
