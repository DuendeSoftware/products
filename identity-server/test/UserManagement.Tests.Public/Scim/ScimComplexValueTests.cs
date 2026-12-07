// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Duende.IdentityServer.DataExtensions;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimComplexValueTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private const string Rejected = "rejected";
    private const string InitialAttributes =
        """{"badge":{"label":"old","details":{"count":7,"note":"n"}},"milestones":[{"label":"A","details":{"count":7,"note":"n"}}]}""";
    private const string RequiredInitialAttributes =
        """{"reqbadge":{"details":{"count":7}},"reqlist":[{"label":"A"}]}""";
    private const string Filter = """milestones[label eq \"A\"]""";

    private readonly ScimFixture Fixture = new(output, serverFixture);

    private static string Fill(string template, string op, string value) =>
        template.Replace("@op@", op, StringComparison.Ordinal)
            .Replace("@value@", value, StringComparison.Ordinal)
            .Replace("@filter@", Filter, StringComparison.Ordinal);

    public static TheoryData<string, string> CreateAndReplaceCases()
    {
        var data = new TheoryData<string, string>();

        foreach (var value in new[]
                 {
                     """{"bogus":null}""", """{"bogus":"x"}""",
                     """{"details":{"bogus":null}}""", """{"details":{"bogus":"x"}}"""
                 })
        {
            data.Add(Fill("""{"badge":@value@}""", "", value), Rejected);
            data.Add(Fill("""{"milestones":[@value@]}""", "", value), Rejected);
        }

        data.Add("""{"badge":{"bogus":"x"},"Badge":{"label":"ok"}}""", Rejected);
        data.Add("""{"badge":{"details":{"count":"x"}},"Badge":{"label":"ok"}}""", Rejected);

        data.Add("""{"badge":{"label":null,"details":{"note":"n"}}}""", """{"badge":{"details":{"note":"n"}}}""");
        data.Add("""{"badge":{"label":"L","details":{"count":null,"note":"n"}}}""", """{"badge":{"label":"L","details":{"note":"n"}}}""");
        data.Add("""{"milestones":[{"label":null,"details":{"note":"n"}}]}""", """{"milestones":[{"details":{"note":"n"}}]}""");
        data.Add("""{"milestones":[{"label":"L","details":{"count":null,"note":"n"}}]}""", """{"milestones":[{"label":"L","details":{"note":"n"}}]}""");

        foreach (var empty in new[]
                 {
                     """{}""", """{"details":{}}""", """{"label":null}""", """{"details":{"count":null}}"""
                 })
        {
            data.Add(Fill("""{"badge":@value@}""", "", empty), """{"badge":null}""");
        }

        foreach (var empty in new[]
                 {
                     """[{}]""", """[{"details":{}}]""", """[{"label":null}]""", """[{"details":{"count":null}}]"""
                 })
        {
            data.Add(Fill("""{"milestones":@value@}""", "", empty), """{"milestones":null}""");
        }

        data.Add("""{"milestones":[{},{"label":"A"}]}""", """{"milestones":[{"label":"A"}]}""");

        data.Add("""{"badge":{"details":{"note":"n"},"Details":{}}}""", """{"badge":null}""");
        data.Add("""{"badge":{"label":"L","Label":null,"details":{"note":"n"}}}""", """{"badge":{"details":{"note":"n"}}}""");
        data.Add("""{"milestones":[{"label":"A","Label":null,"details":{"note":"n"}}]}""", """{"milestones":[{"details":{"note":"n"}}]}""");

        return data;
    }

    public static TheoryData<string, string> PatchCases()
    {
        var data = new TheoryData<string, string>();

        foreach (var op in new[] { "add", "replace" })
        {
            foreach (var value in new[]
                     {
                         """{"bogus":null}""", """{"bogus":"x"}""",
                         """{"details":{"bogus":null}}""", """{"details":{"bogus":"x"}}"""
                     })
            {
                data.Add(Fill("""{"op":"@op@","value":{"badge":@value@}}""", op, value), Rejected);
                data.Add(Fill("""{"op":"@op@","path":"badge","value":@value@}""", op, value), Rejected);
                data.Add(Fill("""{"op":"@op@","path":"milestones","value":[@value@]}""", op, value), Rejected);
                data.Add(Fill("""{"op":"@op@","path":"@filter@","value":@value@}""", op, value), Rejected);
            }

            foreach (var value in new[] { """{"bogus":null}""", """{"bogus":"x"}""" })
            {
                data.Add(Fill("""{"op":"@op@","path":"badge.details","value":@value@}""", op, value), Rejected);
                data.Add(Fill("""{"op":"@op@","path":"@filter@.details","value":@value@}""", op, value), Rejected);
            }

            const string badgeLabelRemoved = """{"badge":{"details":{"count":7,"note":"n"}}}""";
            const string badgeCountRemoved = """{"badge":{"label":"old","details":{"note":"n"}}}""";
            const string entryLabelRemoved = """{"milestones":[{"details":{"count":7,"note":"n"}}]}""";
            const string entryCountRemoved = """{"milestones":[{"label":"A","details":{"note":"n"}}]}""";

            const string badgeCountUpdated = """{"badge":{"label":"old","details":{"count":1,"note":"n"}}}""";
            const string entryCountUpdated = """{"milestones":[{"label":"A","details":{"count":1,"note":"n"}}]}""";

            data.Add(Fill("""{"op":"@op@","value":{"badge":{"details":{"count":1}}}}""", op, ""), badgeCountUpdated);
            data.Add(Fill("""{"op":"@op@","path":"badge","value":{"details":{"count":1}}}""", op, ""), badgeCountUpdated);
            data.Add(Fill("""{"op":"@op@","path":"badge.details","value":{"count":1}}""", op, ""), badgeCountUpdated);
            data.Add(Fill("""{"op":"@op@","path":"@filter@","value":{"details":{"count":1}}}""", op, ""), entryCountUpdated);
            data.Add(Fill("""{"op":"@op@","path":"@filter@.details","value":{"count":1}}""", op, ""), entryCountUpdated);
            data.Add(Fill("""{"op":"@op@","value":{"badge":{"label":null}}}""", op, ""), badgeLabelRemoved);
            data.Add(Fill("""{"op":"@op@","path":"badge","value":{"label":null}}""", op, ""), badgeLabelRemoved);
            data.Add(Fill("""{"op":"@op@","value":{"badge":{"details":{"count":null}}}}""", op, ""), badgeCountRemoved);
            data.Add(Fill("""{"op":"@op@","path":"badge","value":{"details":{"count":null}}}""", op, ""), badgeCountRemoved);
            data.Add(Fill("""{"op":"@op@","path":"badge.details","value":{"count":null}}""", op, ""), badgeCountRemoved);
            data.Add(Fill("""{"op":"@op@","path":"@filter@","value":{"label":null}}""", op, ""), entryLabelRemoved);
            data.Add(Fill("""{"op":"@op@","path":"@filter@","value":{"details":{"count":null}}}""", op, ""), entryCountRemoved);
            data.Add(Fill("""{"op":"@op@","path":"@filter@.details","value":{"count":null}}""", op, ""), entryCountRemoved);

            data.Add(Fill("""{"op":"@op@","path":"badge.details","value":{"count":null,"note":null}}""", op, ""), """{"badge":{"label":"old"}}""");
            data.Add(Fill("""{"op":"@op@","path":"@filter@.details","value":{"count":null,"note":null}}""", op, ""), """{"milestones":[{"label":"A"}]}""");

            foreach (var empty in new[] { """{}""", """{"details":{}}""" })
            {
                data.Add(Fill("""{"op":"@op@","value":{"badge":@value@}}""", op, empty), InitialAttributes);
                data.Add(Fill("""{"op":"@op@","path":"badge","value":@value@}""", op, empty), InitialAttributes);
                data.Add(Fill("""{"op":"@op@","path":"@filter@","value":@value@}""", op, empty), InitialAttributes);
            }

            data.Add(Fill("""{"op":"@op@","path":"badge.details","value":{}}""", op, ""), InitialAttributes);
            data.Add(Fill("""{"op":"@op@","path":"@filter@.details","value":{}}""", op, ""), InitialAttributes);
            data.Add(Fill("""{"op":"@op@","value":{"badge.details":{"count":null}}}""", op, ""), badgeCountRemoved);
            data.Add(Fill("""{"op":"@op@","value":{"badge.details":{}}}""", op, ""), InitialAttributes);
            data.Add(Fill("""{"op":"@op@","value":{"badge.details":{"bogus":null}}}""", op, ""), Rejected);
            data.Add(Fill("""{"op":"@op@","value":{"badge.details":{"bogus":"x"}}}""", op, ""), Rejected);
        }

        data.Add("""{"op":"add","path":"milestones","value":[{"label":null,"details":{"note":"x"}}]}""",
            """{"milestones":[{"label":"A","details":{"count":7,"note":"n"}},{"details":{"note":"x"}}]}""");
        data.Add("""{"op":"replace","path":"milestones","value":[{"label":null,"details":{"note":"x"}}]}""",
            """{"milestones":[{"details":{"note":"x"}}]}""");
        data.Add("""{"op":"add","path":"milestones","value":[{"label":"B","details":{"count":null,"note":"x"}}]}""",
            """{"milestones":[{"label":"A","details":{"count":7,"note":"n"}},{"label":"B","details":{"note":"x"}}]}""");
        data.Add("""{"op":"replace","path":"milestones","value":[{"label":"B","details":{"count":null,"note":"x"}}]}""",
            """{"milestones":[{"label":"B","details":{"note":"x"}}]}""");
        data.Add("""{"op":"replace","value":{"milestones":[{"label":"B","details":{"count":null,"note":"x"}}]}}""",
            """{"milestones":[{"label":"B","details":{"note":"x"}}]}""");

        foreach (var empty in new[] { """[{}]""", """[{"details":{}}]""", """[{"details":{"count":null}}]""" })
        {
            data.Add(Fill("""{"op":"add","path":"milestones","value":@value@}""", "", empty), InitialAttributes);
            data.Add(Fill("""{"op":"replace","path":"milestones","value":@value@}""", "", empty), """{"milestones":null}""");
        }

        data.Add("""{"op":"replace","value":{"milestones":[{}]}}""", """{"milestones":null}""");
        data.Add("""{"op":"add","value":{"milestones":[{}]}}""", InitialAttributes);

        return data;
    }

    public static TheoryData<string> RequiredEmptiedBodies() => new()
    {
        """{"reqbadge":null}""",
        """{"reqbadge":{}}""",
        """{"reqbadge":{"details":{}}}""",
        """{"reqlist":[]}""",
        """{"reqlist":[{}]}""",
        """{"reqlist":[{"details":{"count":null}}]}""",
        """{"Reqlist":[{}]}""",
        """{"Reqbadge":{}}"""
    };

    public static TheoryData<string> RequiredEmptiedOperations()
    {
        var data = new TheoryData<string>();
        foreach (var value in new[] { "[]", """[{}]""" })
        {
            data.Add($$$"""{"op":"replace","path":"reqlist","value":{{{value}}}}""");
            data.Add($$$"""{"op":"replace","value":{"reqlist":{{{value}}}}}""");
        }

        data.Add("""{"op":"replace","path":"reqlist[label eq \"A\"]","value":{"label":null}}""");
        data.Add("""{"op":"replace","path":"reqbadge","value":{"details":{"count":null}}}""");
        data.Add("""{"op":"replace","path":"reqbadge.details","value":{"count":null}}""");
        data.Add("""{"op":"replace","value":{"reqbadge":{"details":{"count":null}}}}""");
        return data;
    }

    public static TheoryData<string, string> BulkPatchCases() => new()
    {
        { """{"op":"replace","path":"badge","value":{"details":{"bogus":null}}}""", Rejected },
        { """{"op":"replace","path":"badge","value":{"details":{"count":null}}}""", """{"badge":{"label":"old","details":{"note":"n"}}}""" },
        { """{"op":"replace","path":"badge","value":{"details":{}}}""", InitialAttributes }
    };

    [Theory]
    [MemberData(nameof(CreateAndReplaceCases))]
    public async Task Post_treats_complex_values_the_same_at_every_depth(string attributesJson, string expected)
    {
        await RegisterSchemaAsync();

        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(UserBody("nina", attributesJson)));

        if (expected == Rejected)
        {
            AssertRejected((int)response.StatusCode, await ScimTypeAsync(response));
            return;
        }

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var created = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        AssertAttributes(created.RootElement, expected);
        AssertAttributes(await GetUserAsync(ScimHttpClient.GetUserId(created)), expected);
    }

    [Theory]
    [MemberData(nameof(CreateAndReplaceCases))]
    public async Task Put_treats_complex_values_the_same_at_every_depth(string attributesJson, string expected)
    {
        var id = await CreateInitialUserAsync();

        var response = await Fixture.Client.PutAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(UserBody("nina", attributesJson)));

        if (expected == Rejected)
        {
            AssertRejected((int)response.StatusCode, await ScimTypeAsync(response));
            AssertAttributes(await GetUserAsync(id), InitialAttributes);
            return;
        }

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertAttributes(await GetUserAsync(id), expected);
    }

    [Theory]
    [MemberData(nameof(CreateAndReplaceCases))]
    public async Task Bulk_post_treats_complex_values_the_same_at_every_depth(string attributesJson, string expected)
    {
        await RegisterSchemaAsync();

        var (status, scimType, location) = await BulkAsync("POST", "/Users", UserBody("nina", attributesJson));

        if (expected == Rejected)
        {
            AssertRejected(status, scimType);
            return;
        }

        status.ShouldBe(201);
        AssertAttributes(await GetUserAsync(location!.Split('/')[^1]), expected);
    }

    [Theory]
    [MemberData(nameof(PatchCases))]
    public async Task Patch_treats_complex_values_the_same_at_every_depth(string operationJson, string expected)
    {
        var id = await CreateInitialUserAsync();

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(PatchBody(operationJson)));

        if (expected == Rejected)
        {
            AssertRejected((int)response.StatusCode, await ScimTypeAsync(response));
            AssertAttributes(await GetUserAsync(id), InitialAttributes);
            return;
        }

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertAttributes(await GetUserAsync(id), expected);
    }

    [Theory]
    [InlineData("""{"op":"add","path":"milestones[label eq \"B\"]","value":{}}""")]
    [InlineData("""{"op":"add","path":"milestones[label eq \"B\"]","value":{"details":{"count":null}}}""")]
    [InlineData("""{"op":"add","path":"milestones[label eq \"B\"].details","value":{}}""")]
    [InlineData("""{"op":"add","path":"milestones[label eq \"B\"].details","value":{"count":null}}""")]
    public async Task Patch_add_at_an_unmatched_filter_with_a_value_that_assigns_nothing_changes_nothing(string operationJson)
    {
        var id = await CreateInitialUserAsync();

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(PatchBody(operationJson)));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertAttributes(await GetUserAsync(id), InitialAttributes);
    }

    [Theory]
    [MemberData(nameof(BulkPatchCases))]
    public async Task Bulk_patch_treats_complex_values_the_same_at_every_depth(string operationJson, string expected)
    {
        var id = await CreateInitialUserAsync();

        var (status, scimType, _) = await BulkAsync("PATCH", $"/Users/{id}", PatchBody(operationJson));

        if (expected == Rejected)
        {
            AssertRejected(status, scimType);
            AssertAttributes(await GetUserAsync(id), InitialAttributes);
            return;
        }

        status.ShouldBe(200);
        AssertAttributes(await GetUserAsync(id), expected);
    }

    [Theory]
    [MemberData(nameof(RequiredEmptiedBodies))]
    public async Task Post_put_and_bulk_reject_a_required_attribute_left_with_no_value(string attributesJson)
    {
        var id = await CreateRequiredUserAsync();
        var body = ValidRequiredAttributes();
        foreach (var (name, value) in JsonNode.Parse(attributesJson)!.AsObject().ToList())
        {
            body[name] = value?.DeepClone();
        }

        if (body["reqbadge"] is null)
        {
            body.Remove("reqbadge");
        }

        var post = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(UserBody("rhea", body.ToJsonString())));
        var put = await Fixture.Client.PutAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(UserBody("nina", body.ToJsonString())));
        var (bulkStatus, bulkScimType, _) = await BulkAsync("POST", "/Users", UserBody("bea", body.ToJsonString()));

        ((int)post.StatusCode, (int)put.StatusCode, bulkStatus).ShouldBe((400, 400, 400));
        (await ScimTypeAsync(post), await ScimTypeAsync(put), bulkScimType).ShouldBe(
            ("invalidValue", "invalidValue", "invalidValue"),
            "a required attribute left with no value is reported as a missing value, not as another 400");
        AssertAttributes(await GetUserAsync(id), RequiredInitialAttributes);
    }

    [Theory]
    [MemberData(nameof(RequiredEmptiedOperations))]
    public async Task Patch_that_leaves_a_required_attribute_with_no_value_returns_400_mutability_and_changes_nothing(string operationJson)
    {
        var id = await CreateRequiredUserAsync();

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(PatchBody(operationJson)));

        ((int)response.StatusCode).ShouldBe(400);
        (await ScimTypeAsync(response)).ShouldBe("mutability");
        AssertAttributes(await GetUserAsync(id), RequiredInitialAttributes);
    }

    [Fact]
    public async Task Patch_replace_of_a_required_complex_attribute_with_an_empty_value_changes_nothing()
    {
        var id = await CreateRequiredUserAsync();

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}",
            ScimHttpClient.ScimJsonContent(PatchBody("""{"op":"replace","path":"reqbadge","value":{}}""")));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertAttributes(await GetUserAsync(id), RequiredInitialAttributes);
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"reqlist","value":[]}""")]
    [InlineData("""{"op":"replace","path":"reqlist","value":[{}]}""")]
    [InlineData("""{"op":"replace","path":"note","value":"changed"}""")]
    public async Task Patch_of_a_user_missing_an_attribute_made_required_later_returns_400_and_changes_nothing(string operationJson)
    {
        await Fixture.InitializeAsync();
        var entryType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var listType = new ListAttributeType(entryType);
        await Fixture.RegisterComplexAttributeDefinitionAsync("reqlist", listType, "Required list");
        await Fixture.RegisterAttributeDefinitionAsync("note", ScalarDataType.String, "Note");
        var created = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(UserBody("nina", """{"note":"kept"}""")));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, "the user without the list is a precondition");
        using var createdBody = await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync());
        var id = ScimHttpClient.GetUserId(createdBody);
        await Fixture.ReplaceAttributeDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("reqlist"),
            AttributeType = listType,
            Description = AttributeDescription.Create("Required list"),
            IsRequired = true
        });

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(PatchBody(operationJson)));

        ((int)response.StatusCode).ShouldBe(400);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        error.RootElement.GetProperty("detail").GetString().ShouldBe("Required attribute 'reqlist' is missing.");
        AssertAttributes(await GetUserAsync(id), """{"note":"kept"}""");
    }

    [Theory]
    [InlineData("""{"op":"add","path":"reqbadge","value":{"details":{}}}""")]
    [InlineData("""{"op":"replace","path":"reqbadge.details","value":{}}""")]
    public async Task Patch_that_assigns_nothing_to_a_missing_required_attribute_returns_400_invalid_value_and_changes_nothing(string operationJson)
    {
        var id = await CreateUserMissingRequiredBadgeAsync();

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(PatchBody(operationJson)));

        ((int)response.StatusCode).ShouldBe(400);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        error.RootElement.GetProperty("detail").GetString().ShouldBe("Required attribute 'reqbadge' is missing.");
        AssertAttributes(await GetUserAsync(id), """{"note":"kept","reqbadge":null}""");
    }

    [Fact]
    public async Task Patch_can_supply_a_missing_required_attribute_after_an_operation_that_assigned_nothing()
    {
        var id = await CreateUserMissingRequiredBadgeAsync();
        var patch = new JsonObject
        {
            ["schemas"] = new JsonArray(ScimHttpClient.PatchOpSchemaUrn),
            ["Operations"] = new JsonArray(
                JsonNode.Parse("""{"op":"add","path":"reqbadge","value":{"details":{}}}"""),
                JsonNode.Parse("""{"op":"add","path":"reqbadge","value":{"label":"x"}}"""))
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(patch));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertAttributes(await GetUserAsync(id), """{"reqbadge":{"label":"x"}}""");
    }

    [Fact]
    public async Task Post_put_and_bulk_keep_the_last_spelling_of_a_required_attribute()
    {
        var id = await CreateRequiredUserAsync();
        var body = UserBody("rhea", RequiredInitialAttributes);
        body.Remove("reqbadge");
        body["reqbadge"] = JsonNode.Parse("""{"label":"first"}""");
        body["Reqbadge"] = JsonNode.Parse("{}");
        body["REQBADGE"] = JsonNode.Parse("""{"label":"last"}""");

        var post = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(body));
        body["userName"] = "nina";
        var put = await Fixture.Client.PutAsync($"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(body));
        body["userName"] = "bea";
        var (bulkStatus, _, _) = await BulkAsync("POST", "/Users", body);

        ((int)post.StatusCode, (int)put.StatusCode, bulkStatus).ShouldBe((201, 200, 201));
        AssertAttributes(await GetUserAsync(id), """{"reqbadge":{"label":"last"}}""");
    }

    private async Task<string> CreateUserMissingRequiredBadgeAsync()
    {
        await Fixture.InitializeAsync();
        var detailsType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("count")] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
        });
        var badgeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("details")] = ComplexAttributeProperty.Of(detailsType)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("reqbadge", badgeType, "Required badge");
        await Fixture.RegisterAttributeDefinitionAsync("note", ScalarDataType.String, "Note");
        var created = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(UserBody("nina", """{"note":"kept"}""")));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, "the user without the badge is a precondition");
        using var createdBody = await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync());
        var id = ScimHttpClient.GetUserId(createdBody);
        await Fixture.ReplaceAttributeDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("reqbadge"),
            AttributeType = badgeType,
            Description = AttributeDescription.Create("Required badge"),
            IsRequired = true
        });
        return id;
    }

    private static JsonObject ValidRequiredAttributes() =>
        JsonNode.Parse(RequiredInitialAttributes)!.AsObject();

    private async Task<string> CreateRequiredUserAsync()
    {
        await Fixture.InitializeAsync();
        var detailsType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("count")] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
        });
        var entryType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("details")] = ComplexAttributeProperty.Of(detailsType)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("reqbadge", entryType, "Required badge", isRequired: true);
        await Fixture.RegisterComplexAttributeDefinitionAsync("reqlist", new ListAttributeType(entryType), "Required list", isRequired: true);
        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(UserBody("nina", RequiredInitialAttributes)));
        response.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with the required attributes is a precondition");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return ScimHttpClient.GetUserId(body);
    }

    private async Task RegisterSchemaAsync()
    {
        await Fixture.InitializeAsync();
        var detailsType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("count")] = ComplexAttributeProperty.Of(ScalarDataType.Integer),
            [AttributeCode.Create("note")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var badgeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("details")] = ComplexAttributeProperty.Of(detailsType)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("badge", badgeType, "Badge");
        await Fixture.RegisterComplexAttributeDefinitionAsync("milestones", new ListAttributeType(badgeType), "Milestones");
    }

    private async Task<string> CreateInitialUserAsync()
    {
        await RegisterSchemaAsync();
        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(UserBody("nina", InitialAttributes)));
        response.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with complex values is a precondition");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return ScimHttpClient.GetUserId(body);
    }

    private static JsonObject UserBody(string userName, string attributesJson)
    {
        var body = JsonNode.Parse(attributesJson)!.AsObject();
        body["schemas"] = new JsonArray(ScimHttpClient.UserSchemaUrn);
        body["userName"] = userName;
        return body;
    }

    private static JsonObject PatchBody(string operationJson) =>
        new()
        {
            ["schemas"] = new JsonArray(ScimHttpClient.PatchOpSchemaUrn),
            ["Operations"] = new JsonArray(JsonNode.Parse(operationJson))
        };

    private async Task<(int Status, string? ScimType, string? Location)> BulkAsync(string method, string path, JsonObject data)
    {
        var (_, body) = await Fixture.Client.BulkAsync(new JsonObject
        {
            ["schemas"] = new JsonArray(ScimHttpClient.BulkRequestSchemaUrn),
            ["Operations"] = new JsonArray(new JsonObject
            {
                ["method"] = method,
                ["path"] = path,
                ["bulkId"] = "op1",
                ["data"] = data
            })
        });
        using (body)
        {
            var operation = body.RootElement.GetProperty("Operations")[0];
            var scimType = operation.TryGetProperty("response", out var response) &&
                           response.TryGetProperty("scimType", out var type)
                ? type.GetString()
                : null;
            return (
                int.Parse(operation.GetProperty("status").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
                scimType,
                operation.TryGetProperty("location", out var location) ? location.GetString() : null);
        }
    }

    private static async Task<string?> ScimTypeAsync(HttpResponseMessage response)
    {
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.TryGetProperty("scimType", out var type) ? type.GetString() : null;
    }

    private static void AssertRejected(int status, string? scimType)
    {
        status.ShouldBe(400);
        scimType.ShouldBe("invalidValue");
    }

    private async Task<JsonElement> GetUserAsync(string id)
    {
        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.Clone();
    }

    private static void AssertAttributes(JsonElement user, string expectedJson)
    {
        foreach (var (name, expected) in JsonNode.Parse(expectedJson)!.AsObject())
        {
            if (expected is null)
            {
                user.TryGetProperty(name, out _).ShouldBeFalse($"'{name}' is unassigned");
                continue;
            }

            user.TryGetProperty(name, out var actual).ShouldBeTrue($"'{name}' is assigned");
            JsonNode.DeepEquals(JsonNode.Parse(actual.GetRawText()), expected)
                .ShouldBeTrue($"'{name}' should be {expected.ToJsonString()} but was {actual.GetRawText()}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
