// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Extensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage.ApiResources;
using Duende.IdentityServer.Stores.Storage.ApiScopes;
using Duende.IdentityServer.Stores.Storage.IdentityResources;
using Microsoft.Extensions.Logging;

namespace Duende.IdentityServer.Stores.Storage.Resources;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class StorageResourceStore(
    ApiResourceRepository apiResourceRepository,
    ApiScopeRepository apiScopeRepository,
    IdentityResourceRepository identityResourceRepository,
    ISchemaStore schemaStore,
    AttributeValueReader attributeValueReader,
    ILogger<StorageResourceStore> logger) : IResourceStore
{
    private const int PageSize = 200;

    public async Task<IReadOnlyCollection<IdentityResource>> FindIdentityResourcesByScopeNameAsync(IEnumerable<string> scopeNames, Ct ct)
    {
        using var activity = Tracing.StoreActivitySource.StartActivity("ResourceStore.FindIdentityResourcesByScopeName");

        var names = scopeNames.ToList();
        activity?.SetTag(Tracing.Properties.ScopeNames, names.ToSpaceSeparatedString());

        if (names.Count == 0)
        {
            return [];
        }

        var dsos = (await identityResourceRepository.FindByExactNamesAsync(names, ct)).Values;
        var schema = await schemaStore.GetAsync(SchemaId.IdentityResource, ct);
        var results = dsos.Select(dso => MapToIdentityResource(dso, schema, attributeValueReader)).ToList();

        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.IdentityResourcesFound(LogLevel.Debug, results.Select(x => x.Name));
        }

        return results;
    }

    public async Task<IReadOnlyCollection<ApiScope>> FindApiScopesByNameAsync(IEnumerable<string> scopeNames, Ct ct)
    {
        using var activity = Tracing.StoreActivitySource.StartActivity("ResourceStore.FindApiScopesByName");

        var names = scopeNames.ToList();
        activity?.SetTag(Tracing.Properties.ScopeNames, names.ToSpaceSeparatedString());

        if (names.Count == 0)
        {
            return [];
        }

        var dsos = (await apiScopeRepository.FindByExactNamesAsync(names, ct)).Values;
        var schema = await schemaStore.GetAsync(SchemaId.ApiScope, ct);
        var results = dsos.Select(dso => MapToApiScope(dso, schema, attributeValueReader)).ToList();

        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.ApiScopesFound(LogLevel.Debug, results.Select(x => x.Name));
        }

        return results;
    }

    public async Task<IReadOnlyCollection<ApiResource>> FindApiResourcesByScopeNameAsync(IEnumerable<string> scopeNames, Ct ct)
    {
        using var activity = Tracing.StoreActivitySource.StartActivity("ResourceStore.FindApiResourcesByScopeName");

        var names = scopeNames.ToList();
        activity?.SetTag(Tracing.Properties.ScopeNames, names.ToSpaceSeparatedString());

        if (names.Count == 0)
        {
            return [];
        }

        var apiResources = await apiResourceRepository.FindByScopeNamesAsync(names, ct);
        var results = await MapToApiResourcesAsync(apiResources.OrderBy(d => d.Name, StringComparer.Ordinal), null, ct);

        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.ApiResourcesFound(LogLevel.Debug, results.Select(x => x.Name));
        }

        return results;
    }

    public async Task<IReadOnlyCollection<ApiResource>> FindApiResourcesByNameAsync(IEnumerable<string> apiResourceNames, Ct ct)
    {
        using var activity = Tracing.StoreActivitySource.StartActivity("ResourceStore.FindApiResourcesByName");

        var names = apiResourceNames.ToList();
        activity?.SetTag(Tracing.Properties.ApiResourceNames, names.ToSpaceSeparatedString());

        if (names.Count == 0)
        {
            return [];
        }

        var dsos = await apiResourceRepository.FindByNamesAsync(names, ct);
        var results = await MapToApiResourcesAsync(dsos, null, ct);

        if (results.Count > 0)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.ApiResourcesFound(LogLevel.Debug, results.Select(x => x.Name));
            }
        }
        else
        {
            logger.ApiResourcesNotFound(LogLevel.Debug, names);
        }

        return results;
    }

    public async Task<Models.Resources> GetAllResourcesAsync(Ct ct)
    {
        using var activity = Tracing.StoreActivitySource.StartActivity("ResourceStore.GetAllResources");

        var identityResources = await GetAllIdentityResourcesAsync(ct);
        var apiResources = await GetAllApiResourcesAsync(ct);
        var apiScopes = await GetAllApiScopesAsync(ct);

        var result = new Models.Resources(identityResources, apiResources, apiScopes);

        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.AllResourcesFound(LogLevel.Debug,
                result.IdentityResources.Select(x => x.Name).Union(result.ApiScopes.Select(x => x.Name)),
                result.ApiResources.Select(x => x.Name));
        }

        return result;
    }

    private async Task<List<IdentityResource>> GetAllIdentityResourcesAsync(Ct ct)
    {
        var results = new List<IdentityResource>();
        var schema = await schemaStore.GetAsync(SchemaId.IdentityResource, ct);
        var pageNumber = 1;

        while (true)
        {
            var range = StorageDataRange.FromPage(pageNumber, PageSize);
            var result = await identityResourceRepository.QueryAsync(null, null, range, ct);

            foreach (var item in result.Items)
            {
                results.Add(MapToIdentityResource(item.Dso, schema, attributeValueReader));
            }

            if (!result.HasMoreData)
            {
                break;
            }

            pageNumber++;
        }

        return results;
    }

    private async Task<List<ApiResource>> GetAllApiResourcesAsync(Ct ct)
    {
        var results = new List<ApiResource>();
        var schema = await schemaStore.GetAsync(SchemaId.ApiResource, ct);
        var pageNumber = 1;

        while (true)
        {
            var range = StorageDataRange.FromPage(pageNumber, PageSize);
            var result = await apiResourceRepository.QueryAsync(null, null, range, ct);

            results.AddRange(await MapToApiResourcesAsync(result.Items.Select(item => item.Dso), schema, ct));

            if (!result.HasMoreData)
            {
                break;
            }

            pageNumber++;
        }

        return results;
    }

    private async Task<List<ApiScope>> GetAllApiScopesAsync(Ct ct)
    {
        var results = new List<ApiScope>();
        var schema = await schemaStore.GetAsync(SchemaId.ApiScope, ct);
        var pageNumber = 1;

        while (true)
        {
            var range = StorageDataRange.FromPage(pageNumber, PageSize);
            var result = await apiScopeRepository.QueryAsync(null, null, range, ct);

            foreach (var item in result.Items)
            {
                results.Add(MapToApiScope(item.Dso, schema, attributeValueReader));
            }

            if (!result.HasMoreData)
            {
                break;
            }

            pageNumber++;
        }

        return results;
    }

    private async Task<List<ApiResource>> MapToApiResourcesAsync(IEnumerable<ApiResourceDso.V1> dsos, IReadOnlyAttributeSchema? schema, Ct ct)
    {
        var dsoList = dsos.ToList();
        var scopesByResource = await apiResourceRepository.GetScopesByResourceAsync(dsoList.Select(d => d.Id), ct);
        var resolvedSchema = schema ?? await schemaStore.GetAsync(SchemaId.ApiResource, ct);

        return dsoList
            .Select(dso => MapToApiResource(dso, scopesByResource[dso.Id].Select(s => s.Name), resolvedSchema, attributeValueReader))
            .ToList();
    }

    private static ApiResource MapToApiResource(
        ApiResourceDso.V1 dso, IEnumerable<string> scopeNames, IReadOnlyAttributeSchema schema, AttributeValueReader attributeValueReader) => new()
    {
        Name = dso.Name,
        Enabled = dso.Enabled,
        DisplayName = dso.DisplayName,
        Description = dso.Description,
        ShowInDiscoveryDocument = dso.ShowInDiscoveryDocument,
        RequireResourceIndicator = dso.RequireResourceIndicator,
        UserClaims = new HashSet<string>(dso.UserClaims),
        Scopes = new HashSet<string>(scopeNames),
        AllowedAccessTokenSigningAlgorithms = new HashSet<string>(dso.AllowedAccessTokenSigningAlgorithms),
        Properties = EavPropertyMapper.ToProperties(attributeValueReader.Read(
            dso.ExtendedAttributeValues, schema, StoredAttributeOwner.ForApiResource(dso)).Values),
        ApiSecrets = dso.ApiSecrets.Select(s => new Secret
        {
            Value = s.Value,
            Description = s.Description,
            Expiration = s.Expiration,
            Type = s.Type
        }).ToList()
    };

    private static ApiScope MapToApiScope(ApiScopeDso.V1 dso, IReadOnlyAttributeSchema schema, AttributeValueReader attributeValueReader) => new()
    {
        Name = dso.Name,
        Enabled = dso.Enabled,
        DisplayName = dso.DisplayName,
        Description = dso.Description,
        ShowInDiscoveryDocument = dso.ShowInDiscoveryDocument,
        Required = dso.Required,
        Emphasize = dso.Emphasize,
        UserClaims = new HashSet<string>(dso.UserClaims),
        Properties = EavPropertyMapper.ToProperties(attributeValueReader.Read(
            dso.ExtendedAttributeValues, schema, StoredAttributeOwner.ForApiScope(dso)).Values),
    };

    private static IdentityResource MapToIdentityResource(
        IdentityResourceDso.V1 dso, IReadOnlyAttributeSchema schema, AttributeValueReader attributeValueReader) => new()
    {
        Name = dso.Name,
        Enabled = dso.Enabled,
        DisplayName = dso.DisplayName,
        Description = dso.Description,
        ShowInDiscoveryDocument = dso.ShowInDiscoveryDocument,
        Required = dso.Required,
        Emphasize = dso.Emphasize,
        UserClaims = new HashSet<string>(dso.UserClaims),
        Properties = EavPropertyMapper.ToProperties(attributeValueReader.Read(
            dso.ExtendedAttributeValues, schema, StoredAttributeOwner.ForIdentityResource(dso)).Values),
    };
}
