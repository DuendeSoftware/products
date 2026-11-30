// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Fields;

namespace Duende.Storage.Internal.Querying.SearchFields;

/// <summary>
/// Builder for constructing <see cref="SearchFieldCollection"/> collections.
/// Provides helper methods for adding scalar values, nested values, and array item values.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
///
/// Values are written through the same field objects (<see cref="StringField"/>, <see cref="NumberField"/>, etc.)
/// used for queries, so a field's path identity and <see cref="StringCasing"/> can never diverge between
/// writing and querying.
/// </remarks>
public sealed class SearchFieldsBuilder
{
    private readonly List<SearchFieldValue> _values = new();
    private readonly HashSet<SearchFieldKey> _keys = new();

    /// <summary>
    /// Adds a string-typed search field value for a scalar (non-array) field.
    /// </summary>
    /// <param name="field">The string field to write.</param>
    /// <param name="value">The string value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(StringField field, string value)
    {
        ValidateUniqueKey(field, null);
        _values.Add(SearchFieldValue.String(field, value));
        return this;
    }

    /// <summary>
    /// Adds a string-typed search field value for an array item.
    /// </summary>
    /// <param name="field">The string field to write.</param>
    /// <param name="itemIndex">The array item index (0-based)</param>
    /// <param name="value">The string value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(StringField field, int itemIndex, string value)
    {
        ValidateUniqueKey(field, itemIndex);
        _values.Add(SearchFieldValue.String(field, value, itemIndex));
        return this;
    }

    /// <summary>
    /// Adds a string-typed search field value for an array item of a <see cref="StringArrayField"/>.
    /// </summary>
    /// <param name="field">The string array field to write.</param>
    /// <param name="itemIndex">The array item index (0-based)</param>
    /// <param name="value">The string value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(StringArrayField field, int itemIndex, string value)
    {
        ValidateUniqueKey(field, itemIndex);
        _values.Add(SearchFieldValue.String(field, value, itemIndex));
        return this;
    }

    /// <summary>
    /// Adds a decimal-typed search field value for a scalar (non-array) field.
    /// </summary>
    /// <param name="field">The number field to write.</param>
    /// <param name="value">The decimal value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(NumberField field, decimal value)
    {
        ValidateUniqueKey(field, null);
        _values.Add(SearchFieldValue.Number(field, value));
        return this;
    }

    /// <summary>
    /// Adds a decimal-typed search field value for an array item.
    /// </summary>
    /// <param name="field">The number field to write.</param>
    /// <param name="itemIndex">The array item index (0-based)</param>
    /// <param name="value">The decimal value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(NumberField field, int itemIndex, decimal value)
    {
        ValidateUniqueKey(field, itemIndex);
        _values.Add(SearchFieldValue.Number(field, value, itemIndex));
        return this;
    }

    /// <summary>
    /// Adds a DateTime-typed search field value for a scalar (non-array) field.
    /// </summary>
    /// <param name="field">The date-time field to write.</param>
    /// <param name="value">The DateTime value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(DateTimeField field, DateTime value)
    {
        ValidateUniqueKey(field, null);
        _values.Add(SearchFieldValue.DateTime(field, value));
        return this;
    }

    /// <summary>
    /// Adds a DateTime-typed search field value for an array item.
    /// </summary>
    /// <param name="field">The date-time field to write.</param>
    /// <param name="itemIndex">The array item index (0-based)</param>
    /// <param name="value">The DateTime value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(DateTimeField field, int itemIndex, DateTime value)
    {
        ValidateUniqueKey(field, itemIndex);
        _values.Add(SearchFieldValue.DateTime(field, value, itemIndex));
        return this;
    }

    /// <summary>
    /// Adds a DateTimeOffset-typed search field value for a scalar (non-array) field.
    /// </summary>
    /// <param name="field">The date-time field to write.</param>
    /// <param name="value">The DateTimeOffset value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(DateTimeField field, DateTimeOffset value)
    {
        ValidateUniqueKey(field, null);
        _values.Add(SearchFieldValue.DateTime(field, value));
        return this;
    }

    /// <summary>
    /// Adds a DateTimeOffset-typed search field value for an array item.
    /// </summary>
    /// <param name="field">The date-time field to write.</param>
    /// <param name="itemIndex">The array item index (0-based)</param>
    /// <param name="value">The DateTimeOffset value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(DateTimeField field, int itemIndex, DateTimeOffset value)
    {
        ValidateUniqueKey(field, itemIndex);
        _values.Add(SearchFieldValue.DateTime(field, value, itemIndex));
        return this;
    }

