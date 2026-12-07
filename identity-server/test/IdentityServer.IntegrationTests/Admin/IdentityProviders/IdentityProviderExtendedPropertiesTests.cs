// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.IdentityProviders;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.Storage.Schema;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Duende.IdentityServer.IntegrationTests.Admin.IdentityProviders;

public sealed class IdentityProviderExtendedPropertiesTests : IAsyncLifetime
{
    private readonly StorageTestFixture _fixture = new();
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    // ── Schema validation ──────────────────────────────────────────────────

    [Fact]
    public async Task create_with_unknown_attribute_returns_validation_error()
    {
        var admin = _fixture.IdentityProviderAdmin;
        var provider = new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "oidc"
        };
        provider.ExtendedProperties.Set(AttributeCode.Create("bogus_attribute"), "value");

        var result = await admin.CreateAsync(provider, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed");
        var error = result.Errors.First(e => e.Code == "validation_failed");
        error.Message.ShouldContain("bogus_attribute");
    }

    [Fact]
    public async Task update_path_rejects_unknown_attribute()
    {
        var admin = _fixture.IdentityProviderAdmin;
        var provider = new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "oidc"
        };

        var createResult = await admin.CreateAsync(provider, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(AttributeCode.Create("bad_attr"), "value");

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors.ShouldNotBeNull();
        updateResult.Errors!.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task empty_extended_properties_bypasses_validation_for_any_type()
    {
        var admin = _fixture.IdentityProviderAdmin;

        // Create providers of different types with no extended properties - all should succeed
        var oidcResult = await admin.CreateAsync(new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "oidc"
        }, _ct);
        oidcResult.IsSuccess.ShouldBeTrue();

        var samlResult = await admin.CreateAsync(new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "saml"
        }, _ct);
        samlResult.IsSuccess.ShouldBeTrue();

