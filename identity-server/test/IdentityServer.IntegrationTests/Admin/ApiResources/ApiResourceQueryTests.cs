// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.ApiResources;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using SortDirection = Duende.IdentityServer.Models.SortDirection;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.IntegrationTests.Admin.ApiResources;

/// <summary>
/// Querying API resources through one model: a typed filter or a filter expression over built-in fields
/// and queryable extended attributes; a sort on one built-in field or one queryable, single-valued
/// attribute; unique attributes enforced and looked up. The scope-relationship filter
/// (<see cref="ApiResourceFilter.Scope"/>) is only available through the typed filter.
/// </summary>
public sealed class ApiResourceQueryTests : IAsyncLifetime
{
    private static readonly AttributeCode Region = AttributeCode.Create("region");
    private static readonly AttributeCode Tier = AttributeCode.Create("tier");
    private static readonly AttributeCode ExternalId = AttributeCode.Create("external_id");
    private static readonly AttributeCode Tags = AttributeCode.Create("tags");
    private static readonly AttributeCode Note = AttributeCode.Create("note");

    private static readonly SchemaConfiguration Schema = new()
    {
        SchemaId = SchemaId.ApiResource,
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

    private IApiResourceAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IApiResourceAdmin>();

    [Fact]
    public async Task Expression_combines_built_in_field_and_attribute()
    {
        await CreateAsync("s1", "Alpha", region: "eu-west", tier: 1);
        await CreateAsync("s2", "Beta", region: "eu-west", tier: 2);
        await CreateAsync("s3", "Atlas", region: "us-east", tier: 3);

        var result = await Admin.QueryAsync(new()
        {
            Filter = SearchExpression.Create("region eq \"EU-WEST\" and name sw \"s\""),
            Sort = ApiResourceSortField.Name
        }, _ct);

        result.Results.Select(c => c.Name).ShouldBe(["s1", "s2"]);
    }

    [Fact]
    public async Task Expression_compares_integer_attribute()
    {
        await CreateAsync("s1", "Alpha", tier: 1);
        await CreateAsync("s2", "Beta", tier: 2);
        await CreateAsync("s3", "Gamma", tier: 3);

        var result = await Admin.QueryAsync(new()
        {
            Filter = SearchExpression.Create("tier ge 2"),
            Sort = SortBy.Field(ApiResourceSortField.Name, SortDirection.Descending)
        }, _ct);

        result.Results.Select(c => c.Name).ShouldBe(["s3", "s2"]);
    }

    [Fact]
    public async Task Typed_filter_with_attribute_sort_descending()
    {
        await CreateAsync("s1", "Alpha", region: "b");
        await CreateAsync("s2", "Atlas", region: "c");
        await CreateAsync("s3", "Andes", region: "a");
        await CreateAsync("s4", "Beta", region: "z");

        var result = await Admin.QueryAsync(new()
        {
            Filter = new ApiResourceFilter { Name = "s" },
            Sort = SortBy.Attribute(Region, SortDirection.Descending)
        }, _ct);

        result.Results.Select(c => c.Name).ShouldBe(["s4", "s2", "s1", "s3"]);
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
        await CreateAsync("s1", "Alpha", externalId: "E-1");

        var duplicate = new CreateApiResource { Name = "s2" };
        duplicate.ExtendedProperties.Set(ExternalId, "e-1");
        var result = await Admin.CreateAsync(duplicate, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.PropertyNames != null && e.PropertyNames.Contains("ExtendedProperties.external_id"));
    }

    [Fact]
    public async Task Name_conflict_is_still_reported_as_already_exists()
    {
        await CreateAsync("s1", "Alpha", externalId: "E-1");

        var duplicate = new CreateApiResource { Name = "s1" };
        var result = await Admin.CreateAsync(duplicate, _ct);

        result.Errors!.ShouldContain(e => e.Code == "already_exists");
    }

    [Fact]
    public async Task Unique_attribute_lookup_finds_the_api_resource()
    {
        await CreateAsync("s1", "Alpha", externalId: "E-1");
        await CreateAsync("s2", "Beta", externalId: "E-2");

        var found = await Admin.GetByAttributeAsync(ExternalId, "e-2", _ct);
        var missing = await Admin.GetByAttributeAsync(ExternalId, "E-3", _ct);
        var notUnique = await Admin.GetByAttributeAsync(Region, "eu-west", _ct);

        found.Item!.Name.ShouldBe("s2");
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
        var resource = new CreateApiResource { Name = name, DisplayName = displayName };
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
