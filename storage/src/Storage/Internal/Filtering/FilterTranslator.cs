// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Globalization;
using Duende.Storage.Internal.Filtering.Expressions;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;

namespace Duende.Storage.Internal.Filtering;

/// <summary>
/// Translates parsed filter expression trees into query filter expressions.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
public sealed class FilterTranslator
{
    private readonly IQueryAttributeTypeResolver _resolver;

    /// <summary>
    /// Initializes a new instance of <see cref="FilterTranslator"/>.
    /// </summary>
    /// <param name="resolver">The attribute type resolver for mapping attribute paths to fields.</param>
    public FilterTranslator(IQueryAttributeTypeResolver resolver) =>
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));

    /// <summary>
    /// Translates a filter string into a query filter expression.
    /// </summary>
    /// <param name="filter">The filter string to translate, or null for no filter.</param>
    /// <returns>The query filter expression, or null if the filter is empty.</returns>
    public IQueryFilterExpression? Translate(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return null;
        }

        var expression = FilterExpressionParser.Parse(filter);
        return Translate(expression);
    }

    /// <summary>
    /// Translates a parsed filter expression into a query filter expression.
    /// </summary>
    /// <param name="expression">The filter expression to translate.</param>
    /// <returns>The query filter expression.</returns>
    public IQueryFilterExpression Translate(FilterExpression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        return expression switch
        {
            ComparisonExpression comparison => TranslateComparison(comparison),
            LogicalExpression logical => TranslateLogical(logical),
            ComplexAttributeExpression complex => TranslateComplexAttribute(complex),
            _ => throw new NotSupportedException($"Unsupported expression type: {expression.GetType().Name}")
        };
    }

    private IQueryFilterExpression TranslateComparison(ComparisonExpression comparison)
    {
        var field = _resolver.ResolveField(comparison.AttributePath.Path);

        // A resolver that maps a system field path to a field with a different type than the system field's
        // declared type is a resolver bug, not an invalid filter: there is no well-formed filter string a
        // caller could write to avoid it, so this is InvalidOperationException, not FilterParseException.
        // Array element paths are relative names, not top-level system fields.
        if (_resolver is not ArrayElementResolver &&
            SystemFields.TryGetField(field.Path, out var systemField) && field.Type != systemField.Type)
        {
            throw new InvalidOperationException(
                $"Resolver misconfiguration: system field '{field.Path}' resolved to type {field.Type} ({field.GetType().Name}), but must resolve to {systemField.Type}.");
        }

        if (field is ExactMatchField exactMatchField)
        {
            return TranslateExactMatchComparison(exactMatchField, comparison.Operator, comparison.Value);
        }

        return comparison.Operator switch
        {
            ComparisonOperator.Equal => TranslateEqual(field, comparison.Value),
            ComparisonOperator.NotEqual => comparison.Value is null
                ? new PresentExpression(field)
                : new NotExpression(TranslateEqual(field, comparison.Value)),
            ComparisonOperator.Contains => TranslateStringOp(field, comparison.Value,
                static (sf, v) => new ContainsExpression(sf, v)),
            ComparisonOperator.StartsWith => TranslateStringOp(field, comparison.Value,
                static (sf, v) => new StartsWithExpression(sf, v)),
            ComparisonOperator.EndsWith => TranslateStringOp(field, comparison.Value,
                static (sf, v) => new EndsWithExpression(sf, v)),
            ComparisonOperator.GreaterThan => new GreaterThanExpression(field, ConvertValue(field, comparison.Value)),
            ComparisonOperator.GreaterThanOrEqual => new GreaterOrEqualExpression(field, ConvertValue(field, comparison.Value)),
            ComparisonOperator.LessThan => new LessThanExpression(field, ConvertValue(field, comparison.Value)),
            ComparisonOperator.LessThanOrEqual => new LessOrEqualExpression(field, ConvertValue(field, comparison.Value)),
            ComparisonOperator.Present => new PresentExpression(field),
            _ => throw new NotSupportedException($"Unsupported comparison operator: {comparison.Operator}")
        };
    }

    /// <summary>
    /// Exact-match fields (<see cref="ExactMatchField"/>) store only a deterministic hash of their value
    /// (<c>guid_value</c>), never the raw string (<c>string_value</c>). Only equality can be evaluated against
    /// a hash, so <c>eq</c>/<c>ne</c>/<c>pr</c> are the only operators supported; string operators (<c>co</c>,
    /// <c>sw</c>, <c>ew</c>) and ordering operators would otherwise silently compare the raw filter value
    /// against a hash column and never match.
    /// </summary>
    private static IQueryFilterExpression TranslateExactMatchComparison(ExactMatchField field, ComparisonOperator op, object? value) =>
        op switch
        {
            ComparisonOperator.Equal => value is null
                ? new NotExpression(new PresentExpression(field))
                : field.Equals(RequireExactMatchStringValue(field, value)),
            ComparisonOperator.NotEqual => value is null
                ? new PresentExpression(field)
                : new NotExpression(field.Equals(RequireExactMatchStringValue(field, value))),
            ComparisonOperator.Present => new PresentExpression(field),
            _ => throw new FilterParseException(
                $"Exact-match field '{field.Path}' only supports eq, ne and pr.")
        };

    private static string RequireExactMatchStringValue(Field field, object value)
    {
        if (value is not string stringValue)
        {
            throw new FilterParseException(
                $"Exact-match field '{field.Path}' requires a string value, but got {value.GetType().Name}.");
        }

        ValidateSearchableValue(field, stringValue);
        return stringValue;
    }

    /// <summary>
    /// Validates a filter literal as a searchable string (see <see cref="StringNormalization"/>), raising
    /// <see cref="FilterParseException"/> instead of letting <see cref="StringNormalization"/>'s
    /// <see cref="ArgumentException"/> escape as an uncaught exception. A filter literal can smuggle an
    /// invalid value (e.g. a literal U+0000 or a lone surrogate) past the lexer inside a quoted string.
    /// </summary>
    private static void ValidateSearchableValue(Field field, string value)
    {
        if (!StringNormalization.TryValidateSearchableString(value, out var reason))
        {
            throw new FilterParseException($"Filter value for '{field.Path}' is not a valid search string: {reason}");
        }
    }

    /// <summary>
    /// Converts a non-string filter literal (number/boolean) to the invariant string form it would have if
    /// typed as a quoted string literal, so <c>eq</c>/<c>ne</c> on a <see cref="StringField"/> or
    /// <see cref="StringArrayField"/> always compares the hash, never <c>string_value</c> - regardless of
    /// whether the caller quoted the value (e.g. <c>userName eq 3</c> must behave the same as
    /// <c>userName eq "3"</c>).
    /// </summary>
    private static string ToComparableStringLiteral(Field field, object value)
    {
        var literal = value switch
        {
            string s => s,
            bool b => b ? "true" : "false",
            int i => i.ToString(CultureInfo.InvariantCulture),
            long l => l.ToString(CultureInfo.InvariantCulture),
            double d => d.ToString(CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? throw new FilterParseException(
                $"Filter value for '{field.Path}' cannot be converted to a string: unsupported literal type {value.GetType().Name}.")
        };

        ValidateSearchableValue(field, literal);
        return literal;
    }


    private static IQueryFilterExpression TranslateEqual(Field field, object? value)
    {
        // title eq null → not present
        if (value is null)
        {
            return new NotExpression(new PresentExpression(field));
        }

        // For string array fields, "eq" means "any element equals the value". A non-string literal
        // (e.g. `tags eq 3`) is converted to its invariant string form first - see ToComparableStringLiteral -
        // so it goes through the same deterministic hash as a quoted literal.
        if (field is StringArrayField arrayField)
        {
            var literal = ToComparableStringLiteral(arrayField, value);
            return new ArrayContainsExpression(arrayField, StringNormalization.Value(literal, arrayField.Casing));
        }

        // String fields (scalar or multi-valued, e.g. SCIM emails[type eq "work"].value) must compare the
        // deterministic hash (guid_value), never the raw value (string_value): SQL Server's `=` ignores
        // trailing spaces under ANSI padding ("Bob" would match "Bob "), and raw comparison bypasses the
        // casing-aware hash that keeps sensitive string values from leaking via equality timing/matching.
        // StringField.Equals already produces an EqualExpression over guid_value; EqualExpression's own
        // handling of Field.IsMultiValued (item_index >= 0 vs. = -1) applies unchanged. A non-string literal
        // (e.g. `userName eq 3`) is converted to its invariant string form first, so it never falls through
        // to the generic EqualExpression below and compares string_value instead of the hash.
        if (field is StringField stringField)
        {
            var literal = ToComparableStringLiteral(stringField, value);
            return stringField.Equals(literal);
        }

        // For multi-valued fields resolved from schema (not StringArrayField), equality
        // works via the standard EqualExpression with IsMultiValued producing item_index >= 0
        return new EqualExpression(field, ConvertValue(field, value));
    }

    private static IQueryFilterExpression TranslateStringOp(
        Field field,
        object? value,
        Func<StringField, string, IQueryFilterExpression> factory)
    {
        if (value is not string stringValue)
        {
            throw new FilterParseException(
                $"String operator requires a string value, but got {value?.GetType().Name ?? "null"}");
        }

        // For string array fields, co/sw/ew match when at least one element contains, starts with or ends
        // with the value. Array elements are stored like multi-valued string values (normalized string_value
        // next to the hash, item_index >= 0, same field path identity), so a multi-valued StringField with
        // the same path and casing addresses exactly the same rows.
        var stringField = field switch
        {
            StringField s => s,
            StringArrayField arrayField => new StringField(arrayField.Path, isMultiValued: true, casing: arrayField.Casing),
            _ => throw new FilterParseException(
                $"String operator cannot be applied to field '{field.Path}' of type {field.Type}")
        };

        ValidateSearchableValue(stringField, stringValue);
        return factory(stringField, StringNormalization.Value(stringValue, stringField.Casing));
    }

    private IQueryFilterExpression TranslateLogical(LogicalExpression logical) =>
        logical.Operator switch
        {
            LogicalOperator.And => new AndExpression(Translate(logical.Left), Translate(logical.Right!)),
            LogicalOperator.Or => new OrExpression(Translate(logical.Left), Translate(logical.Right!)),
            LogicalOperator.Not => new NotExpression(Translate(logical.Left)),
            _ => throw new NotSupportedException($"Unsupported logical operator: {logical.Operator}")
        };

    private ArrayFilterExpression TranslateComplexAttribute(ComplexAttributeExpression complex)
    {
        var prefixedFilter = PrefixAttributePaths(complex.Filter, complex.AttributePath.Path);
        var scopedTranslator = new FilterTranslator(new ArrayElementResolver(_resolver, complex.AttributePath.Path));
        var innerFilter = scopedTranslator.Translate(prefixedFilter);
        return new ArrayFilterExpression(complex.AttributePath.Path, innerFilter);
    }

    private static FilterExpression PrefixAttributePaths(FilterExpression expression, string prefix) =>
        expression switch
        {
            ComparisonExpression comparison => new ComparisonExpression(
                new AttributePathExpression($"{prefix}.{comparison.AttributePath.Path}"),
                comparison.Operator,
                comparison.Value),
            LogicalExpression logical => logical.Operator == LogicalOperator.Not
                ? new LogicalExpression(LogicalOperator.Not, PrefixAttributePaths(logical.Left, prefix))
                : new LogicalExpression(logical.Operator,
                    PrefixAttributePaths(logical.Left, prefix),
                    PrefixAttributePaths(logical.Right!, prefix)),
            _ => expression
        };

    /// <summary>
    /// Wraps a resolver to strip the array prefix from resolved field paths.
    /// Inside an array filter, fields are per-element and the SQL builder
    /// re-adds the array prefix when building the query.
    /// </summary>
    private sealed class ArrayElementResolver(IQueryAttributeTypeResolver inner, string arrayPrefix) : IQueryAttributeTypeResolver
    {
        public Field ResolveField(string attributePath)
        {
            var field = inner.ResolveField(attributePath);
            var strippedPath = StripPrefix(field.Path);
            return field switch
            {
                StringField sf => new StringField(strippedPath, casing: sf.Casing),
                StringArrayField saf => new StringArrayField(strippedPath, casing: saf.Casing),
                ExactMatchField emf => new ExactMatchField(strippedPath, casing: emf.Casing),
                NumberField => new NumberField(strippedPath),
                BooleanField => new BooleanField(strippedPath),
                DateTimeField => new DateTimeField(strippedPath),
                GuidField => new GuidField(strippedPath),
                _ => field
            };
        }

        private string StripPrefix(string path)
        {
            var prefix = StringNormalization.UpperPath(arrayPrefix) + ".";
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? path[prefix.Length..]
                : path;
        }
    }

    private static object ConvertValue(Field field, object? value)
    {
        if (value is null)
        {
            throw new FilterParseException(
                $"Filter value for '{field.Path}' cannot be null for this operator.");
        }

        return field.Type switch
        {
            FieldType.String => ConvertStringValue(field, value),
            FieldType.Number => ConvertNumberValue(field, value),
            FieldType.Boolean => ConvertBooleanValue(field, value),
            FieldType.DateTime => ConvertDateTimeValue(field, value),
            _ => value
        };
    }

    private static string ConvertStringValue(Field field, object value)
    {
        var literal = value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture)!;
        ValidateSearchableValue(field, literal);
        return StringNormalization.Value(literal, field.Casing);
    }

    private static decimal ConvertNumberValue(Field field, object value) =>
        value switch
        {
            decimal d => d,
            int i => i,
            long l => l,
            double d => ParseDecimal(field, d.ToString(CultureInfo.InvariantCulture)),
            float f => ParseDecimal(field, f.ToString(CultureInfo.InvariantCulture)),
            string s => ParseDecimal(field, s),
            _ => throw new FilterParseException(
                $"Filter value for '{field.Path}' is not a valid {field.Type}: unsupported literal type {value.GetType().Name}.")
        };

    private static decimal ParseDecimal(Field field, string text)
    {
        if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var result))
        {
            return result;
        }

        throw new FilterParseException(
            $"Filter value for '{field.Path}' is not a valid {field.Type}: '{text}' is not a valid number.");
    }

    private static bool ConvertBooleanValue(Field field, object value) =>
        value switch
        {
            bool b => b,
            string s => bool.TryParse(s, out var parsed)
                ? parsed
                : throw new FilterParseException(
                    $"Filter value for '{field.Path}' is not a valid {field.Type}: '{s}' is not 'true' or 'false'."),
            _ => throw new FilterParseException(
                $"Filter value for '{field.Path}' is not a valid {field.Type}: unsupported literal type {value.GetType().Name}.")
        };

    private static DateTimeOffset ConvertDateTimeValue(Field field, object value) =>
        value switch
        {
            DateTimeOffset dto => dto,
            DateTime dt => new DateTimeOffset(dt, TimeSpan.Zero),
            // Use AssumeUniversal so date-only strings (e.g. "2024-01-01") are interpreted as UTC,
            // matching how DateOnly values are stored as DateTimeOffset at midnight UTC.
            string s => DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
                ? parsed
                : throw new FilterParseException(
                    $"Filter value for '{field.Path}' is not a valid {field.Type}: '{s}' is not a valid date/time."),
            _ => throw new FilterParseException(
                $"Filter value for '{field.Path}' is not a valid {field.Type}: unsupported literal type {value.GetType().Name}.")
        };
}
