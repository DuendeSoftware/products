// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.Clients;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.IntegrationTests.Admin;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Stores.Storage.ApiResources;
using Duende.IdentityServer.Stores.Storage.ApiScopes;
using Duende.IdentityServer.Stores.Storage.Clients;
using Duende.IdentityServer.Stores.Storage.IdentityProviders;
using Duende.IdentityServer.Stores.Storage.IdentityResources;
using Duende.IdentityServer.Stores.Storage.Resources;
using Duende.IdentityServer.Validation;
using Duende.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Duende.IdentityServer.IntegrationTests.Stores.Storage;

/// <summary>
/// Task 5: the runtime client, identity provider and resource stores read through the shared
/// <see cref="AttributeValueReader"/>, warn once per cache fill (with store caching registered) or once
/// per lookup (without it, Decision 17), and expose every schema-defined attribute in <c>Properties</c>
/// in the Decision 13 representations.
/// </summary>
public sealed class StorageRuntimeStorePropertiesTests : IAsyncDisposable
{
    private static readonly AttributeCode CountCode = AttributeCode.Create("count");
    private static readonly AttributeCode FlagCode = AttributeCode.Create("flag");
    private static readonly AttributeCode PriceCode = AttributeCode.Create("price");
    private static readonly AttributeCode StartCode = AttributeCode.Create("start");
    private static readonly AttributeCode StampCode = AttributeCode.Create("stamp");
    private static readonly AttributeCode AddressCode = AttributeCode.Create("address");
    private static readonly AttributeCode StreetCode = AttributeCode.Create("street");
    private static readonly AttributeCode TagsCode = AttributeCode.Create("tags");
    private static readonly AttributeCode EmptyListCode = AttributeCode.Create("empty_list");
    private static readonly AttributeCode EmptyComplexCode = AttributeCode.Create("empty_complex");

    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private ServiceProvider? _provider;

