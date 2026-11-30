// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using Duende.IdentityServer.DataExtensions.Internal;

namespace Duende.IdentityServer.DataExtensions;

/// <summary>
///     An in-memory implementation of <see cref="ISchemaStore"/> that resolves schemas from
///     a fixed set of <see cref="SchemaConfiguration"/> objects provided at construction time.
///     Use this for deployments that define schemas in code or configuration.
/// </summary>
public sealed class InMemorySchemaStore : ISchemaStore
{
    private readonly Dictionary<SchemaId, IReadOnlyAttributeSchema> _schemas;

    /// <summary>
    ///     Initialises a new <see cref="InMemorySchemaStore"/> with the given schema configurations.
    /// </summary>
    /// <param name="schemas">The schemas to make available for resolution.</param>
    public InMemorySchemaStore(IEnumerable<SchemaConfiguration> schemas)
    {
        ArgumentNullException.ThrowIfNull(schemas);
        _schemas = new Dictionary<SchemaId, IReadOnlyAttributeSchema>();
        foreach (var schema in schemas)
        {
            ValidateNoReservedCodes(schema);
            ValidateNoUniqueNonScalar(schema);
            _schemas[schema.SchemaId] = SchemaConfigurationMapper.ToReadOnlySchema(schema);
        }
    }

    private static void ValidateNoUniqueNonScalar(SchemaConfiguration schema)
    {
        if (Internal.AttributeSchemaValidation.FindInvalidUniqueNonScalar(schema.AttributeDefinitions) is { } code)
        {
            throw new InvalidOperationException(
                $"Schema '{schema.SchemaId}' can't mark attribute '{code.Value}' as unique: a unique attribute must be a scalar type, not a complex or list type.");
        }
    }

    private static void ValidateNoReservedCodes(SchemaConfiguration schema)
    {
        var reserved = Internal.Storage.ReservedBuiltInFieldNames.ForSchema(schema.SchemaId);
        if (reserved is null)
        {
            return;
        }

        foreach (var attribute in schema.AttributeDefinitions)
        {
            if (reserved.TryGetValue(attribute.Code.Value, out var builtIn))
            {
                throw new InvalidOperationException(
                    $"Schema '{schema.SchemaId}' can't define attribute '{attribute.Code.Value}': " +
                    $"it is reserved for the built-in field '{builtIn}'.");
            }
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyAttributeSchema> GetAsync(SchemaId schemaId, Ct ct) =>
        Task.FromResult(_schemas.TryGetValue(schemaId, out var schema)
            ? schema
            : (IReadOnlyAttributeSchema)AttributeSchema.Empty);
}
