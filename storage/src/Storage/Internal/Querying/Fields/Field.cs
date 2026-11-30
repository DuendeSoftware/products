// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Expressions;

namespace Duende.Storage.Internal.Querying.Fields;

/// <summary>
/// Base class for all field types, representing a queryable field path.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
public abstract record Field
{
    /// <summary>
    /// The field path (e.g., "userName", "emails.value", "consoleProperties.id").
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// The type of the field, indicating which typed column to read from (string_value, number_value, datetime_value, or boolean_value).
    /// This ensures QueryFields reads from the correct column instead of checking the first non-null value.
    /// </summary>
    public FieldType Type { get; }

    /// <summary>
    /// Indicates whether this field is multi-valued (i.e., stored with item_index >= 0).
    /// When true, queries omit the item_index = -1 condition so any array element can match.
    /// When false, queries include item_index = -1 to target scalar values only.
    /// </summary>
    public bool IsMultiValued { get; }

    /// <summary>
    /// The casing this field's string values (and field path identity) are compared with.
    /// Always <see cref="StringCasing.Insensitive"/> for non-string fields.
    /// </summary>
    public StringCasing Casing { get; }

    /// <summary>
    /// A deterministic GUID that identifies this field's path, taking <see cref="Casing"/> into account so a
    /// case-sensitive field never collides with the case-insensitive field of the same path.
    /// Computed once, in the constructor.
    /// </summary>
    internal Guid PathId { get; }

    /// <summary>
    /// Initializes a new instance of <see cref="Field"/>.
    /// </summary>
    /// <param name="path">The field path.</param>
    /// <param name="type">The field type.</param>
    /// <param name="isMultiValued">Whether the field is multi-valued.</param>
    /// <param name="casing">The casing this field's string values are compared with. Non-string fields should keep the default.</param>
    protected Field(string path, FieldType type, bool isMultiValued = false, StringCasing casing = StringCasing.Insensitive)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Field path cannot be null or whitespace.", nameof(path));
        }

        Path = StringNormalization.UpperPath(path);
        Type = type;
        IsMultiValued = isMultiValued;
        Casing = casing;
        PathId = StringNormalization.FieldPathId(Path, casing);
    }

    /// <summary>
    /// Creates an expression that checks if this field has a value (is present).
    /// For scalar fields, checks that a non-null value exists.
    /// For multi-valued fields, checks that at least one array element exists.
    /// </summary>
    public IQueryFilterExpression Present() => new PresentExpression(this);
}
