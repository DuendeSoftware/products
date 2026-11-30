// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Data;
using System.Data.Common;
using Duende.Storage.Internal.Querying;
using Microsoft.Data.SqlClient;

namespace Duende.Storage.MsSql.Internal;

/// <summary>
/// SQL Server-specific SQL dialect implementation.
/// </summary>
internal sealed class MsSqlDialect : ISqlDialect
{
    public string TrueLiteral => "1=1";

    public string FalseLiteral => "1=0";

    // string_value has collation Latin1_General_100_BIN2 (V004), so plain LIKE already does a
    // byte-for-byte case-sensitive match and can seek on the column's index.
    public string BuildPatternPredicate(string columnExpression, PatternMatchKind kind, string value, bool negate, Func<object, string> addParameter)
    {
        var escaped = EscapeLikeWildcards(value);
        var pattern = kind switch
        {
            PatternMatchKind.Contains => $"%{escaped}%",
            PatternMatchKind.StartsWith => $"{escaped}%",
            _ => $"%{escaped}"
        };

        var param = addParameter(pattern);
        var op = negate ? "NOT LIKE" : "LIKE";
        return $"{columnExpression} {op} {param}";
    }

    // field_path_text (unlike string_value) was never given an explicit binary collation, so it still uses
    // the database's default collation. On an accent- and/or case-insensitive database collation, a plain
    // LIKE against it could match a differently-cased or accented sibling path. COLLATE here forces a
    // byte-for-byte ordinal comparison for this one predicate, without altering the column's declared
    // collation.
    public string OrdinalTextColumn(string columnExpression) => $"{columnExpression} COLLATE Latin1_General_100_BIN2";

    private static string EscapeLikeWildcards(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        // SQL Server uses brackets to escape special characters
        return value
            .Replace("[", "[[]", StringComparison.OrdinalIgnoreCase)
            .Replace("%", "[%]", StringComparison.OrdinalIgnoreCase)
            .Replace("_", "[_]", StringComparison.OrdinalIgnoreCase);
    }

    public string QuoteIdentifier(string identifier) => $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";

    public void AddParameter(DbCommand command, string name, object value)
    {
        var sqlCommand = (SqlCommand)command;

        // Handle DateTimeOffset with explicit type
        if (value is DateTimeOffset dto)
        {
            var param = sqlCommand.Parameters.AddWithValue(name, dto);
            param.SqlDbType = SqlDbType.DateTimeOffset;
        }
        else if (value is DateTime dt)
        {
            // Convert to DateTimeOffset assuming UTC
            var param = sqlCommand.Parameters.AddWithValue(name, new DateTimeOffset(dt, TimeSpan.Zero));
            param.SqlDbType = SqlDbType.DateTimeOffset;
        }
        else
        {
            _ = sqlCommand.Parameters.AddWithValue(name, value);
        }
    }
}
