// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.IdentityResources;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using SortDirection = Duende.IdentityServer.Models.SortDirection;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.IntegrationTests.Admin.IdentityResources;

/// <summary>
/// Querying identity resources through one model: a typed filter or a filter expression over built-in
/// fields and queryable extended attributes; a sort on one built-in field or one queryable, single-valued
/// attribute; unique attributes enforced and looked up.
/// </summary>
public sealed class IdentityResourceQueryTests : IAsyncLifetime
{
    private static readonly AttributeCode Region = AttributeCode.Create("region");
    private static readonly AttributeCode Tier = AttributeCode.Create("tier");
    private static readonly AttributeCode ExternalId = AttributeCode.Create("external_id");
    private static readonly AttributeCode Tags = AttributeCode.Create("tags");
    private static readonly AttributeCode Note = AttributeCode.Create("note");

    private static readonly SchemaConfiguration Schema = new()
    {
        SchemaId = SchemaId.IdentityResource,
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

    private IIdentityResourceAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IIdentityResourceAdmin>();

    [Fact]
    public async Task Expression_combines_built_in_field_and_attribute()
    {
        await CreateAsync("r1", "Alpha", region: "eu-west", tier: 1);
        await CreateAsync("r2", "Beta", region: "eu-west", tier: 2);
        await CreateAsync("r3", "Atlas", region: "us-east", tier: 3);

        var result = await Admin.QueryAsync(new()
        {
            Filter = SearchExpression.Create("region eq \"EU-WEST\" and name sw \"r\""),
            Sort = IdentityResourceSortField.Name
        }, _ct);

        result.Results.Select(c => c.Name).ShouldBe(["r1", "r2"]);
    }

    [Fact]
    public async Task Expression_compares_integer_attribute()
    {
        await CreateAsync("r1", "Alpha", tier: 1);
        await CreateAsync("r2", "Beta", tier: 2);
        await CreateAsync("r3", "Gamma", tier: 3);

        var result = await Admin.QueryAsync(new()
        {
            Filter = SearchExpression.Create("tier ge 2"),
            Sort = SortBy.Field(IdentityResourceSortField.Name, SortDirection.Descending)
        }, _ct);

        result.Results.Select(c => c.Name).ShouldBe(["r3", "r2"]);
    }

    [Fact]
    public async Task Typed_filter_with_attribute_sort_descending()
    {
        await CreateAsync("r1", "Alpha", region: "b");
        await CreateAsync("r2", "Atlas", region: "c");
        await CreateAsync("r3", "Andes", region: "a");
        await CreateAsync("r4", "Beta", region: "z");

        var result = await Admin.QueryAsync(new()
        {
            Filter = new IdentityResourceFilter { Name = "r" },
            Sort = SortBy.Attribute(Region, SortDirection.Descending)
        }, _ct);

        result.Results.Select(c => c.Name).ShouldBe(["r4", "r2", "r1", "r3"]);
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
        await CreateAsync("r1", "Alpha", externalId: "E-1");

        var duplicate = new CreateIdentityResource { Name = "r2" };
        duplicate.ExtendedProperties.Set(ExternalId, "e-1");
        var result = await Admin.CreateAsync(duplicate, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.PropertyNames != null && e.PropertyNames.Contains("ExtendedProperties.external_id"));
    }

    [Fact]
    public async Task Name_conflict_is_still_reported_as_already_exists()
    {
        await CreateAsync("r1", "Alpha", externalId: "E-1");

        var duplicate = new CreateIdentityResource { Name = "r1" };
        var result = await Admin.CreateAsync(duplicate, _ct);

        result.Errors!.ShouldContain(e => e.Code == "already_exists");
    }

    [Fact]
    public async Task Unique_attribute_lookup_finds_the_identity_resource()
    {
        await CreateAsync("r1", "Alpha", externalId: "E-1");
        await CreateAsync("r2", "Beta", externalId: "E-2");

        var found = await Admin.GetByAttributeAsync(ExternalId, "e-2", _ct);
        var missing = await Admin.GetByAttributeAsync(ExternalId, "E-3", _ct);
        var notUnique = await Admin.GetByAttributeAsync(Region, "eu-west", _ct);

        found.Item!.Name.ShouldBe("r2");
        missing.Found.ShouldBeFalse();
        notUnique.Found.ShouldBeFalse();
    }

    private async Task<string> CreateAsync(
        string name,
        string displayName,
        string? region = null,
        int? tier = null,
        string? externalId = null)
    {
        var resource = new CreateIdentityResource { Name = name, DisplayName = displayName };
        if (region is not null)
        {
            resource.ExtendedProperties.Set(Region, region);
        }

        if (tier is not null)
        {
            resource.ExtendedProperties.Set(Tier, tier.Value);
        }

        if (externalId is not null)
        {
            resource.ExtendedProperties.Set(ExternalId, externalId);
        }

        var result = await Admin.CreateAsync(resource, _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed: {string.Join("; ", result.Errors?.Select(e => e.Message) ?? [])}");
        return name;
    }

    public async ValueTask InitializeAsync()
    {
        _provider = await StorageTestFixture.CreateProviderAsync(
            builder => builder.AddInMemoryDataExtensionSchemas([Schema]),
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
