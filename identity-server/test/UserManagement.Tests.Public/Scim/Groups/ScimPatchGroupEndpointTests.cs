// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text;
using System.Text.Json;
using Duende.UserManagement;
using Duende.UserManagement.Membership;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Platform.UserManagement.Scim.Groups;

public sealed class ScimPatchGroupEndpointTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);

    [Fact]
    public async Task PatchReplaceDisplayName()
    {
        await Fixture.InitializeAsync();

        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("PatchGroup");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = "displayName", value = "PatchedGroup" }
            }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("PatchedGroup");
    }

    [Fact]
    public async Task PatchAddMembers()
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("patch-add-member");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("PatchAddGroup");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "members", value = new[] { new { value = userId } } }
            }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        var members = body.RootElement.GetProperty("members").EnumerateArray().ToList();
        members.Count.ShouldBeGreaterThanOrEqualTo(1);
        members.Select(m => m.GetProperty("value").GetString()).ShouldContain(userId);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    public async Task Patch_add_null_or_empty_members_leaves_members_unchanged_and_applies_other_ops(string valueJson)
    {
        await Fixture.InitializeAsync();

        var existingMemberId = await Fixture.CreateUserAsync("patch-add-null-existing-member");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "PatchAddNullMembersGroup", new[] { existingMemberId });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var payloadJson = $$"""
            {
                "schemas": ["{{ScimGroupHttpClient.PatchOpSchemaUrn}}"],
                "Operations": [
                    { "op": "add", "path": "members", "value": {{valueJson}} },
                    { "op": "replace", "path": "displayName", "value": "PatchAddNullMembersGroupRenamed" }
                ]
            }
            """;
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            new StringContent(payloadJson, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("PatchAddNullMembersGroupRenamed");
        var members = body.RootElement.GetProperty("members").EnumerateArray().ToList();
        members.Count.ShouldBe(1);
        members.Select(m => m.GetProperty("value").GetString()).ShouldContain(existingMemberId);
    }

    [Fact]
    public async Task Patch_add_members_with_missing_value_returns_400_invalid_value_and_leaves_members_unchanged()
    {
        await Fixture.InitializeAsync();

        var existingMemberId = await Fixture.CreateUserAsync("patch-add-missing-value-existing-member");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "PatchAddMissingValueGroup", new[] { existingMemberId });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var payloadJson = $$"""
            {
                "schemas": ["{{ScimGroupHttpClient.PatchOpSchemaUrn}}"],
                "Operations": [
                    { "op": "add", "path": "members" }
                ]
            }
            """;
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            new StringContent(payloadJson, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var getBody = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        var members = getBody.RootElement.GetProperty("members").EnumerateArray().ToList();
        members.Count.ShouldBe(1);
        members.Select(m => m.GetProperty("value").GetString()).ShouldContain(existingMemberId);
    }

    /// <summary>
    /// A SCIM PATCH that only adds a member still writes the group resource itself, so it saves the
    /// group's own record and moves its <c>LastUpdated</c>, even though the only thing that changed is
    /// its members (admin-api-interfaces.md §5.1.1).
    /// </summary>
    [Fact]
    public async Task Scim_patch_that_only_changes_members_moves_group_last_updated()
    {
        var timeProvider = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        Fixture.ConfigureServices = services => services.AddSingleton<TimeProvider>(timeProvider);
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("patch-member-last-updated");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("PatchMemberTimestampGroup");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);
        var groupId = GroupId.Create(id);

        var before = (await Fixture.GroupAdmin.GetAsync(groupId, TestContext.Current.CancellationToken)).Item!.LastUpdated;

        timeProvider.Advance(TimeSpan.FromMinutes(1));
        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "members", value = new[] { new { value = userId } } }
            }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var after = (await Fixture.GroupAdmin.GetAsync(groupId, TestContext.Current.CancellationToken)).Item!.LastUpdated;
        after.ShouldBe(before + TimeSpan.FromMinutes(1));
        after.ShouldNotBe(before);
    }

    /// <summary>
    /// A SCIM PATCH that changes nothing doesn't save the group's own record, so it MUST NOT move
    /// its <c>LastUpdated</c> (admin-api-interfaces.md §5.1.1).
    /// </summary>
    [Fact]
    public async Task Scim_patch_that_changes_nothing_keeps_group_last_updated()
    {
        var timeProvider = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        Fixture.ConfigureServices = services => services.AddSingleton<TimeProvider>(timeProvider);
        await Fixture.InitializeAsync();

        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("PatchNoopTimestampGroup");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);
        var groupId = GroupId.Create(id);

        var before = (await Fixture.GroupAdmin.GetAsync(groupId, TestContext.Current.CancellationToken)).Item!.LastUpdated;

        timeProvider.Advance(TimeSpan.FromMinutes(1));
        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "replace", path = "displayName", value = "PatchNoopTimestampGroup" }
            }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var after = (await Fixture.GroupAdmin.GetAsync(groupId, TestContext.Current.CancellationToken)).Item!.LastUpdated;
        after.ShouldBe(before);
    }

    [Fact]
    public async Task PatchRemoveMembersByValue()
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("patch-remove-member");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "PatchRemoveGroup", new[] { userId });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "remove", path = "members", value = new[] { new { value = userId } } }
            }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.TryGetProperty("members", out var membersElement).ShouldBeFalse();
        _ = membersElement;
    }

    [Fact]
    public async Task PatchRemoveMemberByFilter()
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("patch-filter-member");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "PatchFilterGroup", new[] { userId });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var filterPath = $"members[value eq \"{userId}\"]";
        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "remove", path = filterPath }
            }
        };
        var content = ScimGroupHttpClient.ScimJsonContent(payload);
        var response = await Fixture.GroupClient.PatchAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}", content);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        if (body.RootElement.TryGetProperty("members", out var membersEl))
        {
            var remaining = membersEl.EnumerateArray()
                .Select(m => m.GetProperty("value").GetString())
                .ToList();
            remaining.ShouldNotContain(userId);
        }
    }

    [Fact]
    public async Task PatchReplaceMembers()
    {
        await Fixture.InitializeAsync();

        var userId1 = await Fixture.CreateUserAsync("patch-replace-1");
        var userId2 = await Fixture.CreateUserAsync("patch-replace-2");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "PatchReplaceGroup", new[] { userId1 });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "replace", path = "members", value = new[] { new { value = userId2 } } }
            }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        var members = body.RootElement.GetProperty("members").EnumerateArray().ToList();
        members.Count.ShouldBe(1);
        members[0].GetProperty("value").GetString().ShouldBe(userId2);
    }

    [Fact]
    public async Task PatchAddNonexistentMemberSucceeds()
    {
        await Fixture.InitializeAsync();

        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("PatchBadMember");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var nonExistentUserId = Guid.NewGuid().ToString();
        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "add", path = "members", value = new[] { new { value = nonExistentUserId } } }
            }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task PatchReplaceWithNonexistentMemberSucceeds()
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("patch-replace-existing");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "PatchReplaceBadMember", [userId]);
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var nonExistentUserId = Guid.NewGuid().ToString();
        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new { op = "replace", path = "members", value = new[] { new { value = nonExistentUserId } } }
            }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task PatchReplaceNoPath_with_members_replaces_membership()
    {
        await Fixture.InitializeAsync();

        var userId1 = await Fixture.CreateUserAsync("patch-nopath-replace-1");
        var userId2 = await Fixture.CreateUserAsync("patch-nopath-replace-2");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "PatchNoPathReplace", [userId1]);
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        // replace with no path — members key should replace, not add
        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new object[]
            {
                new
                {
                    op = "replace",
                    value = new { members = new[] { new { value = userId2 } } }
                }
            }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        var members = body.RootElement.GetProperty("members").EnumerateArray().ToList();
        // userId1 should be gone (replaced), only userId2 should remain
        members.Count.ShouldBe(1);
        members[0].GetProperty("value").GetString().ShouldBe(userId2);
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"members","value":null}""")]
    [InlineData("""{"op":"replace","value":{"members":null}}""")]
    public async Task Patch_replace_with_null_members_clears_membership_with_and_without_a_path(string operation)
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("patch-null-members");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "PatchNullMembers", [userId]);
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            new StringContent(
                $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{{operation}}]}""",
                System.Text.Encoding.UTF8,
                ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.TryGetProperty("members", out var members).ShouldBeFalse(members.ToString());
    }

    [Fact]
    public async Task Patch_replace_members_without_value_returns_400_invalidValue_and_keeps_membership()
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("patch-no-value-members");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "PatchNoValueMembers", [userId]);
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            new StringContent(
                """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"members"}]}""",
                System.Text.Encoding.UTF8,
                ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("members").EnumerateArray()
            .Select(m => m.GetProperty("value").GetString())
            .ShouldBe([userId]);
    }

    [Fact]
    public async Task PatchReplaceNoPath_with_matching_id_and_displayName_renames_group()
    {
        await Fixture.InitializeAsync();

        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("MatchingIdRenameGroup");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            new StringContent(
                $$$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","value":{"id":"{{{id}}}","displayName":"Test SCIMv2"}}]}""",
                System.Text.Encoding.UTF8,
                ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("Test SCIMv2");
    }

    [Theory]
    [InlineData("add", "foo", "\"x\"", "invalidPath")]
    [InlineData("replace", "foo", "\"x\"", "invalidPath")]
    [InlineData("replace", "id", "\"not-the-group-id\"", "mutability")]
    [InlineData("replace", "id", "42", "mutability")]
    [InlineData("replace", "id", "\"\\uD800\"", "mutability")]
    [InlineData("add", "schemas", "[\"urn:x\"]", "mutability")]
    [InlineData("replace", "meta", "{}", "mutability")]
    public async Task PatchNoPath_with_unsupported_attribute_returns_error_and_applies_nothing(
        string op, string key, string valueJson, string expectedScimType)
    {
        await Fixture.InitializeAsync();

        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("PatchUnknownKey");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            new StringContent(
                $$$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"{{{op}}}","value":{"displayName":"Renamed","{{{key}}}":{{{valueJson}}}}}]}""",
                System.Text.Encoding.UTF8,
                ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe(expectedScimType);

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("PatchUnknownKey");
    }

    [Fact]
    public async Task PatchNonexistentGroupReturns404()
    {
        await Fixture.InitializeAsync();

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new[]
            {
                new { op = "replace", path = "displayName", value = "X" }
            }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{Guid.NewGuid()}",
            ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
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
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("RemoveReadOnlyGroup");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "remove", path } }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        ScimGroupHttpClient.GetETag(getResponse).ShouldBe(ScimGroupHttpClient.GetETag(createResponse));
        using var getBody = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        ScimGroupHttpClient.GetGroupId(getBody).ShouldBe(id);
    }

    [Theory]
    [InlineData("add", "id", null)]
    [InlineData("replace", "id", "null")]
    [InlineData("replace", "ID", "\"x\"")]
    [InlineData("add", "schemas", null)]
    [InlineData("replace", "schemas", "null")]
    [InlineData("add", "meta", "null")]
    [InlineData("replace", "meta", null)]
    [InlineData("replace", "meta.lastModified", "null")]
    [InlineData("add", "meta[x eq \"y\"]", null)]
    public async Task Patch_add_or_replace_of_read_only_common_attribute_returns_400_mutability(string op, string path, string? valueJson)
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("AddReadOnlyGroup");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var operation = new Dictionary<string, object?> { ["op"] = op, ["path"] = path };
        if (valueJson is not null)
        {
            operation["value"] = JsonDocument.Parse(valueJson).RootElement;
        }

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
            Operations = new[] { operation }
        };
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("mutability");

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        ScimGroupHttpClient.GetETag(getResponse).ShouldBe(ScimGroupHttpClient.GetETag(createResponse));
    }

    [Theory]
    [InlineData("""{"op":"remove","path":" meta"}""")]
    [InlineData("""{"op":"remove","path":"id "}""")]
    [InlineData("""{"op":"replace","path":" id","value":null}""")]
    public async Task when_patching_a_group_with_an_attribute_name_surrounded_by_whitespace_expect_400_invalidPath_and_no_change(string operation)
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("PaddedNameGroup");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "creating the group is a precondition");
        var groupId = ScimGroupHttpClient.GetGroupId(createBody);
        var patchBody = $$"""{"schemas":["{{ScimGroupHttpClient.PatchOpSchemaUrn}}"],"Operations":[{{operation}}]}""";

        using var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{groupId}", new StringContent(patchBody, Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "an attribute name with surrounding whitespace is not a SCIM attribute name");
        using var error = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        error.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidPath",
            "a padded name is rejected as sent, not trimmed to the read-only attribute it was padded from");
        using var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{groupId}");
        ScimGroupHttpClient.GetETag(getResponse).ShouldBe(ScimGroupHttpClient.GetETag(createResponse), "a rejected PATCH leaves the group unchanged");
    }

    [Theory]
    [InlineData("add", true, "\"y\"")]
    [InlineData("add", true, "null")]
    [InlineData("add", false, "\"y\"")]
    [InlineData("add", false, "null")]
    [InlineData("replace", true, "\"y\"")]
    [InlineData("replace", true, "null")]
    [InlineData("replace", false, "\"y\"")]
    [InlineData("replace", false, "null")]
    [InlineData("remove", true, "\"y\"")]
    [InlineData("remove", true, "null")]
    public async Task Patch_members_with_a_sub_attribute_not_in_the_schema_returns_400_invalidValue_and_leaves_members_unchanged(
        string operation, bool withPath, string valueJson)
    {
        await Fixture.InitializeAsync();

        var existingMemberId = await Fixture.CreateUserAsync("patch-unknown-sub-attr-existing");
        var newMemberId = await Fixture.CreateUserAsync("patch-unknown-sub-attr-new");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "PatchUnknownSubAttr", [existingMemberId]);
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var memberId = operation == "remove" ? existingMemberId : newMemberId;
        var members = $$"""[{"value":"{{memberId}}","bogus":{{valueJson}}}]""";
        var op = withPath
            ? $$"""{"op":"{{operation}}","path":"members","value":{{members}}}"""
            : $$"""{"op":"{{operation}}","value":{"members":{{members}} } }""";
        var payloadJson = $$"""{"schemas":["{{ScimGroupHttpClient.PatchOpSchemaUrn}}"],"Operations":[{{op}}]}""";
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            new StringContent(payloadJson, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        body.RootElement.GetProperty("detail").GetString()!.ShouldContain("bogus");

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        using var stored = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        var storedMembers = stored.RootElement.GetProperty("members").EnumerateArray().ToList();
        storedMembers.Count.ShouldBe(1);
        storedMembers[0].GetProperty("value").GetString().ShouldBe(existingMemberId);
    }

    [Fact]
    public async Task Patch_add_members_accepts_display_ref_and_type()
    {
        await Fixture.InitializeAsync();

        var memberId = await Fixture.CreateUserAsync("patch-known-sub-attrs-member");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("PatchKnownSubAttrs");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var payloadJson = $$"""
            {"schemas":["{{ScimGroupHttpClient.PatchOpSchemaUrn}}"],"Operations":[
            {"op":"add","path":"members","value":[{"value":"{{memberId}}","display":"d","$ref":"https://example.com/Users/x","type":"User"}]}]}
            """;
        var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            new StringContent(payloadJson, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        using var stored = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        stored.RootElement.GetProperty("members").EnumerateArray()
            .Select(m => m.GetProperty("value").GetString()).ShouldContain(memberId);
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
