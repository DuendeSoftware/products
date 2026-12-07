// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Duende.IdentityServer.DataExtensions;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimCreateUserEndpointTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);

    public static TheoryData<string, string, string> UnindexableValues => new()
    {
        { "userName too long", "userName", new string('u', 501) },
        { "displayName empty", "displayName", "" },
        { "displayName contains null", "displayName", "a\0b" },
        { "displayName too long", "displayName", new string('d', 501) },
        { "externalId empty", "externalId", "" },
        { "externalId contains null", "externalId", "a\0b" },
        { "externalId too long", "externalId", new string('e', 501) },
        { "department too long", "department", new string('d', 501) },
        { "displayName exceeds UTF-16 limit", "displayName", string.Concat(Enumerable.Repeat("\U0001F600", 251)) }
    };

    [Theory]
    [MemberData(nameof(UnindexableValues))]
    public async Task Create_rejects_unindexable_queryable_strings(string scenario, string attribute, string value)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "External ID");
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var payload = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimHttpClient.UserSchemaUrn },
            ["userName"] = "alice",
            [attribute] = value
        };
        using var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, scenario);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        var detail = body.RootElement.GetProperty("detail").GetString().ShouldNotBeNull();
        detail.ShouldContain("at most 500 UTF-16 code units");
        detail.ShouldContain($"actual length: {value.Length}");
        detail.ShouldNotContain("(Parameter 'value')");
    }

    [Fact]
    public async Task Create_with_names_in_any_casing_stores_the_schema_spelling()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var payload = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimHttpClient.UserSchemaUrn },
            ["USERNAME"] = "alice",
            ["EXTERNALID"] = "ext-1",
            ["NAME"] = new { GIVENNAME = "Alice" }
        };

        using var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var stored = await Fixture.ReadStoredProfileAttributesAsync(UserSubjectId.Create(body.RootElement.GetProperty("id").GetString()!));
        stored.Keys.ShouldBe(["userName", "externalId", "name"], ignoreOrder: true);
        stored["name"].EnumerateObject().Select(p => p.Name).ShouldBe(["givenName"]);
    }

    [Fact]
    public async Task Create_accepts_queryable_strings_at_the_index_limit()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "External ID");
        var userName = new string('u', 500);
        var displayName = string.Concat(Enumerable.Repeat("\U0001F600", 250));
        var externalId = new string('e', 500);

        var (response, body) = await Fixture.Client.CreateUserAsync(userName, externalId, new { displayName });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        body.RootElement.GetProperty("userName").GetString().ShouldBe(userName);
        body.RootElement.GetProperty("displayName").GetString().ShouldBe(displayName);
        body.RootElement.GetProperty("externalId").GetString().ShouldBe(externalId);
    }

    [Fact]
    public async Task Create_rejects_unindexable_string_in_queryable_complex_list()
    {
        await Fixture.InitializeAsync();
        var contact = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("contacts", new ListAttributeType(contact), "Contacts");

        var (response, body) = await Fixture.Client.CreateUserAsync(
            "alice", new { contacts = new[] { new { value = new string('x', 501) } } });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        body.RootElement.GetProperty("detail").GetString().ShouldNotBeNull().ShouldContain("contacts.value");
    }

    [Fact]
    public async Task Create_normalizes_duplicate_complex_properties_to_the_last_value()
    {
        await Fixture.InitializeAsync();
        var contact = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("contact", contact, "Contact");
        var value = new Dictionary<string, object> { ["value"] = "first", [" VALUE "] = "last" };

        var (response, body) = await Fixture.Client.CreateUserAsync("alice", new { contact = value });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        body.RootElement.GetProperty("contact").GetProperty("value").GetString().ShouldBe("last");
    }

    [Fact]
    public async Task Create_user_returns_201_with_location_and_etag()
    {
        await Fixture.InitializeAsync();

        var (response, body) = await Fixture.Client.CreateUserAsync("alice");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var id = ScimHttpClient.GetUserId(body);
        id.ShouldNotBeNullOrEmpty();

        _ = response.Headers.Location.ShouldNotBeNull();
        ShouldlyExtensions.ShouldContain(response.Headers.Location!.ToString(), $"/scim/Users/{id}");

        var etag = ScimHttpClient.GetETag(response);
        etag.ShouldNotBeNullOrEmpty();
        etag.ShouldStartWith("W/\"");

        var schemas = body.RootElement.GetProperty("schemas").EnumerateArray()
            .Select(e => e.GetString()).ToList();
        schemas.ShouldContain(ScimHttpClient.UserSchemaUrn);

        body.RootElement.GetProperty("userName").GetString().ShouldBe("alice");

        var meta = body.RootElement.GetProperty("meta");
        meta.GetProperty("resourceType").GetString().ShouldBe("User");
        meta.GetProperty("location").GetString().ShouldNotBeNullOrEmpty();
        meta.GetProperty("version").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Create_user_with_externalId_returns_externalId_in_response()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "SCIM externalId");

        var (response, body) = await Fixture.Client.CreateUserAsync("bob", externalId: "ext-123");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        body.RootElement.GetProperty("externalId").GetString().ShouldBe("ext-123");
    }

    [Fact]
    public async Task Create_user_with_custom_attributes()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (response, body) = await Fixture.Client.CreateUserAsync(
            "charlie",
            new { department = "Engineering" });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        body.RootElement.GetProperty("department").GetString().ShouldBe("Engineering");
    }

    [Fact]
    public async Task Create_user_without_userName_returns_400_invalidValue()
    {
        await Fixture.InitializeAsync();

        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn } };
        var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task Create_user_with_empty_userName_returns_400()
    {
        await Fixture.InitializeAsync();

        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "" };
        var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Create_user_with_whitespace_userName_returns_400()
    {
        await Fixture.InitializeAsync();

        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "   " };
        var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Create_user_with_wrong_schema_returns_400_invalidSyntax()
    {
        await Fixture.InitializeAsync();

        var payload = new { schemas = new[] { "urn:wrong:schema" }, userName = "x" };
        var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidSyntax");
    }

    [Fact]
    public async Task Create_user_with_null_body_returns_400()
    {
        await Fixture.InitializeAsync();

        var content = new StringContent("", Encoding.UTF8, ScimHttpClient.ScimContentType);
        var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, content);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidSyntax");
    }

    [Fact]
    public async Task Create_user_with_duplicate_userName_returns_409_uniqueness()
    {
        await Fixture.InitializeAsync();

        var (first, _) = await Fixture.Client.CreateUserAsync("alice");
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        var (second, body) = await Fixture.Client.CreateUserAsync("alice");
        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("uniqueness");
    }

    [Fact]
    public async Task Create_user_with_different_casing_of_existing_user_name_returns_409_uniqueness()
    {
        await Fixture.InitializeAsync();

        var (first, _) = await Fixture.Client.CreateUserAsync("alice");
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        var (second, body) = await Fixture.Client.CreateUserAsync("Alice");
        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("uniqueness");
    }

    [Fact]
    public async Task Create_user_with_unknown_attribute_returns_400()
    {
        await Fixture.InitializeAsync();

        var payload = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimHttpClient.UserSchemaUrn },
            ["userName"] = "dave",
            ["unknownAttr"] = "someValue"
        };
        var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task Create_user_with_externalId_without_backing_definition_returns_400_invalidValue()
    {
        await Fixture.InitializeAsync();

        var (response, body) = await Fixture.Client.CreateUserAsync("bob", externalId: "ext-1");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task Create_user_response_content_type_is_scim_json()
    {
        await Fixture.InitializeAsync();

        var (response, _) = await Fixture.Client.CreateUserAsync("eve");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(ScimHttpClient.ScimContentType);
    }

    [Fact]
    public async Task Create_user_with_unsupported_content_type_returns_415()
    {
        await Fixture.InitializeAsync();

        var content = new StringContent("{\"userName\":\"frank\"}", Encoding.UTF8, "text/plain");
        var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, content);

        response.StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
    }

    [Fact]
    public async Task Create_user_with_name_complex_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (response, body) = await Fixture.Client.CreateUserAsync(
            "alice",
            new
            {
                name = new { givenName = "Alice", familyName = "Smith" }
            });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var user = body.RootElement.Deserialize<ScimUserWithName>();
        _ = user.ShouldNotBeNull();
        user.Name.ShouldBeEquivalentTo(new ScimName { GivenName = "Alice", FamilyName = "Smith" });
    }

    [Fact]
    public async Task Create_user_with_emails_list_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (response, body) = await Fixture.Client.CreateUserAsync(
            "bob",
            new
            {
                emails = new[]
                {
                    new { value = "bob@example.com", type = "work", primary = true }
                }
            });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var user = body.RootElement.Deserialize<ScimUserWithEmails>();
        _ = user.ShouldNotBeNull();
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "bob@example.com", Type = "work", Primary = true }
        });
    }

    [Fact]
    public async Task Create_user_with_a_null_sub_attribute_and_a_null_list_element_succeeds_and_leaves_them_absent()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var payload = new Dictionary<string, object?>
        {
            ["schemas"] = new[] { ScimHttpClient.UserSchemaUrn },
            ["userName"] = "dana",
            ["name"] = new Dictionary<string, object?> { ["givenName"] = "Dana", ["familyName"] = null },
            ["emails"] = new object?[]
            {
                new Dictionary<string, object?> { ["value"] = "dana@example.com", ["type"] = null },
                null
            }
        };

        using var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var name = body.RootElement.GetProperty("name");
        name.GetProperty("givenName").GetString().ShouldBe("Dana");
        name.TryGetProperty("familyName", out _).ShouldBeFalse();
        var emails = body.RootElement.GetProperty("emails").EnumerateArray().ToList();
        emails.ShouldHaveSingleItem();
        emails[0].GetProperty("value").GetString().ShouldBe("dana@example.com");
        emails[0].TryGetProperty("type", out _).ShouldBeFalse();

        var id = body.RootElement.GetProperty("id").GetString()!;
        using var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var getBody = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        getBody.RootElement.GetProperty("name").TryGetProperty("familyName", out _).ShouldBeFalse();
        getBody.RootElement.GetProperty("emails").EnumerateArray().ShouldHaveSingleItem()
            .TryGetProperty("type", out _).ShouldBeFalse();

        var stored = await Fixture.ReadStoredProfileAttributesAsync(UserSubjectId.Create(id));
        foreach (var (_, value) in stored)
        {
            AssertNoJsonNull(value);
        }
    }

    private static void AssertNoJsonNull(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
                throw new InvalidOperationException("A stored attribute value contained a JSON null.");
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    AssertNoJsonNull(property.Value);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    AssertNoJsonNull(item);
                }
                break;
        }
    }

    [Fact]
    public async Task Create_user_with_full_rfc7643_schema()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (response, body) = await Fixture.Client.CreateUserAsync(
            "charlie",
            new
            {
                name = new { givenName = "Charlie", familyName = "Brown" },
                emails = new[]
                {
                    new { value = "charlie@example.com", type = "work", primary = true }
                },
                phoneNumbers = new[]
                {
                    new { value = "+1-555-555-0100", type = "work" }
                },
                addresses = new[]
                {
                    new
                    {
                        streetAddress = "100 Universal City Plaza",
                        locality = "Hollywood",
                        region = "CA",
                        postalCode = "91608",
                        country = "USA"
                    }
                },
                displayName = "Charlie Brown",
                active = true
            });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var user = body.RootElement.Deserialize<ScimUserFull>();
        _ = user.ShouldNotBeNull();
        user.Name.ShouldBeEquivalentTo(new ScimName { GivenName = "Charlie", FamilyName = "Brown" });
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "charlie@example.com", Type = "work", Primary = true }
        });
        user.PhoneNumbers.ShouldBeEquivalentTo(new[]
        {
            new ScimPhoneNumber { Value = "+1-555-555-0100", Type = "work" }
        });
        user.Addresses.ShouldBeEquivalentTo(new[]
        {
            new ScimAddress
            {
                StreetAddress = "100 Universal City Plaza",
                Locality = "Hollywood",
                Region = "CA",
                PostalCode = "91608",
                Country = "USA"
            }
        });
        user.DisplayName.ShouldBe("Charlie Brown");
        user.Active.ShouldBe(true);
    }

    [Fact]
    public async Task Create_user_with_string_encoded_boolean_attributes()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (response, body) = await Fixture.Client.CreateUserAsync(
            "isabel",
            new
            {
                active = "true",
                emails = new[]
                {
                    new { value = "isabel@example.com", type = "work", primary = "true" }
                }
            });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var user = body.RootElement.Deserialize<ScimUserFull>();
        _ = user.ShouldNotBeNull();
        user.Active.ShouldBe(true);
        user.Emails.ShouldBeEquivalentTo(new[]
        {
            new ScimEmail { Value = "isabel@example.com", Type = "work", Primary = true }
        });
    }

    [Fact]
    public async Task Create_user_with_non_boolean_string_value_returns_400()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var payload = new
        {
            schemas = new[] { ScimHttpClient.UserSchemaUrn },
            userName = "isabel",
            active = "maybe"
        };
        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task Create_user_with_invalid_complex_subattribute_returns_400()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var payload = new
        {
            schemas = new[] { ScimHttpClient.UserSchemaUrn },
            userName = "dave",
            name = new { givenName = "Dave", bogusField = "bad" }
        };
        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task Create_user_with_wrong_type_for_complex_returns_400()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var payload = new
        {
            schemas = new[] { ScimHttpClient.UserSchemaUrn },
            userName = "eve",
            name = "not-an-object"
        };
        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Theory]
    [InlineData("groups", "[]")]
    [InlineData("groups", "[{\"value\":\"g1\",\"display\":\"Group 1\"}]")]
    [InlineData("Groups", "[]")]
    public async Task Create_user_ignores_read_only_groups_attribute(string name, string valueJson)
    {
        await Fixture.InitializeAsync();

        var payload = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimHttpClient.UserSchemaUrn },
            ["userName"] = "groups-create",
            [name] = JsonSerializer.Deserialize<JsonElement>(valueJson)
        };
        var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Theory]
    [InlineData("groups")]
    public async Task Create_user_ignores_groups_even_when_profile_schema_defines_it(string key)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("groups", ScalarDataType.String, "Deployer groups");

        var (response, body) = await Fixture.Client.CreateUserAsync(
            "groups-schema-create", new Dictionary<string, object> { [key] = "admins" });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        body.RootElement.TryGetProperty("groups", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("POST", " groups")]
    [InlineData("POST", "groups ")]
    [InlineData("POST", "\tgroups")]
    [InlineData("POST", " password")]
    [InlineData("PUT", " groups")]
    [InlineData("PUT", "groups ")]
    [InlineData("PUT", "\tgroups")]
    [InlineData("PUT", " password")]
    public async Task when_creating_or_replacing_a_user_with_an_attribute_name_surrounded_by_whitespace_expect_400_invalidValue(string method, string key)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("groups", ScalarDataType.String, "Deployer groups");
        await Fixture.RegisterAttributeDefinitionAsync("password", ScalarDataType.String, "Profile attribute named like the SCIM password");
        var existingUserId = await Fixture.CreateUserAsync("padded-key-existing");
        var userBody = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimHttpClient.UserSchemaUrn },
            ["userName"] = "padded-key-user",
            [key] = "admins"
        };
        var usersEndpoint = method == "POST" ? ScimHttpClient.UsersRoute : $"{ScimHttpClient.UsersRoute}/{existingUserId}";
        using var request = new HttpRequestMessage(new HttpMethod(method), usersEndpoint) { Content = ScimHttpClient.ScimJsonContent(userBody) };

        using var response = await Fixture.Client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest,
            $"a {method} key with surrounding whitespace is not a SCIM attribute name, so it is neither ignored nor stored");
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue",
            "a padded key gets the same error as any other invalid attribute name");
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

    private sealed record ScimUserFull
    {
        [JsonPropertyName("name")]
        public ScimName? Name { get; init; }

        [JsonPropertyName("emails")]
        public ScimEmail[]? Emails { get; init; }

        [JsonPropertyName("phoneNumbers")]
        public ScimPhoneNumber[]? PhoneNumbers { get; init; }

        [JsonPropertyName("addresses")]
        public ScimAddress[]? Addresses { get; init; }

        [JsonPropertyName("displayName")]
        public string? DisplayName { get; init; }

        [JsonPropertyName("active")]
        public bool? Active { get; init; }
    }

    private sealed record ScimName
    {
        [JsonPropertyName("givenName")]
        public string? GivenName { get; init; }

        [JsonPropertyName("familyName")]
        public string? FamilyName { get; init; }
    }

    private sealed record ScimEmail
    {
        [JsonPropertyName("value")]
        public string? Value { get; init; }

        [JsonPropertyName("type")]
        public string? Type { get; init; }

        [JsonPropertyName("primary")]
        public bool? Primary { get; init; }
    }

    private sealed record ScimPhoneNumber
    {
        [JsonPropertyName("value")]
        public string? Value { get; init; }

        [JsonPropertyName("type")]
        public string? Type { get; init; }
    }

    private sealed record ScimAddress
    {
        [JsonPropertyName("streetAddress")]
        public string? StreetAddress { get; init; }

        [JsonPropertyName("locality")]
        public string? Locality { get; init; }

        [JsonPropertyName("region")]
        public string? Region { get; init; }

        [JsonPropertyName("postalCode")]
        public string? PostalCode { get; init; }

        [JsonPropertyName("country")]
        public string? Country { get; init; }
    }
}
