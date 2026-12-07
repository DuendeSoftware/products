// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.Admin.Clients;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;

namespace Duende.IdentityServer.Stores.Storage.Clients;

internal sealed class ClientExtensionPropertyValidator(IReadOnlyAttributeSchema schema) : IConfigurationValidator<ClientConfiguration>
{
    public Task<IReadOnlyList<StorageError>> ValidateAsync(ClientConfiguration configuration, Ct ct)
    {
        if (configuration.ExtendedProperties.Count == 0 && !schema.AttributeDefinitions.Values.Any(d => d.IsRequired))
        {
            return Task.FromResult<IReadOnlyList<StorageError>>([]);
        }

        var attributes = new AttributeValueCollection();

        foreach (var attribute in configuration.ExtendedProperties)
        {
            attributes.Set(attribute);
        }

        // Todo: we should be able to show which properties have errors.
        if (!attributes.TryValidateAgainst(schema, out var errors))
        {
            return Task.FromResult<IReadOnlyList<StorageError>>([StorageError.ValidationFailed(string.Join("; ", errors))]);
        }

        if (ExtendedAttributeStorage.ValidateIndexable(SchemaId.Client, schema, attributes) is { } indexError)
        {
            return Task.FromResult<IReadOnlyList<StorageError>>([indexError]);
        }

        return Task.FromResult<IReadOnlyList<StorageError>>([]);
    }
}
