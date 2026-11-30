// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

namespace Duende.IdentityServer.DataExtensions.Internal.Storage;

/// <summary>
/// Persisted representation of an <see cref="AttributeType"/>.
/// <c>EnumValues</c> and <c>ConstrainedValues</c> are reserved for future enum/constrained-string
/// attribute types and are currently always <c>null</c>.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
/// <param name="Kind">The attribute type kind (for example "Scalar", "Complex" or "List").</param>
/// <param name="ScalarDataType">The scalar data type, for a <c>Scalar</c> kind.</param>
/// <param name="EnumValues">Reserved for future enum attribute types; currently always <c>null</c>.</param>
/// <param name="ConstrainedValues">Reserved for future constrained-string attribute types; currently always <c>null</c>.</param>
/// <param name="Properties">The sub-properties, for a <c>Complex</c> kind.</param>
/// <param name="ElementType">The element type, for a <c>List</c> kind.</param>
/// <param name="CaseExact">
/// Whether the attribute's scalar String values are compared case-sensitively. Only applies to scalar String
/// attributes. Rows saved before this flag existed don't have it, so it deserializes as <c>false</c> for them.
/// </param>
internal sealed record AttributeTypeDso(
    string Kind,
    string? ScalarDataType,
    IReadOnlyList<EnumValueDso>? EnumValues,
    IReadOnlyList<string>? ConstrainedValues,
    Dictionary<string, ComplexPropertyDso>? Properties,
    AttributeTypeDso? ElementType,
    bool CaseExact = false);

/// <summary>
/// Persisted representation of a sub-property within a complex attribute type.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
internal sealed record ComplexPropertyDso(
    AttributeTypeDso Type,
    string? DisplayName,
    string? Description);
