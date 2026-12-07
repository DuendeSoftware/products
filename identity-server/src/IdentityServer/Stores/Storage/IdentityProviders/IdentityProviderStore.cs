// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Models;
using Microsoft.Extensions.Logging;

namespace Duende.IdentityServer.Stores.Storage.IdentityProviders;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class IdentityProviderStore(
    IdentityProviderRepository repository,
    IIdentityProviderFactory identityProviderFactory,
    ISchemaStore schemaStore,
    AttributeValueReader attributeValueReader,
    ILogger<IdentityProviderStore> logger) : IIdentityProviderStore
{
    private const int PageSize = 200;

    /// <inheritdoc/>
    public async Task<IReadOnlyCollection<IdentityProviderName>> GetAllSchemeNamesAsync(Ct ct)
    {
        using var activity = Tracing.StoreActivitySource.StartActivity("IdentityProviderStore.GetAllSchemeNames");

        var names = new List<IdentityProviderName>();
        var pageNumber = 1;

        while (true)
        {
            var range = StorageDataRange.FromPage(pageNumber, PageSize);
            var result = await repository.QueryAsync(null, null, null, range, ct);

            foreach (var item in result.Items)
            {
                names.Add(new IdentityProviderName
                {
                    Scheme = item.Dso.Scheme,
                    DisplayName = item.Dso.DisplayName,
                    Enabled = item.Dso.Enabled
                });
            }

            if (!result.HasMoreData)
            {
                break;
            }

            pageNumber++;
        }

        logger.SchemesRetrieved(LogLevel.Debug, names.Count);

        return names;
    }

    /// <inheritdoc/>
    public async Task<IdentityProvider?> GetBySchemeAsync(string scheme, Ct ct)
    {
        using var activity = Tracing.StoreActivitySource.StartActivity("IdentityProviderStore.GetByScheme");
        activity?.SetTag(Tracing.Properties.Scheme, scheme);

        var result = await repository.TryReadBySchemeAsync(scheme, ct);
        if (result is null)
        {
            return null;
        }

        var dso = result.Value.Dso;
        var schema = await schemaStore.GetAsync(SchemaId.BuildIdentityProviderId(dso.Type), ct);
        var baseProvider = MapToBaseProvider(dso, schema, attributeValueReader);
        var provider = identityProviderFactory.Create(baseProvider);

        if (provider is null)
        {
            logger.IdentityProviderMappingFailed(LogLevel.Error, scheme, dso.Type);
            return baseProvider;
        }

        return provider;
    }

    private static IdentityProvider MapToBaseProvider(
        IdentityProviderDso.V1 dso, IReadOnlyAttributeSchema schema, AttributeValueReader attributeValueReader) =>
        new(dso.Type)
        {
            Scheme = dso.Scheme,
            DisplayName = dso.DisplayName,
            Enabled = dso.Enabled,
            Properties = EavPropertyMapper.ToProperties(attributeValueReader.Read(
                dso.ExtendedAttributeValues, schema, StoredAttributeOwner.ForIdentityProvider(dso)).Values)
        };
}
