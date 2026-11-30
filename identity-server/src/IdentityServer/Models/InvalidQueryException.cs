// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.IdentityServer.Models;

/// <summary>
/// Why an <see cref="InvalidQueryException"/> was thrown.
/// </summary>
public enum InvalidQueryReason
{
    /// <summary>The name isn't a built-in field or a queryable extended attribute of the schema.</summary>
    UnknownAttribute,

    /// <summary>The name is an extended attribute, but the schema doesn't mark it queryable.</summary>
    AttributeNotQueryable,

    /// <summary>The name can't be sorted on: it's a built-in field that isn't a typed sort field, or it can hold more than one value.</summary>
    AttributeNotSortable,

    /// <summary>The entity, or this query, doesn't support filtering or sorting on extended attributes at all.</summary>
    NotSupported,

    /// <summary>The filter expression is malformed, uses unsupported syntax, or compares a field with a value of the wrong type.</summary>
    InvalidExpression,

    /// <summary>An extended attribute name can't be resolved without first stating the entity's schema type.</summary>
    SchemaTypeRequired
}

/// <summary>
/// Thrown by an admin <c>QueryAsync</c> when the filter or sort of a <see cref="QueryRequest{TFilter, TSort}"/>
/// can't be applied: the search expression is malformed, names an unknown or non-queryable field, compares a
/// field with a value of the wrong type, or the sort names a field that can't be sorted on.
/// The message states the reason; <see cref="Field"/> names the field, when the error is about one, and
/// <see cref="Reason"/> states why, for callers who want to branch on it without parsing the message.
/// </summary>
/// <remarks>
/// Derives from <see cref="ArgumentException"/>; <see cref="ArgumentException.ParamName"/> is always
/// <c>"request"</c>. Thrown before any data is read.
/// </remarks>
#pragma warning disable CA1032 // The standard constructors would allow creating it without a field or reason.
public sealed class InvalidQueryException : ArgumentException
{
    /// <summary>
    /// The field or attribute name, as written in the filter expression or sort, that the error is about,
    /// or <see langword="null"/> when the error is not about one field (for example a syntax error).
    /// </summary>
    public string? Field { get; }

    /// <summary>Why the filter or sort can't be applied.</summary>
    public InvalidQueryReason Reason { get; }

    /// <summary>
    /// Initializes a new instance of <see cref="InvalidQueryException"/>.
    /// </summary>
    /// <param name="reason">Why the filter or sort can't be applied.</param>
    /// <param name="field">The field the error is about, or <see langword="null"/>.</param>
    /// <param name="message">A message stating the reason.</param>
    /// <param name="inner">An optional inner exception.</param>
    public InvalidQueryException(InvalidQueryReason reason, string? field, string message, Exception? inner = null)
        : base(message, "request", inner)
    {
        Reason = reason;
        Field = field;
    }
}
#pragma warning restore CA1032