        var unknownResult = await admin.CreateAsync(new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "custom_unknown_type"
        }, _ct);
        unknownResult.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task non_registered_provider_type_with_properties_fails_when_no_schema_registered()
    {
        var admin = _fixture.IdentityProviderAdmin;

        var provider = new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "custom_unregistered"
        };
        provider.ExtendedProperties.Set(AttributeCode.Create("SomeAttr"), "value");

        var result = await admin.CreateAsync(provider, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed");
        var error = result.Errors.First(e => e.Code == "validation_failed");
        error.Message.ShouldContain("SomeAttr");
        error.Message.ShouldContain("is not defined in the schema");
    }

    [Fact]
    public async Task create_with_extended_properties_fails_when_no_schema_configured()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var dbName = $"test_{Guid.NewGuid():N}";

        // Override the default schema store with an empty one to simulate a deployment
        // with no OIDC schema registered.
        services.AddIdentityServer()
            .AddStorage(storage =>
                storage.AddSqlite(opt =>
                    opt.ConnectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared"))
            .AddConfigurationStorage()
            .AddOperationalStorage()
            .AddIdentityProviderConfigurationValidator<NopIdentityProviderConfigurationValidator>();

        services.AddSingleton<ISchemaStore>(new InMemorySchemaStore([]));

        await using var provider = services.BuildServiceProvider();
        var schema = provider.GetRequiredService<IStorageInstanceSchema>();
        await schema.MigrateAsync(_ct);

        using var serviceScope = provider.CreateScope();
        var admin = serviceScope.ServiceProvider.GetRequiredService<IIdentityProviderAdmin>();

        var configuration = new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "oidc"
        };
        configuration.ExtendedProperties.Set(AttributeCode.Create("Authority"), "https://idp.example.com");

        var result = await admin.CreateAsync(configuration, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task user_schema_overrides_built_in_oidc_schema()
    {
        // The test fixture registers TestIdentityProviderAttributes.Schema with SchemaId idp:oidc
        // which extends the built-in schema with TenantId. If the override didn't work,
        // TenantId would be rejected as an unknown attribute.
        var admin = _fixture.IdentityProviderAdmin;

        var provider = new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "oidc"
        };
        provider.ExtendedProperties.Set(TestIdentityProviderAttributes.TenantId, "override-works");

        var result = await admin.CreateAsync(provider, _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed - schema override not working: {result}");

        var getResult = await admin.GetAsync(result.Id!, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.ExtendedProperties.TryGet(TestIdentityProviderAttributes.TenantId.Code, out var attr).ShouldBeTrue();
        attr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("override-works");
    }

    // ── OIDC provider round-trip ───────────────────────────────────────────

    [Fact]
    public async Task extended_properties_round_trip_after_create()
    {
        var admin = _fixture.IdentityProviderAdmin;
        var provider = new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "oidc"
        };
        provider.ExtendedProperties.Set(AttributeCode.Create("Authority"), "https://idp.example.com");
        provider.ExtendedProperties.Set(AttributeCode.Create("ClientId"), "my-client");
        provider.ExtendedProperties.Set(TestIdentityProviderAttributes.TenantId, "acme");

        var createResult = await admin.CreateAsync(provider, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var loaded = getResult.Item!;
        loaded.ExtendedProperties.Count.ShouldBe(3);

        loaded.ExtendedProperties.TryGet(AttributeCode.Create("Authority"), out var authorityAttr).ShouldBeTrue();
        authorityAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("https://idp.example.com");

        loaded.ExtendedProperties.TryGet(AttributeCode.Create("ClientId"), out var clientIdAttr).ShouldBeTrue();
        clientIdAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("my-client");

        loaded.ExtendedProperties.TryGet(TestIdentityProviderAttributes.TenantId.Code, out var tenantAttr).ShouldBeTrue();
        tenantAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("acme");
    }

    [Fact]
    public async Task update_with_extended_properties_succeeds()
    {
        var admin = _fixture.IdentityProviderAdmin;
        var provider = new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "oidc"
        };

        var createResult = await admin.CreateAsync(provider, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(TestIdentityProviderAttributes.TenantId, "updated-tenant");

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue();
        afterUpdate.Item!.ExtendedProperties.TryGet(TestIdentityProviderAttributes.TenantId.Code, out var attr).ShouldBeTrue();
        attr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("updated-tenant");
    }

    [Fact]
    public async Task all_oidc_attributes_round_trip_with_typed_accessors()
    {
        var admin = _fixture.IdentityProviderAdmin;
        var store = _fixture.IdentityProviderStore;

        var scheme = $"provider_{Guid.NewGuid():N}";
        var provider = new CreateIdentityProvider
        {
            Scheme = scheme,
            Type = "oidc"
        };
        provider.ExtendedProperties.Set(AttributeCode.Create("Authority"), "https://idp.example.com");
        provider.ExtendedProperties.Set(AttributeCode.Create("ClientId"), "my-client");
        provider.ExtendedProperties.Set(AttributeCode.Create("ClientSecret"), "super-secret");
        provider.ExtendedProperties.Set(AttributeCode.Create("ResponseType"), "code");
        provider.ExtendedProperties.Set(AttributeCode.Create("Scope"), "openid profile email");
        provider.ExtendedProperties.Set(AttributeCode.Create("GetClaimsFromUserInfoEndpoint"), "false");
        provider.ExtendedProperties.Set(AttributeCode.Create("UsePkce"), "true");
        provider.ExtendedProperties.Set(TestIdentityProviderAttributes.TenantId, "acme");

        var createResult = await admin.CreateAsync(provider, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        // Verify admin round-trip
        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.ExtendedProperties.Count.ShouldBe(8);

        // Verify store produces correct OidcProvider typed accessors
        var loaded = await store.GetBySchemeAsync(scheme, _ct);
        loaded.ShouldNotBeNull();
        var oidc = loaded.ShouldBeOfType<Models.OidcProvider>();
        oidc.Authority.ShouldBe("https://idp.example.com");
        oidc.ClientId.ShouldBe("my-client");
        oidc.ClientSecret.ShouldBe("super-secret");
        oidc.ResponseType.ShouldBe("code");
        oidc.Scope.ShouldBe("openid profile email");
        oidc.GetClaimsFromUserInfoEndpoint.ShouldBeFalse();
        oidc.UsePkce.ShouldBeTrue();
    }

    [Fact]
    public async Task oidc_provider_boolean_string_values_map_to_typed_accessors()
    {
        var admin = _fixture.IdentityProviderAdmin;
        var store = _fixture.IdentityProviderStore;

        var scheme = $"provider_{Guid.NewGuid():N}";
        var provider = new CreateIdentityProvider
        {
            Scheme = scheme,
            Type = "oidc"
        };
        provider.ExtendedProperties.Set(AttributeCode.Create("Authority"), "https://idp.example.com");
        provider.ExtendedProperties.Set(AttributeCode.Create("ClientId"), "client");
        provider.ExtendedProperties.Set(AttributeCode.Create("GetClaimsFromUserInfoEndpoint"), "false");
        provider.ExtendedProperties.Set(AttributeCode.Create("UsePkce"), "false");

        var createResult = await admin.CreateAsync(provider, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var loaded = await store.GetBySchemeAsync(scheme, _ct);
        var oidc = loaded.ShouldBeOfType<Models.OidcProvider>();
        oidc.GetClaimsFromUserInfoEndpoint.ShouldBeFalse();
        oidc.UsePkce.ShouldBeFalse();
    }

    // ── SAML provider round-trip ───────────────────────────────────────────

    [Fact]
    public async Task saml_provider_extended_properties_round_trip()
    {
        var admin = _fixture.IdentityProviderAdmin;

        var provider = new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "saml"
        };
        provider.ExtendedProperties.Set(AttributeCode.Create("IdpEntityId"), "https://idp.example.com/saml");
        provider.ExtendedProperties.Set(AttributeCode.Create("SingleSignOnServiceUrl"), "https://idp.example.com/sso");
        provider.ExtendedProperties.Set(AttributeCode.Create("BindingType"), "post");
        provider.ExtendedProperties.Set(AttributeCode.Create("AllowUnsolicitedAuthnResponse"), "true");
        provider.ExtendedProperties.Set(AttributeCode.Create("WantAssertionsSigned"), "false");
        provider.ExtendedProperties.Set(AttributeCode.Create("RequestedAuthnContextClassRef"), "urn:example:staff");
        provider.ExtendedProperties.Set(AttributeCode.Create("RequestedAuthnContextComparison"), "Maximum");

        var createResult = await admin.CreateAsync(provider, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.ExtendedProperties.Count.ShouldBe(7);

        getResult.Item!.ExtendedProperties.TryGet(AttributeCode.Create("IdpEntityId"), out var entityAttr).ShouldBeTrue();
        entityAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("https://idp.example.com/saml");

        getResult.Item!.ExtendedProperties.TryGet(AttributeCode.Create("BindingType"), out var bindingAttr).ShouldBeTrue();
        bindingAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("post");

        getResult.Item.ExtendedProperties.TryGet(AttributeCode.Create("RequestedAuthnContextClassRef"), out var classRef).ShouldBeTrue();
        classRef.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("urn:example:staff");
        getResult.Item.ExtendedProperties.TryGet(AttributeCode.Create("RequestedAuthnContextComparison"), out var comparison).ShouldBeTrue();
        comparison.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("Maximum");
    }

    [Fact]
    public async Task saml_provider_store_populates_properties_from_extended_values()
    {
        var admin = _fixture.IdentityProviderAdmin;
        var store = _fixture.IdentityProviderStore;

        var scheme = $"provider_{Guid.NewGuid():N}";
        var provider = new CreateIdentityProvider
        {
            Scheme = scheme,
            Type = "saml"
        };
        provider.ExtendedProperties.Set(AttributeCode.Create("IdpEntityId"), "https://idp.example.com/saml");
        provider.ExtendedProperties.Set(AttributeCode.Create("SingleSignOnServiceUrl"), "https://idp.example.com/sso");
        provider.ExtendedProperties.Set(AttributeCode.Create("AllowUnsolicitedAuthnResponse"), "true");
        provider.ExtendedProperties.Set(AttributeCode.Create("WantAssertionsSigned"), "false");

        var createResult = await admin.CreateAsync(provider, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var loaded = await store.GetBySchemeAsync(scheme, _ct);
        loaded.ShouldNotBeNull();

        // The store populates Properties from EAV - verify the dict values that
        // SamlProvider typed accessors would read.
        loaded.Properties.ShouldContainKeyAndValue("IdpEntityId", "https://idp.example.com/saml");
        loaded.Properties.ShouldContainKeyAndValue("SingleSignOnServiceUrl", "https://idp.example.com/sso");
        loaded.Properties.ShouldContainKeyAndValue("AllowUnsolicitedAuthnResponse", "true");
        loaded.Properties.ShouldContainKeyAndValue("WantAssertionsSigned", "false");

        // Verify that constructing a SamlProvider from the base model yields correct typed accessors
        var saml = new Models.SamlProvider(loaded);
        saml.IdpEntityId.ShouldBe("https://idp.example.com/saml");
        saml.SingleSignOnServiceUrl.ShouldBe("https://idp.example.com/sso");
        saml.AllowUnsolicitedAuthnResponse.ShouldBeTrue();
        saml.WantAssertionsSigned.ShouldBeFalse();
    }

    [Fact]
    public async Task saml_provider_authn_request_signing_behavior_round_trips_through_create_and_update()
    {
        var admin = _fixture.IdentityProviderAdmin;

        var provider = new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "saml"
        };
        provider.ExtendedProperties.Set(AttributeCode.Create("AuthnRequestSigningBehavior"), "Always");

        var createResult = await admin.CreateAsync(provider, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var afterCreate = await admin.GetAsync(createResult.Id!, _ct);
        afterCreate.Found.ShouldBeTrue();
        afterCreate.Item!.ExtendedProperties.TryGet(AttributeCode.Create("AuthnRequestSigningBehavior"), out var createdAttr).ShouldBeTrue();
        createdAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("Always");

        var toUpdate = afterCreate.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(AttributeCode.Create("AuthnRequestSigningBehavior"), "Never");

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, afterCreate.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue();
        afterUpdate.Item!.ExtendedProperties.TryGet(AttributeCode.Create("AuthnRequestSigningBehavior"), out var updatedAttr).ShouldBeTrue();
        updatedAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("Never");
    }

    [Fact]
    public async Task saml_provider_rejects_unknown_attributes()
    {
        var admin = _fixture.IdentityProviderAdmin;

        var provider = new CreateIdentityProvider
        {
            Scheme = $"provider_{Guid.NewGuid():N}",
            Type = "saml"
        };
        provider.ExtendedProperties.Set(AttributeCode.Create("Authority"), "https://wrong-schema-attr");

        var result = await admin.CreateAsync(provider, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed");
    }

    public async ValueTask InitializeAsync() => await _fixture.InitializeAsync();

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    [Fact]
    public async Task Reading_an_identity_provider_whose_stored_values_no_longer_match_the_schema_skips_them_and_logs_one_warning()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        await using var provider = await Duende.IdentityServer.IntegrationTests.Admin.StorageTestFixture.CreateProviderAsync(
            builder =>
            {
                builder.AddDynamicSchemas();
                builder.AddIdentityProviderConfigurationValidator<NopIdentityProviderConfigurationValidator>();
                builder.Services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs)));
            },
            _ct);
        using var scope = provider.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<IIdentityProviderAdmin>();
        var schemaAdmin = scope.ServiceProvider.GetRequiredService<ISchemaAdmin>();

        var noteCode = AttributeCode.Create("note");
        var detailCode = AttributeCode.Create("detail");
        var detailsCode = AttributeCode.Create("details");
        var legacyCode = AttributeCode.Create("legacy");
        var schemaId = SchemaId.BuildIdentityProviderId("oidc");

        var createSchemaResult = await schemaAdmin.CreateAsync(
            new SchemaConfiguration
            {
                SchemaId = schemaId,
                AttributeDefinitions =
                [
                    new AttributeDefinition
                    {
                        Code = detailCode,
                        AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                        {
                            [noteCode] = ComplexAttributeProperty.Of(ScalarDataType.String)
                        })
                    },
                    new AttributeDefinition { Code = detailsCode, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)) },
                    new AttributeDefinition { Code = legacyCode, AttributeType = new ScalarAttributeType(ScalarDataType.String) }
                ]
            },
            _ct);
        createSchemaResult.IsSuccess.ShouldBeTrue();

        var scheme = $"provider_{Guid.NewGuid():N}";
        var configuration = new CreateIdentityProvider { Scheme = scheme, Type = "oidc" };
        configuration.ExtendedProperties.Set(detailCode, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["note"] = "ok" });
        configuration.ExtendedProperties.Set(detailsCode, (IReadOnlyList<object>)new List<object> { "5", "not-a-number" });
        configuration.ExtendedProperties.Set(legacyCode, "value");
        var createResult = await admin.CreateAsync(configuration, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var currentSchema = await schemaAdmin.GetAsync(schemaId, _ct);
        var driftedSchema = new SchemaConfiguration
        {
            SchemaId = currentSchema.Item!.SchemaId,
            DisplayName = currentSchema.Item!.DisplayName,
            Description = currentSchema.Item!.Description,
            AttributeDefinitions =
            [
                new AttributeDefinition
                {
                    Code = detailCode,
                    AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                    {
                        [noteCode] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
                    })
                },
                new AttributeDefinition { Code = detailsCode, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.Integer)) }
            ]
        };
        (await schemaAdmin.UpdateAsync(schemaId, driftedSchema, currentSchema.Version!.Value, _ct)).IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetBySchemeAsync(scheme, _ct);
        getResult.Found.ShouldBeTrue();
        var detailAfterRead = getResult.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailCode);
        detailAfterRead.ShouldBeOfType<AttributeValue<IReadOnlyDictionary<string, object>>>().TypedValue.ShouldNotContainKey("note");
        getResult.Item!.ExtendedProperties.TryGet(legacyCode, out _).ShouldBeFalse();
        var detailsAfterRead = getResult.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailsCode);
        detailsAfterRead.ShouldBeOfType<AttributeValue<IReadOnlyList<object>>>().TypedValue.ShouldBe([5]);

        var warnings = logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warnings.Count.ShouldBe(1);
        var message = warnings[0].Message;
        message.ShouldContain("identity_provider");
        message.ShouldContain(scheme);
        message.ShouldContain(schemaId.Value);
        message.ShouldContain("detail.note");
        message.ShouldContain("details[1]");
        message.ShouldContain("legacy");
        foreach (var record in logs.GetSnapshot())
        {
            record.Message.ShouldNotContain("ok");
            record.Message.ShouldNotContain("not-a-number");
        }

        var toUpdate = getResult.Item!.ToUpdate();
        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");

        var secondGet = await admin.GetBySchemeAsync(scheme, _ct);
        var detailAfterUpdate = secondGet.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailCode);
        detailAfterUpdate.ShouldBeOfType<AttributeValue<IReadOnlyDictionary<string, object>>>().TypedValue.ShouldNotContainKey("note");
        secondGet.Item!.ExtendedProperties.TryGet(legacyCode, out _).ShouldBeFalse();

        var warningsAfterUnchangedRead = logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warningsAfterUnchangedRead.Count.ShouldBe(1);
    }

    private static readonly AttributeDefinition RequiredField = new()
    {
        Code = AttributeCode.Create("required_field"),
        AttributeType = new ScalarAttributeType(ScalarDataType.String),
        IsRequired = true
    };

    private async Task<(ServiceProvider Provider, IIdentityProviderAdmin Admin)> BuildProviderWithSchemaAsync(SchemaConfiguration schemaConfig)
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var dbName = $"test_{Guid.NewGuid():N}";
        services.AddIdentityServer()
            .AddStorage(storage =>
                storage.AddSqlite(opt =>
                    opt.ConnectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared"))
            .AddConfigurationStorage()
            .AddOperationalStorage()
            .AddIdentityProviderConfigurationValidator<NopIdentityProviderConfigurationValidator>();

        services.AddSingleton<ISchemaStore>(new InMemorySchemaStore([schemaConfig]));

        var provider = services.BuildServiceProvider();
        var schema = provider.GetRequiredService<IStorageInstanceSchema>();
        await schema.MigrateAsync(_ct);

        var scope = provider.CreateScope();
        return (provider, scope.ServiceProvider.GetRequiredService<IIdentityProviderAdmin>());
    }

    [Fact]
    public async Task create_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.BuildIdentityProviderId("oidc"), AttributeDefinitions = [RequiredField] };
        var (provider, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = provider;

        var configuration = new CreateIdentityProvider { Scheme = $"provider_{Guid.NewGuid():N}", Type = "oidc" };

        var result = await admin.CreateAsync(configuration, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("Required attribute"));
    }

    [Fact]
    public async Task update_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.BuildIdentityProviderId("oidc"), AttributeDefinitions = [RequiredField] };
        var (provider, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = provider;

        var configuration = new CreateIdentityProvider { Scheme = $"provider_{Guid.NewGuid():N}", Type = "oidc" };
        configuration.ExtendedProperties.Set(RequiredField.Code, "value");
        var createResult = await admin.CreateAsync(configuration, _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Remove(RequiredField.Code);

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors.ShouldNotBeNull();
        updateResult.Errors!.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("Required attribute"));
    }

    [Fact]
    public async Task create_with_no_extended_properties_succeeds_when_the_schema_has_no_required_attribute()
    {
        var admin = _fixture.IdentityProviderAdmin;
        var configuration = new CreateIdentityProvider { Scheme = $"provider_{Guid.NewGuid():N}", Type = "oidc" };

        var result = await admin.CreateAsync(configuration, _ct);

        result.IsSuccess.ShouldBeTrue($"Create failed: {result}");
    }

    [Fact]
    public async Task update_with_no_extended_properties_succeeds_when_the_schema_has_no_required_attribute()
    {
        var admin = _fixture.IdentityProviderAdmin;
        var configuration = new CreateIdentityProvider { Scheme = $"provider_{Guid.NewGuid():N}", Type = "oidc" };
        var createResult = await admin.CreateAsync(configuration, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");
    }

    public static IEnumerable<object[]> Rejection_cases() =>
        ExtendedPropertyRejectionCases.Build(TestIdentityProviderAttributes.TenantId.Code, TestIdentityProviderAttributes.Detail.Code, TestIdentityProviderAttributes.Details.Code)
            .Select(c => new object[] { c.Name, c.Value });

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task create_with_a_non_compliant_value_built_through_load_is_rejected_and_stores_nothing(string name, AttributeValue value)
    {
        var admin = _fixture.IdentityProviderAdmin;
        var scheme = $"provider_{Guid.NewGuid():N}";
        var provider = new CreateIdentityProvider { Scheme = scheme, Type = "oidc" };
        provider.ExtendedProperties.Set(value);

        var result = await admin.CreateAsync(provider, _ct);

        result.IsSuccess.ShouldBeFalse(name);
        result.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed);

        var getResult = await admin.GetBySchemeAsync(scheme, _ct);
        getResult.Found.ShouldBeFalse(name);
    }

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task update_with_a_non_compliant_value_built_through_load_is_rejected_and_leaves_the_provider_unchanged(string name, AttributeValue value)
    {
        var admin = _fixture.IdentityProviderAdmin;
        var provider = new CreateIdentityProvider { Scheme = $"provider_{Guid.NewGuid():N}", Type = "oidc" };
        provider.ExtendedProperties.Set(TestIdentityProviderAttributes.TenantId, "acme");

        var createResult = await admin.CreateAsync(provider, _ct);
        createResult.IsSuccess.ShouldBeTrue(name);

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(value);

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse(name);
        updateResult.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed);

        var afterUpdate = await admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue(name);
        afterUpdate.Item!.ExtendedProperties.TryGet(TestIdentityProviderAttributes.TenantId.Code, out var tenantAttr).ShouldBeTrue(name);
        tenantAttr.ShouldBeOfType<AttributeValue<string>>().TypedValue.ShouldBe("acme", name);
    }
}