    public async ValueTask DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
    }

    private static SchemaConfiguration ClientSchema() => new()
    {
        SchemaId = SchemaId.Client,
        AttributeDefinitions =
        [
            new AttributeDefinition { Code = CountCode, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) },
        ]
    };

    private static SchemaConfiguration CountSchema(SchemaId schemaId) => new()
    {
        SchemaId = schemaId,
        AttributeDefinitions =
        [
            new AttributeDefinition { Code = CountCode, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) },
        ]
    };

    [Fact]
    public async Task Without_store_caching_registered_i_client_store_resolves_to_validating_client_store()
    {
        _provider = await StorageContractTestServices.CreateAsync(
            $"RuntimeDi_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage().AddClientConfigurationValidator<NopClientConfigurationValidator>(),
            schemas: [ClientSchema()]);

        var store = _provider.GetRequiredService<IClientStore>();

        store.ShouldBeOfType<ValidatingClientStore<ClientStore>>();
    }

    [Fact]
    public async Task Without_store_caching_each_lookup_of_a_drifted_client_warns()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        _provider = await StorageContractTestServices.CreateAsync(
            $"RuntimeNoCache_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage().AddClientConfigurationValidator<NopClientConfigurationValidator>(),
            services => services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs))),
            schemas: [ClientSchema()]);

        var clientId = await SeedDriftedClientAsync();

        var store = _provider.GetRequiredService<IClientStore>();
        await store.FindClientByIdAsync(clientId, _ct);
        await store.FindClientByIdAsync(clientId, _ct);

        SkippedWarnings(logs).Count.ShouldBe(2);
    }

    [Fact]
    public async Task With_store_caching_two_lookups_of_a_drifted_client_warn_once_naming_the_client_id()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        _provider = await StorageContractTestServices.CreateAsync(
            $"RuntimeCached_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage()
                .AddClientConfigurationValidator<NopClientConfigurationValidator>()
                .AddClientStoreCache<ClientStore>(),
            services => services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs))),
            schemas: [ClientSchema()]);

        var clientId = await SeedDriftedClientAsync();

        var store = _provider.GetRequiredService<IClientStore>();
        await store.FindClientByIdAsync(clientId, _ct);
        await store.FindClientByIdAsync(clientId, _ct);

        var warnings = SkippedWarnings(logs);
        warnings.Count.ShouldBe(1);
        warnings[0].Message.ShouldContain(clientId);
    }

    [Fact]
    public async Task Properties_contains_every_defined_attribute_in_decision_13_representations()
    {
        var schema = new SchemaConfiguration
        {
            SchemaId = SchemaId.Client,
            AttributeDefinitions =
            [
                new AttributeDefinition { Code = CountCode, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) },
                new AttributeDefinition { Code = FlagCode, AttributeType = new ScalarAttributeType(ScalarDataType.Boolean) },
                new AttributeDefinition { Code = PriceCode, AttributeType = new ScalarAttributeType(ScalarDataType.Decimal) },
                new AttributeDefinition { Code = StartCode, AttributeType = new ScalarAttributeType(ScalarDataType.Date) },
                new AttributeDefinition { Code = StampCode, AttributeType = new ScalarAttributeType(ScalarDataType.DateTime) },
                new AttributeDefinition
                {
                    Code = AddressCode,
                    AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                    {
                        [StreetCode] = ComplexAttributeProperty.Of(ScalarDataType.String)
                    })
                },
                new AttributeDefinition { Code = TagsCode, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)) },
                new AttributeDefinition { Code = EmptyListCode, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)) },
                new AttributeDefinition
                {
                    Code = EmptyComplexCode,
                    AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                    {
                        [StreetCode] = ComplexAttributeProperty.Of(ScalarDataType.String)
                    })
                },
            ]
        };

        _provider = await StorageContractTestServices.CreateAsync(
            $"RuntimeProps_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage().AddClientConfigurationValidator<NopClientConfigurationValidator>(),
            schemas: [schema]);

        var extendedProperties = new AttributeValueCollection();
        extendedProperties.Set(CountCode, 42);
        extendedProperties.Set(FlagCode, true);
        extendedProperties.Set(PriceCode, 9.90m);
        extendedProperties.Set(StartCode, new DateOnly(2026, 1, 2));
        extendedProperties.Set(StampCode, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        extendedProperties.Set(AddressCode, new Dictionary<string, object> { ["street"] = "Main St" });
        extendedProperties.Set(TagsCode, new List<object> { "a", "b" });
        extendedProperties.Set(EmptyListCode, new List<object>());
        extendedProperties.Set(EmptyComplexCode, new Dictionary<string, object>());

        var clientId = $"props_client_{Guid.NewGuid():N}";
        var create = await _provider.GetRequiredService<IClientAdmin>().CreateAsync(new CreateClient
        {
            ClientId = clientId,
            ExtendedProperties = extendedProperties
        }, _ct);
        create.IsSuccess.ShouldBeTrue($"Create failed: {string.Join("; ", create.Errors?.Select(e => e.Message) ?? [])}");

        var client = await _provider.GetRequiredService<IClientStore>().FindClientByIdAsync(clientId, _ct);

        client.ShouldNotBeNull();
        client.Properties.ShouldSatisfyAllConditions(
            p => p["count"].ShouldBe("42"),
            p => p["flag"].ShouldBe("true"),
            p => p["price"].ShouldBe("9.90"),
            p => p["start"].ShouldBe("2026-01-02"),
            p => p["stamp"].ShouldBe("2026-01-01T00:00:00+00:00"),
            p => p["address.street"].ShouldBe("Main St"),
            p => p["tags[0]"].ShouldBe("a"),
            p => p["tags[1]"].ShouldBe("b"),
            p => p.ContainsKey("empty_list").ShouldBeFalse(),
            p => p.ContainsKey("empty_complex").ShouldBeFalse());
    }

    [Fact]
    public async Task Without_store_caching_each_lookup_of_a_drifted_identity_provider_warns()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        var schema = new SchemaConfiguration
        {
            SchemaId = SchemaId.BuildIdentityProviderId("oidc"),
            AttributeDefinitions = [new AttributeDefinition { Code = CountCode, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) }]
        };
        _provider = await StorageContractTestServices.CreateAsync(
            $"IdpNoCache_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage().AddIdentityProviderConfigurationValidator<NopIdentityProviderConfigurationValidator>(),
            services =>
            {
                services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs)));
                services.Replace(ServiceDescriptor.Singleton<IIdentityProviderFactory, TestIdentityProviderFactory>());
            },
            schemas: [schema]);

        var scheme = await SeedDriftedIdentityProviderAsync();

        var store = _provider.GetRequiredService<IIdentityProviderStore>();
        await store.GetBySchemeAsync(scheme, _ct);
        await store.GetBySchemeAsync(scheme, _ct);

        SkippedWarnings(logs).Count.ShouldBe(2);
    }

    [Fact]
    public async Task With_store_caching_two_lookups_of_a_drifted_identity_provider_warn_once_naming_the_scheme()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        var schema = new SchemaConfiguration
        {
            SchemaId = SchemaId.BuildIdentityProviderId("oidc"),
            AttributeDefinitions = [new AttributeDefinition { Code = CountCode, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) }]
        };
        _provider = await StorageContractTestServices.CreateAsync(
            $"IdpCached_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage()
                .AddIdentityProviderConfigurationValidator<NopIdentityProviderConfigurationValidator>()
                .AddIdentityProviderStoreCache<IdentityProviderStore>(),
            services =>
            {
                services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs)));
                services.Replace(ServiceDescriptor.Singleton<IIdentityProviderFactory, TestIdentityProviderFactory>());
            },
            schemas: [schema]);

        var scheme = await SeedDriftedIdentityProviderAsync();

        var store = _provider.GetRequiredService<IIdentityProviderStore>();
        await store.GetBySchemeAsync(scheme, _ct);
        await store.GetBySchemeAsync(scheme, _ct);

        var warnings = SkippedWarnings(logs);
        warnings.Count.ShouldBe(1);
        warnings[0].Message.ShouldContain(scheme);
    }

    [Fact]
    public async Task An_oidc_dynamic_provider_stored_with_a_boolean_attribute_is_read_with_the_typed_value()
    {
        _provider = await StorageContractTestServices.CreateAsync(
            $"IdpBool_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage().AddIdentityProviderConfigurationValidator<NopIdentityProviderConfigurationValidator>(),
            services => services.Replace(ServiceDescriptor.Singleton<IIdentityProviderFactory, TestIdentityProviderFactory>()),
            schemas:
            [
                new SchemaConfiguration
                {
                    SchemaId = SchemaId.BuildIdentityProviderId("oidc"),
                    AttributeDefinitions = [new AttributeDefinition { Code = AttributeCode.Create("UsePkce"), AttributeType = new ScalarAttributeType(ScalarDataType.Boolean) }]
                }
            ]);

        var repo = _provider.GetRequiredService<IdentityProviderRepository>();
        var scheme = $"oidc_{Guid.NewGuid():N}";
        await repo.CreateAsync(UuidV7.New(), new IdentityProviderDso.V1
        {
            Id = Guid.NewGuid(),
            Scheme = scheme,
            DisplayName = scheme,
            Enabled = true,
            Type = "oidc",
            ExtendedAttributeValues = [new AttributeValueDso.V1("UsePkce", "false")]
        }, _ct);

        var provider = await _provider.GetRequiredService<IIdentityProviderStore>().GetBySchemeAsync(scheme, _ct);

        provider.ShouldBeOfType<OidcProvider>();
        ((OidcProvider)provider!).UsePkce.ShouldBeFalse();
    }

    [Fact]
    public async Task Without_store_caching_each_lookup_of_a_drifted_api_scope_warns()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        var scopeName = $"drifted_scope_{Guid.NewGuid():N}";
        _provider = await StorageContractTestServices.CreateAsync(
            $"ScopeNoCache_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage(),
            services => services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs))),
            schemas: [CountSchema(SchemaId.ApiScope)]);
        await SeedDriftedApiScopeAsync(scopeName);

        var store = _provider.GetRequiredService<IResourceStore>();
        await store.FindApiScopesByNameAsync([scopeName], _ct);
        await store.FindApiScopesByNameAsync([scopeName], _ct);

        SkippedWarnings(logs).Count.ShouldBe(2);
    }

    [Fact]
    public async Task With_store_caching_two_lookups_of_a_drifted_api_scope_warn_once_naming_the_scope_name()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        var scopeName = $"drifted_scope_{Guid.NewGuid():N}";
        _provider = await StorageContractTestServices.CreateAsync(
            $"ScopeCached_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage().AddResourceStoreCache<StorageResourceStore>(),
            services => services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs))),
            schemas: [CountSchema(SchemaId.ApiScope)]);
        await SeedDriftedApiScopeAsync(scopeName);

        var store = _provider.GetRequiredService<IResourceStore>();
        await store.FindApiScopesByNameAsync([scopeName], _ct);
        await store.FindApiScopesByNameAsync([scopeName], _ct);

        var warnings = SkippedWarnings(logs);
        warnings.Count.ShouldBe(1);
        warnings[0].Message.ShouldContain(scopeName);
    }

    [Fact]
    public async Task Without_store_caching_each_lookup_of_a_drifted_api_resource_warns()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        var resourceName = $"drifted_resource_{Guid.NewGuid():N}";
        _provider = await StorageContractTestServices.CreateAsync(
            $"ResourceNoCache_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage(),
            services => services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs))),
            schemas: [CountSchema(SchemaId.ApiResource)]);
        await SeedDriftedApiResourceAsync(resourceName);

        var store = _provider.GetRequiredService<IResourceStore>();
        await store.FindApiResourcesByNameAsync([resourceName], _ct);
        await store.FindApiResourcesByNameAsync([resourceName], _ct);

        SkippedWarnings(logs).Count.ShouldBe(2);
    }

    [Fact]
    public async Task With_store_caching_two_lookups_of_a_drifted_api_resource_warn_once_naming_the_resource_name()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        var resourceName = $"drifted_resource_{Guid.NewGuid():N}";
        _provider = await StorageContractTestServices.CreateAsync(
            $"ResourceCached_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage().AddResourceStoreCache<StorageResourceStore>(),
            services => services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs))),
            schemas: [CountSchema(SchemaId.ApiResource)]);
        await SeedDriftedApiResourceAsync(resourceName);

        var store = _provider.GetRequiredService<IResourceStore>();
        await store.FindApiResourcesByNameAsync([resourceName], _ct);
        await store.FindApiResourcesByNameAsync([resourceName], _ct);

        var warnings = SkippedWarnings(logs);
        warnings.Count.ShouldBe(1);
        warnings[0].Message.ShouldContain(resourceName);
    }

    [Fact]
    public async Task Without_store_caching_each_lookup_of_a_drifted_identity_resource_warns()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        var resourceName = $"drifted_identity_resource_{Guid.NewGuid():N}";
        _provider = await StorageContractTestServices.CreateAsync(
            $"IdentityResourceNoCache_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage(),
            services => services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs))),
            schemas: [CountSchema(SchemaId.IdentityResource)]);
        await SeedDriftedIdentityResourceAsync(resourceName);

        var store = _provider.GetRequiredService<IResourceStore>();
        await store.FindIdentityResourcesByScopeNameAsync([resourceName], _ct);
        await store.FindIdentityResourcesByScopeNameAsync([resourceName], _ct);

        SkippedWarnings(logs).Count.ShouldBe(2);
    }

    [Fact]
    public async Task With_store_caching_two_lookups_of_a_drifted_identity_resource_warn_once_naming_the_resource_name()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        var resourceName = $"drifted_identity_resource_{Guid.NewGuid():N}";
        _provider = await StorageContractTestServices.CreateAsync(
            $"IdentityResourceCached_{Guid.NewGuid():N}",
            b => b.AddConfigurationStorage().AddResourceStoreCache<StorageResourceStore>(),
            services => services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs))),
            schemas: [CountSchema(SchemaId.IdentityResource)]);
        await SeedDriftedIdentityResourceAsync(resourceName);

        var store = _provider.GetRequiredService<IResourceStore>();
        await store.FindIdentityResourcesByScopeNameAsync([resourceName], _ct);
        await store.FindIdentityResourcesByScopeNameAsync([resourceName], _ct);

        var warnings = SkippedWarnings(logs);
        warnings.Count.ShouldBe(1);
        warnings[0].Message.ShouldContain(resourceName);
    }

    // Seeds an API scope directly through ApiScopeRepository with a stored "count" value
    // ("not-a-number") that no longer complies with the schema's Integer type.
    private async Task SeedDriftedApiScopeAsync(string scopeName)
    {
        var repo = _provider!.GetRequiredService<ApiScopeRepository>();
        var dso = new ApiScopeDso.V1
        {
            Id = Guid.NewGuid(),
            Name = scopeName,
            Enabled = true,
            ShowInDiscoveryDocument = true,
            Required = false,
            Emphasize = false,
            UserClaims = [],
            ExtendedAttributeValues = [new AttributeValueDso.V1(CountCode.Value, "not-a-number")]
        };
        await repo.CreateAsync(UuidV7.New(), dso, _ct);
    }

    // Seeds an API resource directly through ApiResourceRepository with a stored "count" value
    // ("not-a-number") that no longer complies with the schema's Integer type.
    private async Task SeedDriftedApiResourceAsync(string resourceName)
    {
        var repo = _provider!.GetRequiredService<ApiResourceRepository>();
        var dso = new ApiResourceDso.V1
        {
            Id = UuidV7.New().Value,
            Name = resourceName,
            Enabled = true,
            ShowInDiscoveryDocument = true,
            RequireResourceIndicator = false,
            UserClaims = [],
            AllowedAccessTokenSigningAlgorithms = [],
            ApiSecrets = [],
            ExtendedAttributeValues = [new AttributeValueDso.V1(CountCode.Value, "not-a-number")]
        };
        await repo.CreateAsync(UuidV7.New(), dso, [], _ct);
    }

    // Seeds an identity resource directly through IdentityResourceRepository with a stored "count"
    // value ("not-a-number") that no longer complies with the schema's Integer type.
    private async Task SeedDriftedIdentityResourceAsync(string resourceName)
    {
        var repo = _provider!.GetRequiredService<IdentityResourceRepository>();
        var dso = new IdentityResourceDso.V1
        {
            Id = Guid.NewGuid(),
            Name = resourceName,
            Enabled = true,
            ShowInDiscoveryDocument = true,
            Required = false,
            Emphasize = false,
            UserClaims = [],
            ExtendedAttributeValues = [new AttributeValueDso.V1(CountCode.Value, "not-a-number")]
        };
        await repo.CreateAsync(UuidV7.New(), dso, _ct);
    }

    private static List<FakeLogRecord> SkippedWarnings(FakeLogCollector logs) =>
        [.. logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped")];

    // Seeds an identity provider directly through IdentityProviderRepository, with a stored "count"
    // value that no longer complies with the schema's Integer type.
    private async Task<string> SeedDriftedIdentityProviderAsync()
    {
        var repo = _provider!.GetRequiredService<IdentityProviderRepository>();
        var scheme = $"drifted_idp_{Guid.NewGuid():N}";
        await repo.CreateAsync(UuidV7.New(), new IdentityProviderDso.V1
        {
            Id = Guid.NewGuid(),
            Scheme = scheme,
            DisplayName = scheme,
            Enabled = true,
            Type = "oidc",
            ExtendedAttributeValues = [new AttributeValueDso.V1(CountCode.Value, "not-a-number")]
        }, _ct);
        return scheme;
    }

    // Seeds a client directly through ClientRepository (bypassing admin validation, like the contract
    // tests do) with a stored "count" value ("not-a-number") that no longer complies with the schema's
    // Integer type, so the shared reader skips it and warns on every read.
    private async Task<string> SeedDriftedClientAsync()
    {
        var repo = _provider!.GetRequiredService<ClientRepository>();
        var clientId = $"drifted_client_{Guid.NewGuid():N}";
        var id = UuidV7.New();
        var dso = new ClientDso.V1
        {
            Id = id.Value,
            ClientId = clientId,
            Enabled = true,
            ProtocolType = "oidc",
            RequireClientSecret = false,
            RequirePkce = true,
            AllowPlainTextPkce = false,
            RequireRequestObject = false,
            RequireDPoP = false,
            DPoPValidationMode = 0,
            DPoPClockSkewTicks = 0,
            RequireConsent = false,
            AllowRememberConsent = true,
            AllowAccessTokensViaBrowser = false,
            AllowOfflineAccess = false,
            AccessTokenType = 0,
            IncludeJwtId = false,
            IdentityTokenLifetime = 300,
            AccessTokenLifetime = 3600,
            AuthorizationCodeLifetime = 300,
            AbsoluteRefreshTokenLifetime = 2592000,
            SlidingRefreshTokenLifetime = 1296000,
            RefreshTokenUsage = 1,
            RefreshTokenExpiration = 1,
            UpdateAccessTokenClaimsOnRefresh = false,
            AlwaysIncludeUserClaimsInIdToken = false,
            AlwaysSendClientClaims = false,
            EnableLocalLogin = true,
            FrontChannelLogoutSessionRequired = true,
            BackChannelLogoutSessionRequired = true,
            RequirePushedAuthorization = false,
            DeviceCodeLifetime = 300,
            AllowedGrantTypes = ["client_credentials"],
            RedirectUris = [],
            PostLogoutRedirectUris = [],
            AllowedIdentityTokenSigningAlgorithms = [],
            IdentityProviderRestrictions = [],
            AllowedCorsOrigins = [],
            ClientSecrets = [],
            Claims = [],
            ExtendedAttributeValues = [new AttributeValueDso.V1(CountCode.Value, "not-a-number")]
        };

        await repo.CreateAsync(id, dso, [], _ct);
        return clientId;
    }
}
