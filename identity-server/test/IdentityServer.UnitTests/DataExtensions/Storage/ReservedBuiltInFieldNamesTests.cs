// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using System.Reflection;
using Duende.IdentityServer.Admin.ApiResources;
using Duende.IdentityServer.Admin.ApiScopes;
using Duende.IdentityServer.Admin.Clients;
using Duende.IdentityServer.Admin.IdentityProviders;
using Duende.IdentityServer.Admin.IdentityResources;
using Duende.IdentityServer.Admin.SamlServiceProviders;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Stores.Storage.ApiResources;
using Duende.IdentityServer.Stores.Storage.ApiScopes;
using Duende.IdentityServer.Stores.Storage.Clients;
using Duende.IdentityServer.Stores.Storage.IdentityProviders;
using Duende.IdentityServer.Stores.Storage.IdentityResources;
using Duende.IdentityServer.Stores.Storage.SamlServiceProviders;
using Duende.Spaces;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.UserManagement.Profiles;

namespace IdentityServer.UnitTests.DataExtensions.Storage;

/// <summary>
/// Tests for the reserved built-in field names (<see cref="ReservedBuiltInFieldNames"/>) that a schema
/// attribute code can't use because it would collide with a built-in search field.
///
/// The "covers built-in fields" tests below build a fully populated sample DSO for each entity, with an
/// empty schema (so no extended attributes get written), run it through the entity's real
/// <c>BuildSearchFields</c>, and assert every distinct top-level field path it wrote is in
/// <see cref="ReservedBuiltInFieldNames"/> for that schema. That way a new built-in search field added to a
/// repository without a matching addition to <see cref="ReservedBuiltInFieldNames"/> fails this test, instead
/// of silently becoming indexable through an extended attribute with the same code.
/// </summary>
public sealed class ReservedBuiltInFieldNamesTests
{
    private static void AssertAllPathsAreReserved(SchemaId schemaId, SearchFieldCollection fields)
    {
        var topLevelPaths = fields
            .Select(f => f.FieldPath.Split('.')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        topLevelPaths.ShouldNotBeEmpty();

        var reserved = ReservedBuiltInFieldNames.ForSchema(schemaId);
        reserved.ShouldNotBeNull();

        foreach (var path in topLevelPaths)
        {
            reserved!.Contains(path).ShouldBeTrue($"'{path}' is written by BuildSearchFields for {schemaId} but isn't in ReservedBuiltInFieldNames.");
        }
    }

    [Fact]
    public void client_reserved_names_cover_built_in_fields()
    {
        var dso = new ClientDso.V1
        {
            Id = Guid.NewGuid(),
            ClientId = "client1",
            Enabled = true,
            ProtocolType = "oidc",
            ClientName = "Client One",
            RequireClientSecret = false,
            RequirePkce = false,
            AllowPlainTextPkce = false,
            RequireRequestObject = false,
            RequireDPoP = false,
            DPoPValidationMode = 0,
            DPoPClockSkewTicks = TimeSpan.FromMinutes(5).Ticks,
            RequireConsent = false,
            AllowRememberConsent = true,
            AllowAccessTokensViaBrowser = false,
            AllowOfflineAccess = true,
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
            AllowedGrantTypes = ["authorization_code", "refresh_token"],
            RedirectUris = [],
            PostLogoutRedirectUris = [],
            AllowedIdentityTokenSigningAlgorithms = [],
            IdentityProviderRestrictions = [],
            AllowedCorsOrigins = ["https://example.com", "https://other.example.com"],
            ClientSecrets = [],
            Claims = []
        };

        var fields = ClientRepository.BuildSearchFields(dso, AttributeSchema.Empty);

        AssertAllPathsAreReserved(SchemaId.Client, fields);
    }

    [Fact]
    public void api_resource_reserved_names_cover_built_in_fields()
    {
        var dso = new ApiResourceDso.V1
        {
            Id = Guid.NewGuid(),
            Name = "resource1",
            Enabled = true,
            DisplayName = "Resource One",
            ShowInDiscoveryDocument = true,
            RequireResourceIndicator = false,
            UserClaims = [],
            AllowedAccessTokenSigningAlgorithms = [],
            ApiSecrets = []
        };

        var fields = ApiResourceRepository.BuildSearchFields(dso, AttributeSchema.Empty);

        AssertAllPathsAreReserved(SchemaId.ApiResource, fields);
    }

    [Fact]
    public void api_scope_reserved_names_cover_built_in_fields()
    {
        var dso = new ApiScopeDso.V1
        {
            Id = Guid.NewGuid(),
            Name = "scope1",
            Enabled = true,
            DisplayName = "Scope One",
            ShowInDiscoveryDocument = true,
            Required = false,
            Emphasize = false,
            UserClaims = []
        };

        var fields = ApiScopeRepository.BuildSearchFields(dso, AttributeSchema.Empty);

        AssertAllPathsAreReserved(SchemaId.ApiScope, fields);
    }

    [Fact]
    public void identity_resource_reserved_names_cover_built_in_fields()
    {
        var dso = new IdentityResourceDso.V1
        {
            Id = Guid.NewGuid(),
            Name = "identity1",
            Enabled = true,
            DisplayName = "Identity One",
            ShowInDiscoveryDocument = true,
            Required = false,
            Emphasize = false,
            UserClaims = []
        };

        var fields = IdentityResourceRepository.BuildSearchFields(dso, AttributeSchema.Empty);

        AssertAllPathsAreReserved(SchemaId.IdentityResource, fields);
    }

    [Fact]
    public void saml_service_provider_reserved_names_cover_built_in_fields()
    {
        var dso = new SamlServiceProviderDso.V1
        {
            Id = Guid.NewGuid(),
            EntityId = "urn:entity:1",
            Enabled = true,
            DisplayName = "SP One",
            AssertionConsumerServiceUrls = [],
            SingleLogoutServiceUrls = [],
            Certificates = [],
            AllowIdpInitiated = false,
            ClaimMappings = new Dictionary<string, string>(),
            AuthnContextMappings = new Dictionary<string, string>(),
            RequestedClaimTypes = [],
            AllowedSignatureAlgorithms = []
        };

        var fields = SamlServiceProviderRepository.BuildSearchFields(dso, AttributeSchema.Empty);

        AssertAllPathsAreReserved(SchemaId.SamlServiceProvider, fields);
    }

    [Fact]
    public void identity_provider_reserved_names_cover_built_in_fields_for_any_type()
    {
        var dso = new IdentityProviderDso.V1
        {
            Id = Guid.NewGuid(),
            Scheme = "scheme1",
            Enabled = true,
            Type = "oidc",
            DisplayName = "IdP One"
        };

        var oidcFields = IdentityProviderRepository.BuildSearchFields(dso, AttributeSchema.Empty);
        AssertAllPathsAreReserved(SchemaId.OidcIdentityProvider, oidcFields);

        var customDso = dso with { Type = "custom" };
        var customFields = IdentityProviderRepository.BuildSearchFields(customDso, AttributeSchema.Empty);
        AssertAllPathsAreReserved(SchemaId.BuildIdentityProviderId("custom"), customFields);
    }

    [Fact]
    public void user_profile_reserves_active_for_the_native_state() =>
        ReservedBuiltInFieldNames.ForSchema(SchemaId.UserProfile).ShouldNotBeNull().ShouldContain("active");

    [Fact]
    public void user_profile_reservation_is_case_insensitive()
    {
        ReservedBuiltInFieldNames.Reserved(SchemaId.UserProfile, AttributeCode.Create("active")).ShouldBe("active");
        ReservedBuiltInFieldNames.Reserved(SchemaId.UserProfile, AttributeCode.Create("ACTIVE")).ShouldBe("active");
        ReservedBuiltInFieldNames.Reserved(SchemaId.UserProfile, AttributeCode.Create("department")).ShouldBeNull();
    }

    [Fact]
    public void reservation_is_case_insensitive()
    {
        ReservedBuiltInFieldNames.Reserved(SchemaId.Client, AttributeCode.Create("enabled")).ShouldBe("enabled");
        ReservedBuiltInFieldNames.Reserved(SchemaId.Client, AttributeCode.Create("ENABLED")).ShouldBe("enabled");
        ReservedBuiltInFieldNames.Reserved(SchemaId.Client, AttributeCode.Create("department")).ShouldBeNull();
    }

    [Theory]
    [InlineData("created_at")]
    [InlineData("CREATED_AT")]
    [InlineData("last_updated_at")]
    [InlineData("LAST_UPDATED_AT")]
    public void user_profile_reserves_the_storage_system_fields_too(string code)
    {
        // created_at/last_updated_at are resolved specifically for user profiles
        // (Duende.UserManagement.Profiles.UserProfileQueryFields) to the storage-level system fields
        // (Duende.Storage.Internal.Querying.SystemFields). AttributeSchema.AddAttributeDefinition checks
        // this too (via SystemFields.IsReservedAttributeName) but isn't reachable from AttributeSchema.Load,
        // StorageSchemaAdmin or InMemorySchemaStore, so ReservedBuiltInFieldNames.Reserved must check it too
        // for user profile schemas specifically. Every AdminQueryModel without a custom builtInResolver
        // (see Duende.IdentityServer.Internal.AdminQueryModel) resolves these names the same way, so
        // configuration entities (e.g. clients) reserve them too, not just user profiles.
        ReservedBuiltInFieldNames.Reserved(SchemaId.UserProfile, AttributeCode.Create(code)).ShouldNotBeNull();
        ReservedBuiltInFieldNames.Reserved(SchemaId.Client, AttributeCode.Create(code)).ShouldNotBeNull();
    }

    [Fact]
    public void in_memory_schema_store_throws_for_a_reserved_code()
    {
        var schema = new SchemaConfiguration
        {
            SchemaId = SchemaId.Client,
            AttributeDefinitions = [new TypedAttributeDefinition<bool>(AttributeCode.Create("enabled"), new ScalarAttributeType(ScalarDataType.Boolean))]
        };

        Should.Throw<InvalidOperationException>(() => new InMemorySchemaStore([schema]))
            .Message.ShouldContain("enabled");
    }

    [Fact]
    public void in_memory_schema_store_throws_for_idp_custom_type_colliding_with_scheme()
    {
        var schema = new SchemaConfiguration
        {
            SchemaId = SchemaId.BuildIdentityProviderId("custom"),
            AttributeDefinitions = [new TypedAttributeDefinition<string>(AttributeCode.Create("scheme"), new ScalarAttributeType(ScalarDataType.String))]
        };

        Should.Throw<InvalidOperationException>(() => new InMemorySchemaStore([schema]));
    }

    [Fact]
    public void in_memory_schema_store_accepts_a_non_colliding_code() =>
        Should.NotThrow(() => new InMemorySchemaStore([new SchemaConfiguration
        {
            SchemaId = SchemaId.Client,
            AttributeDefinitions = [new TypedAttributeDefinition<string>(AttributeCode.Create("department"), new ScalarAttributeType(ScalarDataType.String))]
        }]));

    // Pins each entity's reserved set to exactly the names this refactor replaced (previously hand-written
    // string literals in ReservedBuiltInFieldNames), so moving the source of truth to each repository's
    // Field definitions doesn't silently change behaviour. Also includes "created_at"/"last_updated_at":
    // every AdminQueryModel without a custom builtInResolver resolves them to Storage's system
    // DateTimeFields, so they're reserved for these entities too (see ReservedBuiltInFieldNames).
    [Theory]
    [InlineData("Client", "clientId", "clientName", "enabled", "grantType", "allowedCorsOrigin", "created_at", "last_updated_at")]
    [InlineData("ApiResource", "name", "enabled", "apiResourceId", "created_at", "last_updated_at")]
    [InlineData("ApiScope", "name", "enabled", "id", "created_at", "last_updated_at")]
    [InlineData("IdentityResource", "name", "enabled", "id", "created_at", "last_updated_at")]
    [InlineData("SamlServiceProvider", "entityId", "displayName", "enabled", "created_at", "last_updated_at")]
    [InlineData("IdentityProvider", "scheme", "displayName", "enabled", "type", "created_at", "last_updated_at")]
    [InlineData("Space", "name", "enabled", "poolId", "isDeleted", "origin", "originWithPath", "created_at", "last_updated_at")]
    public void reserved_set_matches_the_previous_literal_list(string entity, params string[] expected)
    {
        var schemaId = entity switch
        {
            "Client" => SchemaId.Client,
            "ApiResource" => SchemaId.ApiResource,
            "ApiScope" => SchemaId.ApiScope,
            "IdentityResource" => SchemaId.IdentityResource,
            "SamlServiceProvider" => SchemaId.SamlServiceProvider,
            "IdentityProvider" => SchemaId.OidcIdentityProvider,
            "Space" => SchemaId.Space,
            _ => throw new ArgumentOutOfRangeException(nameof(entity), entity, "Unknown entity")
        };

        var reserved = ReservedBuiltInFieldNames.ForSchema(schemaId);

        reserved.ShouldNotBeNull();
        reserved!.Count.ShouldBe(expected.Length);
        foreach (var name in expected)
        {
            reserved.Contains(name).ShouldBeTrue($"'{name}' expected in the reserved set for {entity}.");
        }
    }

    [Fact]
    public void user_profile_reserved_set_matches_the_previous_literal_list()
    {
        var reserved = ReservedBuiltInFieldNames.ForSchema(SchemaId.UserProfile);

        reserved.ShouldNotBeNull();
        reserved!.Count.ShouldBe(3);
        reserved.ShouldContain("active");
        reserved.ShouldContain(Duende.Storage.Internal.Querying.SystemFields.CreatedAttributeName);
        reserved.ShouldContain(Duende.Storage.Internal.Querying.SystemFields.LastUpdatedAttributeName);
    }

    // Every public const string in each XxxQueryFields class must be in that entity's reserved set
    // (case-insensitively): an admin filter/sort name a client can use must always name a built-in field
    // that's reserved against schema attribute collisions, not something ReservedBuiltInFieldNames forgot.
    [Theory]
    [InlineData(typeof(ClientQueryFields), "Client")]
    [InlineData(typeof(ApiResourceQueryFields), "ApiResource")]
    [InlineData(typeof(ApiScopeQueryFields), "ApiScope")]
    [InlineData(typeof(IdentityResourceQueryFields), "IdentityResource")]
    [InlineData(typeof(SamlServiceProviderQueryFields), "SamlServiceProvider")]
    [InlineData(typeof(IdentityProviderQueryFields), "IdentityProvider")]
    [InlineData(typeof(SpaceQueryFields), "Space")]
    [InlineData(typeof(UserProfileQueryFields), "UserProfile")]
    public void every_query_field_constant_is_reserved(Type queryFieldsType, string entity)
    {
        var schemaId = entity switch
        {
            "Client" => SchemaId.Client,
            "ApiResource" => SchemaId.ApiResource,
            "ApiScope" => SchemaId.ApiScope,
            "IdentityResource" => SchemaId.IdentityResource,
            "SamlServiceProvider" => SchemaId.SamlServiceProvider,
            "IdentityProvider" => SchemaId.OidcIdentityProvider,
            "Space" => SchemaId.Space,
            "UserProfile" => SchemaId.UserProfile,
            _ => throw new ArgumentOutOfRangeException(nameof(entity), entity, "Unknown entity")
        };

        var reserved = ReservedBuiltInFieldNames.ForSchema(schemaId);
        reserved.ShouldNotBeNull();

        var constants = queryFieldsType
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

        constants.ShouldNotBeEmpty();

        foreach (var name in constants)
        {
            reserved!.Contains(name).ShouldBeTrue($"'{name}' ({queryFieldsType.Name}) isn't in ReservedBuiltInFieldNames for {entity}.");
        }
    }
}
