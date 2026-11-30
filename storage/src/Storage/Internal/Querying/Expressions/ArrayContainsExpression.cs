// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Fields;

namespace Duende.Storage.Internal.Querying.Expressions;

/// <summary>
/// Expression that checks if a string array field contains an element equal to the specified value.
/// Generates an EXISTS subquery with item_index >= 0 to match any array element.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
public sealed record ArrayContainsExpression : IQueryExpression, IQueryFilterExpression
{
    /// <summary>Gets the string array field to search.</summary>
    public StringArrayField Field { get; }

    /// <summary>Gets the value to search for.</summary>
    public string Value { get; }

    /// <summary>
    /// Initializes a new instance of <see cref="ArrayContainsExpression"/>.
    /// </summary>
    /// <param name="field">The string array field to search.</param>
    /// <param name="value">The value to search for.</param>
    internal ArrayContainsExpression(StringArrayField field, string value)
    {
        Field = field;
        Value = value;
    }
}
