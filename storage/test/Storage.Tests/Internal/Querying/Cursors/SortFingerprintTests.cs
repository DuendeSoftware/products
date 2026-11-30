// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.Sorting;

namespace Duende.Storage.Internal.Querying.Cursors;

public sealed class SortFingerprintTests
{
    private static readonly EntityType EntityType = new(1, "Test");

    /// <summary>
    /// Pins the fingerprint for a case-insensitive string sort field, computed with the code before
    /// fingerprints started taking a field's <see cref="StringCasing"/> into account. Existing cursor
    /// tokens for insensitive fields must keep decoding after that change, so this value must never change.
    /// </summary>
    [Fact]
    public void insensitive_string_sort_fingerprint_is_unchanged_by_casing_support()
    {
        var field = new StringField("name");
        var sort = new SortParameter(field);

        var fingerprint = SortFingerprint.Compute(EntityType, sort);

        Convert.ToBase64String(fingerprint).ShouldBe("lE76Zyctddo=");
    }

    [Fact]
    public void sensitive_string_sort_fingerprint_differs_from_insensitive()
    {
        var insensitiveField = new StringField("name");
        var sensitiveField = new StringField("name", casing: StringCasing.Sensitive);

        var insensitiveFingerprint = SortFingerprint.Compute(EntityType, new SortParameter(insensitiveField));
        var sensitiveFingerprint = SortFingerprint.Compute(EntityType, new SortParameter(sensitiveField));

        sensitiveFingerprint.ShouldNotBe(insensitiveFingerprint);
    }
}
