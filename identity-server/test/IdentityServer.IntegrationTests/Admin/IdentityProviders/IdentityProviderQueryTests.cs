// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.IdentityProviders;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Stores.Storage.IdentityProviders;
using SortDirection = Duende.IdentityServer.Models.SortDirection;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.IntegrationTests.Admin.IdentityProviders;

/// <summary>
/// Querying identity providers through one model: a typed filter or a filter expression over built-in
/// fields and, with a stated provider type, the queryable extended attributes of that type's schema; a
/// sort on one built-in field or one queryable, single-valued attribute of that type's schema; unique
/// attributes enforced and looked up per type.
/// </summary>
public sealed class IdentityProviderQueryTests : IAsyncLifetime
{
    private static readonly AttributeCode Region = AttributeCode.Create("region");
    private static readonly AttributeCode Tier = AttributeCode.Create("tier");
    private static readonly AttributeCode ExternalId = AttributeCode.Create("external_id");

    private static readonly SchemaConfiguration OidcSchema = new()
    {
        SchemaId = SchemaId.OidcIdentityProvider,
        AttributeDefinitions =
        [
            .. DefaultOidcProviderSchema.CreateSchema().AttributeDefinitions,
            new AttributeDefinition { Code = Region, AttributeType = new ScalarAttributeType(ScalarDataType.String) },
            new AttributeDefinition { Code = Tier, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) },
            new AttributeDefinition { Code = ExternalId, AttributeType = new ScalarAttributeType(ScalarDataType.String), IsUnique = true, IsQueryable = false },
        ]
    };

    private static readonly SchemaConfiguration SamlSchema = new()
    {
        SchemaId = SchemaId.SamlIdentityProvider,
        AttributeDefinitions =
        [
            .. DefaultSamlProviderSchema.CreateSchema().AttributeDefinitions,
            new AttributeDefinition { Code = Region, AttributeType = new ScalarAttributeType(ScalarDataType.String) },
            new AttributeDefinition { Code = ExternalId, AttributeType = new ScalarAttributeType(ScalarDataType.String), IsUnique = true, IsQueryable = false },
        ]
    };

    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private ServiceProvider? _provider;
    private IServiceScope? _scope;

    private IIdentityProviderAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IIdentityProviderAdmin>();

    [Fact]
    public async Task Built_in_expression_works_across_types_without_a_type()
    {
        await CreateOidcAsync("o1", displayName: "Acme OIDC");
        await CreateSamlAsync("s1", displayName: "Acme SAML");
        await CreateOidcAsync("o2", displayName: "Other");

        var result = await Admin.QueryAsync(new()
        {
            Filter = SearchExpression.Create("displayName sw \"Acme\""),
            Sort = IdentityProviderSortField.Scheme
        }, _ct);

        result.Results.Select(p => p.Scheme).ShouldBe(["o1", "s1"]);
    }

    [Fact]
    public async Task Attribute_expression_without_type_fails_with_invalid_query()
    {
        await CreateOidcAsync("o1", region: "eu-west");

        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Filter = SearchExpression.Create("region eq \"eu-west\"") }, _ct));

        ex.Field.ShouldBe("region");
        ex.Reason.ShouldBe(InvalidQueryReason.SchemaTypeRequired);
        ex.Message.ShouldContain("QueryAsync(type, request, ct)");
    }

    [Fact]
    public async Task Attribute_sort_without_type_fails_with_invalid_query()
    {
        await CreateOidcAsync("o1", region: "eu-west");

        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Sort = SortBy.Attribute(Region, SortDirection.Ascending) }, _ct));

        ex.Field.ShouldBe("region");
        ex.Reason.ShouldBe(InvalidQueryReason.SchemaTypeRequired);
    }

    [Fact]
    public async Task Unregistered_type_returns_only_providers_of_that_type()
    {
        await CreateOidcAsync("o1");

        var result = await Admin.QueryAsync(SchemaId.BuildIdentityProviderId("bogus"), new() { Sort = IdentityProviderSortField.Scheme }, _ct);

        result.Results.ShouldBeEmpty();
    }

    [Fact]
    public async Task Unregistered_type_still_supports_built_in_expressions()
    {
        await CreateOidcAsync("o1", displayName: "Acme OIDC");

        var result = await Admin.QueryAsync(SchemaId.BuildIdentityProviderId("bogus"), new()
        {
            Filter = SearchExpression.Create("displayName sw \"Acme\"")
        }, _ct);

        result.Results.ShouldBeEmpty();
    }

    [Fact]
    public async Task Attribute_name_against_unregistered_type_fails_with_unknown_attribute()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(SchemaId.BuildIdentityProviderId("bogus"), new() { Filter = SearchExpression.Create("region eq \"eu-west\"") }, _ct));

        ex.Field.ShouldBe("region");
        ex.Reason.ShouldBe(InvalidQueryReason.UnknownAttribute);
    }

    [Fact]
    public async Task Non_identity_provider_schema_id_throws_argument_exception()
    {
        var ex = await Should.ThrowAsync<ArgumentException>(() =>
            Admin.QueryAsync(SchemaId.Client, new() { Filter = SearchExpression.Create("region eq \"eu-west\"") }, _ct));

        ex.ParamName.ShouldBe("schemaId");
    }

    [Fact]
    public async Task Schema_id_with_empty_type_throws_argument_exception()
    {
        var ex = await Should.ThrowAsync<ArgumentException>(() =>
            Admin.QueryAsync(SchemaId.Create("idp:"), new(), _ct));

        ex.ParamName.ShouldBe("schemaId");
    }

    [Fact]
    public async Task Custom_type_via_build_identity_provider_id_works()
    {
        var provider = CreateMinimalConfig("c1", "custom");
        var result = await Admin.CreateAsync(provider, _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed: {string.Join("; ", result.Errors?.Select(e => e.Message) ?? [])}");

        var query = await Admin.QueryAsync(SchemaId.BuildIdentityProviderId("custom"), new() { Sort = IdentityProviderSortField.Scheme }, _ct);

        query.Results.Select(p => p.Scheme).ShouldBe(["c1"]);
    }

    [Fact]
    public async Task Attribute_expression_with_type_matches_only_that_types_providers()
    {
        await CreateOidcAsync("o1", region: "eu-west");
        await CreateOidcAsync("o2", region: "us-east");
        await CreateSamlAsync("s1", region: "eu-west");

        var result = await Admin.QueryAsync(SchemaId.OidcIdentityProvider, new()
        {
            Filter = SearchExpression.Create("region eq \"eu-west\""),
            Sort = IdentityProviderSortField.Scheme
        }, _ct);

        result.Results.Select(p => p.Scheme).ShouldBe(["o1"]);
    }

    [Fact]
    public async Task Type_overload_with_no_filter_only_returns_that_type()
    {
        await CreateOidcAsync("o1");
        await CreateOidcAsync("o2");
        await CreateSamlAsync("s1");

        var result = await Admin.QueryAsync(SchemaId.OidcIdentityProvider, new() { Sort = IdentityProviderSortField.Scheme }, _ct);

        result.Results.Select(p => p.Scheme).ShouldBe(["o1", "o2"]);
    }

    [Fact]
    public async Task Attribute_sort_with_type()
    {
        await CreateOidcAsync("o1", tier: 2);
        await CreateOidcAsync("o2", tier: 1);
        await CreateOidcAsync("o3", tier: 3);

        var result = await Admin.QueryAsync(SchemaId.OidcIdentityProvider, new()
        {
            Sort = SortBy.Attribute(Tier, SortDirection.Ascending)
        }, _ct);

        result.Results.Select(p => p.Scheme).ShouldBe(["o2", "o1", "o3"]);
    }

    [Fact]
    public async Task Unique_attribute_is_enforced_on_create()
    {
        await CreateOidcAsync("o1", externalId: "E-1");

        var duplicate = CreateMinimalConfig("o2", "oidc");
        duplicate.ExtendedProperties.Set(ExternalId, "e-1");
        var result = await Admin.CreateAsync(duplicate, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.PropertyNames != null && e.PropertyNames.Contains("ExtendedProperties.external_id"));
    }

    [Fact]
    public async Task Scheme_conflict_is_still_reported_as_already_exists()
    {
        await CreateOidcAsync("o1", externalId: "E-1");

        var duplicate = CreateMinimalConfig("o1", "oidc");
        var result = await Admin.CreateAsync(duplicate, _ct);

        result.Errors!.ShouldContain(e => e.Code == "already_exists");
    }

    [Fact]
    public async Task Unique_attribute_lookup_with_type_finds_the_provider()
    {
        await CreateOidcAsync("o1", externalId: "E-1");
        await CreateOidcAsync("o2", externalId: "E-2");

        var found = await Admin.GetByAttributeAsync(SchemaId.OidcIdentityProvider, ExternalId, "e-2", _ct);
        var missing = await Admin.GetByAttributeAsync(SchemaId.OidcIdentityProvider, ExternalId, "E-3", _ct);
        var notUnique = await Admin.GetByAttributeAsync(SchemaId.OidcIdentityProvider, Region, "eu-west", _ct);

        found.Item!.Scheme.ShouldBe("o2");
        missing.Found.ShouldBeFalse();
        notUnique.Found.ShouldBeFalse();
    }

    [Fact]
    public async Task Unique_attribute_values_are_scoped_per_provider_type()
    {
        await CreateOidcAsync("o1", externalId: "E-1");
        await CreateSamlAsync("s1", externalId: "E-1");

        var foundOidc = await Admin.GetByAttributeAsync(SchemaId.OidcIdentityProvider, ExternalId, "E-1", _ct);
        var foundSaml = await Admin.GetByAttributeAsync(SchemaId.SamlIdentityProvider, ExternalId, "E-1", _ct);

        foundOidc.Item!.Scheme.ShouldBe("o1");
        foundSaml.Item!.Scheme.ShouldBe("s1");
    }

    [Fact]
    public async Task Get_by_attribute_with_non_identity_provider_schema_id_throws_argument_exception()
    {
        var ex = await Should.ThrowAsync<ArgumentException>(() =>
            Admin.GetByAttributeAsync(SchemaId.Client, ExternalId, "E-1", _ct));

        ex.ParamName.ShouldBe("schemaId");
    }

    [Fact]
    public async Task Get_by_attribute_with_idp_prefix_and_empty_type_throws_argument_exception()
    {
        var ex = await Should.ThrowAsync<ArgumentException>(() =>
            Admin.GetByAttributeAsync(SchemaId.Create("idp:"), ExternalId, "E-1", _ct));

        ex.ParamName.ShouldBe("schemaId");
    }

    [Fact]
    public async Task Unique_attribute_conflict_is_still_enforced_within_the_same_type()
    {
        await CreateOidcAsync("o1", externalId: "E-1");

        var duplicate = CreateMinimalConfig("o2", "oidc");
        duplicate.ExtendedProperties.Set(ExternalId, "e-1");
        var result = await Admin.CreateAsync(duplicate, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.PropertyNames != null && e.PropertyNames.Contains("ExtendedProperties.external_id"));
    }

    private static CreateIdentityProvider CreateMinimalConfig(string scheme, string type) =>
        new() { Scheme = scheme, Type = type };

    private async Task<string> CreateOidcAsync(
        string scheme,
        string? displayName = null,
        string? region = null,
        int? tier = null,
        string? externalId = null) =>
        await CreateAsync(scheme, "oidc", displayName, region, tier, externalId);

    private async Task<string> CreateSamlAsync(
        string scheme,
        string? displayName = null,
        string? region = null,
        string? externalId = null) =>
        await CreateAsync(scheme, "saml", displayName, region, tier: null, externalId);

    private async Task<string> CreateAsync(
        string scheme,
        string type,
        string? displayName,
        string? region,
        int? tier,
        string? externalId)
    {
        var provider = CreateMinimalConfig(scheme, type);
        provider.DisplayName = displayName;

        if (region is not null)
        {
            provider.ExtendedProperties.Set(Region, region);
        }

        if (tier is not null)
        {
            provider.ExtendedProperties.Set(Tier, tier.Value);
        }

        if (externalId is not null)
        {
            provider.ExtendedProperties.Set(ExternalId, externalId);
        }

        var result = await Admin.CreateAsync(provider, _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed: {string.Join("; ", result.Errors?.Select(e => e.Message) ?? [])}");
        return scheme;
    }

    public async ValueTask InitializeAsync()
    {
        _provider = await StorageTestFixture.CreateProviderAsync(
            builder => builder
                .AddSamlDynamicProvider()
                .AddIdentityProviderConfigurationValidator<NopIdentityProviderConfigurationValidator>()
                .AddInMemoryDataExtensionSchemas([OidcSchema, SamlSchema]),
            _ct);
        _scope = _provider.CreateScope();
    }

    public async ValueTask DisposeAsync()
    {
        _scope?.Dispose();
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
    }
}
