// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

namespace Duende.IdentityServer.DataExtensions.Internal;

/// <summary>
/// Validation shared by every place an <see cref="AttributeDefinition"/> is registered into a schema: runtime
/// registration through <see cref="AttributeSchema.AddAttributeDefinition"/>, storage-backed schema admin
/// (<see cref="StorageSchemaAdmin"/>), and code-configured schemas (<see cref="InMemorySchemaStore"/>). Keeps
/// the "unique complex/list attribute" rule in one place so every registration path rejects it the same way.
/// </summary>
internal static class AttributeSchemaValidation
{
    /// <summary>
    /// Finds the first attribute definition in <paramref name="definitions"/> that marks a
    /// <see cref="ComplexAttributeType"/> or <see cref="ListAttributeType"/> attribute as unique: the unique-key
    /// writer formats non-scalar values with <c>ToString()</c>, so two different lists or complex values can
    /// collide and produce a false duplicate-value error.
    /// </summary>
    /// <returns>The first offending definition's code, or <see langword="null"/> when none is invalid.</returns>
    internal static AttributeCode? FindInvalidUniqueNonScalar(IEnumerable<AttributeDefinition> definitions)
    {
        foreach (var definition in definitions)
        {
            if (definition.IsUnique && definition.AttributeType is ComplexAttributeType or ListAttributeType)
            {
                return definition.Code;
            }
        }

        return null;
    }
}
