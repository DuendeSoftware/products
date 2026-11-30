// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Globalization;
using Duende.IdentityServer.DataExtensions;
using Duende.Storage.Internal.Filtering;
using Duende.Storage.Internal.Filtering.Expressions;

namespace Duende.UserManagement.Scim.Internal.Endpoints.Users;

internal static class ScimValueFilterEvaluator
{
    internal static bool Matches(FilterExpression filter, IReadOnlyDictionary<string, object> entry) =>
        filter switch
        {
            LogicalExpression { Operator: LogicalOperator.And } and => Matches(and.Left, entry) && Matches(and.Right!, entry),
            LogicalExpression { Operator: LogicalOperator.Or } or => Matches(or.Left, entry) || Matches(or.Right!, entry),
            LogicalExpression { Operator: LogicalOperator.Not } not => !Matches(not.Left, entry),
            ComparisonExpression comparison => Matches(comparison, entry),
            _ => false
        };

    private static bool Matches(ComparisonExpression comparison, IReadOnlyDictionary<string, object> entry)
    {
        var hasValue = TryGetProperty(entry, comparison.AttributePath.Path, out var actual);
        if (comparison.Operator == ComparisonOperator.Present)
        {
            return hasValue && actual is not null and not "";
        }

        if (comparison.Value is null)
        {
            return comparison.Operator switch
            {
                ComparisonOperator.Equal => !hasValue || actual is null,
                ComparisonOperator.NotEqual => hasValue && actual is not null,
                _ => false
            };
        }

        if (!hasValue)
        {
            return comparison.Operator == ComparisonOperator.NotEqual;
        }

        var expected = comparison.Value!;
        return comparison.Operator switch
        {
            ComparisonOperator.Equal => Compare(actual!, expected) is 0,
            ComparisonOperator.NotEqual => Compare(actual!, expected) is not 0,
            ComparisonOperator.GreaterThan => Compare(actual!, expected) is > 0,
            ComparisonOperator.GreaterThanOrEqual => Compare(actual!, expected) is >= 0,
            ComparisonOperator.LessThan => Compare(actual!, expected) is < 0,
            ComparisonOperator.LessThanOrEqual => Compare(actual!, expected) is <= 0,
            ComparisonOperator.Contains => actual is string text && expected is string part && text.Contains(part, StringComparison.OrdinalIgnoreCase),
            ComparisonOperator.StartsWith => actual is string text && expected is string prefix && text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase),
            ComparisonOperator.EndsWith => actual is string text && expected is string suffix && text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static int? Compare(object actual, object expected) => (actual, expected) switch
    {
        (string text, string expectedText) => string.Compare(text, expectedText, StringComparison.OrdinalIgnoreCase),
        (bool flag, bool expectedFlag) => flag.CompareTo(expectedFlag),
        (DateOnly date, string expectedText) when DateOnly.TryParse(expectedText, CultureInfo.InvariantCulture, DateTimeStyles.None, out var expectedDate) =>
            date.CompareTo(expectedDate),
        (DateTimeOffset dateTime, string expectedText) when DateTimeOffset.TryParse(expectedText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expectedDateTime) =>
            dateTime.CompareTo(expectedDateTime),
        _ when IsNumber(actual) && IsNumber(expected) =>
            Convert.ToDecimal(actual, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(expected, CultureInfo.InvariantCulture)),
        _ => null
    };

    private static bool IsNumber(object value) => value is int or long or decimal or double;

    private static bool TryGetProperty(IReadOnlyDictionary<string, object> entry, string name, out object? value)
    {
        if (entry.TryGetValue(name, out value))
        {
            return true;
        }

        if (AttributeCode.TryCreate(name, out var code))
        {
            foreach (var (key, stored) in entry)
            {
                if (AttributeCode.TryCreate(key, out var storedCode) && storedCode == code)
                {
                    value = stored;
                    return true;
                }
            }
        }

        value = null;
        return false;
    }
}
