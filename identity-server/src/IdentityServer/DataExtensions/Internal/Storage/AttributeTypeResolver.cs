// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using Duende.IdentityServer.Models;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;

namespace Duende.IdentityServer.DataExtensions.Internal.Storage;

/// <summary>
/// Resolves query attribute paths to Faro Field types based on the dynamic user schema.
/// Unlike other <see cref="IQueryAttributeTypeResolver"/> implementations which map fixed schema attributes,
/// this resolver dynamically maps user-defined schema attributes to their Faro field types.
/// Supports dotted paths (e.g., <c>address.city</c>, <c>phones.type</c>) for complex and list types.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
internal sealed class AttributeTypeResolver : IQueryAttributeTypeResolver
{
    /// <summary>
    /// The reserved search field path that carries a copy of the user's active state on the
    /// profile record. A missing value means active (the profile was written before this field
    /// existed).
    /// </summary>
    internal const string ActiveFieldPath = "$user.active";

    private readonly IReadOnlyDictionary<AttributeCode, AttributeDefinition> _attributeDefinitions;

    /// <summary>
    /// Creates a new resolver with the given user schema attribute definitions.
    /// </summary>
    /// <param name="attributeDefinitions">The schema attribute definitions for the user schema.</param>
    public AttributeTypeResolver(
        IReadOnlyDictionary<AttributeCode, AttributeDefinition> attributeDefinitions) =>
        _attributeDefinitions = attributeDefinitions ?? throw new ArgumentNullException(nameof(attributeDefinitions));

    /// <inheritdoc />
    public Field ResolveField(string attributePath)
    {
        var normalized = attributePath.Trim();

        // The user's active state is copied onto the profile record so it can be filtered and
        // sorted on alongside profile attributes. A missing value means active.
        if (string.Equals(normalized, "active", StringComparison.OrdinalIgnoreCase))
        {
            return new BooleanField(ActiveFieldPath);
        }

        // Handle system timestamp fields
        if (string.Equals(normalized, SystemFields.CreatedAttributeName, StringComparison.OrdinalIgnoreCase))
        {
            return SystemFields.CreatedAtField;
        }
        if (string.Equals(normalized, SystemFields.LastUpdatedAttributeName, StringComparison.OrdinalIgnoreCase))
        {
            return SystemFields.LastUpdatedAtField;
        }

        return ResolveSchemaAttribute(_attributeDefinitions, attributePath, normalized, entityNoun: "user");
    }

    /// <summary>
    /// Resolves a (possibly dotted) path to a queryable attribute of a schema to the <see cref="Field"/> its
    /// values are indexed under. The field path is the attribute path itself: extended attributes are
    /// indexed under their bare attribute code, exactly like built-in fields, so the same walk serves user
    /// profiles and every other admin entity.
    /// </summary>
    /// <exception cref="InvalidQueryException">The path names no queryable attribute, or no scalar inside one.</exception>
    internal static Field ResolveSchemaAttribute(
        IReadOnlyDictionary<AttributeCode, AttributeDefinition> attributeDefinitions,
        string attributePath,
        string normalized,
        string entityNoun)
    {
        // Split on '.' to handle dotted paths (e.g., "address.city", "phones.type")
        var segments = normalized.Split('.');
        var rootSegment = segments[0];

        // Resolve the root attribute from dynamic schema
        if (!AttributeCode.TryCreate(rootSegment, out var schemaCode) ||
            !attributeDefinitions.TryGetValue(schemaCode, out var definition))
        {
            throw new InvalidQueryException(InvalidQueryReason.UnknownAttribute, attributePath,
                $"Unknown {entityNoun} attribute: {attributePath}");
        }

        if (!definition.IsQueryable)
        {
            throw new InvalidQueryException(InvalidQueryReason.AttributeNotQueryable, attributePath,
                $"Attribute '{attributePath}' is not queryable and cannot be used in filter or sort expressions.");
        }

        // Walk the remaining segments through the type tree
        var isArray = false;
        var currentType = definition.AttributeType;

        for (var i = 1; i < segments.Length; i++)
        {
            var segment = segments[i];

            // Unwrap any list wrapper before navigating into the segment
            if (currentType is ListAttributeType listWrapper)
            {
                isArray = true;
                currentType = listWrapper.ElementType;
            }

            switch (currentType)
            {
                case ComplexAttributeType complex:
                    if (!complex.TryGetProperty(segment, out _, out var prop))
                    {
                        throw new InvalidQueryException(InvalidQueryReason.UnknownAttribute, attributePath,
                            $"Unknown property '{segment}' on complex attribute '{attributePath}'.");
                    }
                    currentType = prop.Type;
                    break;

                default:
                    throw new InvalidQueryException(InvalidQueryReason.AttributeNotSortable, attributePath,
                        $"Cannot navigate into segment '{segment}' of type '{currentType.GetType().Name}' in path '{attributePath}'.");
            }
        }

        // Unwrap any trailing list wrapper (e.g., root type is List<scalar> with no sub-path).
        // For a root list attribute (e.g., "tags" where tags: List<string>), we resolve to a
        // multi-valued field so the evaluator checks all array-indexed entries.
        if (currentType is ListAttributeType trailingList)
        {
            isArray = true;
            currentType = trailingList.ElementType;
        }

        return MapToField(currentType, normalized, isArray);
    }

    private static Field MapToField(AttributeType type, string fullPath, bool isArray) =>
        type switch
        {
            ScalarAttributeType scalar => AttributeFieldFactory.CreateField(scalar.DataType, fullPath, isArray, scalar.Casing == AttributeCasing.Sensitive),

            ComplexAttributeType => throw new InvalidQueryException(InvalidQueryReason.AttributeNotSortable, fullPath,
                $"Cannot query a complex attribute directly at path '{fullPath}'. Use a sub-property path."),

            ListAttributeType => throw new InvalidQueryException(InvalidQueryReason.AttributeNotSortable, fullPath,
                $"Cannot query a list attribute directly at path '{fullPath}'. Use a sub-property path."),

            _ => throw new InvalidQueryException(InvalidQueryReason.InvalidExpression, fullPath,
                $"Unsupported schema attribute type: {type.GetType().Name}")
        };

    /// <summary>
    /// A user is active by default, so a profile written before the "$user.active" search field
    /// existed has no value for it. "active eq true" (and "ne false") must therefore also match a
    /// missing value, so a plain equality against <c>true</c> on that field is rewritten as
    /// "not(equal false)" instead. Every user has a state (set or defaulted), so "active pr" always
    /// matches, independent of whether the field has a stored value. Used by every query path that
    /// filters user profiles (<c>UserProfileRepository</c> and <c>UserProfileReader</c>).
    /// </summary>
    internal static IQueryFilterExpression RewriteActiveComparisons(IQueryFilterExpression expression) =>
        expression switch
        {
            EqualExpression { Value: true } eq when eq.Field.Path == ActiveFieldPathNormalized =>
                new NotExpression(((BooleanField)eq.Field).Equals(false)),
            PresentExpression pr when pr.Field.Path == ActiveFieldPathNormalized =>
                AllExpression.Instance,
            AndExpression and => new AndExpression(and.Parts.Select(RewriteActiveComparisons).ToList()),
            OrExpression or => new OrExpression(or.Parts.Select(RewriteActiveComparisons).ToList()),
            NotExpression not => new NotExpression(RewriteActiveComparisons(not.Inner)),
            _ => expression
        };

    private static readonly string ActiveFieldPathNormalized = new BooleanField(ActiveFieldPath).Path;
}
