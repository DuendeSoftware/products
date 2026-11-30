// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Data.Common;
using System.Text;
using Duende.Storage.Internal.Querying;
using Microsoft.Data.Sqlite;

namespace Duende.Storage.Sqlite.Internal;

/// <summary>
/// SQLite-specific SQL dialect implementation.
/// </summary>
internal sealed class SqliteDialect : ISqlDialect
{
    public string TrueLiteral => "1";

    public string FalseLiteral => "0";

    // string_value is already binary (SQLite's default BINARY collation). SQLite's LIKE is always
    // ASCII case-insensitive (there is no way to make it case-sensitive, even with a BINARY column),
    // so use GLOB instead — it is case-sensitive and matches byte-for-byte. GLOB has no ESCAPE
    // clause, so wildcards ('*', '?') and the escape character ('[') are escaped with GLOB's own
    // bracket syntax rather than reusing the LIKE escaping used by the other dialects.
    public string BuildPatternPredicate(string columnExpression, PatternMatchKind kind, string value, bool negate, Func<object, string> addParameter)
    {
        var escaped = EscapeGlobWildcards(value);
        var pattern = kind switch
        {
            PatternMatchKind.Contains => $"*{escaped}*",
            PatternMatchKind.StartsWith => $"{escaped}*",
            _ => $"*{escaped}"
        };

        var param = addParameter(pattern);
        var op = negate ? "NOT GLOB" : "GLOB";
        return $"{columnExpression} {op} {param}";
    }

    private static string EscapeGlobWildcards(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            _ = sb.Append(c switch
            {
                '*' => "[*]",
                '?' => "[?]",
                '[' => "[[]",
                _ => c.ToString()
            });
        }

        return sb.ToString();
    }

    public object FieldPathToParameterValue(Guid fieldPathId) => fieldPathId.ToByteArray();

    public void AddParameter(DbCommand command, string name, object value)
    {
        var sqliteCommand = (SqliteCommand)command;

        _ = value switch
        {
            DateTimeOffset dto => sqliteCommand.Parameters.AddWithValue(name, dto.UtcDateTime.ToString("O")),
            DateTime dt => sqliteCommand.Parameters.AddWithValue(name, new DateTimeOffset(dt, TimeSpan.Zero).UtcDateTime.ToString("O")),
            Guid guid => sqliteCommand.Parameters.AddWithValue(name, guid.ToString()),
            bool b => sqliteCommand.Parameters.AddWithValue(name, b ? 1 : 0),
            _ => sqliteCommand.Parameters.AddWithValue(name, value)
        };
    }
}
