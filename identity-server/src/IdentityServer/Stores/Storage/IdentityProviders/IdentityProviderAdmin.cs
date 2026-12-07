// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.IdentityProviders;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Internal;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Validation;
using Duende.Storage.Internal.Operations;
using Microsoft.Extensions.Logging;

namespace Duende.IdentityServer.Stores.Storage.IdentityProviders;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class IdentityProviderAdmin(
    IdentityProviderRepository repository,
    ISchemaStore schemaStore,
    IIdentityProviderConfigurationValidator validator,
    IIdentityProviderFactory identityProviderFactory,
    ILogger<IdentityProviderAdmin> logger,
    AttributeValueReader attributeValueReader) : IIdentityProviderAdmin
{
    public async Task<SaveResult<IdentityProviderId>> CreateAsync(CreateIdentityProvider provider, Ct ct)
    {
        logger.CreatingProvider(LogLevel.Debug, provider.Scheme);

        var structuralError = ValidateStructure(provider.Scheme, provider.Type);
        if (structuralError is not null)
        {
            return SaveResult.Failure<IdentityProviderId>(structuralError);
        }

        var extendedPropertiesError = await ValidateExtendedPropertiesAsync(provider.Type, provider.ExtendedProperties, ct);
        if (extendedPropertiesError.Error is not null)
        {
            return SaveResult.Failure<IdentityProviderId>(extendedPropertiesError.Error);
        }

        var validationError = await RunValidatorAsync(provider.Scheme, provider.DisplayName, provider.Enabled, provider.Type, provider.ExtendedProperties, ct);
        if (validationError is not null)
        {
            return SaveResult.Failure<IdentityProviderId>(validationError);
        }

        var id = Duende.Storage.UuidV7.New();
        var dso = MapToDso(id.Value, provider.Scheme, provider.DisplayName, provider.Enabled, provider.Type, provider.ExtendedProperties, extendedPropertiesError.Schema);

        var result = await repository.CreateAsync(id, dso, ct);

        return result.Kind switch
        {
            IdentityProviderBatchOutcomeKind.Success => LogAndReturn(
                SaveResult.Success<IdentityProviderId>(id.Value, (DataVersion)(1)),
                () => logger.ProviderCreated(LogLevel.Debug, id.Value, provider.Scheme)),
            IdentityProviderBatchOutcomeKind.AttributeConflict => SaveResult.Failure<IdentityProviderId>(result.Error!),
            IdentityProviderBatchOutcomeKind.AlreadyExists or IdentityProviderBatchOutcomeKind.KeyConflict =>
                LogAndReturn<SaveResult<IdentityProviderId>>(
                    SaveResult.Failure<IdentityProviderId>(StorageError.AlreadyExists("identity_provider", provider.Scheme)),
                    () => logger.ProviderAlreadyExists(LogLevel.Warning, provider.Scheme)),
            _ => throw new InvalidOperationException($"Unexpected IdentityProviderBatchOutcomeKind: {result.Kind}")
        };
    }

    public async Task<GetResult<IdentityProviderConfiguration>> GetAsync(IdentityProviderId id, Ct ct)
    {
        var idValue = id.Value;
        var result = await repository.TryReadByIdAsync(idValue, ct);
        if (result is null)
        {
            logger.ProviderNotFound(LogLevel.Debug, idValue);
            return GetResult.NotFound<IdentityProviderConfiguration>();
        }

        var (dso, version, timestamps) = result.Value;
        var schema = await schemaStore.GetAsync(SchemaId.BuildIdentityProviderId(dso.Type), ct);
        return GetResult.Found(MapToConfiguration(dso, schema, timestamps), (DataVersion)(version));
    }

    public async Task<GetResult<IdentityProviderConfiguration>> GetBySchemeAsync(string scheme, Ct ct)
    {
        var result = await repository.TryReadBySchemeAsync(scheme, ct);
        if (result is null)
        {
            logger.ProviderSchemeNotFound(LogLevel.Debug, scheme);
            return GetResult.NotFound<IdentityProviderConfiguration>();
        }

        var (dso, version, timestamps) = result.Value;
        var schema = await schemaStore.GetAsync(SchemaId.BuildIdentityProviderId(dso.Type), ct);
        return GetResult.Found(MapToConfiguration(dso, schema, timestamps), (DataVersion)(version));
    }

    public async Task<GetResult<IdentityProviderConfiguration>> GetByAttributeAsync(SchemaId schemaId, AttributeCode code, object value, Ct ct)
    {
        var providerType = ResolveProviderType(schemaId);
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(value);

        var result = await repository.TryReadByAttributeAsync(providerType, code, value, ct);
        if (result is null)
        {
            return GetResult.NotFound<IdentityProviderConfiguration>();
        }

        var (dso, version, timestamps) = result.Value;
        var schema = await schemaStore.GetAsync(SchemaId.BuildIdentityProviderId(dso.Type), ct);
        return GetResult.Found(MapToConfiguration(dso, schema, timestamps), (DataVersion)(version));
    }

    public async Task<SaveResult<IdentityProviderId>> UpdateAsync(IdentityProviderId id, UpdateIdentityProvider provider, DataVersion expectedVersion, Ct ct)
    {
        var idValue = id.Value;
        logger.UpdatingProvider(LogLevel.Debug, idValue);

        var structuralError = ValidateStructure(provider.Scheme, provider.Type);
        if (structuralError is not null)
        {
            return SaveResult.Failure<IdentityProviderId>(structuralError);
        }

        var existing = await repository.TryReadByIdAsync(idValue, ct);
        if (existing is null)
        {
            logger.ProviderNotFound(LogLevel.Warning, idValue);
            return SaveResult.Failure<IdentityProviderId>(StorageError.NotFound("identity_provider", idValue.ToString()));
        }

        var extendedPropertiesError = await ValidateExtendedPropertiesAsync(provider.Type, provider.ExtendedProperties, ct);
        if (extendedPropertiesError.Error is not null)
        {
            return SaveResult.Failure<IdentityProviderId>(extendedPropertiesError.Error);
        }

        var validationError = await RunValidatorAsync(provider.Scheme, provider.DisplayName, provider.Enabled, provider.Type, provider.ExtendedProperties, ct);
        if (validationError is not null)
        {
            return SaveResult.Failure<IdentityProviderId>(validationError);
        }

        var dso = MapToDso(idValue, provider.Scheme, provider.DisplayName, provider.Enabled, provider.Type, provider.ExtendedProperties, extendedPropertiesError.Schema);
        var result = await repository.UpdateAsync(Duende.Storage.UuidV7.From(idValue), dso, expectedVersion.Value, ct);

        return result.Kind switch
        {
            IdentityProviderBatchOutcomeKind.Success => LogAndReturn(
                SaveResult.Success<IdentityProviderId>(idValue, (DataVersion)(expectedVersion.Value + 1)),
                () => logger.ProviderUpdated(LogLevel.Debug, idValue)),
            IdentityProviderBatchOutcomeKind.UnexpectedVersion => LogAndReturn<SaveResult<IdentityProviderId>>(
                SaveResult.Failure<IdentityProviderId>(StorageError.VersionConflict()),
                () => logger.VersionConflict(LogLevel.Warning, idValue)),
            IdentityProviderBatchOutcomeKind.DoesNotExist => LogAndReturn<SaveResult<IdentityProviderId>>(
                SaveResult.Failure<IdentityProviderId>(StorageError.NotFound("identity_provider", idValue.ToString())),
                () => logger.ProviderNotFound(LogLevel.Warning, idValue)),
            IdentityProviderBatchOutcomeKind.AttributeConflict => SaveResult.Failure<IdentityProviderId>(result.Error!),
            IdentityProviderBatchOutcomeKind.KeyConflict => LogAndReturn<SaveResult<IdentityProviderId>>(
                SaveResult.Failure<IdentityProviderId>(StorageError.AlreadyExists("identity_provider", provider.Scheme)),
                () => logger.ProviderAlreadyExists(LogLevel.Warning, provider.Scheme)),
            _ => throw new InvalidOperationException($"Unexpected IdentityProviderBatchOutcomeKind: {result.Kind}")
        };
    }

    public async Task<SaveResult<IdentityProviderId>> DeleteAsync(IdentityProviderId id, Ct ct)
    {
        var idValue = id.Value;
        logger.DeletingProvider(LogLevel.Debug, idValue);

        var result = await repository.DeleteAsync(idValue, ct);

        return result switch
        {
            DeleteResult.Success => SaveResult.Success<IdentityProviderId>(idValue, (DataVersion)(0)),
            _ => throw new InvalidOperationException($"Unexpected DeleteResult: {result}")
        };
    }

    public async Task<QueryResult<IdentityProviderListItem>> QueryAsync(QueryRequest<IdentityProviderFilter, IdentityProviderSortField> request, Ct ct)
    {
        logger.QueryingProviders(LogLevel.Debug);

        var result = await StorageMapping.ExecuteQueryAsync(() => repository.QueryAsync(null, request.Filter, request.Sort, request.Range.ToStorage(), ct));
        return result.ConvertTo(item => MapToListItem(item.Dso, item.Timestamps)).ToModel(request.Range);
    }

    public async Task<QueryResult<IdentityProviderListItem>> QueryAsync(SchemaId schemaId, QueryRequest<IdentityProviderFilter, IdentityProviderSortField> request, Ct ct)
    {
        var providerType = ResolveProviderType(schemaId);
        logger.QueryingProviders(LogLevel.Debug);

        var result = await StorageMapping.ExecuteQueryAsync(() => repository.QueryAsync(providerType, request.Filter, request.Sort, request.Range.ToStorage(), ct));
        return result.ConvertTo(item => MapToListItem(item.Dso, item.Timestamps)).ToModel(request.Range);
    }

    private static string ResolveProviderType(SchemaId schemaId)
    {
        if (!SchemaIdExtensions.TryGetIdentityProviderType(schemaId, out var type))
        {
            throw new ArgumentException(
                $"The schema ID '{schemaId.Value}' must be an identity provider schema such as SchemaId.OidcIdentityProvider ('idp:oidc').",
                nameof(schemaId));
        }

        return type;
    }

    private async Task<(StorageError? Error, IReadOnlyAttributeSchema? Schema)> ValidateExtendedPropertiesAsync(string type, AttributeValueCollection extendedProperties, Ct ct)
    {
        var schemaId = SchemaId.BuildIdentityProviderId(type);
        var schema = await schemaStore.GetAsync(schemaId, ct);

        if (extendedProperties.Count == 0 && !schema.AttributeDefinitions.Values.Any(d => d.IsRequired))
        {
            return (null, schema);
        }

        if (!extendedProperties.TryValidateAgainst(schema, out var errors))
        {
            return (StorageError.ValidationFailed(string.Join("; ", errors)), schema);
        }

        if (ExtendedAttributeStorage.ValidateIndexable(schemaId, schema, extendedProperties) is { } indexError)
        {
            return (indexError, schema);
        }

        return (null, schema);
    }

    private static StorageError? ValidateStructure(string scheme, string type)
    {
        if (string.IsNullOrWhiteSpace(scheme))
        {
            return StorageError.Required("Scheme");
        }

        if (string.IsNullOrWhiteSpace(type))
        {
            return StorageError.Required("Type");
        }

        return null;
    }

    private async Task<StorageError?> RunValidatorAsync(string scheme, string? displayName, bool enabled, string type, AttributeValueCollection extendedProperties, Ct ct)
    {
        var baseProvider = MapToIsProvider(scheme, displayName, enabled, type, extendedProperties);
        var typedProvider = identityProviderFactory.Create(baseProvider) ?? baseProvider;

        if (typedProvider is SamlProvider samlProvider &&
            samlProvider.Properties.TryGetValue("RequestedAuthnContextComparison", out var rawComparison) &&
            Duende.IdentityServer.Internal.Saml.Sp.RequestedAuthnContextMapper.ValidateComparison(rawComparison, scheme) is { } comparisonError)
        {
            logger.ConfigurationValidationFailed(LogLevel.Warning, scheme, comparisonError);
            return StorageError.ValidationFailed(comparisonError);
        }

        var context = new IdentityProviderConfigurationValidationContext(typedProvider);
        await validator.ValidateAsync(context, ct);

        if (!context.IsValid)
        {
            var message = context.ErrorMessage ?? "Identity provider configuration validation failed.";
            logger.ConfigurationValidationFailed(LogLevel.Warning, scheme, message);
            return StorageError.ValidationFailed(message);
        }

        return null;
    }

    private static IdentityProvider MapToIsProvider(string scheme, string? displayName, bool enabled, string type, AttributeValueCollection extendedProperties) =>
        new(type)
        {
            Scheme = scheme,
            DisplayName = displayName,
            Enabled = enabled,
            Properties = EavPropertyMapper.ToProperties(extendedProperties)
        };

    private static IdentityProviderDso.V1 MapToDso(Guid id, string scheme, string? displayName, bool enabled, string type, AttributeValueCollection extendedProperties, IReadOnlyAttributeSchema? schema) =>
        new()
        {
            Id = id,
            Scheme = scheme,
            DisplayName = displayName,
            Enabled = enabled,
            Type = type,
            ExtendedAttributeValues = EavMapper.ToDsoList(schema, extendedProperties)
        };

    private IdentityProviderConfiguration MapToConfiguration(IdentityProviderDso.V1 dso, IReadOnlyAttributeSchema? schema, EntityTimestamps timestamps) =>
        new()
        {
            Scheme = dso.Scheme,
            DisplayName = dso.DisplayName,
            Enabled = dso.Enabled,
            Type = dso.Type,
            ExtendedProperties = attributeValueReader.Read(dso.ExtendedAttributeValues, schema, StoredAttributeOwner.ForIdentityProvider(dso)).Values.ToList(),
            Created = timestamps.Created,
            LastUpdated = timestamps.LastUpdated
        };

    private static IdentityProviderListItem MapToListItem(IdentityProviderDso.V1 dso, EntityTimestamps timestamps) =>
        new()
        {
            Id = dso.Id,
            Scheme = dso.Scheme,
            DisplayName = dso.DisplayName,
            Enabled = dso.Enabled,
            Type = dso.Type,
            Created = timestamps.Created,
            LastUpdated = timestamps.LastUpdated
        };

    private static T LogAndReturn<T>(T value, Action logAction)
    {
        logAction();
        return value;
    }
}
