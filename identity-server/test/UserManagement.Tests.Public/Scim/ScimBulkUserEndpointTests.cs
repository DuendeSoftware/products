// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimBulkUserEndpointTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private static readonly string[] WrongSchema = ["urn:wrong:schema"];

    private readonly ScimFixture Fixture = new(output, serverFixture);

    [Fact]
    public async Task bulk_create_reports_unindexable_value_as_operation_error()
    {
        await Fixture.InitializeAsync();

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new { method = "POST", path = "/Users", bulkId = "bad", data = new { userName = new string('x', 501) } },
                new { method = "POST", path = "/Users", bulkId = "good", data = new { userName = "alice" } }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var operations = body.RootElement.GetProperty("Operations");
        operations[0].GetProperty("status").GetString().ShouldBe("400");
        operations[0].GetProperty("response").GetProperty("scimType").GetString().ShouldBe("invalidValue");
        operations[1].GetProperty("status").GetString().ShouldBe("201");
    }

    [Fact]
    public async Task bulk_create_user_returns_200_with_201_operation_status()
    {
        await Fixture.InitializeAsync();

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "POST",
                    path = "/Users",
                    bulkId = "user1",
                    data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "bulk-alice" }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var ops = body.RootElement.GetProperty("Operations");
        ops.GetArrayLength().ShouldBe(1);

        var op = ops[0];
        op.GetProperty("status").GetString().ShouldBe("201");
        op.GetProperty("bulkId").GetString().ShouldBe("user1");
        ShouldlyExtensions.ShouldContain(op.GetProperty("location").GetString()!, "/scim/Users/");
        op.GetProperty("method").GetString().ShouldBe("POST");
    }

    [Fact]
    public async Task bulk_create_user_location_points_to_real_resource()
    {
        await Fixture.InitializeAsync();

        var (_, bulkBody) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "POST",
                    path = "/Users",
                    bulkId = "u1",
                    data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "bulk-bob" }
                }
            }
        });

        var location = bulkBody.RootElement.GetProperty("Operations")[0]
            .GetProperty("location").GetString()!;

        var getResponse = await Fixture.Client.GetAsync(location.Replace(Fixture.Client.BaseAddress!.ToString(), "/"));
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task bulk_create_multiple_users_all_succeed()
    {
        await Fixture.InitializeAsync();

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new { method = "POST", path = "/Users", bulkId = "u1", data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "bulk-carol" } },
                new { method = "POST", path = "/Users", bulkId = "u2", data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "bulk-dave" } }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var ops = body.RootElement.GetProperty("Operations");
        ops.GetArrayLength().ShouldBe(2);
        ops[0].GetProperty("status").GetString().ShouldBe("201");
        ops[1].GetProperty("status").GetString().ShouldBe("201");
    }

    [Fact]
    public async Task bulk_replace_user_returns_200_operation_status()
    {
        await Fixture.InitializeAsync();

        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-eve");
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PUT",
                    path = $"/Users/{userId}",
                    data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "bulk-eve-updated" }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
    }

    [Fact]
    public async Task bulk_patch_user_returns_200_operation_status()
    {
        await Fixture.InitializeAsync();

        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-frank");
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Users/{userId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new[]
                        {
                            new { op = "replace", path = "userName", value = "bulk-frank-patched" }
                        }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
    }

    [Fact]
    public async Task bulk_patch_user_with_full_schema_path_returns_200_operation_status()
    {
        await Fixture.InitializeAsync();

        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-frank-urn");
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Users/{userId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new[]
                        {
                            new { op = "replace", path = ScimHttpClient.UserSchemaUrn + ":userName", value = "bulk-frank-urn-patched" }
                        }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a full-schema-URN path in a Bulk user PATCH behaves like the short attribute name");
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");

        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{userId}");
        using var getBody = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        getBody.RootElement.GetProperty("userName").GetString().ShouldBe("bulk-frank-urn-patched");
    }

    [Theory]
    [InlineData("""{ "op": "replace", "path": "name", "value": { "givenName": "X" } }""", "X")]
    [InlineData("""{ "op": "replace", "value": { "name": { "givenName": "X" } } }""", "X")]
    [InlineData("""{ "op": "add", "value": { "name": { "givenName": "X" } } }""", "X")]
    [InlineData("""{ "op": "replace", "value": { "name": { "givenName": null } } }""", null)]
    public async Task bulk_patch_user_on_complex_attribute_changes_only_the_named_sub_attributes(string operationJson, string? expectedGivenName)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-ann", new { name = new { givenName = "Ann", familyName = "Lee" } });
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Users/{userId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new[] { JsonDocument.Parse(operationJson).RootElement }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{userId}");
        using var stored = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        var name = stored.RootElement.GetProperty("name");
        name.GetProperty("familyName").GetString().ShouldBe("Lee", "a sub-attribute the operation doesn't name is left unchanged");
        (name.TryGetProperty("givenName", out var givenName) ? givenName.GetString() : null).ShouldBe(expectedGivenName);
    }

    [Theory]
    [InlineData("userName", "bulk-ivan")]
    [InlineData("department", "eng")]
    public async Task bulk_patch_user_removing_required_attribute_reports_400_mutability_and_keeps_it(string path, string expectedValue)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department", isUnique: false, isRequired: true);
        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-ivan", new { department = "eng" });
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Users/{userId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new[] { new { op = "remove", path } }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var operation = body.RootElement.GetProperty("Operations")[0];
        operation.GetProperty("status").GetString().ShouldBe("400");
        operation.GetProperty("response").GetProperty("scimType").GetString().ShouldBe("mutability");
        var storedUser = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{userId}");
        using var storedBody = await JsonDocument.ParseAsync(await storedUser.Content.ReadAsStreamAsync());
        storedBody.RootElement.GetProperty(path).GetString().ShouldBe(expectedValue);
    }

    [Fact]
    public async Task bulk_patch_user_setting_userName_to_null_reports_400_mutability_and_keeps_it()
    {
        await Fixture.InitializeAsync();
        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-judy");
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Users/{userId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new[] { new { op = "replace", value = new Dictionary<string, object?> { ["userName"] = null } } }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var operation = body.RootElement.GetProperty("Operations")[0];
        operation.GetProperty("status").GetString().ShouldBe("400");
        operation.GetProperty("response").GetProperty("scimType").GetString().ShouldBe("mutability");
        var storedUser = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{userId}");
        using var storedBody = await JsonDocument.ParseAsync(await storedUser.Content.ReadAsStreamAsync());
        storedBody.RootElement.GetProperty("userName").GetString().ShouldBe("bulk-judy");
    }
    [Fact]
    public async Task bulk_patch_user_with_value_path_changes_matching_entry()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-heidi", new
        {
            emails = new object[]
            {
                new { value = "heidi@work.example.com", type = "work" },
                new { value = "heidi@home.example.com", type = "home" }
            }
        });
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Users/{userId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new[]
                        {
                            new { op = "Replace", path = "emails[type eq \"work\"].value", value = "heidi.smith@work.example.com" }
                        }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "the bulk request is accepted");
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200", "Entra's value path operation succeeds inside a bulk request");
        var storedUser = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{userId}");
        using var storedBody = await JsonDocument.ParseAsync(await storedUser.Content.ReadAsStreamAsync());
        var storedEmails = storedBody.RootElement.GetProperty("emails").EnumerateArray()
            .Select(email => (Type: email.GetProperty("type").GetString(), Value: email.GetProperty("value").GetString()))
            .ToArray();
        storedEmails.ShouldBe(
            [("work", "heidi.smith@work.example.com"), ("home", "heidi@home.example.com")],
            "the bulk PATCH changed only the work email");
    }

    [Fact]
    public async Task bulk_patch_user_add_emails_keeps_existing_values()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-nina", new
        {
            emails = new object[]
            {
                new { value = "nina@work.example.com", type = "work" },
                new { value = "nina@home.example.com", type = "home" }
            }
        });
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Users/{userId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new object[]
                        {
                            new { op = "add", path = "emails", value = new[] { new { value = "nina@other.example.com", type = "other" } } }
                        }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "the bulk request is accepted");
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
        var storedUser = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{userId}");
        using var storedBody = await JsonDocument.ParseAsync(await storedUser.Content.ReadAsStreamAsync());
        var storedEmails = storedBody.RootElement.GetProperty("emails").EnumerateArray()
            .Select(email => (Type: email.GetProperty("type").GetString(), Value: email.GetProperty("value").GetString()))
            .ToArray();
        storedEmails.ShouldBe(
            [("work", "nina@work.example.com"), ("home", "nina@home.example.com"), ("other", "nina@other.example.com")],
            "the bulk PATCH added to, rather than replaced, the existing emails");
    }

    [Fact]
    public async Task bulk_patch_user_add_null_emails_leaves_emails_unchanged_and_applies_the_rest()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-oren", new
        {
            emails = new object[] { new { value = "oren@work.example.com", type = "work" } }
        });
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Users/{userId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new object[]
                        {
                            new { op = "add", path = "emails", value = (object?)null },
                            new { op = "replace", path = "displayName", value = "Oren O" }
                        }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "the bulk request is accepted");
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
        var storedUser = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{userId}");
        using var storedBody = await JsonDocument.ParseAsync(await storedUser.Content.ReadAsStreamAsync());
        storedBody.RootElement.GetProperty("displayName").GetString().ShouldBe("Oren O", "the other operation in the request still applied");
        var storedEmails = storedBody.RootElement.GetProperty("emails").EnumerateArray()
            .Select(email => (Type: email.GetProperty("type").GetString(), Value: email.GetProperty("value").GetString()))
            .ToArray();
        storedEmails.ShouldBe([("work", "oren@work.example.com")], "adding a null value left the existing email unchanged");
    }

    [Fact]
    public async Task bulk_patch_user_setting_externalId_to_null_clears_it_and_applies_the_rest()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "SCIM externalId");
        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-clear-ext", "original");
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Users/{userId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new Dictionary<string, object?>[]
                        {
                            new() { ["op"] = "replace", ["path"] = "externalId", ["value"] = null },
                            new() { ["op"] = "replace", ["path"] = "userName", ["value"] = "bulk-clear-ext-patched" }
                        }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
        var storedUser = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{userId}");
        using var storedBody = await JsonDocument.ParseAsync(await storedUser.Content.ReadAsStreamAsync());
        storedBody.RootElement.TryGetProperty("externalId", out _).ShouldBeFalse();
        storedBody.RootElement.GetProperty("userName").GetString().ShouldBe("bulk-clear-ext-patched");
    }

    [Fact]
    public async Task bulk_patch_user_setting_custom_attribute_to_null_clears_it()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");
        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-null-dept", new { department = "Sales" });
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Users/{userId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new Dictionary<string, object?>[]
                        {
                            new() { ["op"] = "replace", ["path"] = "department", ["value"] = null }
                        }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
        var storedUser = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{userId}");
        using var storedBody = await JsonDocument.ParseAsync(await storedUser.Content.ReadAsStreamAsync());
        storedBody.RootElement.TryGetProperty("department", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task bulk_delete_user_returns_204_operation_status()
    {
        await Fixture.InitializeAsync();

        var (_, createBody) = await Fixture.Client.CreateUserAsync("bulk-grace");
        var userId = ScimHttpClient.GetUserId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new { method = "DELETE", path = $"/Users/{userId}" }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("204");
    }

    [Fact]
    public async Task bulk_mixed_operations_all_succeed()
    {
        await Fixture.InitializeAsync();

        var (_, existingBody) = await Fixture.Client.CreateUserAsync("bulk-henry");
        var existingId = ScimHttpClient.GetUserId(existingBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new object[]
            {
                new { method = "POST", path = "/Users", bulkId = "new1", data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "bulk-iris" } },
                new { method = "PUT",  path = $"/Users/{existingId}", data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "bulk-henry-updated" } },
                new { method = "DELETE", path = $"/Users/{existingId}" }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var ops = body.RootElement.GetProperty("Operations");
        ops[0].GetProperty("status").GetString().ShouldBe("201");
        ops[1].GetProperty("status").GetString().ShouldBe("200");
        ops[2].GetProperty("status").GetString().ShouldBe("204");
    }

    [Fact]
    public async Task null_body_returns_400()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.PostAsync(ScimHttpClient.BulkRoute,
            ScimHttpClient.ScimJsonContent(new { }));

        // Minimal body with no Operations field — ASP.NET returns 400 for required binding failure
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task wrong_schema_returns_400()
    {
        await Fixture.InitializeAsync();

        var (response, _) = await Fixture.Client.BulkAsync(new
        {
            schemas = WrongSchema,
            Operations = new[]
            {
                new { method = "POST", path = "/Users", bulkId = "x", data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "x" } }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task response_content_type_is_scim_json()
    {
        await Fixture.InitializeAsync();

        var (response, _) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new { method = "POST", path = "/Users", bulkId = "u1", data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "bulk-ct-test" } }
            }
        });

        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/scim+json");
    }

    [Fact]
    public async Task bulk_response_includes_correct_schema_urn()
    {
        await Fixture.InitializeAsync();

        var (_, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new { method = "POST", path = "/Users", bulkId = "u1", data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "bulk-schema-test" } }
            }
        });

        body.RootElement.GetProperty("schemas").EnumerateArray()
            .Select(e => e.GetString())
            .ShouldContain(ScimHttpClient.BulkResponseSchemaUrn);
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
