// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Security.Cryptography;
using System.Text;
using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.Clients;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Internal;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage.ApiScopes;
using Duende.IdentityServer.Stores.Storage.IdentityResources;
using Duende.IdentityServer.Validation;
using Duende.Storage.Internal.Operations;
using SecretHashAlgorithm = Duende.IdentityServer.Admin.SecretHashAlgorithm;

namespace Duende.IdentityServer.Stores.Storage.Clients;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class ClientAdmin(
    ClientRepository repository,
    IClientConfigurationValidator extensionPointValidator,
    ISchemaStore schemaStore,
    IdentityServerOptions options,
    ApiScopeRepository apiScopeRepository,
    IdentityResourceRepository identityResourceRepository,
    AttributeValueReader attributeValueReader) : IClientAdmin
{
    private IConfigurationValidator<ClientConfiguration>[] BuildValidators(IReadOnlyAttributeSchema schema) =>
    [
        new ClientStructureValidator(options.Validation),
        new ClientExtensionPointValidator(extensionPointValidator),
        new ClientExtensionPropertyValidator(schema),
    ];

    public async Task<SaveResult<ClientId>> CreateAsync(CreateClient client, Ct ct)
    {
        var secretError = ValidateCreateSecrets(client);
        if (secretError is not null)
        {
            return SaveResult.Failure<ClientId>(secretError);
        }

        var schema = await schemaStore.GetAsync(SchemaId.Client, ct);
        var configuration = MapToClientConfiguration(client);
        var validationErrors = await RunValidationPipelineAsync(configuration, schema, ct);
        if (validationErrors is not null)
        {
            return SaveResult.Failure<ClientId>(validationErrors);
        }

        var (scopes, scopeError) = await ResolveAllowedScopesAsync(client.AllowedScopes, ct);
        if (scopeError is not null)
        {
            return SaveResult.Failure<ClientId>(scopeError);
        }

        var id = Duende.Storage.UuidV7.New();
        var dso = MapToDso(id.Value, client, schema);

        var outcome = await repository.CreateAsync(id, dso, scopes, ct);

        return outcome.Kind switch
        {
            ClientBatchOutcomeKind.Success => SaveResult.Success((ClientId)id.Value, (DataVersion)(1)),
            ClientBatchOutcomeKind.AlreadyExists or ClientBatchOutcomeKind.KeyConflict =>
                SaveResult.Failure<ClientId>(StorageError.AlreadyExists("client", client.ClientId)),
            ClientBatchOutcomeKind.AttributeConflict or ClientBatchOutcomeKind.AttributeNotIndexable => SaveResult.Failure<ClientId>(outcome.Error!),
            ClientBatchOutcomeKind.ScopeDoesNotExist =>
                SaveResult.Failure<ClientId>(StorageError.InvalidValue("AllowedScopes", $"Scope '{outcome.ScopeName}' does not exist.")),
            _ => throw new InvalidOperationException($"Unexpected ClientBatchOutcome: {outcome.Kind}")
        };
    }

    public async Task<GetResult<ClientConfiguration>> GetAsync(ClientId id, Ct ct)
    {
        var result = await repository.TryReadByIdAsync(id.Value, ct);
        if (result is null)
        {
            return GetResult.NotFound<ClientConfiguration>();
        }

        var (dso, version, timestamps) = result.Value;
        var scopeNames = await repository.GetAllowedScopeNamesAsync(dso.Id, ct);
        var schema = await schemaStore.GetAsync(SchemaId.Client, ct);
        return GetResult.Found(MapToConfiguration(dso, scopeNames, schema, timestamps), (DataVersion)(version));
    }

    public async Task<GetResult<ClientConfiguration>> GetByClientIdAsync(string clientId, Ct ct)
    {
        var result = await repository.TryReadByClientIdAsync(clientId, ct);
        if (result is null)
        {
            return GetResult.NotFound<ClientConfiguration>();
        }

        var (dso, version, timestamps) = result.Value;
        var scopeNames = await repository.GetAllowedScopeNamesAsync(dso.Id, ct);
        var schema = await schemaStore.GetAsync(SchemaId.Client, ct);
        return GetResult.Found(MapToConfiguration(dso, scopeNames, schema, timestamps), (DataVersion)(version));
    }

    public async Task<GetResult<ClientConfiguration>> GetByAttributeAsync(AttributeCode code, object value, Ct ct)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(value);

        var result = await repository.TryReadByAttributeAsync(code, value, ct);
        if (result is null)
        {
            return GetResult.NotFound<ClientConfiguration>();
        }

        var (dso, version, timestamps) = result.Value;
        var scopeNames = await repository.GetAllowedScopeNamesAsync(dso.Id, ct);
        var schema = await schemaStore.GetAsync(SchemaId.Client, ct);
        return GetResult.Found(MapToConfiguration(dso, scopeNames, schema, timestamps), (DataVersion)(version));
    }

    public async Task<SaveResult<ClientId>> UpdateAsync(ClientId id, UpdateClient client, DataVersion expectedVersion, Ct ct)
    {
        // Load existing DSO to preserve secrets
        var existing = await repository.TryReadByIdAsync(id.Value, ct);
        if (existing is null)
        {
            return SaveResult.Failure<ClientId>(StorageError.NotFound("client", id.ToString()));
        }

        var (existingDso, _, _) = existing.Value;

        var schema = await schemaStore.GetAsync(SchemaId.Client, ct);
        var configuration = MapToClientConfiguration(client, existingDso.ClientSecrets);
        var validationErrors = await RunValidationPipelineAsync(configuration, schema, ct);
        if (validationErrors is not null)
        {
            return SaveResult.Failure<ClientId>(validationErrors);
        }

        var (scopes, scopeError) = await ResolveAllowedScopesAsync(client.AllowedScopes, ct);
        if (scopeError is not null)
        {
            return SaveResult.Failure<ClientId>(scopeError);
        }

        var dso = MapToDso(id.Value, client, schema, existingDso.ClientSecrets);

        var currentScopes = await repository.GetAllowedScopesAsync(id.Value, ct);
        var currentScopeIds = currentScopes.Select(s => (s.Id, s.Kind)).ToHashSet();
        var requestedScopeIds = scopes.Select(s => (s.Id, s.Kind)).ToHashSet();
        var scopesToLink = scopes.Where(s => !currentScopeIds.Contains((s.Id, s.Kind))).ToList();
        var scopesToUnlink = currentScopes.Where(s => !requestedScopeIds.Contains((s.Id, s.Kind))).ToList();

        var outcome = await repository.UpdateAsync(
            Duende.Storage.UuidV7.From(id.Value), dso, expectedVersion.Value, scopesToLink, scopesToUnlink, ct);

        return outcome.Kind switch
        {
            ClientBatchOutcomeKind.Success => SaveResult.Success(id, (DataVersion)(expectedVersion.Value + 1)),
            ClientBatchOutcomeKind.UnexpectedVersion => SaveResult.Failure<ClientId>(StorageError.VersionConflict()),
            ClientBatchOutcomeKind.ClientDoesNotExist => SaveResult.Failure<ClientId>(StorageError.NotFound("client", id.ToString())),
            ClientBatchOutcomeKind.KeyConflict => SaveResult.Failure<ClientId>(StorageError.AlreadyExists("client", client.ClientId)),
            ClientBatchOutcomeKind.AttributeConflict or ClientBatchOutcomeKind.AttributeNotIndexable => SaveResult.Failure<ClientId>(outcome.Error!),
            ClientBatchOutcomeKind.ScopeDoesNotExist =>
                SaveResult.Failure<ClientId>(StorageError.InvalidValue("AllowedScopes", $"Scope '{outcome.ScopeName}' does not exist.")),
            _ => throw new InvalidOperationException($"Unexpected ClientBatchOutcome: {outcome.Kind}")
        };
    }

    public async Task<SaveResult<ClientId>> DeleteAsync(ClientId id, Ct ct)
    {
        var result = await repository.DeleteAsync(id.Value, ct);

        return result switch
        {
            DeleteResult.Success => SaveResult.Success(id, (DataVersion)(0)),
            _ => throw new InvalidOperationException($"Unexpected DeleteResult: {result}")
        };
    }

    public async Task<QueryResult<ClientListItem>> QueryAsync(QueryRequest<ClientFilter, ClientSortField> request, Ct ct)
    {
        var result = await StorageMapping.ExecuteQueryAsync(() => repository.QueryAsync(request.Filter, request.Sort, request.Range.ToStorage(), ct));

        var clientIds = result.Items.Select(item => item.Dso.Id).ToList();
        var scopeCounts = await repository.CountAllowedScopesByClientIdsAsync(clientIds, ct);

        return result.ConvertTo(item => MapToListItem(item.Dso, scopeCounts.GetValueOrDefault(item.Dso.Id), item.Timestamps)).ToModel(request.Range);
    }

    // === Secret Management ===

    public async Task<SaveResult<SecretId>> CreateSecretAsync(ClientId clientId, CreateClientSecret secret, Ct ct)
    {
        // Snapshot the mutable model so the values validated are the values persisted,
        // even if the caller changes the object while the read below is pending.
        secret = new CreateClientSecret
        {
            PlaintextValue = secret.PlaintextValue,
            HashAlgorithm = secret.HashAlgorithm,
            Description = secret.Description,
            Expiration = secret.Expiration,
            Type = secret.Type
        };

        if (string.IsNullOrWhiteSpace(secret.PlaintextValue))
        {
            return SaveResult.Failure<SecretId>(StorageError.Required("PlaintextValue"));
        }

        if (secret.Type is not null && string.IsNullOrWhiteSpace(secret.Type))
        {
            return SaveResult.Failure<SecretId>(StorageError.InvalidValue("Type", "Secret type must not be empty or whitespace."));
        }

        var existing = await repository.TryReadByIdAsync(clientId.Value, ct);
        if (existing is null)
        {
            return SaveResult.Failure<SecretId>(StorageError.NotFound("client", clientId.ToString()));
        }

        var (dso, version, _) = existing.Value;

        var shaped = ShapeSecret(secret);

        var secretId = Duende.Storage.UuidV7.New().Value;
        var newSecret = new ClientDso.SecretDso(
            Id: secretId,
            Value: shaped.Value,
            Description: secret.Description,
            Expiration: secret.Expiration,
            Type: shaped.Type,
            HashAlgorithm: shaped.HashAlgorithmName);

        var updatedSecrets = dso.ClientSecrets.Append(newSecret).ToList();
        var updatedDso = dso with { ClientSecrets = updatedSecrets };

        var (validationErrors, gatedDso) = await ValidateUpdatedDsoAsync(updatedDso, ct);
        if (validationErrors is not null)
        {
            return SaveResult.Failure<SecretId>(validationErrors);
        }

        var outcome = await repository.UpdateWithAttributeConflictAsync(Duende.Storage.UuidV7.From(clientId.Value), gatedDso, version, ct);

        return outcome.Kind switch
        {
            ClientBatchOutcomeKind.Success => SaveResult.Success((SecretId)secretId, (DataVersion)(version + 1)),
            ClientBatchOutcomeKind.UnexpectedVersion => SaveResult.Failure<SecretId>(StorageError.VersionConflict()),
            ClientBatchOutcomeKind.ClientDoesNotExist => SaveResult.Failure<SecretId>(StorageError.NotFound("client", clientId.ToString())),
            ClientBatchOutcomeKind.AttributeConflict or ClientBatchOutcomeKind.AttributeNotIndexable => SaveResult.Failure<SecretId>(outcome.Error!),
            ClientBatchOutcomeKind.KeyConflict or ClientBatchOutcomeKind.AlreadyExists => SaveResult.Failure<SecretId>(StorageError.AlreadyExists("client", clientId.ToString())),
            _ => throw new InvalidOperationException($"Unexpected ClientBatchOutcome: {outcome.Kind}")
        };
    }

    public async Task<SaveResult<SecretId>> DeleteSecretAsync(ClientId clientId, SecretId secretId, Ct ct)
    {
        var existing = await repository.TryReadByIdAsync(clientId.Value, ct);
        if (existing is null)
        {
            return SaveResult.Failure<SecretId>(StorageError.NotFound("client", clientId.ToString()));
        }

        var (dso, version, _) = existing.Value;

        var secretToDelete = dso.ClientSecrets.FirstOrDefault(s => s.Id == secretId.Value);
        if (secretToDelete is null)
        {
            return SaveResult.Failure<SecretId>(StorageError.NotFound("secret", secretId.ToString()));
        }

        var updatedSecrets = dso.ClientSecrets.Where(s => s.Id != secretId.Value).ToList();
        var updatedDso = dso with { ClientSecrets = updatedSecrets };

        var (validationErrors, gatedDso) = await ValidateUpdatedDsoAsync(updatedDso, ct);
        if (validationErrors is not null)
        {
            return SaveResult.Failure<SecretId>(validationErrors);
        }

        var outcome = await repository.UpdateWithAttributeConflictAsync(Duende.Storage.UuidV7.From(clientId.Value), gatedDso, version, ct);

        return outcome.Kind switch
        {
            ClientBatchOutcomeKind.Success => SaveResult.Success(secretId, (DataVersion)(version + 1)),
            ClientBatchOutcomeKind.UnexpectedVersion => SaveResult.Failure<SecretId>(StorageError.VersionConflict()),
            ClientBatchOutcomeKind.ClientDoesNotExist => SaveResult.Failure<SecretId>(StorageError.NotFound("client", clientId.ToString())),
            ClientBatchOutcomeKind.AttributeConflict or ClientBatchOutcomeKind.AttributeNotIndexable => SaveResult.Failure<SecretId>(outcome.Error!),
            ClientBatchOutcomeKind.KeyConflict or ClientBatchOutcomeKind.AlreadyExists => SaveResult.Failure<SecretId>(StorageError.AlreadyExists("client", clientId.ToString())),
            _ => throw new InvalidOperationException($"Unexpected ClientBatchOutcome: {outcome.Kind}")
        };
    }

    // === Structural Validation ===

    private static StorageError? ValidateCreateSecrets(CreateClient client)
    {
        foreach (var secret in client.ClientSecrets ?? [])
        {
            if (string.IsNullOrWhiteSpace(secret.PlaintextValue))
            {
                return StorageError.Required("ClientSecrets.PlaintextValue");
            }

            if (secret.Type is not null && string.IsNullOrWhiteSpace(secret.Type))
            {
                return StorageError.InvalidValue("ClientSecrets.Type", "Secret type must not be empty or whitespace.");
            }
        }

        return null;
    }

    // === Validation Pipeline ===

    private async Task<(StorageError? Error, ClientDso.V1 Dso)> ValidateUpdatedDsoAsync(ClientDso.V1 dso, Ct ct)
    {
        var schema = await schemaStore.GetAsync(SchemaId.Client, ct);
        var scopeNames = await repository.GetAllowedScopeNamesAsync(dso.Id, ct);
        var configuration = MapToConfiguration(dso, scopeNames, schema, default);
        var error = await RunValidationPipelineAsync(configuration, schema, ct);
        if (error is not null)
        {
            return (error, dso);
        }

        // Re-encode through the gate with the same schema just validated against: a stored value
        // that no longer complies with the schema is dropped here instead of being copied through
        // unchanged.
        var gatedDso = dso with { ExtendedAttributeValues = EavMapper.ToDsoList(schema, configuration.ExtendedProperties) };
        return (null, gatedDso);
    }

    private async Task<StorageError?> RunValidationPipelineAsync(ClientConfiguration configuration, IReadOnlyAttributeSchema schema, Ct ct)
    {
        foreach (var validator in BuildValidators(schema))
        {
            var errors = await validator.ValidateAsync(configuration, ct);
            if (errors is { Count: > 0 })
            {
                return errors[0];
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves allowed-scope names into links by exact name, against both API scopes and identity
    /// resources, deduplicating names so a name requested more than once is linked only once. Offline_access
    /// and whitespace-only names are rejected by <see cref="ClientStructureValidator"/> earlier in the
    /// pipeline; a nonexistent name is rejected here, the single point that resolves scope names at save
    /// time, so the link target ids are known for the storage batch.
    /// </summary>
    private async Task<(List<ScopeLink> Scopes, StorageError? Error)> ResolveAllowedScopesAsync(List<string>? scopeNames, Ct ct)
    {
        if (scopeNames is null || scopeNames.Count == 0)
        {
            return ([], null);
        }

        var names = scopeNames.Distinct(StringComparer.Ordinal).ToList();

        var apiScopes = await apiScopeRepository.FindByExactNamesAsync(names, ct);
        var identityResources = await identityResourceRepository.FindByExactNamesAsync(names, ct);

        var scopes = new List<ScopeLink>(names.Count);
        foreach (var name in names)
        {
            if (apiScopes.TryGetValue(name, out var apiScope))
            {
                scopes.Add(new ScopeLink(name, apiScope.Id, ScopeLinkKind.ApiScope));
            }
            else if (identityResources.TryGetValue(name, out var identityResource))
            {
                scopes.Add(new ScopeLink(name, identityResource.Id, ScopeLinkKind.IdentityResource));
            }
            else
            {
                return ([], StorageError.InvalidValue("AllowedScopes", $"Scope '{name}' does not exist."));
            }
        }

        return (scopes, null);
    }

    private static ClientConfiguration MapToClientConfiguration(UpdateClient client, IReadOnlyList<ClientDso.SecretDso> existingSecrets) =>
        new()
        {
            // Created/LastUpdated are placeholders: this configuration is used only to run validators,
            // never persisted or returned, so the system-maintained times don't matter here.
            Created = default,
            LastUpdated = default,
            ClientId = client.ClientId,
            Enabled = client.Enabled,
            ClientName = client.ClientName,
            Description = client.Description,
            ClientUri = client.ClientUri,
            LogoUri = client.LogoUri,
            RequireClientSecret = client.RequireClientSecret,
            RequirePkce = client.RequirePkce,
            AllowPlainTextPkce = client.AllowPlainTextPkce,
            RequireRequestObject = client.RequireRequestObject,
            RequireDPoP = client.RequireDPoP,
            DPoPValidationMode = client.DPoPValidationMode,
            DPoPClockSkew = client.DPoPClockSkew,
            MaxPrivateKeyJwtLifetime = client.MaxPrivateKeyJwtLifetime,
            RequireConsent = client.RequireConsent,
            AllowRememberConsent = client.AllowRememberConsent,
            ConsentLifetime = client.ConsentLifetime,
            AllowAccessTokensViaBrowser = client.AllowAccessTokensViaBrowser,
            AllowOfflineAccess = client.AllowOfflineAccess,
            AccessTokenType = client.AccessTokenType,
            IncludeJwtId = client.IncludeJwtId,
            IdentityTokenLifetime = client.IdentityTokenLifetime,
            AccessTokenLifetime = client.AccessTokenLifetime,
            AuthorizationCodeLifetime = client.AuthorizationCodeLifetime,
            AbsoluteRefreshTokenLifetime = client.AbsoluteRefreshTokenLifetime,
            SlidingRefreshTokenLifetime = client.SlidingRefreshTokenLifetime,
            RefreshTokenUsage = client.RefreshTokenUsage,
            RefreshTokenExpiration = client.RefreshTokenExpiration,
            UpdateAccessTokenClaimsOnRefresh = client.UpdateAccessTokenClaimsOnRefresh,
            AlwaysIncludeUserClaimsInIdToken = client.AlwaysIncludeUserClaimsInIdToken,
            AlwaysSendClientClaims = client.AlwaysSendClientClaims,
            ClientClaimsPrefix = client.ClientClaimsPrefix,
            PairWiseSubjectSalt = client.PairWiseSubjectSalt,
            UserSsoLifetime = client.UserSsoLifetime,
            CoordinateLifetimeWithUserSession = client.CoordinateLifetimeWithUserSession,
            EnableLocalLogin = client.EnableLocalLogin,
            FrontChannelLogoutUri = client.FrontChannelLogoutUri,
            FrontChannelLogoutSessionRequired = client.FrontChannelLogoutSessionRequired,
            BackChannelLogoutUri = client.BackChannelLogoutUri,
            BackChannelLogoutSessionRequired = client.BackChannelLogoutSessionRequired,
            InitiateLoginUri = client.InitiateLoginUri,
            RequirePushedAuthorization = client.RequirePushedAuthorization,
            PushedAuthorizationLifetime = client.PushedAuthorizationLifetime,
            UserCodeType = client.UserCodeType,
            DeviceCodeLifetime = client.DeviceCodeLifetime,
            CibaLifetime = client.CibaLifetime,
            PollingInterval = client.PollingInterval,
            AllowedGrantTypes = (client.AllowedGrantTypes ?? []).AsReadOnly(),
            AllowedScopes = (client.AllowedScopes ?? []).AsReadOnly(),
            RedirectUris = (client.RedirectUris ?? []).AsReadOnly(),
            PostLogoutRedirectUris = (client.PostLogoutRedirectUris ?? []).AsReadOnly(),
            AllowedIdentityTokenSigningAlgorithms = (client.AllowedIdentityTokenSigningAlgorithms ?? []).AsReadOnly(),
            IdentityProviderRestrictions = (client.IdentityProviderRestrictions ?? []).AsReadOnly(),
            AllowedCorsOrigins = (client.AllowedCorsOrigins ?? []).AsReadOnly(),
            Claims = (client.Claims ?? []).Select(c => new ClientClaimConfiguration
            {
                Type = c.Type,
                Value = c.Value,
                ValueType = c.ValueType
            }).ToList().AsReadOnly(),
            ClientSecrets = existingSecrets.Select(s => new ClientSecretConfiguration
            {
                Id = s.Id,
                Type = s.Type,
                Description = s.Description,
                Expiration = s.Expiration
            }).ToArray(),
            ExtendedProperties = EavMapper.ToMutableCollection([.. client.ExtendedProperties])
        };

    private static ClientConfiguration MapToClientConfiguration(CreateClient client) =>
        new()
        {
            // Created/LastUpdated are placeholders: this configuration is used only to run validators,
            // never persisted or returned, so the system-maintained times don't matter here.
            Created = default,
            LastUpdated = default,
            ClientId = client.ClientId,
            Enabled = client.Enabled,
            ClientName = client.ClientName,
            Description = client.Description,
            ClientUri = client.ClientUri,
            LogoUri = client.LogoUri,
            RequireClientSecret = client.RequireClientSecret,
            RequirePkce = client.RequirePkce,
            AllowPlainTextPkce = client.AllowPlainTextPkce,
            RequireRequestObject = client.RequireRequestObject,
            RequireDPoP = client.RequireDPoP,
            DPoPValidationMode = client.DPoPValidationMode,
            DPoPClockSkew = client.DPoPClockSkew,
            MaxPrivateKeyJwtLifetime = client.MaxPrivateKeyJwtLifetime,
            RequireConsent = client.RequireConsent,
            AllowRememberConsent = client.AllowRememberConsent,
            ConsentLifetime = client.ConsentLifetime,
            AllowAccessTokensViaBrowser = client.AllowAccessTokensViaBrowser,
            AllowOfflineAccess = client.AllowOfflineAccess,
            AccessTokenType = client.AccessTokenType,
            IncludeJwtId = client.IncludeJwtId,
            IdentityTokenLifetime = client.IdentityTokenLifetime,
            AccessTokenLifetime = client.AccessTokenLifetime,
            AuthorizationCodeLifetime = client.AuthorizationCodeLifetime,
            AbsoluteRefreshTokenLifetime = client.AbsoluteRefreshTokenLifetime,
            SlidingRefreshTokenLifetime = client.SlidingRefreshTokenLifetime,
            RefreshTokenUsage = client.RefreshTokenUsage,
            RefreshTokenExpiration = client.RefreshTokenExpiration,
            UpdateAccessTokenClaimsOnRefresh = client.UpdateAccessTokenClaimsOnRefresh,
            AlwaysIncludeUserClaimsInIdToken = client.AlwaysIncludeUserClaimsInIdToken,
            AlwaysSendClientClaims = client.AlwaysSendClientClaims,
            ClientClaimsPrefix = client.ClientClaimsPrefix,
            PairWiseSubjectSalt = client.PairWiseSubjectSalt,
            UserSsoLifetime = client.UserSsoLifetime,
            CoordinateLifetimeWithUserSession = client.CoordinateLifetimeWithUserSession,
            EnableLocalLogin = client.EnableLocalLogin,
            FrontChannelLogoutUri = client.FrontChannelLogoutUri,
            FrontChannelLogoutSessionRequired = client.FrontChannelLogoutSessionRequired,
            BackChannelLogoutUri = client.BackChannelLogoutUri,
            BackChannelLogoutSessionRequired = client.BackChannelLogoutSessionRequired,
            InitiateLoginUri = client.InitiateLoginUri,
            RequirePushedAuthorization = client.RequirePushedAuthorization,
            PushedAuthorizationLifetime = client.PushedAuthorizationLifetime,
            UserCodeType = client.UserCodeType,
            DeviceCodeLifetime = client.DeviceCodeLifetime,
            CibaLifetime = client.CibaLifetime,
            PollingInterval = client.PollingInterval,
            AllowedGrantTypes = (client.AllowedGrantTypes ?? []).AsReadOnly(),
            AllowedScopes = (client.AllowedScopes ?? []).AsReadOnly(),
            RedirectUris = (client.RedirectUris ?? []).AsReadOnly(),
            PostLogoutRedirectUris = (client.PostLogoutRedirectUris ?? []).AsReadOnly(),
            AllowedIdentityTokenSigningAlgorithms = (client.AllowedIdentityTokenSigningAlgorithms ?? []).AsReadOnly(),
            IdentityProviderRestrictions = (client.IdentityProviderRestrictions ?? []).AsReadOnly(),
            AllowedCorsOrigins = (client.AllowedCorsOrigins ?? []).AsReadOnly(),
            Claims = (client.Claims ?? []).Select(c => new ClientClaimConfiguration
            {
                Type = c.Type,
                Value = c.Value,
                ValueType = c.ValueType
            }).ToList().AsReadOnly(),
            ClientSecrets = (client.ClientSecrets ?? []).Select(x => new ClientSecretConfiguration()
            {
                Id = (SecretId)Duende.Storage.UuidV7.New().Value,
                Type = x.Type ?? IdentityServerConstants.SecretTypes.SharedSecret,
                Description = x.Description,
                Expiration = x.Expiration
            }).ToArray(),

            ExtendedProperties = EavMapper.ToMutableCollection([.. client.ExtendedProperties])
        };

    // === Mapping ===

    internal static Secret MapToIsSecret(ClientDso.SecretDso secret) => new()
    {
        Value = secret.Value,
        Description = secret.Description,
        Expiration = secret.Expiration,
        Type = secret.Type
    };

    internal static IReadOnlyList<Secret> MapToIsSecrets(IReadOnlyList<ClientDso.SecretDso> secrets) =>
        secrets.Select(MapToIsSecret).ToList().AsReadOnly();

    private static ClientDso.V1 MapToDso(Guid id, CreateClient client, IReadOnlyAttributeSchema? schema)
    {
        var secrets = (client.ClientSecrets ?? []).Select(MapToSecretDso).ToList();

        return new ClientDso.V1
        {
            // Identity
            Id = id,
            ClientId = client.ClientId,
            Enabled = client.Enabled,
            ProtocolType = IdentityServerConstants.ProtocolTypes.OpenIdConnect,

            // Display
            ClientName = client.ClientName,
            Description = client.Description,
            ClientUri = client.ClientUri,
            LogoUri = client.LogoUri,

            // Authentication
            RequireClientSecret = client.RequireClientSecret,
            RequirePkce = client.RequirePkce,
            AllowPlainTextPkce = client.AllowPlainTextPkce,
            RequireRequestObject = client.RequireRequestObject,
            RequireDPoP = client.RequireDPoP,
            DPoPValidationMode = (int)client.DPoPValidationMode,
            DPoPClockSkewTicks = client.DPoPClockSkew.Ticks,
            MaxPrivateKeyJwtLifetime = client.MaxPrivateKeyJwtLifetime,

            // Consent
            RequireConsent = client.RequireConsent,
            AllowRememberConsent = client.AllowRememberConsent,
            ConsentLifetime = client.ConsentLifetime,

            // Tokens
            AllowAccessTokensViaBrowser = client.AllowAccessTokensViaBrowser,
            AllowOfflineAccess = client.AllowOfflineAccess,
            AccessTokenType = (int)client.AccessTokenType,
            IncludeJwtId = client.IncludeJwtId,
            IdentityTokenLifetime = client.IdentityTokenLifetime,
            AccessTokenLifetime = client.AccessTokenLifetime,
            AuthorizationCodeLifetime = client.AuthorizationCodeLifetime,

            // Refresh
            AbsoluteRefreshTokenLifetime = client.AbsoluteRefreshTokenLifetime,
            SlidingRefreshTokenLifetime = client.SlidingRefreshTokenLifetime,
            RefreshTokenUsage = (int)client.RefreshTokenUsage,
            RefreshTokenExpiration = (int)client.RefreshTokenExpiration,
            UpdateAccessTokenClaimsOnRefresh = client.UpdateAccessTokenClaimsOnRefresh,

            // Claims
            AlwaysIncludeUserClaimsInIdToken = client.AlwaysIncludeUserClaimsInIdToken,
            AlwaysSendClientClaims = client.AlwaysSendClientClaims,
            ClientClaimsPrefix = client.ClientClaimsPrefix,
            PairWiseSubjectSalt = client.PairWiseSubjectSalt,

            // Session
            UserSsoLifetime = client.UserSsoLifetime,
            CoordinateLifetimeWithUserSession = client.CoordinateLifetimeWithUserSession,

            // Login/Logout
            EnableLocalLogin = client.EnableLocalLogin,
            FrontChannelLogoutUri = client.FrontChannelLogoutUri,
            FrontChannelLogoutSessionRequired = client.FrontChannelLogoutSessionRequired,
            BackChannelLogoutUri = client.BackChannelLogoutUri,
            BackChannelLogoutSessionRequired = client.BackChannelLogoutSessionRequired,
            InitiateLoginUri = client.InitiateLoginUri,

            // PAR
            RequirePushedAuthorization = client.RequirePushedAuthorization,
            PushedAuthorizationLifetime = client.PushedAuthorizationLifetime,

            // Device/CIBA
            UserCodeType = client.UserCodeType,
            DeviceCodeLifetime = client.DeviceCodeLifetime,
            CibaLifetime = client.CibaLifetime,
            PollingInterval = client.PollingInterval,

            // Collections
            AllowedGrantTypes = (client.AllowedGrantTypes ?? []).AsReadOnly(),
            RedirectUris = (client.RedirectUris ?? []).AsReadOnly(),
            PostLogoutRedirectUris = (client.PostLogoutRedirectUris ?? []).AsReadOnly(),
            AllowedIdentityTokenSigningAlgorithms = (client.AllowedIdentityTokenSigningAlgorithms ?? []).AsReadOnly(),
            IdentityProviderRestrictions = (client.IdentityProviderRestrictions ?? []).AsReadOnly(),
            AllowedCorsOrigins = (client.AllowedCorsOrigins ?? []).AsReadOnly(),

            ClientSecrets = secrets,

            Claims = (client.Claims ?? [])
                .Select(c => new ClientDso.ClaimDso(c.Type, c.Value, c.ValueType))
                .ToList(),

            ExtendedAttributeValues = EavMapper.ToDsoList(schema, client.ExtendedProperties)
        };
    }

    private static ClientDso.V1 MapToDso(
        Guid id,
        UpdateClient client,
        IReadOnlyAttributeSchema? schema,
        IReadOnlyList<ClientDso.SecretDso> existingSecrets) =>
        new()
        {
            // Identity
            Id = id,
            ClientId = client.ClientId,
            Enabled = client.Enabled,
            ProtocolType = IdentityServerConstants.ProtocolTypes.OpenIdConnect,

            // Display
            ClientName = client.ClientName,
            Description = client.Description,
            ClientUri = client.ClientUri,
            LogoUri = client.LogoUri,

            // Authentication
            RequireClientSecret = client.RequireClientSecret,
            RequirePkce = client.RequirePkce,
            AllowPlainTextPkce = client.AllowPlainTextPkce,
            RequireRequestObject = client.RequireRequestObject,
            RequireDPoP = client.RequireDPoP,
            DPoPValidationMode = (int)client.DPoPValidationMode,
            DPoPClockSkewTicks = client.DPoPClockSkew.Ticks,
            MaxPrivateKeyJwtLifetime = client.MaxPrivateKeyJwtLifetime,

            // Consent
            RequireConsent = client.RequireConsent,
            AllowRememberConsent = client.AllowRememberConsent,
            ConsentLifetime = client.ConsentLifetime,

            // Tokens
            AllowAccessTokensViaBrowser = client.AllowAccessTokensViaBrowser,
            AllowOfflineAccess = client.AllowOfflineAccess,
            AccessTokenType = (int)client.AccessTokenType,
            IncludeJwtId = client.IncludeJwtId,
            IdentityTokenLifetime = client.IdentityTokenLifetime,
            AccessTokenLifetime = client.AccessTokenLifetime,
            AuthorizationCodeLifetime = client.AuthorizationCodeLifetime,

            // Refresh
            AbsoluteRefreshTokenLifetime = client.AbsoluteRefreshTokenLifetime,
            SlidingRefreshTokenLifetime = client.SlidingRefreshTokenLifetime,
            RefreshTokenUsage = (int)client.RefreshTokenUsage,
            RefreshTokenExpiration = (int)client.RefreshTokenExpiration,
            UpdateAccessTokenClaimsOnRefresh = client.UpdateAccessTokenClaimsOnRefresh,

            // Claims
            AlwaysIncludeUserClaimsInIdToken = client.AlwaysIncludeUserClaimsInIdToken,
            AlwaysSendClientClaims = client.AlwaysSendClientClaims,
            ClientClaimsPrefix = client.ClientClaimsPrefix,
            PairWiseSubjectSalt = client.PairWiseSubjectSalt,

            // Session
            UserSsoLifetime = client.UserSsoLifetime,
            CoordinateLifetimeWithUserSession = client.CoordinateLifetimeWithUserSession,

            // Login/Logout
            EnableLocalLogin = client.EnableLocalLogin,
            FrontChannelLogoutUri = client.FrontChannelLogoutUri,
            FrontChannelLogoutSessionRequired = client.FrontChannelLogoutSessionRequired,
            BackChannelLogoutUri = client.BackChannelLogoutUri,
            BackChannelLogoutSessionRequired = client.BackChannelLogoutSessionRequired,
            InitiateLoginUri = client.InitiateLoginUri,

            // PAR
            RequirePushedAuthorization = client.RequirePushedAuthorization,
            PushedAuthorizationLifetime = client.PushedAuthorizationLifetime,

            // Device/CIBA
            UserCodeType = client.UserCodeType,
            DeviceCodeLifetime = client.DeviceCodeLifetime,
            CibaLifetime = client.CibaLifetime,
            PollingInterval = client.PollingInterval,

            // Collections
            AllowedGrantTypes = (client.AllowedGrantTypes ?? []).AsReadOnly(),
            RedirectUris = (client.RedirectUris ?? []).AsReadOnly(),
            PostLogoutRedirectUris = (client.PostLogoutRedirectUris ?? []).AsReadOnly(),
            AllowedIdentityTokenSigningAlgorithms = (client.AllowedIdentityTokenSigningAlgorithms ?? []).AsReadOnly(),
            IdentityProviderRestrictions = (client.IdentityProviderRestrictions ?? []).AsReadOnly(),
            AllowedCorsOrigins = (client.AllowedCorsOrigins ?? []).AsReadOnly(),

            ClientSecrets = existingSecrets,

            Claims = (client.Claims ?? [])
                .Select(c => new ClientDso.ClaimDso(c.Type, c.Value, c.ValueType))
                .ToList(),

            ExtendedAttributeValues = EavMapper.ToDsoList(schema, client.ExtendedProperties)
        };

    internal static Secret MapToIsSecret(CreateClientSecret secret)
    {
        var shaped = ShapeSecret(secret);
        return new Secret
        {
            Value = shaped.Value,
            Description = secret.Description,
            Expiration = secret.Expiration,
            Type = shaped.Type
        };
    }

    internal static IReadOnlyList<Secret> MapToIsSecrets(IReadOnlyList<CreateClientSecret>? secrets) =>
        secrets?.Select(MapToIsSecret).ToList().AsReadOnly() ?? [];

    private static ClientDso.SecretDso MapToSecretDso(CreateClientSecret secret)
    {
        var shaped = ShapeSecret(secret);

        return new ClientDso.SecretDso(
            Id: Duende.Storage.UuidV7.New().Value,
            Value: shaped.Value,
            Description: secret.Description,
            Expiration: secret.Expiration,
            Type: shaped.Type,
            HashAlgorithm: shaped.HashAlgorithmName);
    }

    private ClientConfiguration MapToConfiguration(ClientDso.V1 dso, List<string> scopeNames, IReadOnlyAttributeSchema? schema, EntityTimestamps timestamps) =>
        new()
        {
            ClientId = dso.ClientId,
            Enabled = dso.Enabled,

            // Display
            ClientName = dso.ClientName,
            Description = dso.Description,
            ClientUri = dso.ClientUri,
            LogoUri = dso.LogoUri,

            // Authentication
            RequireClientSecret = dso.RequireClientSecret,
            RequirePkce = dso.RequirePkce,
            AllowPlainTextPkce = dso.AllowPlainTextPkce,
            RequireRequestObject = dso.RequireRequestObject,
            RequireDPoP = dso.RequireDPoP,
            DPoPValidationMode = (DPoPTokenExpirationValidationMode)dso.DPoPValidationMode,
            DPoPClockSkew = TimeSpan.FromTicks(dso.DPoPClockSkewTicks),
            MaxPrivateKeyJwtLifetime = dso.MaxPrivateKeyJwtLifetime,

            // Consent
            RequireConsent = dso.RequireConsent,
            AllowRememberConsent = dso.AllowRememberConsent,
            ConsentLifetime = dso.ConsentLifetime,

            // Tokens
            AllowAccessTokensViaBrowser = dso.AllowAccessTokensViaBrowser,
            AllowOfflineAccess = dso.AllowOfflineAccess,
            AccessTokenType = (AccessTokenType)dso.AccessTokenType,
            IncludeJwtId = dso.IncludeJwtId,
            IdentityTokenLifetime = dso.IdentityTokenLifetime,
            AccessTokenLifetime = dso.AccessTokenLifetime,
            AuthorizationCodeLifetime = dso.AuthorizationCodeLifetime,

            // Refresh
            AbsoluteRefreshTokenLifetime = dso.AbsoluteRefreshTokenLifetime,
            SlidingRefreshTokenLifetime = dso.SlidingRefreshTokenLifetime,
            RefreshTokenUsage = (TokenUsage)dso.RefreshTokenUsage,
            RefreshTokenExpiration = (TokenExpiration)dso.RefreshTokenExpiration,
            UpdateAccessTokenClaimsOnRefresh = dso.UpdateAccessTokenClaimsOnRefresh,

            // Claims metadata
            AlwaysIncludeUserClaimsInIdToken = dso.AlwaysIncludeUserClaimsInIdToken,
            AlwaysSendClientClaims = dso.AlwaysSendClientClaims,
            ClientClaimsPrefix = dso.ClientClaimsPrefix,
            PairWiseSubjectSalt = dso.PairWiseSubjectSalt,

            // Session
            UserSsoLifetime = dso.UserSsoLifetime,
            CoordinateLifetimeWithUserSession = dso.CoordinateLifetimeWithUserSession,

            // Login/Logout
            EnableLocalLogin = dso.EnableLocalLogin,
            FrontChannelLogoutUri = dso.FrontChannelLogoutUri,
            FrontChannelLogoutSessionRequired = dso.FrontChannelLogoutSessionRequired,
            BackChannelLogoutUri = dso.BackChannelLogoutUri,
            BackChannelLogoutSessionRequired = dso.BackChannelLogoutSessionRequired,
            InitiateLoginUri = dso.InitiateLoginUri,

            // PAR
            RequirePushedAuthorization = dso.RequirePushedAuthorization,
            PushedAuthorizationLifetime = dso.PushedAuthorizationLifetime,

            // Device/CIBA
            UserCodeType = dso.UserCodeType,
            DeviceCodeLifetime = dso.DeviceCodeLifetime,
            CibaLifetime = dso.CibaLifetime,
            PollingInterval = dso.PollingInterval,

            // Collections
            AllowedGrantTypes = dso.AllowedGrantTypes.ToList().AsReadOnly(),
            AllowedScopes = scopeNames,
            RedirectUris = dso.RedirectUris.ToList().AsReadOnly(),
            PostLogoutRedirectUris = dso.PostLogoutRedirectUris.ToList().AsReadOnly(),
            AllowedIdentityTokenSigningAlgorithms = dso.AllowedIdentityTokenSigningAlgorithms.ToList().AsReadOnly(),
            IdentityProviderRestrictions = dso.IdentityProviderRestrictions.ToList().AsReadOnly(),
            AllowedCorsOrigins = dso.AllowedCorsOrigins.ToList().AsReadOnly(),

            ExtendedProperties = EavMapper.ToMutableCollection(attributeValueReader.Read(dso.ExtendedAttributeValues, schema, StoredAttributeOwner.ForClient(dso)).Values),

            // Secrets (metadata only, no Value exposed)
            ClientSecrets = dso.ClientSecrets
                .Select(s => new ClientSecretConfiguration
                {
                    Id = s.Id,
                    Description = s.Description,
                    Expiration = s.Expiration,
                    Type = s.Type
                })
                .ToList()
                .AsReadOnly(),

            Claims = dso.Claims
                .Select(c => new ClientClaimConfiguration
                {
                    Type = c.Type,
                    Value = c.Value,
                    ValueType = c.ValueType
                })
                .ToList()
                .AsReadOnly(),

            Created = timestamps.Created,
            LastUpdated = timestamps.LastUpdated
        };

    private static ClientListItem MapToListItem(ClientDso.V1 dso, int allowedScopeCount, EntityTimestamps timestamps) =>
        new()
        {
            Id = (ClientId)dso.Id,
            ClientId = dso.ClientId,
            ClientName = dso.ClientName,
            Enabled = dso.Enabled,
            Description = dso.Description,
            AllowedGrantTypes = [.. dso.AllowedGrantTypes],
            AllowedScopeCount = allowedScopeCount,
            RedirectUriCount = dso.RedirectUris.Count,
            Created = timestamps.Created,
            LastUpdated = timestamps.LastUpdated
        };

    private static (string Type, string Value, string? HashAlgorithmName) ShapeSecret(CreateClientSecret secret)
    {
        var type = secret.Type ?? IdentityServerConstants.SecretTypes.SharedSecret;
        var algorithm = secret.HashAlgorithm ?? SecretHashAlgorithm.Sha256;

        if (type is IdentityServerConstants.SecretTypes.X509CertificateThumbprint
            or IdentityServerConstants.SecretTypes.X509CertificateName
            or IdentityServerConstants.SecretTypes.JsonWebKey
            or IdentityServerConstants.SecretTypes.X509CertificateBase64)
        {
            // Key-material secret types (JWK and X509 certificate values/thumbprints/names) are
            // compared directly against key material by validators, so they must be stored verbatim.
            return (type, secret.PlaintextValue, null);
        }

        var bytes = Encoding.UTF8.GetBytes(secret.PlaintextValue);
        var (value, algorithmName) = algorithm == SecretHashAlgorithm.Sha512
            ? (Convert.ToBase64String(SHA512.HashData(bytes)), "SHA512")
            : (Convert.ToBase64String(SHA256.HashData(bytes)), "SHA256");

        return (type, value, algorithmName);
    }
}
