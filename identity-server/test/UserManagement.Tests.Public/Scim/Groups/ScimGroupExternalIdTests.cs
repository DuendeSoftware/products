// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text;
using System.Text.Json;
using Duende.IdentityServer.Models;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Membership.Internal.Storage;
using Microsoft.Extensions.DependencyInjection;
using Duende.UserManagement;
using Duende.UserManagement.Membership;

namespace Duende.Platform.UserManagement.Scim.Groups;

public sealed class ScimGroupExternalIdTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private const string ExternalId = "11111111-2222-4333-8444-555555555555";
    private const string PatchOp = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string NullCharacterExternalId = "\"ext\\u0000id\"";

    private readonly ScimFixture Fixture = new(output, serverFixture);

    private static StringContent Scim(string json) => new(json, Encoding.UTF8, ScimGroupHttpClient.ScimContentType);

    private static string PatchBody(params string[] operations) =>
        $$"""{"schemas":["{{PatchOp}}"],"Operations":[{{string.Join(",", operations)}}]}""";

    private static string GroupBody(string displayName, string? externalIdJson = null) =>
        externalIdJson is null
            ? $$"""{"schemas":["{{ScimGroupHttpClient.GroupSchemaUrn}}"],"displayName":"{{displayName}}"}"""
            : $$"""{"schemas":["{{ScimGroupHttpClient.GroupSchemaUrn}}"],"displayName":"{{displayName}}","externalId":{{externalIdJson}}}""";

    private async Task<string> CreateGroupAsync(string displayName, string? externalIdJson = null)
    {
        var response = await Fixture.GroupClient.PostAsync(ScimGroupHttpClient.GroupsRoute, Scim(GroupBody(displayName, externalIdJson)));
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return ScimGroupHttpClient.GetGroupId(body);
    }

    private async Task<HttpResponseMessage> PatchAsync(string id, params string[] operations) =>
        await Fixture.GroupClient.PatchAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}", Scim(PatchBody(operations)));

    private async Task<JsonDocument> GetAsync(string id)
    {
        var response = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
    }

    private async Task<string?> GetExternalIdAsync(string id)
    {
        using var body = await GetAsync(id);
        return body.RootElement.TryGetProperty("externalId", out var value) ? value.GetString() : null;
    }

    [Fact]
    public async Task Patch_adding_externalId_and_replacing_displayName_applies_both()
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync("ExternalIdAndRenameGroup");

        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            Scim("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"Add","path":"externalId","value":"11111111-2222-4333-8444-555555555555"},{"op":"Replace","path":"displayName","value":"users group test1"}]}"""));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await GetAsync(id);
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("users group test1");
        body.RootElement.GetProperty("externalId").GetString().ShouldBe(ExternalId);
    }

    [Fact]
    public async Task Group_stored_before_externalId_existed_can_be_patched_and_found_by_externalId()
    {
        await Fixture.InitializeAsync();
        var (groupId, _) = await SeedV1GroupAsync("LegacyGroup", "Stored before externalId");
        var id = groupId.Value;
        (await GetExternalIdAsync(id)).ShouldBeNull();

        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            Scim("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"Add","path":"externalId","value":"11111111-2222-4333-8444-555555555555"},{"op":"Replace","path":"displayName","value":"users group test1"}]}"""));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await GetAsync(id);
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("users group test1");
        body.RootElement.GetProperty("externalId").GetString().ShouldBe(ExternalId);

        var list = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?filter=externalId eq \"{ExternalId}\"");
        using var found = await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync());
        found.RootElement.GetProperty("Resources").EnumerateArray().Single().GetProperty("id").GetString().ShouldBe(id);
    }

    [Fact]
    public async Task Group_stored_before_externalId_existed_is_read_by_list_get_and_membership_queries()
    {
        await Fixture.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        var (oldGroupId, _) = await SeedV1GroupAsync("LegacyReadA", "Old description");
        var newGroupId = await CreateGroupAsync("LegacyReadB", "\"new-ext\"");

        var list = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?filter=displayName sw \"LegacyRead\"&sortBy=displayName");
        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var listBody = await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync());
        var resources = listBody.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Select(r => r.GetProperty("id").GetString()).ShouldBe([oldGroupId.Value, newGroupId]);
        resources[0].TryGetProperty("externalId", out _).ShouldBeFalse();

        var get = await Fixture.GroupAdmin.GetAsync(oldGroupId, ct);
        get.Found.ShouldBeTrue();
        get.Item!.Description!.ShouldBe("Old description");
        get.Item.ExternalId.ShouldBeNull();

        var (userResponse, userBody) = await Fixture.Client.CreateUserAsync("legacy-member");
        userResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var subjectId = UserSubjectId.Create(ScimHttpClient.GetUserId(userBody));
        (await Fixture.MembershipAdmin.AssignGroupAsync(subjectId, oldGroupId, ct)).IsSuccess.ShouldBeTrue();
        var roleAdmin = Fixture.Services.GetRequiredService<IRoleAdmin>();
        var role = await roleAdmin.CreateAsync(new CreateRole { Name = "LegacyReadRole" }, ct);
        role.IsSuccess.ShouldBeTrue();
        (await Fixture.MembershipAdmin.AssignRoleToGroupAsync(role.Id!.Value, oldGroupId, ct)).IsSuccess.ShouldBeTrue();

        var groupsOfUser = await Fixture.MembershipAdmin.GetGroupsAsync(subjectId, null, ct);
        groupsOfUser.Results.ShouldContain(g => g.Id == oldGroupId && g.Name.Value == "LegacyReadA");
        var groupsInRole = await Fixture.MembershipAdmin.GetGroupsInRoleAsync(role.Id!.Value, null, ct);
        groupsInRole.Results.ShouldContain(g => g.Id == oldGroupId && g.Name.Value == "LegacyReadA");
    }

    [Fact]
    public async Task Group_stored_before_externalId_existed_keeps_its_data_when_renamed_and_is_stored_as_v2()
    {
        await Fixture.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        var (groupId, storeId) = await SeedV1GroupAsync("LegacyRename", "Kept description");

        var response = await PatchAsync(groupId.Value, """{"op":"replace","path":"displayName","value":"LegacyRenamed"}""");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var get = await Fixture.GroupAdmin.GetAsync(groupId, ct);
        get.Item!.Name.ShouldBe("LegacyRenamed");
        get.Item.Description!.ShouldBe("Kept description");
        get.Item.ExternalId.ShouldBeNull();

        var list = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?filter=displayName eq \"LegacyRenamed\"");
        using var found = await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync());
        found.RootElement.GetProperty("Resources").EnumerateArray().Single().GetProperty("id").GetString().ShouldBe(groupId.Value);

        var storage = await Fixture.Services.GetRequiredService<IPartitionedStorageFactory>()
            .GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var stored = await storage.TryReadAsync(GroupDso.EntityType, storeId, ct);
        stored.Dso.ShouldBeOfType<GroupDso.V2>();
    }

    private async Task<(GroupId GroupId, UuidV7 StoreId)> SeedV1GroupAsync(string groupName, string description)
    {
        var ct = TestContext.Current.CancellationToken;
        var name = GroupName.Create(groupName);
        var groupId = GroupId.New();
        var storeId = UuidV7.New();
        var storage = await Fixture.Services.GetRequiredService<IPartitionedStorageFactory>()
            .GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var seeded = await storage.CreateAsync(
            storeId,
            new GroupDso.V1(storeId.Value, groupId.Value, name.Value, description),
            [
                DataStorageKey.Create(GroupNameDskV1.Create(name)),
                DataStorageKey.Create(GroupIdDskV1.Create(groupId))
            ],
            new SearchFieldsBuilder().Add(GroupRepository.SearchFieldDefinitions.Name, name.Value).Add(GroupRepository.SearchFieldDefinitions.Description, description).Build(),
            Expiration.NoExpiration,
            [],
            ct);
        seeded.ShouldBe(CreateResult.Success);
        return (groupId, storeId);
    }

    [Fact]
    public async Task Create_with_externalId_returns_and_stores_it()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.GroupClient.PostAsync(
            ScimGroupHttpClient.GroupsRoute, Scim(GroupBody("CreateWithExternalId", "\"  ext-1  \"")));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var created = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        created.RootElement.GetProperty("externalId").GetString().ShouldBe("ext-1");
        (await GetExternalIdAsync(ScimGroupHttpClient.GetGroupId(created))).ShouldBe("ext-1");
    }

    [Fact]
    public async Task Create_with_externalId_and_members_returns_and_stores_it()
    {
        await Fixture.InitializeAsync();
        var userId = await Fixture.CreateUserAsync("externalid-member");

        var response = await Fixture.GroupClient.PostAsync(
            ScimGroupHttpClient.GroupsRoute,
            Scim($$"""{"schemas":["{{ScimGroupHttpClient.GroupSchemaUrn}}"],"displayName":"CreateWithMembers","externalId":"ext-m","members":[{"value":"{{userId}}"}]}"""));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var created = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        created.RootElement.GetProperty("externalId").GetString().ShouldBe("ext-m");
        (await GetExternalIdAsync(ScimGroupHttpClient.GetGroupId(created))).ShouldBe("ext-m");
    }

    [Fact]
    public async Task Replace_with_externalId_returns_and_stores_it()
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync("ReplaceWithExternalId", "\"old\"");

        var response = await Fixture.GroupClient.PutAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", Scim(GroupBody("ReplaceWithExternalId", "\"new\"")));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var replaced = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        replaced.RootElement.GetProperty("externalId").GetString().ShouldBe("new");
        (await GetExternalIdAsync(id)).ShouldBe("new");
    }

    [Fact]
    public async Task Replace_without_externalId_clears_it()
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync("ReplaceClears", "\"old\"");

        var response = await Fixture.GroupClient.PutAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", Scim(GroupBody("ReplaceClears")));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var replaced = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        replaced.RootElement.TryGetProperty("externalId", out _).ShouldBeFalse();
        (await GetExternalIdAsync(id)).ShouldBeNull();
    }

    [Fact]
    public async Task Patch_replace_by_path_changes_only_externalId_and_bumps_version()
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync("PatchReplacePath", "\"old\"");
        using var before = await GetAsync(id);
        var versionBefore = before.RootElement.GetProperty("meta").GetProperty("version").GetString();

        var response = await PatchAsync(id, """{"op":"replace","path":"externalId","value":"new"}""");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var after = await GetAsync(id);
        after.RootElement.GetProperty("externalId").GetString().ShouldBe("new");
        after.RootElement.GetProperty("displayName").GetString().ShouldBe("PatchReplacePath");
        after.RootElement.GetProperty("meta").GetProperty("version").GetString().ShouldNotBe(versionBefore);
    }

    [Fact]
    public async Task Patch_remove_by_path_clears_externalId_and_succeeds_when_absent()
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync("PatchRemovePath", "\"old\"");

        (await PatchAsync(id, """{"op":"remove","path":"externalId"}""")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetExternalIdAsync(id)).ShouldBeNull();

        (await PatchAsync(id, """{"op":"remove","path":"externalId"}""")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetExternalIdAsync(id)).ShouldBeNull();
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task Patch_without_path_sets_externalId_from_value_object(string op)
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync($"PatchNoPath-{op}");

        var response = await PatchAsync(id, $$$"""{"op":"{{{op}}}","value":{"externalId":"from-object","displayName":"Renamed-{{{op}}}"}}""");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await GetAsync(id);
        body.RootElement.GetProperty("externalId").GetString().ShouldBe("from-object");
        body.RootElement.GetProperty("displayName").GetString().ShouldBe($"Renamed-{op}");
    }

    [Fact]
    public async Task Patch_externalId_with_membership_change_applies_both()
    {
        await Fixture.InitializeAsync();
        var userId = await Fixture.CreateUserAsync("externalid-patch-member");
        var id = await CreateGroupAsync("PatchWithMembers");

        var response = await PatchAsync(
            id,
            """{"op":"add","path":"externalId","value":"with-members"}""",
            $$"""{"op":"add","path":"members","value":[{"value":"{{userId}}"}]}""");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await GetAsync(id);
        body.RootElement.GetProperty("externalId").GetString().ShouldBe("with-members");
        body.RootElement.GetProperty("members").EnumerateArray()
            .Select(m => m.GetProperty("value").GetString()).ShouldContain(userId);
    }

    [Fact]
    public async Task Patch_with_failing_later_operation_leaves_externalId_unchanged()
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync("PatchAtomic", "\"original\"");

        var response = await PatchAsync(
            id,
            """{"op":"replace","path":"externalId","value":"changed"}""",
            """{"op":"replace","path":"displayName","value":42}""");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await GetAsync(id);
        body.RootElement.GetProperty("externalId").GetString().ShouldBe("original");
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("PatchAtomic");
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Create_or_replace_with_invalid_externalId_returns_invalidValue(string method)
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync($"InvalidExternalId-{method}");
        var tooLong = $"\"{new string('x', 201)}\"";

        foreach (var invalid in new[] { "42", "true", "{}", "[]", "\"\"", "\"   \"", NullCharacterExternalId, "\"ext\\uD800id\"", tooLong })
        {
            var content = Scim(GroupBody($"InvalidExternalId-{method}", invalid));
            var response = method == "POST"
                ? await Fixture.GroupClient.PostAsync(ScimGroupHttpClient.GroupsRoute, content)
                : await Fixture.GroupClient.PutAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}", content);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, invalid);
            using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue", invalid);
            if (invalid == NullCharacterExternalId)
            {
                error.RootElement.GetProperty("detail").GetString()!.ShouldContain("U+0000");
            }
        }
    }

    [Theory]
    [InlineData("add", "path")]
    [InlineData("replace", "path")]
    [InlineData("add", "object")]
    [InlineData("replace", "object")]
    public async Task Patch_with_invalid_externalId_returns_invalidValue(string op, string shape)
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync($"PatchInvalid-{op}-{shape}", "\"original\"");

        string[] invalidValues = ["42", "{}", "\"\"", NullCharacterExternalId, "\"ext\\uD800id\"", $"\"{new string('x', 201)}\""];

        foreach (var invalid in invalidValues)
        {
            var operation = shape == "path"
                ? $$"""{"op":"{{op}}","path":"externalId","value":{{invalid}}}"""
                : $$$"""{"op":"{{{op}}}","value":{"externalId":{{{invalid}}}}}""";

            var response = await PatchAsync(id, operation);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, invalid);
            using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue", invalid);
            if (invalid == NullCharacterExternalId)
            {
                error.RootElement.GetProperty("detail").GetString()!.ShouldContain("U+0000");
            }
        }

        (await GetExternalIdAsync(id)).ShouldBe("original");
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task Patch_without_path_setting_externalId_to_null_clears_it_and_applies_the_rest(string op)
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync($"PatchNull-{op}", "\"original\"");

        var response = await PatchAsync(
            id,
            $$$"""{"op":"{{{op}}}","value":{"externalId":null}}""",
            $$"""{"op":"replace","path":"displayName","value":"PatchNull-{{op}}-renamed"}""");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await GetAsync(id);
        body.RootElement.TryGetProperty("externalId", out _).ShouldBeFalse();
        body.RootElement.GetProperty("displayName").GetString().ShouldBe($"PatchNull-{op}-renamed");
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task Patch_setting_externalId_to_null_by_path_clears_it_and_applies_the_rest(string op)
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync($"PatchNullPath-{op}", "\"original\"");

        var response = await PatchAsync(
            id,
            $$"""{"op":"{{op}}","path":"externalId","value":null}""",
            $$"""{"op":"replace","path":"displayName","value":"PatchNullPath-{{op}}-renamed"}""");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await GetAsync(id);
        body.RootElement.TryGetProperty("externalId", out _).ShouldBeFalse();
        body.RootElement.GetProperty("displayName").GetString().ShouldBe($"PatchNullPath-{op}-renamed");
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task Patch_externalId_without_value_returns_400_invalidValue_and_keeps_it(string op)
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync($"PatchNoValue-{op}", "\"original\"");

        var response = await PatchAsync(id, $$"""{"op":"{{op}}","path":"externalId"}""");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        (await GetExternalIdAsync(id)).ShouldBe("original");
    }

    [Fact]
    public async Task Bulk_patch_setting_externalId_to_null_clears_it_and_applies_the_rest()
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync("BulkPatchNull", "\"original\"");

        var (response, body) = await Fixture.Client.BulkAsync(new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = new[]
            {
                new
                {
                    method = "PATCH",
                    path = $"/Groups/{id}",
                    data = new
                    {
                        schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                        Operations = new Dictionary<string, object?>[]
                        {
                            new() { ["op"] = "replace", ["path"] = "externalId", ["value"] = null },
                            new() { ["op"] = "replace", ["path"] = "displayName", ["value"] = "BulkPatchNull-renamed" }
                        }
                    }
                }
            }
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.RootElement.GetProperty("Operations")[0].GetProperty("status").GetString().ShouldBe("200");
        using var stored = await GetAsync(id);
        stored.RootElement.TryGetProperty("externalId", out _).ShouldBeFalse();
        stored.RootElement.GetProperty("displayName").GetString().ShouldBe("BulkPatchNull-renamed");
    }

    [Fact]
    public async Task Filter_by_external_id_with_different_casing_returns_no_match()
    {
        await Fixture.InitializeAsync();
        _ = await CreateGroupAsync("FilterOther", "\"other-ext\"");
        _ = await CreateGroupAsync("FilterTarget", "\"Target-Ext\"");

        var response = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?filter=externalId eq \"target-ext\"");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task Filter_by_external_id_with_exact_casing_returns_only_the_matching_group()
    {
        await Fixture.InitializeAsync();
        _ = await CreateGroupAsync("FilterOther", "\"other-ext\"");
        var id = await CreateGroupAsync("FilterTarget", "\"Target-Ext\"");

        var response = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?filter=externalId eq \"Target-Ext\"");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(1);
        var resource = body.RootElement.GetProperty("Resources")[0];
        resource.GetProperty("id").GetString().ShouldBe(id);
        resource.GetProperty("externalId").GetString().ShouldBe("Target-Ext");
    }

    [Fact]
    public async Task Filter_by_display_name_still_ignores_case()
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync("FilterDisplayNameCasing");

        var response = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?filter={Uri.EscapeDataString("displayName eq \"filterdisplaynamecasing\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(1);
        body.RootElement.GetProperty("Resources")[0].GetProperty("id").GetString().ShouldBe(id);
    }

    [Fact]
    public async Task Filter_by_externalId_returns_no_groups_when_nothing_matches()
    {
        await Fixture.InitializeAsync();
        _ = await CreateGroupAsync("FilterNoMatch", "\"present\"");

        var response = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?filter=externalId eq \"absent\"");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task Search_by_externalId_returns_the_matching_group_with_externalId()
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync("SearchTarget", "\"search-ext\"");

        var response = await Fixture.GroupClient.PostAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/.search",
            Scim($$"""{"schemas":["{{ScimGroupHttpClient.SearchRequestSchemaUrn}}"],"filter":"externalId eq \"search-ext\""}"""));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resource = body.RootElement.GetProperty("Resources").EnumerateArray().Single();
        resource.GetProperty("id").GetString().ShouldBe(id);
        resource.GetProperty("externalId").GetString().ShouldBe("search-ext");
    }

    [Fact]
    public async Task Attribute_projection_includes_or_excludes_externalId()
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync("Projection", "\"proj-ext\"");

        var included = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}?attributes=externalId");
        using var includedBody = await JsonDocument.ParseAsync(await included.Content.ReadAsStreamAsync());
        includedBody.RootElement.GetProperty("externalId").GetString().ShouldBe("proj-ext");
        includedBody.RootElement.TryGetProperty("displayName", out _).ShouldBeFalse();

        var excluded = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}?excludedAttributes=externalId");
        using var excludedBody = await JsonDocument.ParseAsync(await excluded.Content.ReadAsStreamAsync());
        excludedBody.RootElement.TryGetProperty("externalId", out _).ShouldBeFalse();
        excludedBody.RootElement.GetProperty("displayName").GetString().ShouldBe("Projection");
    }

    [Fact]
    public async Task ExternalId_set_through_IGroupAdmin_is_visible_over_scim_and_filterable()
    {
        await Fixture.InitializeAsync();
        var created = await Fixture.GroupAdmin.CreateAsync(
            new CreateGroup { Name = "AdminToScim", ExternalId = "admin-ext" },
            TestContext.Current.CancellationToken);
        created.IsSuccess.ShouldBeTrue();

        (await GetExternalIdAsync(created.Id!.Value)).ShouldBe("admin-ext");
        var list = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?filter=externalId eq \"admin-ext\"");
        using var body = await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task ExternalId_set_over_scim_is_visible_through_IGroupAdmin_and_searchable()
    {
        await Fixture.InitializeAsync();
        var id = await CreateGroupAsync("ScimToAdmin", "\"scim-ext\"");
        var ct = TestContext.Current.CancellationToken;

        var got = await Fixture.GroupAdmin.GetAsync(GroupId.Create(id), ct);
        got.Item!.ExternalId.ShouldBe("scim-ext");

        var query = await Fixture.GroupAdmin.QueryAsync(
            QueryRequest.Create<GroupFilter, GroupSortField>(
                SearchExpression.Create("externalId eq \"scim-ext\"")),
            ct);
        query.Results.Single().ExternalId.ShouldBe(GroupExternalId.Create("scim-ext"));
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
