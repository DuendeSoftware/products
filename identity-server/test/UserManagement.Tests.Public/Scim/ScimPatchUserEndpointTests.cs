// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.UserManagement;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Profiles.Internal.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimPatchUserEndpointTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);

    [Fact]
    public async Task Patch_rejects_unindexable_values_without_changing_the_profile()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "External ID");
        var id = await Fixture.CreateUserAsync("alice");
        var cases = new (string Attribute, string Value)[]
        {
            ("userName", new string('x', 501)),
            ("displayName", ""),
            ("externalId", "a\0b")
        };

        foreach (var (attribute, value) in cases)
        {
            var payload = new
            {
                schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                Operations = new[] { new { op = "replace", path = attribute, value } }
            };
            using var response = await Fixture.Client.PatchAsync(
                $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, attribute);
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        }

        using var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var stored = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        stored.RootElement.GetProperty("userName").GetString().ShouldBe("alice");
        stored.RootElement.TryGetProperty("displayName", out _).ShouldBeFalse();
        stored.RootElement.TryGetProperty("externalId", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Patch_replace_with_a_null_sub_attribute_at_the_top_level_removes_the_key()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var (created, createdBody) = await Fixture.Client.CreateUserAsync(
            "frank", new { name = new { givenName = "Frank", familyName = "Original" } });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createdBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    op = "replace",
                    path = "name",
                    value = new Dictionary<string, object?> { ["givenName"] = "Frank", ["familyName"] = null }
                }
            }
        };

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("name").TryGetProperty("familyName", out _).ShouldBeFalse();

        using var getResponse2 = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var stored2 = await JsonDocument.ParseAsync(await getResponse2.Content.ReadAsStreamAsync());
        stored2.RootElement.GetProperty("name").TryGetProperty("familyName", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Patch_replace_with_a_null_value_at_a_sub_attribute_path_removes_the_key()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var (created, createdBody) = await Fixture.Client.CreateUserAsync(
            "grace", new { name = new { givenName = "Grace", familyName = "Original" } });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createdBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object?[]
            {
                new Dictionary<string, object?> { ["op"] = "replace", ["path"] = "name.familyName", ["value"] = null }
            }
        };

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("name").TryGetProperty("familyName", out _).ShouldBeFalse();

        using var getResponse2 = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var stored2 = await JsonDocument.ParseAsync(await getResponse2.Content.ReadAsStreamAsync());
        stored2.RootElement.GetProperty("name").TryGetProperty("familyName", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Patch_can_repair_a_legacy_value_after_it_becomes_queryable()
    {
        await Fixture.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        var current = await Fixture.UserSchemaAdmin.GetAsync(SchemaId.UserProfile, ct);
        var schema = current.Item!;
        var definition = new AttributeDefinition
        {
            Code = AttributeCode.Create("department"),
            AttributeType = new ScalarAttributeType(ScalarDataType.String),
            IsQueryable = false
        };
        schema.AttributeDefinitions.Add(definition);
        (await Fixture.UserSchemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, current.Version!.Value, ct)).IsSuccess.ShouldBeTrue();
        var (created, createdBody) = await Fixture.Client.CreateUserAsync("alice", new { department = new string('x', 501) });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createdBody);

        current = await Fixture.UserSchemaAdmin.GetAsync(SchemaId.UserProfile, ct);
        schema = current.Item!;
        _ = schema.AttributeDefinitions.Remove(schema.AttributeDefinitions.Single(d => d.Code == definition.Code));
        schema.AttributeDefinitions.Add(definition with { IsQueryable = true });
        (await Fixture.UserSchemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, current.Version!.Value, ct)).IsSuccess.ShouldBeTrue();

        using var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var original = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        original.RootElement.GetProperty("department").GetString().ShouldBe(new string('x', 501));

        var unrelated = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "userName", value = "alice-new" } }
        };
        using var rejected = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(unrelated));
        rejected.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var rejectedBody = await JsonDocument.ParseAsync(await rejected.Content.ReadAsStreamAsync());
        rejectedBody.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");

        var repair = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "department", value = "Engineering" } }
        };
        using var repaired = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(repair));
        repaired.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var repairedBody = await JsonDocument.ParseAsync(await repaired.Content.ReadAsStreamAsync());
        repairedBody.RootElement.GetProperty("department").GetString().ShouldBe("Engineering");
    }

    [Fact]
    public async Task Patch_with_value_path_on_a_profile_stored_with_undefined_property_names_differing_only_in_case_ignores_them()
    {
        await Fixture.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        await Fixture.RegisterComplexAttributeDefinitionAsync("contacts",
            new ListAttributeType(new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [AttributeCode.Create("type")] = ComplexAttributeProperty.Of(ScalarDataType.String),
                [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
            })), "Contacts");
        var attributes = new AttributeValueCollection(await Fixture.UserProfileAdmin.GetSchemaAsync(ct));
        attributes.Set(AttributeCode.Create("username"), "alice");
        attributes.Set(AttributeValue.Load<IReadOnlyList<object>>(AttributeCode.Create("contacts"), new List<object>
        {
            new Dictionary<string, object> { ["type"] = "work" },
            new Dictionary<string, object> { ["type"] = "home", ["value"] = "home" }
        }));
        var id = UserSubjectId.New();
        (await Fixture.UserProfileAdmin.CreateAsync(id, attributes, ct)).IsSuccess.ShouldBeTrue("the stored profile is a precondition");

        // Writes no longer accept properties the schema doesn't define, so store them the way data written
        // under an earlier schema looks.
        var (profile, version, _) = (await Fixture.Services.GetRequiredService<UserProfileRepository>().TryReadAsync(id, ct))!.Value;
        var storedWithUndefinedProperties = new UserProfileDso.V1(profile.Id.Uuid.Value, id.Value,
        [
            new AttributeValueDso.V1("username", "alice"),
            new AttributeValueDso.V1("contacts", new List<object>
            {
                new Dictionary<string, object> { ["type"] = "work", ["foo"] = "first", ["FOO"] = "second" },
                new Dictionary<string, object> { ["type"] = "home", ["value"] = "home" }
            })
        ]);
        var storage = await Fixture.Services.GetRequiredService<IPartitionedStorageFactory>()
            .GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        (await storage.ExecuteBatchAsync(
        [
            UpdateOperation.For(profile.Id.Uuid, storedWithUndefinedProperties, version,
                [DataStorageKey.Create(Duende.UserManagement.Profiles.Internal.Storage.UserSubjectIdDskV1.Create(id))], SearchFieldCollection.Empty, Expiration.NoExpiration)
        ], [], ct)).Success.ShouldBeTrue();
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "contacts[type eq \"home\"].value", value = "changed" } }
        };

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id.Value}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var stored = await JsonDocument.ParseAsync(await Fixture.Client.GetStreamAsync($"{ScimHttpClient.UsersRoute}/{id.Value}", ct), cancellationToken: ct);
        var contacts = stored.RootElement.GetProperty("contacts");
        contacts[1].GetProperty("value").GetString().ShouldBe("changed");
        contacts[0].EnumerateObject().Select(p => p.Name).ShouldBe(["type"]);
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"userName","value":"alice-new"}""", "alice-new", "home")]
    [InlineData("""{"op":"replace","path":"contacts[type eq \"home\"].value","value":"changed"}""", "alice", "changed")]
    public async Task Patch_on_a_profile_stored_with_two_names_for_one_property_succeeds_and_stores_only_the_first(
        string operationJson, string expectedUserName, string expectedHomeValue)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync("contacts",
            new ListAttributeType(new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [AttributeCode.Create("type")] = ComplexAttributeProperty.Of(ScalarDataType.String),
                [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
            })), "Contacts");
        var contact = new AttributeDefinition
        {
            Code = AttributeCode.Create("contact"),
            AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
            })
        };
        await Fixture.RegisterComplexAttributeDefinitionAsync("contact", contact.AttributeType, "Contact");
        await Fixture.ReplaceAttributeDefinitionAsync(contact with { IsQueryable = true });
        var id = await Fixture.StoreProfileDirectlyAsync(
            new AttributeValueDso.V1("username", "alice"),
            new AttributeValueDso.V1("contact", new Dictionary<string, object> { ["value"] = "first", ["VALUE"] = "second" }),
            new AttributeValueDso.V1("contacts", new List<object>
            {
                new Dictionary<string, object> { ["type"] = "work", ["value"] = "first", ["VALUE"] = "second" },
                new Dictionary<string, object> { ["type"] = "home", ["value"] = "home" }
            }));
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { JsonSerializer.Deserialize<JsonElement>(operationJson) }
        };

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id.Value}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var stored = await Fixture.ReadStoredProfileAttributesAsync(id);
        var storedContact = stored["contact"].EnumerateObject().ShouldHaveSingleItem();
        storedContact.Name.ShouldBe("value");
        storedContact.Value.GetString().ShouldBe("first");
        stored["contacts"][0].EnumerateObject().Select(p => (p.Name, p.Value.GetString())).ShouldBe([("type", "work"), ("value", "first")]);
        stored["contacts"][1].GetProperty("value").GetString().ShouldBe(expectedHomeValue);
        stored["username"].GetString().ShouldBe(expectedUserName);
    }

    [Theory]
    [InlineData(
        "contact",
        """{"op":"replace","path":"contact.value","value":"after"}""",
        """{" value ":"before"}""",
        """{"value":"after"}""")]
    [InlineData(
        "contact",
        """{"op":"replace","path":"contact.address.value","value":"after"}""",
        """{" address ":{" value ":"before"}}""",
        """{"address":{"value":"after"}}""")]
    [InlineData(
        "contacts",
        """{"op":"replace","path":"contacts[type eq \"work\"].value","value":"after"}""",
        """[{" type ":"work"," value ":"before"}]""",
        """[{"type":"work","value":"after"}]""")]
    public async Task Patch_on_a_profile_stored_with_padded_property_names_stores_only_the_schema_names(
        string attributeName,
        string operationJson,
        string storedValueJson,
        string expectedValueJson)
    {
        await Fixture.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        var nestedType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        AttributeType attributeType = attributeName == "contacts"
            ? new ListAttributeType(new ComplexAttributeType(
                new Dictionary<AttributeCode, ComplexAttributeProperty>
                {
                    [AttributeCode.Create("type")] = ComplexAttributeProperty.Of(ScalarDataType.String),
                    [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
                }))
            : new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
                [AttributeCode.Create("address")] = ComplexAttributeProperty.Of(nestedType)
            });
        await Fixture.RegisterComplexAttributeDefinitionAsync(attributeName, attributeType, "Contact");
        var subjectId = await Fixture.StoreProfileDirectlyAsync(
            new AttributeValueDso.V1("username", "alice"),
            new AttributeValueDso.V1(
                attributeName, JsonSerializer.Deserialize<JsonElement>(storedValueJson)));
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { JsonSerializer.Deserialize<JsonElement>(operationJson) }
        };

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{subjectId.Value}",
            ScimHttpClient.ScimJsonContent(payload),
            ct);

        response.StatusCode.ShouldBe(
            HttpStatusCode.OK,
            $"PATCH must accept legacy padded property names: {await response.Content.ReadAsStringAsync(ct)}");
        var storedAttributes = await Fixture.ReadStoredProfileAttributesAsync(subjectId);
        storedAttributes.Keys.ShouldBe(
            new[] { "username", attributeName },
            ignoreOrder: true,
            customMessage: "PATCH must retain the profile attributes under their schema names");
        storedAttributes["username"].GetString().ShouldBe(
            "alice", "PATCH must retain the user's unchanged username");
        storedAttributes[attributeName].GetRawText().ShouldBe(
            expectedValueJson,
            "PATCH must save the changed value using only schema property names, with no padded keys");
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"NICKNAME","value":"al"}""", "nickname", "al")]
    [InlineData("""{"op":"add","value":{"NICKNAME":"al","CONTACT":{"VALUE":"after"}}}""", "contact/value", "after")]
    [InlineData("""{"op":"add","path":"CONTACT","value":{"VALUE":"after"}}""", "contact/value", "after")]
    [InlineData("""{"op":"replace","path":"CONTACT","value":{"VALUE":"after","ADDRESS":{"VALUE":"after"}}}""", "contact/address/value", "after")]
    [InlineData("""{"op":"replace","path":"CONTACT.VALUE","value":"after"}""", "contact/value", "after")]
    [InlineData("""{"op":"replace","path":"CONTACT.ADDRESS.VALUE","value":"after"}""", "contact/address/value", "after")]
    [InlineData("""{"op":"remove","path":"CONTACT.VALUE"}""", "contact/value", null)]
    [InlineData("""{"op":"replace","path":"CONTACTS","value":[{"TYPE":"work","VALUE":"after"}]}""", "contacts/0/value", "after")]
    [InlineData("""{"op":"replace","path":"CONTACTS[TYPE eq \"work\"].VALUE","value":"after"}""", "contacts/0/value", "after")]
    [InlineData("""{"op":"add","path":"CONTACTS[TYPE eq \"work\"]","value":{"VALUE":"after"}}""", "contacts/0/value", "after")]
    [InlineData("""{"op":"add","path":"CONTACTS[TYPE eq \"home\"].VALUE","value":"after"}""", "contacts/1/value", "after")]
    [InlineData("""{"op":"remove","path":"CONTACTS[TYPE eq \"work\"].VALUE"}""", "contacts/0/value", null)]
    public async Task Patch_with_names_in_other_casing_is_stored_in_the_schema_spelling(string operationJson, string changedPath, string? expected)
    {
        await Fixture.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        var valueType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        await Fixture.RegisterAttributeDefinitionAsync("nickname", ScalarDataType.String, "Nickname");
        await Fixture.RegisterComplexAttributeDefinitionAsync("contact",
            new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
                [AttributeCode.Create("address")] = ComplexAttributeProperty.Of(valueType)
            }), "Contact");
        await Fixture.RegisterComplexAttributeDefinitionAsync("contacts",
            new ListAttributeType(new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [AttributeCode.Create("type")] = ComplexAttributeProperty.Of(ScalarDataType.String),
                [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
            })), "Contacts");
        var attributes = new AttributeValueCollection(await Fixture.UserProfileAdmin.GetSchemaAsync(ct));
        attributes.Set(AttributeCode.Create("username"), "alice");
        attributes.Set(AttributeCode.Create("nickname"), "ally");
        attributes.Set(AttributeCode.Create("contact"), (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["value"] = "before",
            ["address"] = new Dictionary<string, object> { ["value"] = "before" }
        });
        attributes.Set(AttributeCode.Create("contacts"), (IReadOnlyList<object>)new List<object>
        {
            new Dictionary<string, object> { ["type"] = "work", ["value"] = "before" }
        });
        var id = UserSubjectId.New();
        (await Fixture.UserProfileAdmin.CreateAsync(id, attributes, ct)).IsSuccess.ShouldBeTrue("the stored profile is a precondition");
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { JsonSerializer.Deserialize<JsonElement>(operationJson) }
        };

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id.Value}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        var stored = await Fixture.ReadStoredProfileAttributesAsync(id);
        var segments = changedPath.Split('/');
        if (segments.Length == 1)
        {
            stored[segments[0]].GetString().ShouldBe(expected);
            return;
        }

        var parent = segments[1..^1].Aggregate(stored[segments[0]], (element, segment) =>
            int.TryParse(segment, CultureInfo.InvariantCulture, out var index) ? element[index] : element.GetProperty(segment));
        if (expected is null)
        {
            parent.TryGetProperty(segments[^1], out _).ShouldBeFalse();
        }
        else
        {
            parent.GetProperty(segments[^1]).GetString().ShouldBe(expected);
        }
    }

    [Fact]
    public async Task Patch_replace_userName_in_any_casing_stores_the_schema_spelling()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var ct = TestContext.Current.CancellationToken;
        var attributes = new AttributeValueCollection(await Fixture.UserProfileAdmin.GetSchemaAsync(ct));
        attributes.Set(AttributeCode.Create("userName"), "alice");
        var id = UserSubjectId.New();
        (await Fixture.UserProfileAdmin.CreateAsync(id, attributes, ct)).IsSuccess.ShouldBeTrue("the stored profile is a precondition");
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "USERNAME", value = "alice-new" } }
        };

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id.Value}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Fixture.ReadStoredProfileAttributesAsync(id))["userName"].GetString().ShouldBe("alice-new");
    }

    [Fact]
    public async Task Patch_replace_userName_returns_200()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("alice");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = "userName", value = "alice-patched" }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("userName").GetString().ShouldBe("alice-patched");
    }

    [Fact]
    public async Task Patch_add_externalId_returns_200()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "SCIM externalId");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("bob");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "add", path = "externalId", value = "ext-1" }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("externalId").GetString().ShouldBe("ext-1");
    }

    [Fact]
    public async Task Patch_add_without_path_uses_value_object_keys()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("charlie");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", value = new { userName = "charlie-new" } }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("userName").GetString().ShouldBe("charlie-new");
    }

    [Fact]
    public async Task Patch_add_custom_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("dave");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "add", path = "department", value = "Engineering" }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("department").GetString().ShouldBe("Engineering");
    }

    [Fact]
    public async Task Patch_replace_with_full_schema_path_updates_user_name()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("alice-urn");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = $"{ScimHttpClient.UserSchemaUrn}:userName", value = "alice-urn-patched" }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a full-schema-URN path behaves like the short attribute name");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("userName").GetString().ShouldBe("alice-urn-patched");
    }

    [Fact]
    public async Task Patch_add_with_full_schema_path_adds_external_id()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "SCIM externalId");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("bob-urn");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "add", path = $"{ScimHttpClient.UserSchemaUrn}:externalId", value = "ext-urn-1" }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("externalId").GetString().ShouldBe("ext-urn-1");
    }

    [Fact]
    public async Task Patch_remove_with_full_schema_path_removes_custom_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "eve-urn", new { department = "Engineering" });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "remove", path = $"{ScimHttpClient.UserSchemaUrn}:department" }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.TryGetProperty("department", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Patch_replace_with_full_schema_sub_attribute_path_updates_given_name()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "frank-urn",
            new
            {
                name = new { givenName = "Frank", familyName = "Smith" }
            });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = $"{ScimHttpClient.UserSchemaUrn}:name.givenName", value = "George" }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK, "a full-schema-URN sub-attribute path behaves like the short dot-notation path");
        var user = await patchResponse.Content.ReadFromJsonAsync<ScimUserWithName>();
        _ = user.ShouldNotBeNull();
        user.Name.ShouldBeEquivalentTo(new ScimName { GivenName = "George", FamilyName = "Smith" });
    }

    [Fact]
    public async Task Patch_replace_with_full_schema_value_path_updates_matching_entry()
    {
        var id = await CreateUserWithEmailsAsync("gina-urn",
            new { value = "gina@work.example.com", type = "work" },
            new { value = "gina@home.example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new
                {
                    op = "replace",
                    path = $"{ScimHttpClient.UserSchemaUrn}:emails[type eq \"work\"].value",
                    value = "gina.smith@work.example.com"
                }
            }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a full-schema-URN value path behaves like the short value path");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[]
            {
                new ScimEmail { Value = "gina.smith@work.example.com", Type = "work" },
                new ScimEmail { Value = "gina@home.example.com", Type = "home" }
            },
            "only the work email changes and the home email stays");
    }

    [Fact]
    public async Task Patch_add_without_path_uses_full_schema_value_object_keys()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("henry-urn");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimHttpClient.PatchOpSchemaUrn },
            ["Operations"] = new object[]
            {
                new Dictionary<string, object>
                {
                    ["op"] = "add",
                    ["value"] = new Dictionary<string, object>
                    {
                        [$"{ScimHttpClient.UserSchemaUrn}:userName"] = "henry-urn-new"
                    }
                }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a pathless value object with a full-schema-URN key behaves like the short key");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("userName").GetString().ShouldBe("henry-urn-new");
    }

    [Fact]
    public async Task Patch_add_without_path_with_both_short_and_full_schema_key_applies_the_later_one()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("ivy-urn");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        // When a pathless value object carries both the short key and its full-schema-URN equivalent, they're
        // duplicate keys for the same attribute. As with any duplicate key, properties are applied in document
        // order, so the one that comes later wins.
        var requestJson = $$"""
            {
                "schemas": ["{{ScimHttpClient.PatchOpSchemaUrn}}"],
                "Operations": [
                    {
                        "op": "add",
                        "value": {
                            "userName": "ivy-urn-first",
                            "{{ScimHttpClient.UserSchemaUrn}}:userName": "ivy-urn-second"
                        }
                    }
                ]
            }
            """;
        using var content = new StringContent(requestJson, Encoding.UTF8, ScimHttpClient.ScimContentType);
        var response = await Fixture.Client.PatchAsync($"{ScimHttpClient.UsersRoute}/{id}", content);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("userName").GetString().ShouldBe("ivy-urn-second");
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    [InlineData("remove")]
    public async Task Patch_with_foreign_group_schema_urn_path_returns_400_invalid_path_and_applies_nothing(string op)
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("jack-urn");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var operation = op == "remove"
            ? new Dictionary<string, object> { ["op"] = op, ["path"] = $"{ScimHttpClient.GroupSchemaUrn}:displayName" }
            : new Dictionary<string, object> { ["op"] = op, ["path"] = $"{ScimHttpClient.GroupSchemaUrn}:displayName", ["value"] = "x" };
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { operation }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "a foreign schema URN is not resolved against the User schema");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidPath");

        using var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        ScimHttpClient.GetETag(getResponse).ShouldBe(ScimHttpClient.GetETag(createResponse), "the user is unchanged");
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    [InlineData("remove")]
    public async Task Patch_externalId_without_backing_definition_returns_400_invalidPath(string op)
    {
        await Fixture.InitializeAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("eve");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var operation = op == "remove"
            ? new Dictionary<string, object> { ["op"] = op, ["path"] = "externalId" }
            : new Dictionary<string, object> { ["op"] = op, ["path"] = "externalId", ["value"] = "ext-1" };
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { operation }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await patchResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidPath");
    }

    [Fact]
    public async Task Patch_remove_externalId_returns_200()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "SCIM externalId");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("eve", "ext-remove");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "remove", path = "externalId" }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));
        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Verify via GET
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.TryGetProperty("externalId", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("add", false)]
    [InlineData("replace", false)]
    [InlineData("add", true)]
    [InlineData("replace", true)]
    public async Task Patch_setting_externalId_to_null_clears_it_and_applies_the_rest(string op, bool withoutPath)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "SCIM externalId");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync($"clear-ext-{op}-{withoutPath}", "original");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var clear = withoutPath
            ? new Dictionary<string, object?> { ["op"] = op, ["value"] = new { externalId = (string?)null } }
            : new Dictionary<string, object?> { ["op"] = op, ["path"] = "externalId", ["value"] = null };
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                clear,
                new Dictionary<string, object?> { ["op"] = "replace", ["path"] = "userName", ["value"] = $"cleared-{op}-{withoutPath}" }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.TryGetProperty("externalId", out _).ShouldBeFalse();
        body.RootElement.GetProperty("userName").GetString().ShouldBe($"cleared-{op}-{withoutPath}");
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task Patch_externalId_without_value_returns_400_invalidValue_and_keeps_it(string op)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "SCIM externalId");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync($"no-value-ext-{op}", "original");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op, path = "externalId" } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("externalId").GetString().ShouldBe("original");
    }

    [Theory]
    [InlineData("""{"op":"remove","path":"externalId"}""")]
    [InlineData("""{"op":"add","path":"externalId","value":null}""")]
    [InlineData("""{"op":"replace","path":"externalId","value":null}""")]
    [InlineData("""{"op":"add","value":{"externalId":null}}""")]
    [InlineData("""{"op":"replace","value":{"externalId":null}}""")]
    public async Task Patch_clearing_required_externalId_returns_400_mutability_and_keeps_it(string operation)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "SCIM externalId", isUnique: false, isRequired: true);
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("required-ext", "original");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var json = $$"""{"schemas":["{{ScimHttpClient.PatchOpSchemaUrn}}"],"Operations":[{{operation}}]}""";
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", new StringContent(json, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("externalId").GetString().ShouldBe("original");
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"department","value":null}""")]
    [InlineData("""{"op":"add","path":"department","value":null}""")]
    [InlineData("""{"op":"replace","value":{"department":null}}""")]
    [InlineData("""{"op":"add","value":{"department":null}}""")]
    public async Task Patch_setting_custom_attribute_to_null_clears_it_and_applies_the_rest(string operation)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("null-dept", new { department = "Sales" });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var json = $$"""{"schemas":["{{ScimHttpClient.PatchOpSchemaUrn}}"],"Operations":[{{operation}},{"op":"replace","path":"userName","value":"null-dept-patched"}]}""";
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", new StringContent(json, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.TryGetProperty("department", out _).ShouldBeFalse();
        body.RootElement.GetProperty("userName").GetString().ShouldBe("null-dept-patched");
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task Patch_setting_required_custom_attribute_to_null_returns_400_mutability_and_keeps_it(string op)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department", isUnique: false, isRequired: true);
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync($"required-dept-{op}", new { department = "Sales" });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var json = $$"""{"schemas":["{{ScimHttpClient.PatchOpSchemaUrn}}"],"Operations":[{"op":"{{op}}","path":"department","value":null}]}""";
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", new StringContent(json, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("department").GetString().ShouldBe("Sales");
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task Patch_custom_attribute_without_value_returns_400_invalidValue_and_keeps_it(string op)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync($"no-value-dept-{op}", new { department = "Sales" });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op, path = "department" } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("department").GetString().ShouldBe("Sales");
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"emails[type eq \"work\"].value","value":null}""", """{"op":"remove","path":"emails[type eq \"work\"].value"}""")]
    [InlineData("""{"op":"replace","path":"emails[type eq \"work\"]","value":null}""", """{"op":"remove","path":"emails[type eq \"work\"]"}""")]
    [InlineData("""{"op":"add","path":"emails[type eq \"work\"]","value":null}""", """{"op":"remove","path":"emails[type eq \"work\"]"}""")]
    public async Task Patch_setting_value_path_target_to_null_gives_the_same_result_as_remove(string operation, string removeOperation)
    {
        var removeId = await CreateUserWithEmailsAsync("null-email-remove",
            new { value = "a@work.example.com", type = "work" },
            new { value = "a@home.example.com", type = "home" });

        async Task<string> PatchAndReadEmailsAsync(string userId, string op)
        {
            var json = $$"""{"schemas":["{{ScimHttpClient.PatchOpSchemaUrn}}"],"Operations":[{{op}}]}""";
            var response = await Fixture.Client.PatchAsync(
                $"{ScimHttpClient.UsersRoute}/{userId}", new StringContent(json, Encoding.UTF8, ScimHttpClient.ScimContentType));
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            return body.RootElement.TryGetProperty("emails", out var emails) ? emails.GetRawText() : "none";
        }

        var expected = await PatchAndReadEmailsAsync(removeId, removeOperation);
        var id = await CreateUserWithEmailsAsync("null-email",
            new { value = "a@work.example.com", type = "work" },
            new { value = "a@home.example.com", type = "home" });

        (await PatchAndReadEmailsAsync(id, operation)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("userName", false)]
    [InlineData("userName", true)]
    public async Task Patch_remove_userName_returns_400_mutability_and_keeps_it(string path, bool registerScimUserSchema)
    {
        await Fixture.InitializeAsync();
        if (registerScimUserSchema)
        {
            await Fixture.RegisterScimUserSchemaAsync();
        }
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("frank");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "remove", path }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");
        using var stored = await JsonDocument.ParseAsync(await Fixture.Client.GetStreamAsync($"{ScimHttpClient.UsersRoute}/{id}"));
        stored.RootElement.GetProperty("userName").GetString().ShouldBe("frank");
    }

    [Theory]
    [InlineData("""{"op":"replace","value":{"userName":null}}""", false)]
    [InlineData("""{"op":"add","value":{"userName":null}}""", false)]
    [InlineData("""{"op":"replace","value":{"userName":null}}""", true)]
    [InlineData("""{"op":"replace","path":"userName","value":null}""", false)]
    public async Task Patch_setting_userName_to_null_returns_400_mutability_and_keeps_it(string operation, bool registerScimUserSchema)
    {
        await Fixture.InitializeAsync();
        if (registerScimUserSchema)
        {
            await Fixture.RegisterScimUserSchemaAsync();
        }
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("grace");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var json = $$"""{"schemas":["{{ScimHttpClient.PatchOpSchemaUrn}}"],"Operations":[{{operation}}]}""";
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", new StringContent(json, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");
        using var stored = await JsonDocument.ParseAsync(await Fixture.Client.GetStreamAsync($"{ScimHttpClient.UsersRoute}/{id}"));
        stored.RootElement.GetProperty("userName").GetString().ShouldBe("grace");
    }

    [Theory]
    [InlineData("""{"op":"replace","value":{"meta":null}}""")]
    [InlineData("""{"op":"add","value":{"id":null}}""")]
    [InlineData("""{"op":"replace","value":{"schemas":null}}""")]
    [InlineData("""{"op":"replace","value":{"password":"P@ssw0rd-1234!","meta":null}}""")]
    public async Task Patch_setting_read_only_attribute_to_null_without_path_returns_400_mutability(string operation)
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("ivy");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var json = $$"""{"schemas":["{{ScimHttpClient.PatchOpSchemaUrn}}"],"Operations":[{{operation}}]}""";
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", new StringContent(json, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");
    }
    [Theory]
    [InlineData("""{"op":"replace","path":"notInSchema","value":null}""")]
    [InlineData("""{"op":"add","path":"notInSchema","value":null}""")]
    [InlineData("""{"op":"replace","value":{"notInSchema":null}}""")]
    public async Task Patch_setting_undefined_attribute_to_null_returns_400_invalidPath_and_applies_nothing(string operation)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("heidi", new { department = "Sales" });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var json = $$"""{"schemas":["{{ScimHttpClient.PatchOpSchemaUrn}}"],"Operations":[{"op":"replace","path":"department","value":"Eng"},{{operation}}]}""";
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", new StringContent(json, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidPath");
        using var stored = await JsonDocument.ParseAsync(await Fixture.Client.GetStreamAsync($"{ScimHttpClient.UsersRoute}/{id}"));
        stored.RootElement.GetProperty("department").GetString().ShouldBe("Sales");
    }
    [Theory]
    [InlineData("department")]
    [InlineData("badge.label")]
    public async Task Patch_remove_of_required_attribute_returns_400_mutability_and_keeps_it(string path)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department", isUnique: false, isRequired: true);
        var badgeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("badge", badgeType, "Badge", isRequired: true);
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("ivan", new { department = "eng", badge = new { label = "gold" } });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "remove", path } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");
        using var stored = await JsonDocument.ParseAsync(await Fixture.Client.GetStreamAsync($"{ScimHttpClient.UsersRoute}/{id}"));
        stored.RootElement.GetProperty("department").GetString().ShouldBe("eng");
        stored.RootElement.GetProperty("badge").GetProperty("label").GetString().ShouldBe("gold");
    }

    [Fact]
    public async Task Patch_remove_of_attribute_that_is_not_required_removes_it()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("judy", new { department = "eng" });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "remove", path = "department" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var stored = await JsonDocument.ParseAsync(await Fixture.Client.GetStreamAsync($"{ScimHttpClient.UsersRoute}/{id}"));
        stored.RootElement.TryGetProperty("department", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Patch_with_if_match_matching_returns_200()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("grace");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);
        var etag = createResponse.Headers.ETag!;

        var patchPayload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "userName", value = "grace-v2" } }
        };
        var request = new HttpRequestMessage(HttpMethod.Patch, $"{ScimHttpClient.UsersRoute}/{id}")
        {
            Content = ScimHttpClient.ScimJsonContent(patchPayload)
        };
        request.Headers.IfMatch.Add(etag);
        var response = await Fixture.Client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Patch_with_if_match_mismatched_returns_412()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("harry");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var patchPayload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "userName", value = "harry-v2" } }
        };
        var request = new HttpRequestMessage(HttpMethod.Patch, $"{ScimHttpClient.UsersRoute}/{id}")
        {
            Content = ScimHttpClient.ScimJsonContent(patchPayload)
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue("\"99999\"", isWeak: true));
        var response = await Fixture.Client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
    }

    [Fact]
    public async Task Patch_returns_new_etag()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("ivan");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);
        var originalEtag = ScimHttpClient.GetETag(createResponse);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "userName", value = "ivan-v2" } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var newEtag = ScimHttpClient.GetETag(response);
        newEtag.ShouldNotBe(originalEtag);
    }

    [Fact]
    public async Task Patch_nonexistent_user_returns_404()
    {
        await Fixture.InitializeAsync();

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "userName", value = "x" } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{Guid.NewGuid()}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Patch_with_invalid_id_returns_404()
    {
        await Fixture.InitializeAsync();

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "userName", value = "x" } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/not-a-guid", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Patch_with_null_body_returns_400()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("jane");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var content = new StringContent("", Encoding.UTF8, ScimHttpClient.ScimContentType);
        var response = await Fixture.Client.PatchAsync($"{ScimHttpClient.UsersRoute}/{id}", content);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidSyntax");
    }

    [Fact]
    public async Task Patch_with_wrong_schema_returns_400()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("kate");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { "urn:wrong:schema" },
            Operations = new[] { new { op = "replace", path = "userName", value = "kate-v2" } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidSyntax");
    }

    [Fact]
    public async Task Patch_with_unsupported_op_returns_400()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("leo");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "unsupported", path = "userName", value = "leo-v2" } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task Patch_remove_without_path_returns_400()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("mia");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        // Serialize manually to avoid anonymous type including path=null
        var json = $"{{\"schemas\":[\"{ScimHttpClient.PatchOpSchemaUrn}\"],\"Operations\":[{{\"op\":\"remove\"}}]}}";
        var content = new StringContent(json, Encoding.UTF8, ScimHttpClient.ScimContentType);
        var response = await Fixture.Client.PatchAsync($"{ScimHttpClient.UsersRoute}/{id}", content);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("noTarget");
    }

    [Fact]
    public async Task Patch_replace_with_value_path_changes_only_matching_entry()
    {
        var id = await CreateUserWithEmailsAsync("alice",
            new { value = "alice@work.example.com", type = "work" },
            new { value = "alice@home.example.com", type = "home" });
        var entraPayload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "Replace", path = "emails[type eq \"work\"].value", value = "alice.smith@work.example.com" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(entraPayload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "Entra's request for a changed work email is accepted");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[]
            {
                new ScimEmail { Value = "alice.smith@work.example.com", Type = "work" },
                new ScimEmail { Value = "alice@home.example.com", Type = "home" }
            },
            "only the work email changes and the home email stays");
    }

    [Fact]
    public async Task Patch_add_with_value_path_and_a_null_sub_attribute_removes_that_sub_attribute_from_matching_entries()
    {
        var id = await CreateUserWithEmailsAsync("hank",
            new { value = "a@example.com", type = "work" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "emails[type eq \"work\"]", value = new Dictionary<string, object?> { ["type"] = null } }
            }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var stored = await Fixture.Client.GetFromJsonAsync<ScimUserWithEmails>($"{ScimHttpClient.UsersRoute}/{id}");
        _ = stored.ShouldNotBeNull();
        stored.Emails.ShouldBeEquivalentTo(new[] { new ScimEmail { Value = "a@example.com" } });
    }

    [Fact]
    public async Task Patch_replace_with_value_path_changes_every_matching_entry()
    {
        var id = await CreateUserWithEmailsAsync("bob",
            new { value = "bob@first.example.com", type = "work" },
            new { value = "bob@second.example.com", type = "work" },
            new { value = "bob@home.example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "emails[type eq \"work\"].value", value = "bob@new.example.com" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a filter that selects two entries is accepted");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[]
            {
                new ScimEmail { Value = "bob@new.example.com", Type = "work" },
                new ScimEmail { Value = "bob@new.example.com", Type = "work" },
                new ScimEmail { Value = "bob@home.example.com", Type = "home" }
            },
            "both entries the filter selects change");
    }

    [Theory]
    [InlineData("emails[")]
    [InlineData("emails[]")]
    [InlineData("emails[0]")]
    [InlineData("emails[type eq \"work\"]x")]
    [InlineData("emails[value eq \"a]b\"x")]
    [InlineData("emails[type eq \"work\"].nope")]
    [InlineData("emails[type eq \"work\"].type.value")]
    [InlineData("userName[type eq \"work\"]")]
    public async Task Patch_with_malformed_value_path_returns_400_invalidPath(string path)
    {
        var id = await CreateUserWithEmailsAsync("carol", new { value = "carol@work.example.com", type = "work" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path, value = "x" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"the path '{path}' is not a valid value path");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidPath", "a malformed value path is an invalid path");
    }

    [Fact]
    public async Task Patch_replace_with_value_path_accepts_closing_bracket_inside_quoted_value()
    {
        var id = await CreateUserWithEmailsAsync("dave", new { value = "a]b", type = "work" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "emails[value eq \"a]b\"].type", value = "home" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a ']' inside a quoted filter value is part of the value");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[] { new ScimEmail { Value = "a]b", Type = "home" } },
            "the entry whose value contains ']' is the one that changes");
    }

    [Fact]
    public async Task Patch_with_unparsable_value_filter_returns_400_invalidFilter()
    {
        var id = await CreateUserWithEmailsAsync("erin", new { value = "erin@work.example.com", type = "work" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "emails[type eq ].value", value = "x" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "a filter without a value does not parse");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter", "a filter that does not parse is an invalid filter");
    }

    [Fact]
    public async Task Patch_read_only_attribute_returns_400_mutability()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("olivia");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "id", value = "new-id" } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");
    }


    [Fact]
    public async Task Patch_add_without_path_and_non_object_value_returns_400()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("peter");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        // value is a string, not an object — must use raw JSON to avoid anonymous type always being object
        var json = $"{{\"schemas\":[\"{ScimHttpClient.PatchOpSchemaUrn}\"],\"Operations\":[{{\"op\":\"add\",\"value\":\"stringvalue\"}}]}}";
        var content = new StringContent(json, Encoding.UTF8, ScimHttpClient.ScimContentType);
        var response = await Fixture.Client.PatchAsync($"{ScimHttpClient.UsersRoute}/{id}", content);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task Patch_duplicate_userName_returns_409()
    {
        await Fixture.InitializeAsync();
        var (r1, _) = await Fixture.Client.CreateUserAsync("alice");
        var (r2, b2) = await Fixture.Client.CreateUserAsync("bob");
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);
        var bobId = ScimHttpClient.GetUserId(b2);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "userName", value = "alice" } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{bobId}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("uniqueness");
    }

    [Fact]
    public async Task Patch_response_content_type_is_scim_json()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("quinn");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "userName", value = "quinn-v2" } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(ScimHttpClient.ScimContentType);
    }

    [Fact]
    public async Task Patch_replace_complex_subattribute_via_dot_notation()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "alice",
            new
            {
                name = new { givenName = "Alice", familyName = "Smith" }
            });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = "name.givenName", value = "Bob" }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await patchResponse.Content.ReadFromJsonAsync<ScimUserWithName>();
        _ = user.ShouldNotBeNull();
        user.Name.ShouldBeEquivalentTo(new ScimName { GivenName = "Bob", FamilyName = "Smith" });
    }

    [Fact]
    public async Task Patch_add_complex_subattribute_creates_parent()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        // Create user WITHOUT a name attribute
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("charlie");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "add", path = "name.givenName", value = "Charlie" }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await patchResponse.Content.ReadFromJsonAsync<ScimUserWithName>();
        _ = user.ShouldNotBeNull();
        user.Name.ShouldBeEquivalentTo(new ScimName { GivenName = "Charlie" });
    }

    [Fact]
    public async Task Patch_remove_complex_subattribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "dave",
            new
            {
                name = new { givenName = "Dave", familyName = "Jones" }
            });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "remove", path = "name.givenName" }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Verify via GET: name still exists with only familyname
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await getResponse.Content.ReadFromJsonAsync<ScimUserWithName>();
        _ = user.ShouldNotBeNull();
        user.Name.ShouldBeEquivalentTo(new ScimName { FamilyName = "Jones" });
    }

    [Fact]
    public async Task Patch_replace_entire_complex_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "eve",
            new
            {
                name = new { givenName = "Old", familyName = "Name" }
            });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "replace", path = "name", value = new { givenName = "New", familyName = "Name" } }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await patchResponse.Content.ReadFromJsonAsync<ScimUserWithName>();
        _ = user.ShouldNotBeNull();
        user.Name.ShouldBeEquivalentTo(new ScimName { GivenName = "New", FamilyName = "Name" });
    }

    [Fact]
    public async Task Patch_add_entire_list_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("frank");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "emails", value = new[] { new { value = "frank@example.com", type = "work" } } }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await patchResponse.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "frank@example.com", Type = "work" }
        });
    }

    [Fact]
    public async Task Patch_add_emails_by_path_keeps_existing_values()
    {
        var id = await CreateUserWithEmailsAsync("nancy",
            new { value = "nancy@work.example.com", type = "work" },
            new { value = "nancy@home.example.com", type = "home" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "emails", value = new[] { new { value = "nancy@other.example.com", type = "other" } } }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "nancy@work.example.com", Type = "work" },
            new ScimEmail { Value = "nancy@home.example.com", Type = "home" },
            new ScimEmail { Value = "nancy@other.example.com", Type = "other" }
        });
    }

    [Fact]
    public async Task Patch_add_emails_in_value_object_keeps_existing_values()
    {
        var id = await CreateUserWithEmailsAsync("oscar",
            new { value = "oscar@work.example.com", type = "work" },
            new { value = "oscar@home.example.com", type = "home" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", value = new { emails = new[] { new { value = "oscar@other.example.com", type = "other" } } } }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "oscar@work.example.com", Type = "work" },
            new ScimEmail { Value = "oscar@home.example.com", Type = "home" },
            new ScimEmail { Value = "oscar@other.example.com", Type = "other" }
        });
    }

    [Fact]
    public async Task Patch_add_by_differently_cased_path_stores_the_schemas_canonical_attribute_name()
    {
        var id = await CreateUserWithEmailsAsync("fiona", new { value = "fiona@work.example.com", type = "work" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "Emails", value = new[] { new { value = "fiona@home.example.com", type = "home" } } }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.TryGetProperty("Emails", out _).ShouldBeFalse("the stored/returned name must be the schema's canonical 'emails', not the request path's casing");
        body.RootElement.TryGetProperty("emails", out var emailsEl).ShouldBeTrue();
        emailsEl.Deserialize<ScimEmail[]>().ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "fiona@work.example.com", Type = "work" },
            new ScimEmail { Value = "fiona@home.example.com", Type = "home" }
        }, "existing values are kept alongside the added one");

        using var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var stored = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        stored.RootElement.TryGetProperty("Emails", out _).ShouldBeFalse("the stored profile must use the canonical name too");
        stored.RootElement.TryGetProperty("emails", out _).ShouldBeTrue();
    }

    [Fact]
    public async Task Patch_add_by_differently_cased_value_object_key_stores_the_schemas_canonical_attribute_name()
    {
        var id = await CreateUserWithEmailsAsync("gabriel", new { value = "gabriel@work.example.com", type = "work" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", value = new { Emails = new[] { new { value = "gabriel@home.example.com", type = "home" } } } }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.TryGetProperty("Emails", out _).ShouldBeFalse("the stored/returned name must be the schema's canonical 'emails', not the value object's key casing");
        body.RootElement.TryGetProperty("emails", out var emailsEl).ShouldBeTrue();
        emailsEl.Deserialize<ScimEmail[]>().ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "gabriel@work.example.com", Type = "work" },
            new ScimEmail { Value = "gabriel@home.example.com", Type = "home" }
        }, "existing values are kept alongside the added one");
    }

    [Fact]
    public async Task Patch_add_two_primary_entries_in_one_operation_returns_400_invalid_value_and_changes_nothing_even_when_one_duplicates_a_stored_entry()
    {
        var id = await CreateUserWithEmailsAsync("harold",
            new { value = "harold@work.example.com", type = "work", primary = false });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    op = "add",
                    path = "emails",
                    value = new[]
                    {
                        new { value = "harold@work.example.com", type = "work", primary = true },
                        new { value = "harold@home.example.com", type = "home", primary = true }
                    }
                }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "the request's own entries mark two of them primary, even though one duplicates a stored entry");
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        var stored = await getResponse.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        stored.ShouldNotBeNull().Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "harold@work.example.com", Type = "work", Primary = false }
        });
    }

    [Fact]
    public async Task Patch_add_duplicate_of_a_stored_entry_with_only_the_added_entry_primary_does_not_duplicate_it()
    {
        var id = await CreateUserWithEmailsAsync("harold-single",
            new { value = "harold-single@work.example.com", type = "work", primary = false });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    op = "add",
                    path = "emails",
                    value = new[]
                    {
                        new { value = "harold-single@work.example.com", type = "work", primary = true }
                    }
                }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "harold-single@work.example.com", Type = "work", Primary = false }
        }, "the stored entry wins when the added entry only differs by primary");
    }

    [Fact]
    public async Task Patch_add_without_path_to_a_read_only_list_attribute_returns_400_mutability_for_a_value()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync("groups",
            new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)), "Groups");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("ignacio");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", value = new { groups = new[] { "admins" } } }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");

        using var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var stored = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        stored.RootElement.TryGetProperty("groups", out _).ShouldBeFalse("the profile must be unchanged");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    public async Task Patch_add_without_path_to_a_read_only_list_attribute_returns_400_mutability_for_empty_or_null(string valueJson)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync("groups",
            new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)), "Groups");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("jasmine");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var requestJson = $$"""
            {
                "schemas": ["{{ScimHttpClient.PatchOpSchemaUrn}}"],
                "Operations": [ { "op": "add", "value": { "groups": {{valueJson}} } } ]
            }
            """;
        using var content = new StringContent(requestJson, Encoding.UTF8, ScimHttpClient.ScimContentType);
        var response = await Fixture.Client.PatchAsync($"{ScimHttpClient.UsersRoute}/{id}", content);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, valueJson);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");

        using var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var stored = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        stored.RootElement.TryGetProperty("groups", out _).ShouldBeFalse("the profile must be unchanged");
    }

    [Fact]
    public async Task Patch_add_an_existing_email_value_leaves_emails_unchanged()
    {
        var id = await CreateUserWithEmailsAsync("peggy",
            new { value = "peggy@work.example.com", type = "work" },
            new { value = "peggy@home.example.com", type = "home" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "emails", value = new[] { new { value = "peggy@work.example.com", type = "work" } } }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "peggy@work.example.com", Type = "work" },
            new ScimEmail { Value = "peggy@home.example.com", Type = "home" }
        });
    }

    [Fact]
    public async Task Patch_add_email_with_primary_by_path_clears_the_other_existing_primary()
    {
        var id = await CreateUserWithEmailsAsync("priya",
            new { value = "priya@work.example.com", type = "work", primary = true },
            new { value = "priya@home.example.com", type = "home" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "emails", value = new[] { new { value = "priya@other.example.com", type = "other", primary = true } } }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "priya@work.example.com", Type = "work", Primary = false },
            new ScimEmail { Value = "priya@home.example.com", Type = "home", Primary = null },
            new ScimEmail { Value = "priya@other.example.com", Type = "other", Primary = true }
        });
    }

    [Fact]
    public async Task Patch_add_emails_in_value_object_with_primary_clears_the_other_existing_primary()
    {
        var id = await CreateUserWithEmailsAsync("quincy",
            new { value = "quincy@work.example.com", type = "work", primary = true });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", value = new { emails = new[] { new { value = "quincy@home.example.com", type = "home", primary = true } } } }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "quincy@work.example.com", Type = "work", Primary = false },
            new ScimEmail { Value = "quincy@home.example.com", Type = "home", Primary = true }
        });
    }

    [Fact]
    public async Task Patch_add_two_primary_emails_in_the_same_operation_returns_400_invalid_value_and_changes_nothing()
    {
        var id = await CreateUserWithEmailsAsync("rhonda",
            new { value = "rhonda@work.example.com", type = "work" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    op = "add",
                    path = "emails",
                    value = new[]
                    {
                        new { value = "rhonda@home.example.com", type = "home", primary = true },
                        new { value = "rhonda@other.example.com", type = "other", primary = true }
                    }
                }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "the request's own entries mark two of them primary");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");

        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        var stored = await getResponse.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        stored.ShouldNotBeNull().Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "rhonda@work.example.com", Type = "work", Primary = null }
        });
    }

    [Fact]
    public async Task Patch_add_email_differing_only_in_case_leaves_emails_unchanged()
    {
        var id = await CreateUserWithEmailsAsync("steve",
            new { value = "steve@work.example.com", type = "work" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "emails", value = new[] { new { value = "STEVE@WORK.EXAMPLE.COM", type = "WORK" } } }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "steve@work.example.com", Type = "work" }
        }, "an email that differs only in case from an existing one, for a sub-attribute the schema does not mark caseExact, is a duplicate");
    }

    [Fact]
    public async Task Patch_add_two_identical_emails_in_the_same_operation_appends_only_one()
    {
        var id = await CreateUserWithEmailsAsync("tamara",
            new { value = "tamara@work.example.com", type = "work" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    op = "add",
                    path = "emails",
                    value = new[]
                    {
                        new { value = "tamara@home.example.com", type = "home" },
                        new { value = "tamara@home.example.com", type = "home" }
                    }
                }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "tamara@work.example.com", Type = "work" },
            new ScimEmail { Value = "tamara@home.example.com", Type = "home" }
        }, "two identical entries in the incoming array are deduplicated against each other, not just against the existing list");
    }

    [Fact]
    public async Task Patch_add_an_entry_identical_to_an_existing_primary_entry_leaves_the_list_unchanged()
    {
        var id = await CreateUserWithEmailsAsync("victor",
            new { value = "victor@work.example.com", type = "work", primary = true });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "emails", value = new[] { new { value = "victor@work.example.com", type = "work", primary = true } } }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "victor@work.example.com", Type = "work", Primary = true }
        }, "an added entry identical to an existing primary entry, including primary:true, is a duplicate and must not clear or duplicate the existing primary");
    }

    [Fact]
    public async Task Patch_add_two_identical_primary_emails_in_the_same_operation_appends_only_one()
    {
        var id = await CreateUserWithEmailsAsync("wendy",
            new { value = "wendy@work.example.com", type = "work" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    op = "add",
                    path = "emails",
                    value = new[]
                    {
                        new { value = "wendy@home.example.com", type = "home", primary = true },
                        new { value = "wendy@home.example.com", type = "home", primary = true }
                    }
                }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "wendy@work.example.com", Type = "work" },
            new ScimEmail { Value = "wendy@home.example.com", Type = "home", Primary = true }
        }, "two identical primary:true entries in the incoming array are deduplicated against each other, keeping one");
    }

    [Fact]
    public async Task Patch_add_to_an_existing_typed_list_with_integer_and_date_sub_attributes_returns_200()
    {
        var id = await CreateUserWithEventsAsync("ulrich",
            new { label = "A", count = 3, on = "2026-01-01", at = "2026-01-01T00:00:00Z" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    op = "add",
                    path = "events",
                    value = new[]
                    {
                        new { label = "B", count = 7, on = "2026-06-01", at = "2026-06-01T00:00:00Z" }
                    }
                }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK,
            "adding to an existing typed list must normalize the stored decimal/string sub-attributes back to the schema's types before merging");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var events = body.RootElement.GetProperty("events").EnumerateArray().ToList();
        events.Count.ShouldBe(2, "add merges into the existing typed list instead of replacing it");
        var entryA = events.Single(e => e.GetProperty("label").GetString() == "A");
        entryA.GetProperty("count").GetInt32().ShouldBe(3, "the existing entry's integer sub-attribute is unchanged");
        var entryB = events.Single(e => e.GetProperty("label").GetString() == "B");
        entryB.GetProperty("count").GetInt32().ShouldBe(7, "the added entry's integer sub-attribute is saved");
    }

    [Fact]
    public async Task Patch_add_an_existing_event_to_a_typed_list_leaves_events_unchanged()
    {
        var id = await CreateUserWithEventsAsync("vernon",
            new { label = "A", count = 3, on = "2026-01-01", at = "2026-01-01T00:00:00Z" });

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    op = "add",
                    path = "events",
                    value = new[]
                    {
                        new { label = "A", count = 3, on = "2026-01-01", at = "2026-01-01T00:00:00Z" }
                    }
                }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("events").EnumerateArray().Count()
            .ShouldBe(1, "re-adding the same typed entry, once its stored int/date sub-attributes are normalized, is recognized as a duplicate");
    }

    [Fact]
    public async Task Patch_add_on_a_list_attribute_with_a_stored_entry_with_duplicate_property_names_keeps_the_first_name()
    {
        var id = await CreateUserWithStoredContactsAsync(
            new Dictionary<string, object> { ["type"] = "work", ["value"] = "first", ["VALUE"] = "second" },
            new Dictionary<string, object> { ["type"] = "home", ["value"] = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "add", path = "contacts", value = new[] { new { type = "other", value = "z" } } }
            }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK,
            "the stored entry's duplicate name is already resolved to the schema's spelling when it is loaded, keeping the first value, so the merge is unambiguous");
        using var stored = await JsonDocument.ParseAsync(await Fixture.Client.GetStreamAsync($"{ScimHttpClient.UsersRoute}/{id}"));
        var contacts = stored.RootElement.GetProperty("contacts").EnumerateArray().ToList();
        contacts.Count.ShouldBe(3, "add merges the new entry into the existing list");
        contacts[0].GetProperty("value").GetString().ShouldBe("first", "the first of the two stored names for 'value' is kept");
    }

    [Fact]
    public async Task Patch_add_an_existing_contact_with_reordered_and_differently_cased_properties_leaves_contacts_unchanged()
    {
        var id = await CreateUserWithStoredContactsAsync(
            new Dictionary<string, object> { ["VALUE"] = "match@example.com", ["Type"] = "work" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "add", path = "contacts", value = new[] { new { type = "work", value = "match@example.com" } } }
            }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var stored = await JsonDocument.ParseAsync(await Fixture.Client.GetStreamAsync($"{ScimHttpClient.UsersRoute}/{id}"));
        stored.RootElement.GetProperty("contacts").EnumerateArray().Count()
            .ShouldBe(1, "a stored entry whose properties are reordered and cased differently from the incoming one is still recognized as a duplicate");
    }

    [Fact]
    public async Task Patch_add_a_nested_complex_sub_attribute_on_a_typed_list_returns_200()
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
        await Fixture.RegisterComplexAttributeDefinitionAsync("milestones", new ListAttributeType(entryType), "Milestones");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("beatrix",
            new { milestones = new[] { new { label = "A", details = new { count = 3 } } } });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "a nested complex sub-attribute is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    op = "add",
                    path = "milestones",
                    value = new[] { new { label = "B", details = new { count = 7 } } }
                }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK,
            "a nested complex sub-attribute that POST/PUT accepts must also be accepted by a whole-list 'add'");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var milestones = body.RootElement.GetProperty("milestones").EnumerateArray().ToList();
        milestones.Count.ShouldBe(2, "add merges into the existing typed list instead of replacing it");
        var entryB = milestones.Single(e => e.GetProperty("label").GetString() == "B");
        entryB.GetProperty("details").GetProperty("count").GetInt32().ShouldBe(7, "the nested complex sub-attribute's value is saved");
    }

    [Fact]
    public async Task Patch_add_entry_differing_only_in_a_nested_primary_string_sub_attribute_is_not_dropped_as_a_duplicate()
    {
        await Fixture.InitializeAsync();
        var detailsType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("primary")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var entryType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("details")] = ComplexAttributeProperty.Of(detailsType)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("milestones", new ListAttributeType(entryType), "Milestones");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("petronella",
            new { milestones = new[] { new { label = "A", details = new { primary = "one" } } } });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "a nested complex sub-attribute is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    op = "add",
                    path = "milestones",
                    // The list entry itself ("label"/"details") is the same for both entries except for the
                    // nested "details.primary" string, which is a schema-defined sub-attribute, not the
                    // RFC 7643 "primary" flag on the list entry. Only the top-level entry's own "primary" is
                    // excluded from the duplicate check, so this added entry must be kept as distinct.
                    value = new[] { new { label = "A", details = new { primary = "two" } } }
                }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var milestones = body.RootElement.GetProperty("milestones").EnumerateArray().ToList();
        milestones.Count.ShouldBe(2,
            "the added entry differs from the stored one in a nested 'details.primary' string sub-attribute, so it is not a duplicate");
        milestones.Select(e => e.GetProperty("details").GetProperty("primary").GetString()).ToArray()
            .ShouldBeEquivalentTo(new[] { "one", "two" });
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""null""")]
    public async Task Patch_add_empty_or_null_emails_by_path_leaves_emails_unchanged(string valueJson)
    {
        var id = await CreateUserWithEmailsAsync("quinn",
            new { value = "quinn@work.example.com", type = "work" },
            new { value = "quinn@home.example.com", type = "home" });

        var payload = $$"""
            {
                "schemas": ["{{ScimHttpClient.PatchOpSchemaUrn}}"],
                "Operations": [
                    { "op": "add", "path": "emails", "value": {{valueJson}} },
                    { "op": "replace", "path": "displayName", "value": "Quinn Q" }
                ]
            }
            """;
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", new StringContent(payload, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "quinn@work.example.com", Type = "work" },
            new ScimEmail { Value = "quinn@home.example.com", Type = "home" }
        });
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""null""")]
    public async Task Patch_add_empty_or_null_emails_in_value_object_leaves_emails_unchanged(string valueJson)
    {
        var id = await CreateUserWithEmailsAsync("rupert",
            new { value = "rupert@work.example.com", type = "work" });

        var payload = $$"""
            {
                "schemas": ["{{ScimHttpClient.PatchOpSchemaUrn}}"],
                "Operations": [
                    { "op": "add", "value": { "emails": {{valueJson}}, "displayName": "Rupert R" } }
                ]
            }
            """;
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", new StringContent(payload, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("Rupert R");
        var user = JsonSerializer.Deserialize<ScimUserWithEmails>(body.RootElement.GetRawText());
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "rupert@work.example.com", Type = "work" }
        });
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""null""")]
    public async Task Patch_replace_emails_with_empty_or_null_removes_all_emails(string valueJson)
    {
        var id = await CreateUserWithEmailsAsync("sybil",
            new { value = "sybil@work.example.com", type = "work" });

        var payload = $$"""
            {
                "schemas": ["{{ScimHttpClient.PatchOpSchemaUrn}}"],
                "Operations": [
                    { "op": "replace", "path": "emails", "value": {{valueJson}} }
                ]
            }
            """;
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", new StringContent(payload, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var hasEmails = body.RootElement.TryGetProperty("emails", out var emails)
            && emails.ValueKind == JsonValueKind.Array
            && emails.GetArrayLength() > 0;
        hasEmails.ShouldBeFalse();
    }

    [Fact]
    public async Task Patch_dot_notation_invalid_subattribute_returns_400()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("grace");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = "name.bogusField", value = "x" }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await patchResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidPath");
    }

    [Fact]
    public async Task Patch_dot_notation_on_scalar_attribute_returns_400()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("hannah");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        // displayname is a scalar string — dot-notation should fail
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = "displayName.sub", value = "x" }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await patchResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidPath");
    }

    [Fact]
    public async Task Patch_add_complex_subattribute_merges_with_existing()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "iris",
            new
            {
                name = new { givenName = "Iris", familyName = "Wong" }
            });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        // add op on entire complex should merge (not replace)
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "name", value = new { givenName = "Updated" } }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await patchResponse.Content.ReadFromJsonAsync<ScimUserWithName>();
        _ = user.ShouldNotBeNull();
        // givenname updated, familyname preserved due to merge semantics
        user.Name.ShouldBeEquivalentTo(new ScimName { GivenName = "Updated", FamilyName = "Wong" });
    }

    // RFC 7644 section 3.5.2.3: sub-attributes not named in the value of a replace are left unchanged.
    // An add on a complex attribute merges the same way, with or without a path.
    [Theory]
    [InlineData("""{ "op": "replace", "path": "name", "value": { "givenName": "X" } }""")]
    [InlineData("""{ "op": "replace", "value": { "name": { "givenName": "X" } } }""")]
    [InlineData("""{ "op": "add", "path": "name", "value": { "givenName": "X" } }""")]
    [InlineData("""{ "op": "add", "value": { "name": { "givenName": "X" } } }""")]
    public async Task Patch_on_complex_attribute_changes_only_the_named_sub_attributes(string operationJson)
    {
        var id = await CreateUserWithNameAsync("ann", "Ann", "Lee");

        var patchResponse = await PatchUserAsync(id, operationJson);

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var patched = await patchResponse.Content.ReadFromJsonAsync<ScimUserWithName>();
        patched.ShouldNotBeNull().Name.ShouldBeEquivalentTo(new ScimName { GivenName = "X", FamilyName = "Lee" });
        (await GetUserNameAsync(id)).ShouldBeEquivalentTo(new ScimName { GivenName = "X", FamilyName = "Lee" });
    }

    // RFC 7643 section 2.5: null makes an attribute unassigned, so a null sub-attribute clears only that
    // sub-attribute. The other operations in the same request are applied as well.
    [Theory]
    [InlineData("""{ "op": "replace", "path": "name", "value": { "givenName": null } }""")]
    [InlineData("""{ "op": "replace", "value": { "name": { "givenName": null } } }""")]
    [InlineData("""{ "op": "add", "path": "name", "value": { "givenName": null } }""")]
    [InlineData("""{ "op": "add", "value": { "name": { "givenName": null } } }""")]
    public async Task Patch_null_sub_attribute_in_complex_value_clears_only_that_sub_attribute(string operationJson)
    {
        var id = await CreateUserWithNameAsync("ann", "Ann", "Lee");

        var patchResponse = await PatchUserAsync(id, operationJson,
            """{ "op": "replace", "path": "userName", "value": "ann-renamed" }""");

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var stored = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        stored.RootElement.GetProperty("userName").GetString().ShouldBe("ann-renamed", "the other operation in the request is applied");
        stored.RootElement.GetProperty("name").Deserialize<ScimName>().ShouldBeEquivalentTo(new ScimName { FamilyName = "Lee" });
    }

    [Theory]
    [InlineData("""{ "op": "replace", "path": "emails[type eq \"work\"]", "value": { "display": null } }""")]
    [InlineData("""{ "op": "add", "path": "emails[type eq \"work\"]", "value": { "display": null } }""")]
    public async Task Patch_null_sub_attribute_in_value_path_value_clears_only_that_sub_attribute(string operationJson)
    {
        var id = await CreateUserWithEmailsAsync("ann",
            new { value = "a@example.com", type = "work", display = "d" },
            new { value = "b@example.com", type = "work", display = "e" },
            new { value = "c@example.com", type = "home", display = "f" });

        var patchResponse = await PatchUserAsync(id, operationJson);

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        var stored = await getResponse.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        stored.ShouldNotBeNull().Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "a@example.com", Type = "work" },
            new ScimEmail { Value = "b@example.com", Type = "work" },
            new ScimEmail { Value = "c@example.com", Type = "home", Display = "f" }
        });
    }

    [Fact]
    public async Task Patch_null_for_every_sub_attribute_in_value_path_value_removes_the_entry()
    {
        var id = await CreateUserWithEmailsAsync("ann",
            new { value = "a@example.com", type = "work" },
            new { value = "b@example.com", type = "home" });

        var patchResponse = await PatchUserAsync(id,
            """{ "op": "replace", "path": "emails[type eq \"work\"]", "value": { "value": null, "type": null } }""");

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        var stored = await getResponse.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        stored.ShouldNotBeNull().Emails.ShouldBeEquivalentTo(new[] { new ScimEmail { Value = "b@example.com", Type = "home" } });
    }

    [Fact]
    public async Task Patch_null_for_every_sub_attribute_in_complex_value_clears_the_attribute()
    {
        var id = await CreateUserWithNameAsync("ann", "Ann", "Lee");

        var patchResponse = await PatchUserAsync(id,
            """{ "op": "replace", "value": { "name": { "givenName": null, "familyName": null } } }""");

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetUserNameAsync(id)).ShouldBeNull();
    }

    // RFC 7644 section 3.5.2.3: a replace on a multi-valued attribute without a filter replaces all its values.
    [Theory]
    [InlineData("""{ "op": "replace", "path": "emails", "value": [ { "value": "new@example.com", "type": "home" } ] }""")]
    [InlineData("""{ "op": "replace", "value": { "emails": [ { "value": "new@example.com", "type": "home" } ] } }""")]
    public async Task Patch_replace_on_multi_valued_attribute_without_filter_replaces_all_values(string operationJson)
    {
        var id = await CreateUserWithEmailsAsync("ann",
            new { value = "work@example.com", type = "work", primary = true },
            new { value = "other@example.com", type = "other" });

        var patchResponse = await PatchUserAsync(id, operationJson);

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        var stored = await getResponse.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        stored.ShouldNotBeNull().Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "new@example.com", Type = "home" }
        });
    }

    [Theory]
    [InlineData("""{ "op": "replace", "path": "badge", "value": { "label": "new" } }""")]
    [InlineData("""{ "op": "replace", "value": { "badge": { "label": "new" } } }""")]
    public async Task Patch_on_complex_attribute_keeps_typed_and_nested_sub_attributes_it_does_not_name(string operationJson)
    {
        await Fixture.InitializeAsync();
        var detailsType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("count")] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
        });
        var badgeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("level")] = ComplexAttributeProperty.Of(ScalarDataType.Integer),
            [AttributeCode.Create("on")] = ComplexAttributeProperty.Of(ScalarDataType.Date),
            [AttributeCode.Create("details")] = ComplexAttributeProperty.Of(detailsType)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("badge", badgeType, "Badge");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("ann",
            new { badge = new { label = "old", level = 3, on = "2026-01-02", details = new { count = 7 } } });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with a badge is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);

        var patchResponse = await PatchUserAsync(id, operationJson);

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var stored = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        var badge = stored.RootElement.GetProperty("badge");
        badge.GetProperty("label").GetString().ShouldBe("new");
        badge.GetProperty("level").GetInt32().ShouldBe(3);
        badge.GetProperty("on").GetString().ShouldBe("2026-01-02");
        badge.GetProperty("details").GetProperty("count").GetInt32().ShouldBe(7);
    }

    [Fact]
    public async Task Patch_replace_of_nested_complex_sub_attribute_in_complex_value_returns_200()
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
        await Fixture.RegisterComplexAttributeDefinitionAsync("badge", badgeType, "Badge");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("ann", new { badge = new { label = "old" } });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with a badge is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);

        var patchResponse = await PatchUserAsync(id,
            """{ "op": "replace", "path": "badge", "value": { "details": { "count": 9 } } }""");

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var stored = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        var badge = stored.RootElement.GetProperty("badge");
        badge.GetProperty("label").GetString().ShouldBe("old");
        badge.GetProperty("details").GetProperty("count").GetInt32().ShouldBe(9);
    }

    private async Task<string> CreateUserWithNameAsync(string userName, string givenName, string familyName)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(userName, new { name = new { givenName, familyName } });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with a name is a precondition");
        return ScimHttpClient.GetUserId(createBody);
    }

    private async Task<HttpResponseMessage> PatchUserAsync(string id, params string[] operationsJson)
    {
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = operationsJson.Select(operation => JsonDocument.Parse(operation).RootElement).ToArray()
        };
        return await Fixture.Client.PatchAsync($"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));
    }

    private async Task<ScimName?> GetUserNameAsync(string id)
    {
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var stored = await getResponse.Content.ReadFromJsonAsync<ScimUserWithName>();
        return stored.ShouldNotBeNull().Name;
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("\"true\"", true)]
    [InlineData("\"false\"", false)]
    public async Task Patch_dot_notation_boolean_subattribute_accepts_string_encoded_value(string valueJson, bool expected)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync(
            "profile",
            new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [AttributeCode.Create("verified")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
            }),
            "Profile");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("judy");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = "profile.verified", value = JsonDocument.Parse(valueJson).RootElement }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK, await patchResponse.Content.ReadAsStringAsync());
        using var body = await JsonDocument.ParseAsync(await patchResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("profile").GetProperty("verified").GetBoolean().ShouldBe(expected);
    }

    [Fact]
    public async Task Patch_dot_notation_boolean_subattribute_rejects_non_boolean_string_value()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync(
            "profile",
            new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [AttributeCode.Create("verified")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
            }),
            "Profile");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("kevin");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = "profile.verified", value = "maybe" }
            }
        };
        var patchResponse = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        patchResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await patchResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Theory]
    [InlineData("add", "groups", false)]
    [InlineData("replace", "Groups", false)]
    [InlineData("remove", "groups", false)]
    [InlineData("replace", "groups[value eq \"g1\"]", false)]
    [InlineData("remove", "groups[value eq \"g1\"]", false)]
    [InlineData("replace", "groups.value", false)]
    [InlineData("remove", "groups.value", false)]
    [InlineData("add", null, false)]
    [InlineData("replace", null, false)]
    [InlineData("add", "groups", true)]
    [InlineData("replace", "groups", true)]
    public async Task Patch_groups_returns_400_mutability(string op, string? path, bool explicitNullValue)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("groups", ScalarDataType.String, "Deployer groups");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("groups-patch");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var operation = new Dictionary<string, object?> { ["op"] = op };
        if (path is not null)
        {
            operation["path"] = path;
            operation["value"] = explicitNullValue ? null : new[] { new { value = "g1" } };
        }
        else
        {
            operation["value"] = new { groups = new[] { new { value = "g1" } } };
        }

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { operation }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");
    }

    [Theory]
    [InlineData("id")]
    [InlineData("schemas")]
    [InlineData("meta")]
    [InlineData("meta.lastModified")]
    [InlineData("Meta")]
    [InlineData("meta[x eq \"y\"]")]
    public async Task Patch_remove_of_read_only_common_attribute_returns_400_mutability(string path)
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("remove-read-only");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "remove", path } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");

        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        ScimHttpClient.GetETag(getResponse).ShouldBe(ScimHttpClient.GetETag(createResponse));
        using var getBody = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        ScimHttpClient.GetUserId(getBody).ShouldBe(id);
    }

    [Fact]
    public async Task Patch_add_with_value_path_creates_entry_when_none_matches()
    {
        var id = await CreateUserWithEmailsAsync("frank", new { value = "frank@home.example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "add", path = "emails[type eq \"work\"].value", value = "frank@work.example.com" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "an add with a single eq filter creates the entry the filter describes");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[]
            {
                new ScimEmail { Value = "frank@home.example.com", Type = "home" },
                new ScimEmail { Value = "frank@work.example.com", Type = "work" }
            },
            "the home email stays and a work email is added");
    }

    [Fact]
    public async Task Patch_add_with_non_eq_value_path_and_no_match_returns_400_noTarget()
    {
        var id = await CreateUserWithEmailsAsync("grace", new { value = "grace@home.example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "add", path = "emails[type co \"wor\"].value", value = "grace@work.example.com" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "a filter other than a single eq cannot describe a new entry");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("noTarget", "no entry matches and none can be created");
    }

    [Fact]
    public async Task Patch_replace_with_value_path_creates_entry_when_attribute_has_no_value()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("heidi");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the user without emails is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "emails[type eq \"work\"].value", value = "heidi@work.example.com" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a replace on an attribute without a value behaves as an add");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[] { new ScimEmail { Value = "heidi@work.example.com", Type = "work" } },
            "the first work email is created");
    }

    [Fact]
    public async Task Patch_replace_with_value_path_and_no_match_returns_400_noTarget()
    {
        var id = await CreateUserWithEmailsAsync("ivan", new { value = "ivan@home.example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "emails[type eq \"work\"].value", value = "ivan@work.example.com" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "a replace needs an entry to replace when the list has entries");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("noTarget", "no entry matches the filter");
    }

    [Fact]
    public async Task Patch_add_with_value_path_merges_value_object_into_matching_entry()
    {
        var id = await CreateUserWithEmailsAsync("judy", new { value = "judy@home.example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "add", path = "emails[type eq \"home\"]", value = new { value = "judy@new.example.com", primary = true } } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "an add with a value object is accepted");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[] { new ScimEmail { Value = "judy@new.example.com", Type = "home", Primary = true } },
            "the value object is merged into the entry, so its type stays");
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"emails[type eq \"work\"]","value":{"type":"home"}}""", "home", null, "A")]
    [InlineData("""{"op":"replace","path":"emails[type eq \"work\"]","value":{"type":"home","display":"x"}}""", "home", "x", "A")]
    [InlineData("""{"op":"add","path":"emails[type eq \"work\"]","value":{"type":"home"}}""", "home", null, "A")]
    [InlineData("""{"op":"replace","path":"name","value":{"givenName":"B"}}""", "work", null, "B")]
    [InlineData("""{"op":"replace","value":{"name":{"givenName":"B"}}}""", "work", null, "B")]
    public async Task Patch_with_a_complex_value_keeps_the_sub_attributes_the_request_leaves_out(
        string operationJson, string expectedEmailType, string? expectedEmailDisplay, string expectedGivenName)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("karl", new
        {
            emails = new[] { new { value = "a@example.com", type = "work" } },
            name = new { givenName = "A", familyName = "F" }
        });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { JsonSerializer.Deserialize<JsonElement>(operationJson) }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{ScimHttpClient.GetUserId(createBody)}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync();
        JsonSerializer.Deserialize<ScimUserWithEmails>(body)!.Emails.ShouldBeEquivalentTo(
            new[] { new ScimEmail { Value = "a@example.com", Type = expectedEmailType, Display = expectedEmailDisplay } });
        JsonSerializer.Deserialize<ScimUserWithName>(body)!.Name.ShouldBeEquivalentTo(
            new ScimName { GivenName = expectedGivenName, FamilyName = "F" });
    }

    [Fact]
    public async Task Patch_remove_with_value_path_removes_only_matching_entries()
    {
        var id = await CreateUserWithEmailsAsync("laura",
            new { value = "laura@work.example.com", type = "work" },
            new { value = "laura@home.example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "remove", path = "emails[type eq \"home\"]" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a remove with a value path is accepted");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[] { new ScimEmail { Value = "laura@work.example.com", Type = "work" } },
            "only the home email is removed");
    }

    [Fact]
    public async Task Patch_remove_with_value_path_removes_attribute_when_list_becomes_empty()
    {
        var id = await CreateUserWithEmailsAsync("mike", new { value = "mike@work.example.com", type = "work" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "remove", path = "emails[type eq \"work\"]" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "removing the last entry is accepted");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeNull("a list left empty is no longer assigned");
    }

    [Fact]
    public async Task Patch_remove_sub_attribute_with_value_path_changes_only_matching_entries()
    {
        var id = await CreateUserWithEmailsAsync("nina",
            new { value = "nina@work.example.com", type = "work" },
            new { value = "nina@home.example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "remove", path = "emails[type eq \"home\"].type" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "removing a sub-attribute through a value path is accepted");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[]
            {
                new ScimEmail { Value = "nina@work.example.com", Type = "work" },
                new ScimEmail { Value = "nina@home.example.com" }
            },
            "the type is removed from the home entry only");
    }

    [Fact]
    public async Task Patch_remove_with_value_path_and_no_match_succeeds_without_change()
    {
        var id = await CreateUserWithEmailsAsync("oscar", new { value = "oscar@home.example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "remove", path = "emails[type eq \"work\"]" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a remove that selects nothing is not an error (RFC 7644 3.5.2.2)");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[] { new ScimEmail { Value = "oscar@home.example.com", Type = "home" } },
            "the entries stay as they were");
    }

    [Theory]
    [InlineData("display eq null", "abel@work.example.com", "work", "W")]
    [InlineData("display ne null", "abel@home.example.com", "home", null)]
    public async Task Patch_remove_with_value_path_null_filter_removes_expected_entries(string filter, string expectedValue, string expectedType, string? expectedDisplay)
    {
        var id = await CreateUserWithEmailsAsync("abel",
            new { value = "abel@work.example.com", type = "work", display = "W" },
            new { value = "abel@home.example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "remove", path = $"emails[{filter}]" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, $"removing with the filter '{filter}' is accepted");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[] { new ScimEmail { Value = expectedValue, Type = expectedType, Display = expectedDisplay } },
            $"the filter '{filter}' treats null as an absent value, as a search does");
    }
    [Fact]
    public async Task Patch_remove_with_value_path_that_empties_a_required_attribute_returns_400_mutability()
    {
        await Fixture.InitializeAsync();
        var badgeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("badges", new ListAttributeType(badgeType), "Badges", isRequired: true);
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("xena", new { badges = new[] { new { label = "gold" } } });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with a required badge is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "remove", path = "badges[label eq \"gold\"]" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "removing the only entry of a required attribute is a client error");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability", "RFC 7644 3.5.2.2 refuses the removal of a required attribute with mutability");
        using var stored = await JsonDocument.ParseAsync(await Fixture.Client.GetStreamAsync($"{ScimHttpClient.UsersRoute}/{id}"));
        stored.RootElement.GetProperty("badges").GetArrayLength().ShouldBe(1, "a refused operation changes nothing");
    }

    [Fact]
    public async Task Patch_remove_of_the_last_sub_attribute_with_value_path_removes_the_entry()
    {
        var id = await CreateUserWithEmailsAsync("zoe",
            new { value = "x@example.com" },
            new { value = "y@example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "remove", path = "emails[value eq \"x@example.com\"].value" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var stored = await Fixture.Client.GetFromJsonAsync<ScimUserWithEmails>($"{ScimHttpClient.UsersRoute}/{id}");
        _ = stored.ShouldNotBeNull();
        stored.Emails.ShouldBeEquivalentTo(
            new[] { new ScimEmail { Value = "y@example.com", Type = "home" } },
            "an entry left without sub-attributes is dropped rather than stored as {}");
    }

    [Fact]
    public async Task Patch_with_value_path_keeps_the_schema_name_of_the_attribute()
    {
        var id = await CreateUserWithEmailsAsync("yara", new { value = "yara@work.example.com", type = "work" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "Emails[type eq \"work\"].value", value = "yara.smith@work.example.com" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "attribute names in a path are case-insensitive");
        using var stored = await JsonDocument.ParseAsync(await Fixture.Client.GetStreamAsync($"{ScimHttpClient.UsersRoute}/{id}"));
        stored.RootElement.TryGetProperty("Emails", out _).ShouldBeFalse("the client's casing is not stored");
        stored.RootElement.GetProperty("emails")[0].GetProperty("value").GetString().ShouldBe("yara.smith@work.example.com");
    }

    [Theory]
    [InlineData("replace", "emails[type eq \"home\"].primary", "true")]
    [InlineData("add", "emails[type eq \"home\"]", "{\"primary\":true}")]
    public async Task Patch_setting_primary_with_value_path_clears_primary_on_other_entries(string op, string path, string valueJson)
    {
        var id = await CreateUserWithEmailsAsync("tina",
            new { value = "tina@work.example.com", type = "work", primary = true },
            new { value = "tina@home.example.com", type = "home" },
            new { value = "tina@other.example.com", type = "other" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op, path, value = JsonSerializer.Deserialize<JsonElement>(valueJson) } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, $"setting primary with '{op} {path}' is accepted");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[]
            {
                new ScimEmail { Value = "tina@work.example.com", Type = "work", Primary = false },
                new ScimEmail { Value = "tina@home.example.com", Type = "home", Primary = true },
                new ScimEmail { Value = "tina@other.example.com", Type = "other" }
            },
            "only one entry is primary and an entry that never had primary gets no primary value");
    }
    [Fact]
    public async Task Patch_adding_primary_entry_with_value_path_clears_primary_on_other_entries()
    {
        var id = await CreateUserWithEmailsAsync("uma",
            new { value = "uma@work.example.com", type = "work", primary = true });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "add", path = "emails[type eq \"other\"].primary", value = true } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "adding primary to a path that selects no entry creates the entry");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[]
            {
                new ScimEmail { Value = "uma@work.example.com", Type = "work", Primary = false },
                new ScimEmail { Type = "other", Primary = true }
            },
            "the created entry is the only primary entry");
    }

    [Theory]
    [InlineData("replace", "emails[type eq \"home\"].primary", "true")]
    [InlineData("add", "emails[type eq \"home\"]", "{\"primary\":true}")]
    public async Task Patch_setting_primary_on_several_entries_with_value_path_returns_400_invalidValue(string op, string path, string valueJson)
    {
        var id = await CreateUserWithEmailsAsync("vera",
            new { value = "vera@work.example.com", type = "work", primary = true },
            new { value = "vera@home.example.com", type = "home" },
            new { value = "vera@cabin.example.com", type = "home" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op, path, value = JsonSerializer.Deserialize<JsonElement>(valueJson) } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"'{op} {path}' would make two entries primary");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        var stored = await Fixture.Client.GetFromJsonAsync<ScimUserWithEmails>($"{ScimHttpClient.UsersRoute}/{id}");
        _ = stored.ShouldNotBeNull();
        stored.Emails.ShouldBeEquivalentTo(
            new[]
            {
                new ScimEmail { Value = "vera@work.example.com", Type = "work", Primary = true },
                new ScimEmail { Value = "vera@home.example.com", Type = "home" },
                new ScimEmail { Value = "vera@cabin.example.com", Type = "home" }
            },
            "a refused operation changes nothing");
    }

    [Fact]
    public async Task Patch_with_value_path_that_does_not_set_primary_keeps_primary_on_other_entries()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var subjectId = await Fixture.StoreProfileDirectlyAsync(
            new AttributeValueDso.V1("username", "wanda"),
            new AttributeValueDso.V1(
                "emails",
                JsonSerializer.Deserialize<JsonElement>(
                    """
                    [
                      { "value": "wanda@work.example.com", "type": "work", "primary": true },
                      { "value": "wanda@home.example.com", "type": "home", "primary": true }
                    ]
                    """)));
        var id = subjectId.Value;
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "emails[type eq \"work\"].value", value = "wanda.smith@work.example.com" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "changing the work email's value is accepted");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[]
            {
                new ScimEmail { Value = "wanda.smith@work.example.com", Type = "work", Primary = true },
                new ScimEmail { Value = "wanda@home.example.com", Type = "home", Primary = true }
            },
            "an operation that does not set primary leaves primary on the entries it did not select");
    }

    [Theory]
    [InlineData("label eq \"ALPHA\"", "Changed,Beta,gamma")]
    [InlineData("label ne \"alpha\"", "Alpha,Changed,Changed")]
    [InlineData("label co \"ET\"", "Alpha,Changed,gamma")]
    [InlineData("label sw \"GA\"", "Alpha,Beta,Changed")]
    [InlineData("label ew \"HA\"", "Changed,Beta,gamma")]
    [InlineData("points gt 5", "Alpha,Beta,Changed")]
    [InlineData("points ge 5", "Alpha,Changed,Changed")]
    [InlineData("points gt 4.5", "Alpha,Changed,Changed")]
    [InlineData("points lt 5", "Changed,Beta,gamma")]
    [InlineData("points le 5", "Changed,Changed,gamma")]
    [InlineData("passed pr", "Changed,Changed,gamma")]
    [InlineData("passed eq false", "Alpha,Changed,gamma")]
    [InlineData("points gt 1 and passed pr", "Alpha,Changed,gamma")]
    [InlineData("points lt 2 or points gt 8", "Changed,Beta,Changed")]
    [InlineData("not (points eq 5)", "Changed,Beta,Changed")]
    [InlineData("label ne 5", "Changed,Changed,Changed")]
    public async Task Patch_replace_with_value_path_filter_selects_expected_entries(string filter, string expectedLabels)
    {
        var id = await CreateUserWithScoresAsync("peggy",
            new { label = "Alpha", points = 1, passed = true },
            new { label = "Beta", points = 5, passed = false },
            new { label = "gamma", points = 9 });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = $"scores[{filter}].label", value = "Changed" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, $"the filter '{filter}' is accepted");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var labels = body.RootElement.GetProperty("scores").EnumerateArray().Select(score => score.GetProperty("label").GetString());
        string.Join(",", labels).ShouldBe(expectedLabels, $"the filter '{filter}' selects exactly the entries it describes");
    }

    [Theory]
    [InlineData("emails[nope eq \"work\"].value")]
    [InlineData("emails[type[value eq \"work\"]].value")]
    public async Task Patch_with_value_filter_on_unknown_sub_attribute_returns_400_invalidFilter(string path)
    {
        var id = await CreateUserWithEmailsAsync("quinn", new { value = "quinn@work.example.com", type = "work" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path, value = "x" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"the filter in '{path}' names no value of the entries");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter", "a filter that does not compare values of the entries is an invalid filter");
    }

    [Fact]
    public async Task Patch_with_out_of_range_number_in_value_filter_returns_400_invalidFilter()
    {
        const string NumberBeyondDecimalRange = "100000000000000000000000000000.5";
        var id = await CreateUserWithScoresAsync("rita", new { label = "Alpha", points = 1 });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = $"scores[points gt {NumberBeyondDecimalRange}].label", value = "Changed" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "a number beyond the range of a decimal is a bad request, not a server error");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter", "a number the filter can't compare makes the filter invalid");
    }

    [Theory]
    [InlineData("gt")]
    [InlineData("ge")]
    [InlineData("lt")]
    [InlineData("le")]
    public async Task Patch_with_ordering_operator_on_boolean_in_value_filter_returns_400_invalidFilter(string filterOperator)
    {
        var id = await CreateUserWithScoresAsync("walt", new { label = "Alpha", points = 1, passed = true });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = $"scores[passed {filterOperator} false].label", value = "Changed" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"'{filterOperator}' does not apply to a Boolean (RFC 7644 Table 3)");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter", "an ordering operator on a Boolean makes the filter invalid");
        var storedUser = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var storedBody = await JsonDocument.ParseAsync(await storedUser.Content.ReadAsStreamAsync());
        var labels = storedBody.RootElement.GetProperty("scores").EnumerateArray().Select(score => score.GetProperty("label").GetString());
        string.Join(",", labels).ShouldBe("Alpha", "the refused request changes no entry");
    }
    [Fact]
    public async Task Patch_replace_with_present_filter_on_empty_string_skips_that_entry()
    {
        var id = await CreateUserWithEmailsAsync("xena",
            new { value = "xena@empty.example.com", type = "work", display = "" },
            new { value = "xena@named.example.com", type = "home", display = "Work" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "emails[display pr].value", value = "changed@example.com" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "the filter is accepted");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(
            new[]
            {
                new ScimEmail { Value = "xena@empty.example.com", Type = "work", Display = "" },
                new ScimEmail { Value = "changed@example.com", Type = "home", Display = "Work" }
            },
            "pr selects only the entry whose display has a non-empty value");
    }
    [Fact]
    public async Task Patch_with_decimal_max_value_in_value_filter_returns_400_invalidFilter()
    {
        const string DecimalMaxValue = "79228162514264337593543950335.0";
        var id = await CreateUserWithScoresAsync("yuri", new { label = "Alpha", points = 1 });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = $"scores[points gt {DecimalMaxValue}].label", value = "Changed" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "the largest decimal as a filter number is a bad request, not a server error");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter", "a number the filter can't compare makes the filter invalid");
    }
    [Fact]
    public async Task Patch_with_value_filter_over_condition_limit_returns_400_invalidFilter()
    {
        var id = await CreateUserWithEmailsAsync("sam", new { value = "sam@work.example.com", type = "work" });
        var filterOfThirtyOneConditions = string.Join(" or ", Enumerable.Repeat("type eq \"work\"", 31));
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = $"emails[{filterOfThirtyOneConditions}].value", value = "x" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "a filter with more conditions than the filter parser allows is refused");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter", "the condition limit belongs to the filter");
    }

    [Fact]
    public async Task Patch_with_value_filter_at_length_limit_returns_200()
    {
        const int MaxValueFilterLength = 16_384;
        const string FilterStart = "type eq \"work\" or type eq \"";
        const string FilterEnd = "\"";
        var id = await CreateUserWithEmailsAsync("ursula", new { value = "ursula@work.example.com", type = "work" });
        var filterAtLengthLimit = FilterStart + new string('w', MaxValueFilterLength - FilterStart.Length - FilterEnd.Length) + FilterEnd;
        filterAtLengthLimit.Length.ShouldBe(MaxValueFilterLength, "a filter exactly at the limit is a precondition");
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = $"emails[{filterAtLengthLimit}].value", value = "ursula.smith@work.example.com" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a filter exactly as long as the limit is accepted");
        var user = await response.Content.ReadFromJsonAsync<ScimUserWithEmails>();
        user.ShouldNotBeNull().Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "ursula.smith@work.example.com", Type = "work" }
        });
    }

    [Fact]
    public async Task Patch_with_value_filter_over_length_limit_returns_400_invalidFilter()
    {
        const int MaxValueFilterLength = 16_384;
        const string FilterStart = "type eq \"work\" or type eq \"";
        const string FilterEnd = "\"";
        var id = await CreateUserWithEmailsAsync("tess", new { value = "tess@work.example.com", type = "work" });
        var filterOverLengthLimit = FilterStart + new string('w', MaxValueFilterLength + 1 - FilterStart.Length - FilterEnd.Length) + FilterEnd;
        filterOverLengthLimit.Length.ShouldBe(MaxValueFilterLength + 1, "a filter one character over the limit is a precondition");
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = $"emails[{filterOverLengthLimit}].value", value = "tess.smith@work.example.com" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "a valid filter longer than the length limit is refused before it is parsed");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter", "the length limit belongs to the filter");
    }

    [Fact]
    public async Task Patch_replace_with_value_path_with_wrong_value_type_returns_400_invalidValue()
    {
        var id = await CreateUserWithEmailsAsync("vera", new { value = "vera@work.example.com", type = "work" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "emails[type eq \"work\"].value", value = 5 } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "a number is not a valid email value");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue", "the value does not fit the sub-attribute");
    }

    [Fact]
    public async Task Patch_replace_with_value_path_on_a_list_with_integer_and_date_sub_attributes_changes_only_the_selected_entry()
    {
        var id = await CreateUserWithEventsAsync("aaron",
            new { label = "A", count = 3, on = "2026-01-01", at = "2026-01-01T00:00:00Z" },
            new { label = "B", count = 7, on = "2026-06-01", at = "2026-06-01T00:00:00Z" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "events[label eq \"A\"].label", value = "A-changed" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a value path replace on a typed list is accepted");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var events = body.RootElement.GetProperty("events").EnumerateArray().ToList();
        events.Count.ShouldBe(2, "the replace does not add or remove entries");
        var entryA = events.Single(e => e.GetProperty("count").GetInt32() == 3);
        entryA.GetProperty("label").GetString().ShouldBe("A-changed", "the selected entry's label is replaced");
        entryA.GetProperty("on").GetString().ShouldBe("2026-01-01", "the selected entry's date sub-attribute is unchanged");
        entryA.GetProperty("at").GetString().ShouldBe("2026-01-01T00:00:00+00:00", "the selected entry's date-time sub-attribute is unchanged");
        var entryB = events.Single(e => e.GetProperty("count").GetInt32() == 7);
        entryB.GetProperty("label").GetString().ShouldBe("B", "the entry that did not match the filter is unchanged");
    }

    [Fact]
    public async Task Patch_replace_with_value_path_on_a_list_with_a_nested_integer_keeps_the_nested_value()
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
        await Fixture.RegisterComplexAttributeDefinitionAsync("milestones", new ListAttributeType(entryType), "Milestones");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("abel",
            new { milestones = new[] { new { label = "A", details = new { count = 3 } } } });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with a nested integer is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "milestones[label eq \"A\"].label", value = "A-changed" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a stored nested integer does not stop a change to another sub-attribute");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var entry = body.RootElement.GetProperty("milestones").EnumerateArray().Single();
        entry.GetProperty("label").GetString().ShouldBe("A-changed", "the selected entry's label is replaced");
        entry.GetProperty("details").GetProperty("count").GetInt32().ShouldBe(3, "the nested integer is kept");
    }

    [Theory]
    [InlineData("count eq 3", "A")]
    [InlineData("count gt 3", "B")]
    [InlineData("count le 4", "A")]
    [InlineData("on eq \"2026-01-01\"", "A")]
    [InlineData("on lt \"2026-06-01\"", "A")]
    [InlineData("at eq \"2026-01-01T00:00:00Z\"", "A")]
    [InlineData("at eq \"2026-01-01T01:00:00+01:00\"", "A")]
    [InlineData("at gt \"2026-06-01T00:00:00Z\"", "")]
    public async Task Patch_replace_with_value_path_filter_on_typed_sub_attribute_selects_expected_entries(string filter, string expectedLabels)
    {
        var id = await CreateUserWithEventsAsync("beatrice",
            new { label = "A", count = 3, on = "2026-01-01", at = "2026-01-01T00:00:00Z" },
            new { label = "B", count = 7, on = "2026-06-01", at = "2026-06-01T00:00:00Z" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = $"events[{filter}].label", value = "Changed" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        if (expectedLabels.Length == 0)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"the filter '{filter}' matches no entry");
            return;
        }

        response.StatusCode.ShouldBe(HttpStatusCode.OK, $"the filter '{filter}' is accepted");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var changedLabels = body.RootElement.GetProperty("events").EnumerateArray()
            .Where(e => e.GetProperty("label").GetString() == "Changed")
            .Select(e => e.GetProperty("count").GetInt32() == 3 ? "A" : "B");
        string.Join(",", changedLabels).ShouldBe(expectedLabels, $"the filter '{filter}' selects exactly the entries it describes");
    }

    [Fact]
    public async Task Patch_replace_integer_sub_attribute_with_value_path_saves_an_integer()
    {
        var id = await CreateUserWithEventsAsync("carla",
            new { label = "A", count = 3, on = "2026-01-01", at = "2026-01-01T00:00:00Z" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "events[label eq \"A\"].count", value = 5 } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "an integer sub-attribute value path replace is accepted");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var entry = body.RootElement.GetProperty("events").EnumerateArray().Single();
        entry.GetProperty("count").GetInt32().ShouldBe(5, "the saved value is an integer");
    }

    [Fact]
    public async Task Patch_replace_date_sub_attributes_with_value_path_saves_dates()
    {
        var id = await CreateUserWithEventsAsync("dana",
            new { label = "A", count = 3, on = "2026-01-01", at = "2026-01-01T00:00:00Z" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = "events[label eq \"A\"].on", value = "2026-02-02" },
                new { op = "replace", path = "events[label eq \"A\"].at", value = "2026-02-02T12:00:00Z" }
            }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "date and date-time sub-attribute value path replaces are accepted");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var entry = body.RootElement.GetProperty("events").EnumerateArray().Single();
        entry.GetProperty("on").GetString().ShouldBe("2026-02-02", "the saved date is in the expected format");
        entry.GetProperty("at").GetString().ShouldBe("2026-02-02T12:00:00+00:00", "the saved date-time is in the expected format");
    }

    [Fact]
    public async Task Patch_with_two_value_path_operations_on_a_typed_list_returns_200()
    {
        var id = await CreateUserWithEventsAsync("elena",
            new { label = "A", count = 3, on = "2026-01-01", at = "2026-01-01T00:00:00Z" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = "events[label eq \"A\"].count", value = (object)9 },
                new { op = "replace", path = "events[count eq 9].label", value = (object)"A-nine" }
            }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a second value path operation can filter on a value set by the first");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var entry = body.RootElement.GetProperty("events").EnumerateArray().Single();
        entry.GetProperty("count").GetInt32().ShouldBe(9, "the first operation's value is saved");
        entry.GetProperty("label").GetString().ShouldBe("A-nine", "the second operation's filter matched the value set by the first");
    }

    [Fact]
    public async Task Patch_replace_whole_list_with_integer_and_date_sub_attributes_returns_200()
    {
        var id = await CreateUserWithEventsAsync("fiona",
            new { label = "A", count = 3, on = "2026-01-01", at = "2026-01-01T00:00:00Z" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new
                {
                    op = "replace",
                    path = "events",
                    value = (object)new[]
                    {
                        new { label = "Z", count = 1, on = "2027-01-01", at = "2027-01-01T00:00:00Z" }
                    }
                }
            }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "replacing the whole typed list is accepted");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var entry = body.RootElement.GetProperty("events").EnumerateArray().Single();
        entry.GetProperty("label").GetString().ShouldBe("Z", "the whole-list replace is saved");
        entry.GetProperty("count").GetInt32().ShouldBe(1, "the whole-list replace saves the integer sub-attribute");
    }

    [Theory]
    [InlineData("add", "id", null)]
    [InlineData("replace", "id", "null")]
    [InlineData("add", "schemas", null)]
    [InlineData("replace", "schemas", "null")]
    [InlineData("add", "meta", "null")]
    [InlineData("replace", "meta", null)]
    [InlineData("replace", "meta.lastModified", "null")]
    [InlineData("add", "meta[x eq \"y\"]", null)]
    [InlineData("replace", "ID", "\"x\"")]
    [InlineData("replace", ScimHttpClient.UserSchemaUrn + ":id", "\"x\"")]
    [InlineData("replace", ScimHttpClient.UserSchemaUrn + ":schemas", "null")]
    [InlineData("replace", ScimHttpClient.UserSchemaUrn + ":meta.lastModified", "null")]
    public async Task Patch_add_or_replace_of_read_only_common_attribute_returns_400_mutability(string op, string path, string? valueJson)
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("add-read-only");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var operation = new Dictionary<string, object?> { ["op"] = op, ["path"] = path };
        if (valueJson is not null)
        {
            operation["value"] = JsonDocument.Parse(valueJson).RootElement;
        }

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { operation }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");

        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        ScimHttpClient.GetETag(getResponse).ShouldBe(ScimHttpClient.GetETag(createResponse));
    }

    [Theory]
    [InlineData("id")]
    [InlineData("meta.lastModified")]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:User:id")]
    public async Task Patch_without_path_with_read_only_common_attribute_key_returns_400_mutability(string key)
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("pathless-read-only");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", value = new Dictionary<string, object> { [key] = "x" } } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");

        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        ScimHttpClient.GetETag(getResponse).ShouldBe(ScimHttpClient.GetETag(createResponse));
    }

    [Fact]
    public async Task Patch_of_attribute_whose_name_starts_with_a_read_only_name_is_not_a_mutability_error()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("read-only-look-alike");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "metadata", value = "x" } }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidPath");
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private sealed record ScimUserWithName
    {
        [JsonPropertyName("name")]
        public ScimName? Name { get; init; }
    }

    private sealed record ScimUserWithEmails
    {
        [JsonPropertyName("emails")]
        public ScimEmail[]? Emails { get; init; }
    }

    private sealed record ScimName
    {
        [JsonPropertyName("givenName")]
        public string? GivenName { get; init; }

        [JsonPropertyName("familyName")]
        public string? FamilyName { get; init; }
    }

    [Fact]
    public async Task Patch_replace_userName_with_whitespace_returns_400()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("whitespace-patch");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = "userName", value = "   " }
            }
        };
        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("""{"op":"remove","path":" userName "}""")]
    [InlineData("""{"op":"add","path":" userName ","value":null}""")]
    [InlineData("""{"op":"replace","path":" groups","value":[{"value":"g1"}]}""")]
    [InlineData("""{"op":"remove","path":"groups "}""")]
    [InlineData("""{"op":"replace","path":" groups.value","value":"g1"}""")]
    [InlineData("""{"op":"remove","path":" meta"}""")]
    [InlineData("""{"op":"remove","path":"id "}""")]
    [InlineData("""{"op":"replace","path":" id","value":null}""")]
    [InlineData("""{"op":"replace","value":{" id":"x"}}""")]
    public async Task when_patching_a_user_with_an_attribute_name_surrounded_by_whitespace_expect_400_invalidPath_and_no_change(string operation)
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("padded-name-patch");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "creating the user is a precondition");
        var userId = ScimHttpClient.GetUserId(createBody);
        var patchBody = $$"""{"schemas":["{{ScimHttpClient.PatchOpSchemaUrn}}"],"Operations":[{{operation}}]}""";

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{userId}", new StringContent(patchBody, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "an attribute name with surrounding whitespace is not a SCIM attribute name");
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidPath",
            "a padded name is rejected as sent, not trimmed to the attribute it was padded from");
        using var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{userId}");
        ScimHttpClient.GetETag(getResponse).ShouldBe(ScimHttpClient.GetETag(createResponse), "a rejected PATCH leaves the user unchanged");
    }

    [Theory]
    [InlineData(ScalarDataType.Integer, 3, "3")]
    [InlineData(ScalarDataType.Date, "2026-01-01", "\"2026-01-01\"")]
    [InlineData(ScalarDataType.DateTime, "2026-01-01T00:00:00Z", "\"2026-01-01T00:00:00+00:00\"")]
    public async Task Patch_replace_label_of_a_complex_attribute_keeps_the_typed_sub_attribute(
        ScalarDataType dataType, object typedValue, string expectedJson)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync("item", ItemType(dataType), "Item");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "ivy", new { item = new { label = "a", typed = typedValue } });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with an item is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "item.label", value = "b" } }
        };

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "the stored typed sub-attribute does not block replacing another sub-attribute");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var item = body.RootElement.GetProperty("item");
        item.GetProperty("label").GetString().ShouldBe("b", "the label is replaced");
        item.GetProperty("typed").GetRawText().ShouldBe(expectedJson, "the typed sub-attribute is unchanged");
    }

    private static ComplexAttributeType ItemType(ScalarDataType typedDataType) =>
        new(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("typed")] = ComplexAttributeProperty.Of(typedDataType)
        });

    private sealed record ScimEmail
    {
        [JsonPropertyName("value")]
        public string? Value { get; init; }

        [JsonPropertyName("type")]
        public string? Type { get; init; }

        [JsonPropertyName("primary")]
        public bool? Primary { get; init; }

        [JsonPropertyName("display")]
        public string? Display { get; init; }
    }

    private async Task<string> CreateUserWithScoresAsync(string userName, params object[] scores)
    {
        await Fixture.InitializeAsync();
        var scoreType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("points")] = ComplexAttributeProperty.Of(ScalarDataType.Decimal),
            [AttributeCode.Create("passed")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("scores", new ListAttributeType(scoreType), "Scores");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(userName, new { scores });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with scores is a precondition");
        return ScimHttpClient.GetUserId(createBody);
    }

    private async Task<string> CreateUserWithEventsAsync(string userName, params object[] events)
    {
        await Fixture.InitializeAsync();
        var eventType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("count")] = ComplexAttributeProperty.Of(ScalarDataType.Integer),
            [AttributeCode.Create("on")] = ComplexAttributeProperty.Of(ScalarDataType.Date),
            [AttributeCode.Create("at")] = ComplexAttributeProperty.Of(ScalarDataType.DateTime)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("events", new ListAttributeType(eventType), "Events");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(userName, new { events });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with events is a precondition");
        return ScimHttpClient.GetUserId(createBody);
    }

    private async Task<string> CreateUserWithEmailsAsync(string userName, params object[] emails)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(userName, new { emails });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with emails is a precondition");
        return ScimHttpClient.GetUserId(createBody);
    }

    // Stores "contacts" directly (bypassing the normal write path's validation), so a test can start
    // from a stored entry with a shape POST/PUT would never produce, such as two keys for one
    // property or a casing/order difference from what the schema defines.
    private async Task<string> CreateUserWithStoredContactsAsync(params IReadOnlyDictionary<string, object>[] contacts)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync("contacts",
            new ListAttributeType(new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [AttributeCode.Create("type")] = ComplexAttributeProperty.Of(ScalarDataType.String),
                [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
            })), "Contacts");
        var subjectId = await Fixture.StoreProfileDirectlyAsync(
            new AttributeValueDso.V1("contacts", contacts.Cast<object>().ToList()));
        return subjectId.Value;
    }
}
