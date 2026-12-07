// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim.Groups;

public sealed class ScimBulkGroupEndpointTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);

    [Fact]
    public async Task bulk_create_group_returns_201_operation_status()
    {
        await Fixture.InitializeAsync();

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    method = "POST",
                    path = "/Groups",
                    bulkId = "g1",
                    data = new { schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn }, displayName = "Bulk Group Alpha" }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var ops = body.RootElement.GetProperty("Operations");
        ops.GetArrayLength().ShouldBe(1);

        var op = ops[0];
        op.GetProperty("status").GetString().ShouldBe("201");
        op.GetProperty("bulkId").GetString().ShouldBe("g1");
        ShouldlyExtensions.ShouldContain(op.GetProperty("location").GetString()!, "/scim/Groups/");
        op.GetProperty("method").GetString().ShouldBe("POST");
    }

    [Fact]
    public async Task bulk_replace_group_returns_200_operation_status()
    {
        await Fixture.InitializeAsync();

        var (_, createBody) = await Fixture.GroupClient.CreateGroupAsync("Bulk Group Beta");
        var groupId = ScimGroupHttpClient.GetGroupId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    method = "PUT",
                    path = $"/Groups/{groupId}",
                    data = new { schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn }, displayName = "Bulk Group Beta Updated" }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
    }

    [Fact]
    public async Task bulk_patch_group_returns_200_operation_status()
    {
        await Fixture.InitializeAsync();

        var (_, createBody) = await Fixture.GroupClient.CreateGroupAsync("Bulk Group Gamma");
        var groupId = ScimGroupHttpClient.GetGroupId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Groups/{groupId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new[]
                        {
                            new { op = "replace", path = "displayName", value = "Bulk Group Gamma Patched" }
                        }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task bulk_patch_group_setting_members_to_null_clears_membership(bool withPath)
    {
        await Fixture.InitializeAsync();
        var userId = await Fixture.CreateUserAsync($"bulk-null-members-{withPath}");
        var (_, createBody) = await Fixture.GroupClient.CreateGroupAsync("Bulk Null Members", [userId]);
        var groupId = ScimGroupHttpClient.GetGroupId(createBody);

        var clear = withPath
            ? new Dictionary<string, object?> { ["op"] = "replace", ["path"] = "members", ["value"] = null }
            : new Dictionary<string, object?> { ["op"] = "replace", ["value"] = new { members = (string?)null } };
        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Groups/{groupId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new[] { clear }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{groupId}");
        using var stored = await System.Text.Json.JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        stored.RootElement.TryGetProperty("members", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task bulk_patch_group_add_null_members_leaves_membership_unchanged_and_applies_rest()
    {
        await Fixture.InitializeAsync();
        var userId = await Fixture.CreateUserAsync("bulk-add-null-members-existing");
        var (_, createBody) = await Fixture.GroupClient.CreateGroupAsync("Bulk Add Null Members", [userId]);
        var groupId = ScimGroupHttpClient.GetGroupId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Groups/{groupId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new object[]
                        {
                            new Dictionary<string, object?> { ["op"] = "add", ["path"] = "members", ["value"] = null },
                            new { op = "replace", path = "displayName", value = "Bulk Add Null Members Renamed" }
                        }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{groupId}");
        using var stored = await System.Text.Json.JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        stored.RootElement.GetProperty("displayName").GetString().ShouldBe("Bulk Add Null Members Renamed");
        var members = stored.RootElement.GetProperty("members").EnumerateArray().ToList();
        members.Count.ShouldBe(1);
        members.Select(m => m.GetProperty("value").GetString()).ShouldContain(userId);
    }

    [Fact]
    public async Task bulk_patch_group_add_members_with_missing_value_returns_400_invalid_value_and_leaves_membership_unchanged()
    {
        await Fixture.InitializeAsync();
        var userId = await Fixture.CreateUserAsync("bulk-add-missing-value-existing");
        var (_, createBody) = await Fixture.GroupClient.CreateGroupAsync("Bulk Add Missing Value Members", [userId]);
        var groupId = ScimGroupHttpClient.GetGroupId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Groups/{groupId}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new object[]
                        {
                            new Dictionary<string, object?> { ["op"] = "add", ["path"] = "members" }
                        }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var operations = body.RootElement.GetProperty("Operations");
        operations[0].GetProperty("status").GetString().ShouldBe("400");
        operations[0].GetProperty("response").GetProperty("scimType").GetString().ShouldBe("invalidValue");

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{groupId}");
        using var stored = await System.Text.Json.JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        var members = stored.RootElement.GetProperty("members").EnumerateArray().ToList();
        members.Count.ShouldBe(1);
        members.Select(m => m.GetProperty("value").GetString()).ShouldContain(userId);
    }

    [Theory]
    [InlineData("POST", "\"bogus\":\"y\"", false)]
    [InlineData("POST", "\"bogus\":null", false)]
    [InlineData("POST", "\"bogus\":\"y\"", true)]
    [InlineData("POST", "\"bogus\":null", true)]
    [InlineData("PUT", "\"bogus\":\"y\"", false)]
    [InlineData("PUT", "\"bogus\":null", false)]
    [InlineData("PUT", "\"bogus\":\"y\"", true)]
    [InlineData("PUT", "\"bogus\":null", true)]
    public async Task bulk_group_with_an_attribute_or_member_sub_attribute_not_in_the_schema_returns_400_invalid_value_and_changes_nothing(
        string method, string extraJson, bool inMember)
    {
        await Fixture.InitializeAsync();
        var userId = await Fixture.CreateUserAsync("bulk-unknown-attr-member");
        var (_, createBody) = await Fixture.GroupClient.CreateGroupAsync("Bulk Unknown Attr Existing");
        var groupId = ScimGroupHttpClient.GetGroupId(createBody);

        var schema = ScimGroupHttpClient.GroupSchemaUrn;
        var name = method == "POST" ? "Bulk Unknown Attr New" : "Bulk Unknown Attr Renamed";
        var data = inMember
            ? $$"""{"schemas":["{{schema}}"],"displayName":"{{name}}","members":[{"value":"{{userId}}",{{extraJson}}}]}"""
            : $$"""{"schemas":["{{schema}}"],"displayName":"{{name}}",{{extraJson}}}""";
        var path = method == "POST" ? "/Groups" : $"/Groups/{groupId}";
        var bulkId = method == "POST" ? ",\"bulkId\":\"g1\"" : "";
        var json = $$"""{"schemas":["{{ScimHttpClient.BulkRequestSchemaUrn}}"],"Operations":[{"method":"{{method}}","path":"{{path}}"{{bulkId}},"data":{{data}}}]}""";
        var response = await Fixture.Client.PostAsync(
            "/scim/Bulk", new StringContent(json, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await System.Text.Json.JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var operation = body.RootElement.GetProperty("Operations")[0];
        operation.GetProperty("status").GetString().ShouldBe("400");
        operation.GetProperty("response").GetProperty("scimType").GetString().ShouldBe("invalidValue");

        var listResponse = await Fixture.GroupClient.GetAsync(ScimGroupHttpClient.GroupsRoute);
        using var list = await System.Text.Json.JsonDocument.ParseAsync(await listResponse.Content.ReadAsStreamAsync());
        list.RootElement.GetProperty("Resources").EnumerateArray()
            .Select(g => g.GetProperty("displayName").GetString())
            .ShouldBe(["Bulk Unknown Attr Existing"]);
    }

    [Fact]
    public async Task bulk_delete_group_returns_204_operation_status()
    {
        await Fixture.InitializeAsync();

        var (_, createBody) = await Fixture.GroupClient.CreateGroupAsync("Bulk Group Delta");
        var groupId = ScimGroupHttpClient.GetGroupId(createBody);

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new object[]
            {
                new { method = "DELETE", path = $"/Groups/{groupId}" }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("204");
    }

    [Fact]
    public async Task bulk_mixed_users_and_groups_all_succeed()
    {
        await Fixture.InitializeAsync();

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    method = "POST",
                    path = "/Users",
                    bulkId = "u1",
                    data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "bulk-mixed-user" }
                },
                new
                {
                    method = "POST",
                    path = "/Groups",
                    bulkId = "g1",
                    data = new { schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn }, displayName = "Bulk Mixed Group" }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var ops = body.RootElement.GetProperty("Operations");
        ops.GetArrayLength().ShouldBe(2);
        ops[0].GetProperty("status").GetString().ShouldBe("201");
        ops[1].GetProperty("status").GetString().ShouldBe("201");

        ShouldlyExtensions.ShouldContain(ops[0].GetProperty("location").GetString()!, "/scim/Users/");
        ShouldlyExtensions.ShouldContain(ops[1].GetProperty("location").GetString()!, "/scim/Groups/");
    }

    [Theory]
    [InlineData("\"y\"")]
    [InlineData("null")]
    public async Task bulk_patch_group_members_with_a_sub_attribute_not_in_the_schema_returns_400_invalid_value_and_leaves_membership_unchanged(string valueJson)
    {
        await Fixture.InitializeAsync();
        var existingMemberId = await Fixture.CreateUserAsync("bulk-patch-unknown-sub-attr-existing");
        var newMemberId = await Fixture.CreateUserAsync("bulk-patch-unknown-sub-attr-new");
        var (_, createBody) = await Fixture.GroupClient.CreateGroupAsync("Bulk Patch Unknown Sub Attr", [existingMemberId]);
        var groupId = ScimGroupHttpClient.GetGroupId(createBody);

        var patch = $$"""{"schemas":["{{ScimGroupHttpClient.PatchOpSchemaUrn}}"],"Operations":[{"op":"replace","path":"members","value":[{"value":"{{newMemberId}}","bogus":{{valueJson}}}]}]}""";
        var json = $$"""{"schemas":["{{ScimHttpClient.BulkRequestSchemaUrn}}"],"Operations":[{"method":"PATCH","path":"/Groups/{{groupId}}","data":{{patch}}}]}""";
        var response = await Fixture.Client.PostAsync(
            "/scim/Bulk", new StringContent(json, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await System.Text.Json.JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var operation = body.RootElement.GetProperty("Operations")[0];
        operation.GetProperty("status").GetString().ShouldBe("400", "a Bulk PATCH with a member key not in the schema is refused");
        operation.GetProperty("response").GetProperty("scimType").GetString().ShouldBe("invalidValue");

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{groupId}");
        using var stored = await System.Text.Json.JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        stored.RootElement.GetProperty("members").EnumerateArray()
            .Select(m => m.GetProperty("value").GetString())
            .ShouldBe([existingMemberId], "a refused Bulk PATCH leaves the members unchanged");
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
