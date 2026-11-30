// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.Clients;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Validation;
using SortDirection = Duende.IdentityServer.Models.SortDirection;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.IntegrationTests.Admin.Clients;

/// <summary>
/// Querying clients through one model: a typed filter or a filter expression over built-in fields and
/// queryable extended attributes; a sort on one built-in field or one queryable, single-valued attribute;
/// unique attributes enforced and looked up.
/// </summary>
public sealed class ClientQueryTests : IAsyncLifetime
{
    private static readonly AttributeCode Region = AttributeCode.Create("region");
    private static readonly AttributeCode Tier = AttributeCode.Create("tier");
    private static readonly AttributeCode EmployeeNo = AttributeCode.Create("employee_no");
    private static readonly AttributeCode ExternalId = AttributeCode.Create("external_id");
    private static readonly AttributeCode Tags = AttributeCode.Create("tags");
    private static readonly AttributeCode Note = AttributeCode.Create("note");
    private static readonly AttributeCode Contacts = AttributeCode.Create("contacts");
    private static readonly AttributeCode ContactType = AttributeCode.Create("type");
    private static readonly AttributeCode ContactValue = AttributeCode.Create("value");
    private static readonly AttributeCode ContactPriority = AttributeCode.Create("priority");

    private static readonly ComplexAttributeType ContactSchema = new(new Dictionary<AttributeCode, ComplexAttributeProperty>
    {
        [ContactType] = ComplexAttributeProperty.Of(ScalarDataType.String),
        [ContactValue] = ComplexAttributeProperty.Of(ScalarDataType.String),
        [ContactPriority] = ComplexAttributeProperty.Of(ScalarDataType.Integer),
    });

