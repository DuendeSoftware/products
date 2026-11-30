// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Data.Common;

namespace Duende.Storage.Internal.Querying;

/// <summary>
/// The kind of substring pattern match requested of <see cref="ISqlDialect.BuildPatternPredicate"/>.
/// </summary>
internal enum PatternMatchKind
{
    /// <summary>Matches values that contain the given substring anywhere.</summary>
    Contains,

    /// <summary>Matches values that start with the given substring.</summary>
    StartsWith,

    /// <summary>Matches values that end with the given substring.</summary>
    EndsWith
}

/// <summary>
/// Defines SQL dialect-specific behavior for query building.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
internal interface ISqlDialect
{
    /// <summary>
    /// Builds a case-sensitive substring pattern-match predicate (Contains/StartsWith/EndsWith) against
    /// <paramref name="columnExpression"/>, a binary-collated string column (e.g. "sv0.string_value").
    /// <paramref name="value"/> is the raw, unescaped substring to match — callers normalize casing before
    /// calling this method (an Insensitive field's value is already upper-cased on both sides), this method
    /// only ever does a byte-for-byte case-sensitive match. Implementations escape wildcard characters and
    /// call <paramref name="addParameter"/> for every value they need bound as a command parameter;
    /// <paramref name="addParameter"/> returns the parameter placeholder (e.g. "@value_0") to splice into
    /// the returned SQL. When <paramref name="negate"/> is true, the predicate matches values that do NOT
    /// satisfy the pattern.
    /// </summary>
    string BuildPatternPredicate(string columnExpression, PatternMatchKind kind, string value, bool negate, Func<object, string> addParameter);

    /// <summary>
    /// Wraps a text column expression that does not have an explicit binary/ordinal collation (e.g.
    /// <c>field_path_text</c>, which uses the database's default collation rather than the explicit binary
    /// collation <c>string_value</c> has) so that a subsequent <see cref="BuildPatternPredicate"/> call
    /// against it is a byte-for-byte, case- and accent-sensitive match regardless of the database's default
    /// collation. The default implementation returns the expression unchanged, correct for dialects whose
    /// plain text comparison is already ordinal (SQLite: default BINARY collation; Oracle: the session pins
    /// NLS_COMP/NLS_SORT=BINARY).
    /// </summary>
    string OrdinalTextColumn(string columnExpression) => columnExpression;

    /// <summary>
    /// Adds a parameter to the command, handling type-specific conversions.
    /// Implementations should handle DateTimeOffset, DateTime, and other types appropriately.
    /// </summary>
    void AddParameter(DbCommand command, string name, object value);

    /// <summary>
    /// Converts a field path GUID to the appropriate parameter value for the dialect.
    /// SQLite stores field paths as BLOBs (byte arrays), while other dialects use the native GUID type.
    /// </summary>
    object FieldPathToParameterValue(Guid fieldPathId) => fieldPathId;

    /// <summary>
    /// Gets the SQL literal for TRUE.
    /// PostgreSQL: "TRUE", MSSQL: "1=1"
    /// </summary>
    string TrueLiteral { get; }

    /// <summary>
    /// Gets the SQL literal for FALSE.
    /// PostgreSQL: "FALSE", MSSQL: "1=0"
    /// </summary>
    string FalseLiteral { get; }

    /// <summary>
    /// Quotes a SQL identifier (schema name or table name) using the dialect's quoting style.
    /// SQL Server uses square brackets ([identifier]), PostgreSQL uses double quotes ("identifier"),
    /// and SQLite returns the identifier unchanged.
    /// </summary>
    string QuoteIdentifier(string identifier) => identifier;

    /// <summary>
    /// Whether this dialect supports native <c>NULLS FIRST</c>/<c>NULLS LAST</c> ORDER BY syntax.
    /// PostgreSQL and Oracle support it natively; SQLite and SQL Server emulate null ordering with a
    /// <c>CASE WHEN ... IS NULL</c> expression instead.
    /// </summary>
    bool SupportsNullsOrdering => false;
}
