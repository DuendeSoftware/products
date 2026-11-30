// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage.Internal.Filtering;
using Duende.Storage.Internal.Filtering.Expressions;

namespace Duende.UserManagement.Scim.Internal;

internal static class ScimFilterParser
{
    /// <summary>
    /// Parses a SCIM filter and removes <paramref name="schemaUrn"/> from its attribute paths, so an
    /// attribute given by its full schema name, for example
    /// <c>urn:ietf:params:scim:schemas:core:2.0:User:emails[type eq "work"]</c>, is translated the same
    /// as one given by its short name.
    /// </summary>
    internal static FilterExpression Parse(string filter, string schemaUrn) =>
        RemoveSchemaUrn(FilterExpressionParser.Parse(filter), schemaUrn);

    private static FilterExpression RemoveSchemaUrn(FilterExpression expression, string schemaUrn) =>
        expression switch
        {
            ComparisonExpression comparison => new ComparisonExpression(
                RemoveSchemaUrn(comparison.AttributePath, schemaUrn), comparison.Operator, comparison.Value),
            ComplexAttributeExpression complex => new ComplexAttributeExpression(
                RemoveSchemaUrn(complex.AttributePath, schemaUrn), complex.Filter),
            LogicalExpression logical => new LogicalExpression(
                logical.Operator,
                RemoveSchemaUrn(logical.Left, schemaUrn),
                logical.Right is null ? null : RemoveSchemaUrn(logical.Right, schemaUrn)),
            _ => expression
        };

    private static AttributePathExpression RemoveSchemaUrn(AttributePathExpression path, string schemaUrn) =>
        new(ScimAttributeName.RemoveSchemaUrn(path.Path, schemaUrn));
}
