// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using Duende.Storage.Internal.Querying.Fields;

namespace Duende.IdentityServer.DataExtensions.Internal.Storage;

/// <summary>
/// Builds the <see cref="Field"/> for a dynamic attribute's scalar data type. Used both when writing
/// search field values (UserProfileRepository) and
/// when resolving a query or sort path to a field (<see cref="AttributeTypeResolver"/>), so a field's path,
/// type and <see cref="StringCasing"/> can never diverge between writing and querying.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
internal static class AttributeFieldFactory
{
    /// <summary>
    /// Creates the field for a scalar attribute at the given path.
    /// </summary>
    /// <param name="dataType">The scalar data type.</param>
    /// <param name="path">The field path.</param>
    /// <param name="isMultiValued">Whether the field is multi-valued (part of a list).</param>
    /// <param name="caseExact">
    /// Whether string values are compared case-sensitively. Only meaningful when <paramref name="dataType"/>
    /// is <see cref="ScalarDataType.String"/>.
    /// </param>
    public static Field CreateField(ScalarDataType dataType, string path, bool isMultiValued, bool caseExact = false) =>
        dataType switch
        {
            ScalarDataType.Boolean => new BooleanField(path, isMultiValued),
            ScalarDataType.Date => new DateTimeField(path, isMultiValued),
            ScalarDataType.DateTime => new DateTimeField(path, isMultiValued),
            ScalarDataType.Decimal => new NumberField(path, isMultiValued),
            ScalarDataType.Integer => new NumberField(path, isMultiValued),
            ScalarDataType.String => new StringField(path, isMultiValued, caseExact ? StringCasing.Sensitive : StringCasing.Insensitive),
            _ => throw new NotSupportedException($"Unsupported schema attribute data type: {dataType} for path {path}")
        };
}
