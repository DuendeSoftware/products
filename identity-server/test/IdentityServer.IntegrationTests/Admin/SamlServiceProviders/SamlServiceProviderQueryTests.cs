// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.SamlServiceProviders;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using SortDirection = Duende.IdentityServer.Models.SortDirection;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.IntegrationTests.Admin.SamlServiceProviders;

/// <summary>
/// Querying SAML service providers through one model: a typed filter or a filter expression over
/// built-in fields and queryable extended attributes; a sort on one built-in field or one queryable,
/// single-valued attribute; unique attributes enforced and looked up.
/// </summary>
public sealed class SamlServiceProviderQueryTests : IAsyncLifetime
{
    private static readonly AttributeCode Region = AttributeCode.Create("region");
    private static readonly AttributeCode Tier = AttributeCode.Create("tier");
    private static readonly AttributeCode ExternalId = AttributeCode.Create("external_id");
    private static readonly AttributeCode Tags = AttributeCode.Create("tags");
    private static readonly AttributeCode Note = AttributeCode.Create("note");

    private static readonly SchemaConfiguration Schema = new()
    {
        SchemaId = SchemaId.SamlServiceProvider,
        AttributeDefinitions =
        [
            new AttributeDefinition { Code = Region, AttributeType = new ScalarAttributeType(ScalarDataType.String) },
            new AttributeDefinition { Code = Tier, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) },
            new AttributeDefinition { Code = ExternalId, AttributeType = new ScalarAttributeType(ScalarDataType.String), IsUnique = true, IsQueryable = false },
            new AttributeDefinition { Code = Tags, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)) },
            new AttributeDefinition { Code = Note, AttributeType = new ScalarAttributeType(ScalarDataType.String), IsQueryable = false },
        ]
    };

    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private ServiceProvider? _provider;
    private IServiceScope? _scope;

    private ISamlServiceProviderAdmin Admin => _scope!.ServiceProvider.GetRequiredService<ISamlServiceProviderAdmin>();

    [Fact]
    public async Task Expression_combines_built_in_field_and_attribute()
    {
        await CreateAsync("s1", region: "eu-west", tier: 1);
        await CreateAsync("s2", region: "eu-west", tier: 2);
        await CreateAsync("s3", region: "us-east", tier: 3);

        var result = await Admin.QueryAsync(new()
        {
            Filter = SearchExpression.Create("region eq \"EU-WEST\" and entityId sw \"https://s\""),
            Sort = SamlServiceProviderSortField.EntityId
        }, _ct);

        result.Results.Select(c => c.EntityId).ShouldBe(["https://s1.example.com", "https://s2.example.com"]);
    }

    [Fact]
    public async Task Expression_compares_integer_attribute()
    {
        await CreateAsync("s1", tier: 1);
        await CreateAsync("s2", tier: 2);
        await CreateAsync("s3", tier: 3);

        var result = await Admin.QueryAsync(new()
        {
            Filter = SearchExpression.Create("tier ge 2"),
            Sort = SortBy.Field(SamlServiceProviderSortField.EntityId, SortDirection.Descending)
        }, _ct);

        result.Results.Select(c => c.EntityId).ShouldBe(["https://s3.example.com", "https://s2.example.com"]);
    }

    [Fact]
    public async Task Typed_filter_with_attribute_sort_descending()
    {
        await CreateAsync("s1", region: "b");
        await CreateAsync("s2", region: "c");
        await CreateAsync("s3", region: "a");
        await CreateAsync("s4", region: "z");

        var result = await Admin.QueryAsync(new()
        {
            Filter = new SamlServiceProviderFilter { EntityId = "s" },
            Sort = SortBy.Attribute(Region, SortDirection.Descending)
        }, _ct);

        result.Results.Select(c => c.EntityId).ShouldBe([
            "https://s4.example.com", "https://s2.example.com", "https://s1.example.com", "https://s3.example.com"
        ]);
    }

    [Fact]
    public async Task Unknown_field_in_expression_fails_with_invalid_query()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Filter = SearchExpression.Create("colour eq \"red\"") }, _ct));

        ex.Field.ShouldBe("colour");
    }

    [Fact]
    public async Task Unique_attribute_is_enforced_on_create()
    {
        await CreateAsync("s1", externalId: "E-1");

        var duplicate = CreateMinimalConfig("s2");
        duplicate.ExtendedProperties.Set(ExternalId, "e-1");
        var result = await Admin.CreateAsync(duplicate, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.PropertyNames != null && e.PropertyNames.Contains("ExtendedProperties.external_id"));
    }

    [Fact]
    public async Task Entity_id_conflict_is_still_reported_as_already_exists()
    {
        await CreateAsync("s1", externalId: "E-1");

        var duplicate = CreateMinimalConfig("s1");
        var result = await Admin.CreateAsync(duplicate, _ct);

        result.Errors!.ShouldContain(e => e.Code == "already_exists");
    }

    [Fact]
    public async Task Unique_attribute_lookup_finds_the_saml_service_provider()
    {
        await CreateAsync("s1", externalId: "E-1");
        await CreateAsync("s2", externalId: "E-2");

        var found = await Admin.GetByAttributeAsync(ExternalId, "e-2", _ct);
        var missing = await Admin.GetByAttributeAsync(ExternalId, "E-3", _ct);
        var notUnique = await Admin.GetByAttributeAsync(Region, "eu-west", _ct);

        found.Item!.EntityId.ShouldBe("https://s2.example.com");
        missing.Found.ShouldBeFalse();
        notUnique.Found.ShouldBeFalse();
    }

    private static CreateSamlServiceProvider CreateMinimalConfig(string nameSlug) =>
        new()
        {
            EntityId = $"https://{nameSlug}.example.com",
            AssertionConsumerServiceUrls =
            [
                new SamlIndexedEndpointConfiguration
                {
                    Location = $"https://{nameSlug}.example.com/acs",
                    Binding = SamlBinding.HttpPost,
                    Index = 0,
                    IsDefault = true
                }
            ]
        };

    private async Task<string> CreateAsync(
        string nameSlug,
        string? region = null,
        int? tier = null,
        string? externalId = null)
    {
        var sp = CreateMinimalConfig(nameSlug);
        if (region is not null)
        {
            sp.ExtendedProperties.Set(Region, region);
        }

        if (tier is not null)
        {
            sp.ExtendedProperties.Set(Tier, tier.Value);
        }

        if (externalId is not null)
        {
            sp.ExtendedProperties.Set(ExternalId, externalId);
        }

        var result = await Admin.CreateAsync(sp, _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed: {string.Join("; ", result.Errors?.Select(e => e.Message) ?? [])}");
        return nameSlug;
    }

    public async ValueTask InitializeAsync()
    {
        _provider = await StorageTestFixture.CreateProviderAsync(
            builder => builder
                .AddSamlServiceProviderConfigurationValidator<NopSamlServiceProviderConfigurationValidator>()
                .AddInMemoryDataExtensionSchemas([Schema]),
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
