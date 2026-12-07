// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Duende.UserManagement;
using Duende.UserManagement.Internal.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Platform.UserManagement.Scim.Groups;

public sealed class ScimReplaceGroupEndpointTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);

    [Fact]
    public async Task ReplaceGroupUpdatesDisplayName()
    {
        await Fixture.InitializeAsync();

        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("OldName");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);
        var originalEtag = ScimGroupHttpClient.GetETag(createResponse);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn },
            displayName = "NewName"
        };
        var response = await Fixture.GroupClient.PutAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("NewName");

        var newEtag = ScimGroupHttpClient.GetETag(response);
        newEtag.ShouldNotBe(originalEtag);
    }

    [Fact]
    public async Task ReplaceGroupUpdatesMembers()
    {
        await Fixture.InitializeAsync();

        var userId1 = await Fixture.CreateUserAsync("replace-member-1");
        var userId2 = await Fixture.CreateUserAsync("replace-member-2");

        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "ReplaceGroup", new[] { userId1 });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn },
            displayName = "ReplaceGroup",
            members = new[] { new { value = userId2 } }
        };
        var response = await Fixture.GroupClient.PutAsync(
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
    public async Task ReplaceNonexistentGroupReturns404()
    {
        await Fixture.InitializeAsync();

        var randomId = Guid.NewGuid();
        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn },
            displayName = "Ghost"
        };
        var response = await Fixture.GroupClient.PutAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{randomId}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ReplaceGroupWithNonexistentMemberSucceeds()
    {
        await Fixture.InitializeAsync();

        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("ReplaceNonexistentMember");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var nonExistentUserId = Guid.NewGuid().ToString();
        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn },
            displayName = "ReplaceNonexistentMember",
            members = new[] { new { value = nonExistentUserId } }
        };
        var response = await Fixture.GroupClient.PutAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ReplaceGroupWithoutDisplayNameReturns400()
    {
        await Fixture.InitializeAsync();

        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("GroupToReplace");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var payload = new { schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn } };
        var response = await Fixture.GroupClient.PutAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Replace_group_ignores_id_and_meta_in_body()
    {
        await Fixture.InitializeAsync();
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("IgnoreIdMeta");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn },
            id = "some-other-id",
            displayName = "IgnoreIdMetaV2",
            meta = new { resourceType = "Group", location = "https://example.com/other" }
        };
        var response = await Fixture.GroupClient.PutAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("id").GetString().ShouldBe(id);
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("IgnoreIdMetaV2");
    }

    [Fact]
    public async Task when_another_request_creates_a_new_member_first_expect_the_group_is_replaced_with_all_members()
    {
        await Fixture.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        var userRepository = Fixture.Services.GetRequiredService<UserRepository>();
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("RacedReplace");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the group to replace is a precondition");
        var id = ScimGroupHttpClient.GetGroupId(createBody);
        var memberIds = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid().ToString()).ToArray();
        var memberCreatedByOtherRequest = memberIds[0];
        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn },
            displayName = "RacedReplace",
            members = memberIds.Select(memberId => new { value = memberId }).ToArray()
        };

        using var batchHook = new StorageBatchHook(async batchNumber =>
        {
            if (batchNumber == 1)
            {
                _ = await userRepository.CreateAsync(UserSubjectId.Create(memberCreatedByOtherRequest), ct);
            }
        });
        var response = await Fixture.GroupClient.PutAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}", ScimGroupHttpClient.ScimJsonContent(payload), ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "a user record created by another request just before the group's batch must not fail the replace");
        using var group = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var memberIdsOfGroup = group.RootElement.GetProperty("members").EnumerateArray().Select(m => m.GetProperty("value").GetString());
        memberIdsOfGroup.ShouldBe(memberIds, ignoreOrder: true, "all three members are in the group, including the one another request created");
        (await userRepository.GetCountAsync(ct)).ShouldBe(3, "each member has exactly one user record");
    }

    [Theory]
    [InlineData("\"bogus\":\"y\"", false)]
    [InlineData("\"bogus\":null", false)]
    [InlineData("\"bogus\":\"y\"", true)]
    [InlineData("\"bogus\":null", true)]
    public async Task Replace_group_with_an_attribute_or_member_sub_attribute_not_in_the_schema_returns_400_invalidValue_and_leaves_group_unchanged(
        string extraJson, bool inMember)
    {
        await Fixture.InitializeAsync();

        var existingMemberId = await Fixture.CreateUserAsync("replace-unknown-existing-member");
        var newMemberId = await Fixture.CreateUserAsync("replace-unknown-new-member");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "ReplaceUnknownAttr", [existingMemberId]);
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var json = inMember
            ? $$"""{"schemas":["{{ScimGroupHttpClient.GroupSchemaUrn}}"],"displayName":"ReplaceUnknownAttrRenamed","members":[{"value":"{{newMemberId}}",{{extraJson}}}]}"""
            : $$"""{"schemas":["{{ScimGroupHttpClient.GroupSchemaUrn}}"],"displayName":"ReplaceUnknownAttrRenamed","members":[{"value":"{{newMemberId}}"}],{{extraJson}}}""";
        var response = await Fixture.GroupClient.PutAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            new StringContent(json, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");
        using var stored = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        stored.RootElement.GetProperty("displayName").GetString().ShouldBe("ReplaceUnknownAttr");
        var members = stored.RootElement.GetProperty("members").EnumerateArray().ToList();
        members.Count.ShouldBe(1);
        members[0].GetProperty("value").GetString().ShouldBe(existingMemberId);
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