    /// <summary>
    /// Adds a boolean-typed search field value for a scalar (non-array) field.
    /// </summary>
    /// <param name="field">The boolean field to write.</param>
    /// <param name="value">The boolean value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(BooleanField field, bool value)
    {
        ValidateUniqueKey(field, null);
        _values.Add(SearchFieldValue.Boolean(field, value));
        return this;
    }

    /// <summary>
    /// Adds a boolean-typed search field value for an array item.
    /// </summary>
    /// <param name="field">The boolean field to write.</param>
    /// <param name="itemIndex">The array item index (0-based)</param>
    /// <param name="value">The boolean value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(BooleanField field, int itemIndex, bool value)
    {
        ValidateUniqueKey(field, itemIndex);
        _values.Add(SearchFieldValue.Boolean(field, value, itemIndex));
        return this;
    }

    /// <summary>
    /// Adds a Guid-typed search field value for a scalar (non-array) field.
    /// </summary>
    /// <param name="field">The Guid field to write.</param>
    /// <param name="value">The Guid value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(GuidField field, Guid value)
    {
        ValidateUniqueKey(field, null);
        _values.Add(SearchFieldValue.Guid(field, value));
        return this;
    }

    /// <summary>
    /// Adds a Guid-typed search field value for an array item.
    /// </summary>
    /// <param name="field">The Guid field to write.</param>
    /// <param name="itemIndex">The array item index (0-based)</param>
    /// <param name="value">The Guid value</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(GuidField field, int itemIndex, Guid value)
    {
        ValidateUniqueKey(field, itemIndex);
        _values.Add(SearchFieldValue.Guid(field, value, itemIndex));
        return this;
    }

    /// <summary>
    /// Adds an exact-match search field value (stores deterministic GUID hash) for a scalar (non-array) field.
    /// Use this with <see cref="ExactMatchField"/> for fast exact-match string lookups without storing the full string.
    /// </summary>
    /// <param name="field">The exact-match field to write.</param>
    /// <param name="value">The string value to hash</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(ExactMatchField field, string value)
    {
        ValidateUniqueKey(field, null);
        _values.Add(SearchFieldValue.ExactMatch(field, value));
        return this;
    }

    /// <summary>
    /// Adds an exact-match search field value (stores deterministic GUID hash) for an array item.
    /// Use this with <see cref="ExactMatchField"/> for fast exact-match string lookups without storing the full string.
    /// </summary>
    /// <param name="field">The exact-match field to write.</param>
    /// <param name="itemIndex">The array item index (0-based)</param>
    /// <param name="value">The string value to hash</param>
    /// <returns>This builder for method chaining</returns>
    /// <exception cref="InvalidOperationException">Thrown when a duplicate key (field path + itemIndex) is added</exception>
    public SearchFieldsBuilder Add(ExactMatchField field, int itemIndex, string value)
    {
        ValidateUniqueKey(field, itemIndex);
        _values.Add(SearchFieldValue.ExactMatch(field, value, itemIndex));
        return this;
    }

    /// <summary>
    /// Reserved field paths that cannot be used as user-defined search field names.
    /// These map to system columns on the entities table.
    /// </summary>
    private static readonly HashSet<string> ReservedFieldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        SystemFields.Created, SystemFields.LastUpdated,
        SystemFields.CreatedAttributeName, SystemFields.LastUpdatedAttributeName
    };

    /// <summary>
    /// Validates that the key (field.PathId + itemIndex) has not already been added.
    /// </summary>
    /// <param name="field">The field being written.</param>
    /// <param name="itemIndex">The optional item index</param>
    private void ValidateUniqueKey(Field field, int? itemIndex)
    {
        if (ReservedFieldNames.Contains(field.Path))
        {
            throw new ArgumentException($"Field path '{field.Path}' is reserved and cannot be used as a search field name.", nameof(field));
        }

        var key = new SearchFieldKey(field.PathId, itemIndex);
        if (!_keys.Add(key))
        {
            var indexInfo = itemIndex.HasValue ? $" with item index {itemIndex.Value}" : " (scalar field)";
            throw new ArgumentException($"Duplicate search field key detected: field path '{field.Path}'{indexInfo} has already been added.");
        }
    }

    /// <summary>
    /// Represents a unique key for a search field (field.PathId + itemIndex).
    /// </summary>
    private sealed record SearchFieldKey(Guid FieldPathId, int? ItemIndex);

    /// <summary>
    /// Builds the immutable <see cref="SearchFieldCollection"/> collection.
    /// </summary>
    /// <returns>An immutable SearchFields collection containing all added values</returns>
    public SearchFieldCollection Build() => new SearchFieldCollection(_values.ToArray());
}