    private static readonly SchemaConfiguration Schema = new()
    {
        SchemaId = SchemaId.Client,
        AttributeDefinitions =
        [
            new AttributeDefinition { Code = Region, AttributeType = new ScalarAttributeType(ScalarDataType.String) },
            new AttributeDefinition { Code = Tier, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) },
            new AttributeDefinition { Code = EmployeeNo, AttributeType = new ScalarAttributeType(ScalarDataType.String), IsUnique = true, IsQueryable = false },
            new AttributeDefinition { Code = ExternalId, AttributeType = new ScalarAttributeType(ScalarDataType.String), IsUnique = true },
            new AttributeDefinition { Code = Tags, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)) },
            new AttributeDefinition { Code = Note, AttributeType = new ScalarAttributeType(ScalarDataType.String), IsQueryable = false },
            new AttributeDefinition { Code = Contacts, AttributeType = new ListAttributeType(ContactSchema) },
        ]
    };

    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private ServiceProvider? _provider;
    private IServiceScope? _scope;

    private IClientAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IClientAdmin>();

    [Fact]
    public async Task Expression_combines_built_in_field_and_attribute()
    {
        await CreateAsync("c1", "Alpha", region: "eu-west", tier: 1);
        await CreateAsync("c2", "Beta", region: "eu-west", tier: 2);
        await CreateAsync("c3", "Atlas", region: "us-east", tier: 3);

        var result = await Admin.QueryAsync(new()
        {
            Filter = SearchExpression.Create("region eq \"EU-WEST\" and clientName sw \"a\""),
            Sort = ClientSortField.ClientName
        }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["c1"]);
    }

    [Fact]
    public async Task Expression_compares_integer_attribute()
    {
        await CreateAsync("c1", "Alpha", tier: 1);
        await CreateAsync("c2", "Beta", tier: 2);
        await CreateAsync("c3", "Gamma", tier: 3);

        var result = await Admin.QueryAsync(new()
        {
            Filter = SearchExpression.Create("tier ge 2"),
            Sort = SortBy.Field(ClientSortField.ClientId, SortDirection.Descending)
        }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["c3", "c2"]);
    }

    [Fact]
    public async Task Expression_matches_any_item_of_a_list_attribute()
    {
        await CreateAsync("c1", "Alpha", tags: ["internal", "legacy"]);
        await CreateAsync("c2", "Beta", tags: ["public"]);

        var result = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("tags eq \"legacy\"") }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["c1"]);
    }

    // Built_in_field_wins_over_attribute_with_the_same_name was removed: it relied on the attr: prefix
    // keeping a schema attribute's storage path apart from a built-in field of the same name (e.g. an
    // "enabled" attribute vs. the built-in "enabled" field). Now that extended attributes index under
    // their bare attribute code, creating an entity whose schema defines an attribute with a built-in
    // field's name throws a storage-level "duplicate search field" error instead of silently resolving to
    // the built-in field; rejecting such schema names up front is tracked separately.

    [Fact]
    public async Task Typed_filter_keeps_contains_semantics()
    {
        await CreateAsync("c1", "Alpha");
        await CreateAsync("c2", "Beta");

        var result = await Admin.QueryAsync(new() { Filter = new ClientFilter { ClientName = "lph" } }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["c1"]);
    }

    [Fact]
    public async Task Typed_filter_with_attribute_sort_descending()
    {
        await CreateAsync("c1", "Alpha", region: "b");
        await CreateAsync("c2", "Atlas", region: "c");
        await CreateAsync("c3", "Andes", region: "a");
        await CreateAsync("c4", "Beta", region: "z");

        var result = await Admin.QueryAsync(new()
        {
            Filter = new ClientFilter { ClientName = "a" },
            Sort = SortBy.Attribute(Region, SortDirection.Descending)
        }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["c4", "c2", "c1", "c3"]);
    }

    [Fact]
    public async Task Attribute_sort_pages_with_continuation_token()
    {
        await CreateAsync("c1", "One", tier: 3);
        await CreateAsync("c2", "Two", tier: 1);
        await CreateAsync("c3", "Three", tier: 2);

        var first = await Admin.QueryAsync(new() { Sort = SortBy.Attribute(Tier), Range = DataRange.FromContinuationToken(null, 2) }, _ct);
        var second = await Admin.QueryAsync(new()
        {
            Sort = SortBy.Attribute(Tier),
            Range = DataRange.FromContinuationToken(ContinuationToken.Create(first.ResultsToken), 2)
        }, _ct);

        first.Results.Select(c => c.ClientId).ShouldBe(["c2", "c3"]);
        second.Results.Select(c => c.ClientId).ShouldBe(["c1"]);
    }

    [Fact]
    public async Task Unknown_field_in_expression_fails_with_invalid_query()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Filter = SearchExpression.Create("colour eq \"red\"") }, _ct));

        ex.Field.ShouldBe("colour");
        ex.Reason.ShouldBe(InvalidQueryReason.UnknownAttribute);
        ex.Message.ShouldContain("Unknown client attribute");
    }

    [Fact]
    public async Task Non_queryable_attribute_in_expression_fails_with_invalid_query()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Filter = SearchExpression.Create("note eq \"x\"") }, _ct));

        ex.Field.ShouldBe("note");
        ex.Reason.ShouldBe(InvalidQueryReason.AttributeNotQueryable);
        ex.Message.ShouldContain("not queryable");
    }

    [Fact]
    public async Task Wrong_value_type_fails_with_invalid_query_naming_the_field()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Filter = SearchExpression.Create("tier gt \"abc\"") }, _ct));

        ex.Field.ShouldBe("tier");
        ex.Reason.ShouldBe(InvalidQueryReason.InvalidExpression);
        ex.Message.ShouldContain("'tier'");
        ex.Message.ShouldNotContain("attr:");
    }

    [Fact]
    public async Task Malformed_expression_fails_with_invalid_query()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Filter = SearchExpression.Create("clientName eq") }, _ct));

        ex.ParamName.ShouldBe("request");
        ex.Reason.ShouldBe(InvalidQueryReason.InvalidExpression);
    }

    [Fact]
    public async Task Bracket_filter_matches_entity_where_one_item_satisfies_all_conditions()
    {
        await CreateAsync("c1", "Alpha", contacts:
        [
            new Dictionary<string, object> { ["type"] = "work", ["value"] = "alpha-work" },
            new Dictionary<string, object> { ["type"] = "home", ["value"] = "alpha-home" },
        ]);
        await CreateAsync("c2", "Beta", contacts:
        [
            new Dictionary<string, object> { ["type"] = "home", ["value"] = "beta-home" },
        ]);

        var result = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("contacts[type eq \"work\" and value eq \"alpha-work\"]") }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["c1"]);
    }

    [Fact]
    public async Task Bracket_filter_does_not_match_when_different_items_satisfy_each_condition()
    {
        await CreateAsync("c1", "Alpha", contacts:
        [
            new Dictionary<string, object> { ["type"] = "work", ["value"] = "alpha-work" },
            new Dictionary<string, object> { ["type"] = "home", ["value"] = "alpha-home" },
        ]);

        // "work" and "alpha-home" each appear, but on different items: the bracket filter requires both
        // conditions to hold for the same item, unlike the dotted path.
        var result = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("contacts[type eq \"work\" and value eq \"alpha-home\"]") }, _ct);

        result.Results.ShouldBeEmpty();
    }

    [Fact]
    public async Task Bracket_filter_combines_with_a_built_in_field()
    {
        await CreateAsync("c1", "Alpha", contacts: [new Dictionary<string, object> { ["type"] = "work", ["value"] = "x" }]);
        await CreateAsync("c2", "Atlas", contacts: [new Dictionary<string, object> { ["type"] = "home", ["value"] = "x" }]);
        await CreateAsync("c3", "Beta", contacts: [new Dictionary<string, object> { ["type"] = "work", ["value"] = "x" }]);

        var result = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("clientName sw \"a\" and contacts[type eq \"work\"]") }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["c1"]);
    }

    [Fact]
    public async Task Bracket_filter_with_unknown_sub_attribute_fails_with_invalid_query()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Filter = SearchExpression.Create("contacts[nope eq \"x\"]") }, _ct));

        ex.Reason.ShouldBe(InvalidQueryReason.UnknownAttribute);
        ex.Message.ShouldNotContain("attr:");
    }

    [Fact]
    public async Task Bracket_filter_on_non_queryable_attribute_fails_with_invalid_query()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Filter = SearchExpression.Create("note[type eq \"x\"]") }, _ct));

        ex.Reason.ShouldBe(InvalidQueryReason.AttributeNotQueryable);
        ex.Message.ShouldNotContain("attr:");
    }

    [Fact]
    public async Task Sort_on_multi_valued_attribute_fails_with_invalid_query()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Sort = SortBy.Attribute(Tags) }, _ct));

        ex.Field.ShouldBe("tags");
        ex.Reason.ShouldBe(InvalidQueryReason.AttributeNotSortable);
    }

    [Fact]
    public async Task Sort_on_built_in_field_that_is_not_a_sort_field_fails_with_invalid_query()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Sort = SortBy.Attribute(AttributeCode.Create("allowedCorsOrigin")) }, _ct));

        ex.Field.ShouldBe("allowedCorsOrigin");
        ex.Reason.ShouldBe(InvalidQueryReason.AttributeNotSortable);
    }

    [Fact]
    public async Task Sort_on_built_in_field_that_is_a_sort_field_through_attribute_code_succeeds()
    {
        await CreateAsync("c1", "Beta");
        await CreateAsync("c2", "Alpha");

        var result = await Admin.QueryAsync(new() { Sort = SortBy.Attribute(AttributeCode.Create("clientName")) }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["c2", "c1"]);
    }

    [Fact]
    public async Task Sort_with_undefined_direction_on_typed_field_fails_with_invalid_query()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Sort = SortBy.Field(ClientSortField.ClientName, (SortDirection)99) }, _ct));

        ex.Reason.ShouldBe(InvalidQueryReason.NotSupported);
    }

    [Fact]
    public async Task Sort_with_undefined_direction_on_attribute_fails_with_invalid_query()
    {
        await CreateAsync("c1", "Alpha", region: "eu-west");

        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Sort = SortBy.Attribute(AttributeCode.Create("region"), (SortDirection)99) }, _ct));

        ex.Reason.ShouldBe(InvalidQueryReason.NotSupported);
    }

    [Fact]
    public async Task Sort_on_unknown_attribute_fails_with_invalid_query()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            Admin.QueryAsync(new() { Sort = SortBy.Attribute(AttributeCode.Create("colour")) }, _ct));

        ex.Field.ShouldBe("colour");
        ex.Reason.ShouldBe(InvalidQueryReason.UnknownAttribute);
    }

    [Fact]
    public async Task Unique_attribute_is_enforced_on_create()
    {
        await CreateAsync("c1", "Alpha", employeeNo: "E-1");

        var duplicate = new CreateClient { ClientId = "c2" };
        duplicate.ExtendedProperties.Set(EmployeeNo, "e-1");
        var result = await Admin.CreateAsync(duplicate, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.PropertyNames != null && e.PropertyNames.Contains("ExtendedProperties.employee_no"));
    }

    [Fact]
    public async Task Unique_attribute_is_enforced_on_update()
    {
        await CreateAsync("c1", "Alpha", employeeNo: "E-1");
        var id = await CreateAsync("c2", "Beta", employeeNo: "E-2");

        var current = await Admin.GetAsync(id, _ct);
        var update = current.Item!.ToUpdate();
        update.ExtendedProperties.Set(EmployeeNo, "E-1");
        var result = await Admin.UpdateAsync(id, update, current.Version!, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.PropertyNames != null && e.PropertyNames.Contains("ExtendedProperties.employee_no"));
    }

    [Fact]
    public async Task Unique_attribute_value_is_released_on_update_and_delete()
    {
        var id = await CreateAsync("c1", "Alpha", employeeNo: "E-1");
        var current = await Admin.GetAsync(id, _ct);
        var update = current.Item!.ToUpdate();
        update.ExtendedProperties.Set(EmployeeNo, "E-9");
        (await Admin.UpdateAsync(id, update, current.Version!, _ct)).IsSuccess.ShouldBeTrue();

        await CreateAsync("c2", "Beta", employeeNo: "E-1");
        (await Admin.DeleteAsync(id, _ct)).IsSuccess.ShouldBeTrue();
        await CreateAsync("c3", "Gamma", employeeNo: "E-9");
    }

    [Fact]
    public async Task Client_id_conflict_is_still_reported_as_already_exists()
    {
        await CreateAsync("c1", "Alpha", employeeNo: "E-1");

        var duplicate = new CreateClient { ClientId = "c1" };
        var result = await Admin.CreateAsync(duplicate, _ct);

        result.Errors!.ShouldContain(e => e.Code == "already_exists");
    }

    [Fact]
    public async Task Unique_attribute_lookup_finds_the_client()
    {
        await CreateAsync("c1", "Alpha", employeeNo: "E-1");
        await CreateAsync("c2", "Beta", employeeNo: "E-2");

        var found = await Admin.GetByAttributeAsync(EmployeeNo, "e-2", _ct);
        var missing = await Admin.GetByAttributeAsync(EmployeeNo, "E-3", _ct);
        var notUnique = await Admin.GetByAttributeAsync(Region, "eu-west", _ct);

        found.Item!.ClientId.ShouldBe("c2");
        missing.Found.ShouldBeFalse();
        notUnique.Found.ShouldBeFalse();
    }

    [Fact]
    public async Task Unique_attribute_conflict_is_detected_regardless_of_the_attribute_codes_casing()
    {
        var a = new CreateClient { ClientId = "c1" };
        a.ExtendedProperties.Set(AttributeCode.Create("external_id"), "x");
        (await Admin.CreateAsync(a, _ct)).IsSuccess.ShouldBeTrue();

        var b = new CreateClient { ClientId = "c2" };
        b.ExtendedProperties.Set(AttributeCode.Create("EXTERNAL_ID"), "x");
        var result = await Admin.CreateAsync(b, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "duplicate_value" && e.PropertyNames != null && e.PropertyNames.Contains("ExtendedProperties.external_id"));
    }

    [Fact]
    public async Task Unique_attribute_lookup_finds_the_client_regardless_of_the_attribute_codes_casing()
    {
        var client = new CreateClient { ClientId = "c1" };
        client.ExtendedProperties.Set(ExternalId, "x");
        (await Admin.CreateAsync(client, _ct)).IsSuccess.ShouldBeTrue();

        var found = await Admin.GetByAttributeAsync(AttributeCode.Create("EXTERNAL_ID"), "x", _ct);

        found.Item!.ClientId.ShouldBe("c1");
    }

    [Fact]
    public async Task Filter_on_an_attribute_finds_the_client_regardless_of_the_attribute_codes_casing()
    {
        var client = new CreateClient { ClientId = "c1" };
        client.ExtendedProperties.Set(ExternalId, "x");
        (await Admin.CreateAsync(client, _ct)).IsSuccess.ShouldBeTrue();

        var result = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("EXTERNAL_ID eq \"x\"") }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["c1"]);
    }

    [Fact]
    public async Task Queryable_value_that_cannot_be_indexed_is_rejected_on_create()
    {
        var client = new CreateClient { ClientId = "c1" };
        client.ExtendedProperties.Set(Region, new string('x', 501));

        var result = await Admin.CreateAsync(client, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed" && e.Message.Contains("region"));
    }

    [Fact]
    public async Task Nested_integer_property_stays_queryable_after_an_unrelated_write_rewrites_the_client()
    {
        // Regression for #4958 (fixed by main's #4926/EavMapper normalizing nested values to their
        // schema types on read): a nested Integer used to come back as a decimal, which the search-field
        // writer silently drops (it accepts Integer only as int), so a later write that round-trips
        // stored extended properties unchanged (e.g. CreateSecretAsync) used to stop the entity from
        // matching a filter on that nested field. Adding a secret re-saves the client's extended
        // properties as read from storage, without touching them, so this exercises exactly that path.
        var id = await CreateAsync("c1", "Alpha", contacts:
        [
            new Dictionary<string, object> { ["type"] = "work", ["value"] = "alpha-work", ["priority"] = 1 }
        ]);

        (await Admin.CreateSecretAsync(id, new CreateClientSecret { PlaintextValue = "a-new-secret-value" }, _ct))
            .IsSuccess.ShouldBeTrue();

        var result = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("contacts[priority eq 1]") }, _ct);

        result.Results.Select(c => c.ClientId).ShouldBe(["c1"]);
    }

    private async Task<ClientId> CreateAsync(
        string clientId,
        string name,
        string? region = null,
        int? tier = null,
        string? employeeNo = null,
        IReadOnlyList<object>? tags = null,
        bool enabled = true,
        IReadOnlyList<object>? contacts = null)
    {
        var client = new CreateClient { ClientId = clientId, ClientName = name, Enabled = enabled };
        if (region is not null)
        {
            client.ExtendedProperties.Set(Region, region);
        }

        if (tier is not null)
        {
            client.ExtendedProperties.Set(Tier, tier.Value);
        }

        if (employeeNo is not null)
        {
            client.ExtendedProperties.Set(EmployeeNo, employeeNo);
        }

        if (tags is not null)
        {
            client.ExtendedProperties.Set(Tags, tags);
        }

        if (contacts is not null)
        {
            client.ExtendedProperties.Set(Contacts, contacts);
        }

        var result = await Admin.CreateAsync(client, _ct);
        result.IsSuccess.ShouldBeTrue($"Create failed: {string.Join("; ", result.Errors?.Select(e => e.Message) ?? [])}");
        return result.Id!;
    }

    public async ValueTask InitializeAsync()
    {
        _provider = await StorageTestFixture.CreateProviderAsync(
            builder => builder
                .AddClientConfigurationValidator<NopClientConfigurationValidator>()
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
