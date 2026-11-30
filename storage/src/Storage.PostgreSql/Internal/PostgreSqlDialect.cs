// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Data.Common;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Querying;
using Npgsql;
using NpgsqlTypes;

namespace Duende.Storage.PostgreSql.Internal;

/// <summary>
/// PostgreSQL-specific SQL dialect implementation.
/// </summary>
internal sealed class PostgreSqlDialect : ISqlDialect
{
    public string TrueLiteral => "TRUE";

    public string FalseLiteral => "FALSE";

    public bool SupportsNullsOrdering => true;

    // string_value has collation "C" (V004), so plain LIKE already does a byte-for-byte
    // case-sensitive match. A parameterized LIKE pattern (value only known at execution time) can't be
    // sargued by a generic query plan, so PostgreSQL may seq-scan even though the column is indexed.
    // For a non-negated StartsWith, add a range predicate (string_value >= lo AND string_value < hi)
    // that the index can seek on; keep the LIKE as the authoritative recheck in case the C# upper-bound
    // computation and PostgreSQL's "C" collation ever disagree on an edge case. Contains/EndsWith have
    // no usable leading anchor, so they stay plain LIKE.
    public string BuildPatternPredicate(string columnExpression, PatternMatchKind kind, string value, bool negate, Func<object, string> addParameter)
    {
        var escaped = EscapeLikeWildcards(value);
        var pattern = kind switch
        {
            PatternMatchKind.Contains => $"%{escaped}%",
            PatternMatchKind.StartsWith => $"{escaped}%",
            _ => $"%{escaped}"
        };

        if (kind == PatternMatchKind.StartsWith && !negate)
        {
            var patternParam = addParameter(pattern);
            var upperBound = StringNormalization.PrefixUpperBound(value);
            if (upperBound is not null)
            {
                var loParam = addParameter(value);
                var hiParam = addParameter(upperBound);
                return $"({columnExpression} >= {loParam} AND {columnExpression} < {hiParam} AND {columnExpression} LIKE {patternParam})";
            }

            return $"{columnExpression} LIKE {patternParam}";
        }

        var param = addParameter(pattern);
        var op = negate ? "NOT LIKE" : "LIKE";
        return $"{columnExpression} {op} {param}";
    }

    // field_path_text (unlike string_value) was never given an explicit collation, so it still uses the
    // database's default collation. On an accent- and/or case-insensitive database collation, a plain LIKE
    // against it could match a differently-cased or accented sibling path. COLLATE "C" here forces a
    // byte-for-byte ordinal comparison for this one predicate, without altering the column's declared
    // collation.
    public string OrdinalTextColumn(string columnExpression) => $"{columnExpression} COLLATE \"C\"";

    private static string EscapeLikeWildcards(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        // PostgreSQL uses backslash as escape character
        // Replace backslash first to avoid double-escaping
        return value
            .Replace("\\", "\\\\", StringComparison.OrdinalIgnoreCase)
            .Replace("%", "\\%", StringComparison.OrdinalIgnoreCase)
            .Replace("_", "\\_", StringComparison.OrdinalIgnoreCase);
    }

    public string QuoteIdentifier(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    public void AddParameter(DbCommand command, string name, object value)
    {
        var npgsqlCommand = (NpgsqlCommand)command;

        // Handle DateTimeOffset and DateTime with explicit type
        if (value is DateTime dt)
        {
            _ = npgsqlCommand.Parameters.AddWithValue(name, NpgsqlDbType.TimestampTz, dt);
        }
        else if (value is DateTimeOffset dto)
        {
            _ = npgsqlCommand.Parameters.AddWithValue(name, NpgsqlDbType.TimestampTz, dto.UtcDateTime);
        }
        else
        {
            _ = npgsqlCommand.Parameters.AddWithValue(name, value);
        }
    }
}
