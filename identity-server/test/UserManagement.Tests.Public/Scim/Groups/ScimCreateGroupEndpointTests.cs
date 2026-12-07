// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Duende.IdentityServer.Models;
using Duende.UserManagement;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Membership;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Platform.UserManagement.Scim.Groups;

public sealed class ScimCreateGroupEndpointTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);

    [Fact]
    public async Task CreateGroupReturns201WithLocationAndEtag()
    {
        await Fixture.InitializeAsync();

        var (response, body) = await Fixture.GroupClient.CreateGroupAsync("NewGroup");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var id = ScimGroupHttpClient.GetGroupId(body);
        id.ShouldNotBeNullOrEmpty();

        _ = response.Headers.Location.ShouldNotBeNull();
        ShouldlyExtensions.ShouldContain(response.Headers.Location!.ToString(), $"/scim/Groups/{id}");

        var etag = ScimGroupHttpClient.GetETag(response);
        etag.ShouldNotBeNullOrEmpty();
        etag.ShouldStartWith("W/\"");

        var schemas = body.RootElement.GetProperty("schemas").EnumerateArray()
            .Select(e => e.GetString()).ToList();
        schemas.ShouldContain(ScimGroupHttpClient.GroupSchemaUrn);

        body.RootElement.GetProperty("displayName").GetString().ShouldBe("NewGroup");

        var meta = body.RootElement.GetProperty("meta");
        meta.GetProperty("resourceType").GetString().ShouldBe("Group");
        meta.GetProperty("location").GetString().ShouldNotBeNullOrEmpty();
        meta.GetProperty("version").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task CreateGroupWithoutDisplayNameReturns400()
    {
        await Fixture.InitializeAsync();

        var payload = new { schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn } };
        var response = await Fixture.GroupClient.PostAsync(
            ScimGroupHttpClient.GroupsRoute, ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DuplicateGroupNameReturnsGroupSpecificUniquenessDetail()
    {
        await Fixture.InitializeAsync();

        var (firstResponse, firstBody) = await Fixture.GroupClient.CreateGroupAsync("PrivateGroupName");
        using (firstResponse)
        using (firstBody)
        {
            firstResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        var (duplicateResponse, duplicateBody) = await Fixture.GroupClient.CreateGroupAsync("PrivateGroupName");
        using (duplicateResponse)
        using (duplicateBody)
        {
            duplicateResponse.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            duplicateBody.RootElement.GetProperty("scimType").GetString().ShouldBe("uniqueness");
            duplicateBody.RootElement.GetProperty("detail").GetString()
                .ShouldBe("A Group with identifier 'PrivateGroupName' already exists.");
        }
    }

    [Fact]
    public async Task CreateGroupWithMembersCreatesMemberships()
    {
        await Fixture.InitializeAsync();

        var userId1 = await Fixture.CreateUserAsync("member-a");
        var userId2 = await Fixture.CreateUserAsync("member-b");

        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync(
            "MemberGroup", new[] { userId1, userId2 });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var response = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var members = body.RootElement.GetProperty("members").EnumerateArray().ToList();
        members.Count.ShouldBe(2);
        var memberIds = members.Select(m => m.GetProperty("value").GetString()).ToList();
        memberIds.ShouldContain(userId1);
        memberIds.ShouldContain(userId2);
    }

    [Fact]
    public async Task CreateGroupWithNonexistentMemberSucceeds()
    {
        await Fixture.InitializeAsync();

        var nonExistentUserId = Guid.NewGuid().ToString();

        var (response, _) = await Fixture.GroupClient.CreateGroupAsync(
            "BadMemberGroup", [nonExistentUserId]);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task CreateGroupWithMixOfExistingAndNonexistentMembersSucceeds()
    {
        await Fixture.InitializeAsync();

        var realUserId = await Fixture.CreateUserAsync("create-mix-member");
        var nonExistentUserId = Guid.NewGuid().ToString();

        var (response, _) = await Fixture.GroupClient.CreateGroupAsync(
            "MixedMemberGroup", [realUserId, nonExistentUserId]);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task CreatedGroupIsRetrievableViaGet()
    {
        await Fixture.InitializeAsync();

        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("RetrievableGroup");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(createBody);

        var getResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{id}");

        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("id").GetString().ShouldBe(id);
        body.RootElement.GetProperty("displayName").GetString().ShouldBe("RetrievableGroup");
    }

    [Fact]
    public async Task when_creating_a_group_with_a_taken_name_and_an_unknown_member_expect_the_member_stays_unknown()
    {
        await Fixture.InitializeAsync();
        var (takenNameResponse, _) = await Fixture.GroupClient.CreateGroupAsync("TakenName");
        takenNameResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the group that holds the name is a precondition");
        var unknownMemberId = Guid.NewGuid().ToString();

        var (failedResponse, _) = await Fixture.GroupClient.CreateGroupAsync("TakenName", [unknownMemberId]);
        var replaceUnknownMemberResponse = await Fixture.Client.PutAsync(
            $"{ScimHttpClient.UsersRoute}/{unknownMemberId}",
            ScimHttpClient.ScimJsonContent(new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "unknown-member" }));

        failedResponse.StatusCode.ShouldBe(HttpStatusCode.Conflict, "the taken name is a precondition");
        replaceUnknownMemberResponse.StatusCode.ShouldBe(
            HttpStatusCode.NotFound,
            "a group write that failed must not leave a user record for its member behind, so PUT on that user finds nobody to replace");
    }

    [Fact]
    public async Task when_another_request_creates_a_new_member_first_expect_the_group_is_created_with_all_members()
    {
        await Fixture.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        var userRepository = Fixture.Services.GetRequiredService<UserRepository>();
        var memberIds = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid().ToString()).ToArray();
        var memberCreatedByOtherRequest = memberIds[0];

        using var batchHook = new StorageBatchHook(async batchNumber =>
        {
            if (batchNumber == 1)
            {
                _ = await userRepository.CreateAsync(UserSubjectId.Create(memberCreatedByOtherRequest), ct);
            }
        });
        var (response, body) = await Fixture.GroupClient.CreateGroupAsync("RacedCreate", memberIds);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, "a user record created by another request just before the group's batch must not fail the group");
        var groupResponse = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}/{ScimGroupHttpClient.GetGroupId(body)}", ct);
        using var group = await JsonDocument.ParseAsync(await groupResponse.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var memberIdsOfGroup = group.RootElement.GetProperty("members").EnumerateArray().Select(m => m.GetProperty("value").GetString());
        memberIdsOfGroup.ShouldBe(memberIds, ignoreOrder: true, "all three members are in the group, including the one another request created");
        (await userRepository.GetCountAsync(ct)).ShouldBe(3, "each member has exactly one user record");
    }

    [Fact]
    public async Task when_two_groups_are_created_with_the_same_new_members_at_once_expect_one_user_per_member()
    {
        const int Rounds = 5;
        const int MembersPerRound = 200;
        await Fixture.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        var userRepository = Fixture.Services.GetRequiredService<UserRepository>();

        for (var round = 0; round < Rounds; round++)
        {
            var memberIds = Enumerable.Range(0, MembersPerRound).Select(_ => Guid.NewGuid().ToString()).ToArray();

            var responses = await Task.WhenAll(
                Fixture.GroupClient.CreateGroupAsync($"ConcurrentA{round}", memberIds),
                Fixture.GroupClient.CreateGroupAsync($"ConcurrentB{round}", memberIds));

            responses.Select(r => r.Response.StatusCode).ShouldAllBe(
                status => status == HttpStatusCode.Created,
                "two clients creating groups with the same new members at once must both succeed");
        }

        (await userRepository.GetCountAsync(ct)).ShouldBe(Rounds * MembersPerRound, "each member has exactly one user record, however the requests interleave");
    }

    [Fact]
    public async Task when_two_groups_are_created_with_the_same_1001_new_members_expect_every_member_in_both_groups()
    {
        const int MemberCount = 1001;
        await Fixture.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        var userRepository = Fixture.Services.GetRequiredService<UserRepository>();
        var userCountBefore = await userRepository.GetCountAsync(ct);
        var memberIds = Enumerable.Range(0, MemberCount).Select(_ => Guid.NewGuid().ToString()).ToArray();

        var (firstResponse, firstBody) = await Fixture.GroupClient.CreateGroupAsync("FirstOf1001", memberIds);
        var (secondResponse, secondBody) = await Fixture.GroupClient.CreateGroupAsync("SecondOf1001", memberIds);

        firstResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the first group creates the 1,001 users");
        secondResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the second group finds all 1,001 users already there");
        (await userRepository.GetCountAsync(ct)).ShouldBe(userCountBefore + MemberCount, "each member has exactly one user record");
        foreach (var body in new[] { firstBody, secondBody })
        {
            var members = await ReadAllMemberIdsAsync(ScimGroupHttpClient.GetGroupId(body), ct);
            members.ShouldBe(memberIds, ignoreOrder: true, "both groups contain all 1,001 members, including the one past the first chunk of the lookup");
        }
    }
    [Fact]
    public async Task when_another_request_creates_a_new_member_on_every_attempt_expect_the_write_fails_as_a_failed_user_lookup_does()
    {
        await Fixture.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;
        Exception? unhandled = null;
        Fixture.OnUnhandledException = exception => unhandled = exception;
        var userRepository = Fixture.Services.GetRequiredService<UserRepository>();
        var memberIds = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid().ToString()).ToArray();

        var batchesRun = 0;
        using var batchHook = new StorageBatchHook(async batchNumber =>
        {
            batchesRun = batchNumber;
            _ = await userRepository.CreateAsync(UserSubjectId.Create(memberIds[batchNumber - 1]), ct);
        });
        var response = await Fixture.GroupClient.PostAsync(
            ScimGroupHttpClient.GroupsRoute,
            ScimGroupHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimGroupHttpClient.GroupSchemaUrn },
                displayName = "RacedEveryAttempt",
                members = memberIds.Select(memberId => new { value = memberId }).ToArray()
            }),
            ct);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError, "after three attempts the write ends as it does when a member's user record can be neither created nor read");
        _ = unhandled.ShouldBeOfType<InvalidOperationException>("the failure surfaces as the unhandled exception a failed user lookup throws");
        batchesRun.ShouldBe(3, "the write tries three times before it gives up");
    }

    [Theory]
    [InlineData("\"y\"")]
    [InlineData("null")]
    public async Task Create_group_with_an_attribute_not_in_the_schema_returns_400_invalidValue_and_creates_nothing(string valueJson)
    {
        await Fixture.InitializeAsync();

        var json = $$"""{"schemas":["{{ScimGroupHttpClient.GroupSchemaUrn}}"],"displayName":"CreateUnknownAttr","bogus":{{valueJson}}}""";
        var response = await Fixture.GroupClient.PostAsync(
            ScimGroupHttpClient.GroupsRoute, new StringContent(json, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        await ShouldNotExistAsync("CreateUnknownAttr");
    }

    [Theory]
    [InlineData("\"y\"")]
    [InlineData("null")]
    public async Task Create_group_with_a_member_sub_attribute_not_in_the_schema_returns_400_invalidValue_and_creates_nothing(string valueJson)
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("create-unknown-sub-attr-member");
        var json = $$"""{"schemas":["{{ScimGroupHttpClient.GroupSchemaUrn}}"],"displayName":"CreateUnknownSubAttr","members":[{"value":"{{userId}}","bogus":{{valueJson}}}]}""";
        var response = await Fixture.GroupClient.PostAsync(
            ScimGroupHttpClient.GroupsRoute, new StringContent(json, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        await ShouldNotExistAsync("CreateUnknownSubAttr");
    }

    [Fact]
    public async Task Create_group_with_a_null_members_entry_returns_400_invalidValue_and_creates_nothing()
    {
        await Fixture.InitializeAsync();

        var json = $$"""{"schemas":["{{ScimGroupHttpClient.GroupSchemaUrn}}"],"displayName":"CreateNullMember","members":[null]}""";
        var response = await Fixture.GroupClient.PostAsync(
            ScimGroupHttpClient.GroupsRoute, new StringContent(json, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        await ShouldNotExistAsync("CreateNullMember");
    }

    [Fact]
    public async Task Create_group_accepts_display_ref_and_type_on_members()
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("create-known-sub-attrs-member");
        var json = $$"""{"schemas":["{{ScimGroupHttpClient.GroupSchemaUrn}}"],"displayName":"CreateKnownSubAttrs","members":[{"value":"{{userId}}","display":"d","$ref":"https://example.com/Users/x","type":"User"}]}""";
        var response = await Fixture.GroupClient.PostAsync(
            ScimGroupHttpClient.GroupsRoute, new StringContent(json, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var created = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        created.RootElement.GetProperty("members").EnumerateArray()
            .Select(m => m.GetProperty("value").GetString())
            .ShouldContain(userId, "a create that sends display, $ref and type still adds the member");
    }

    [Fact]
    public async Task Create_group_accepts_a_second_schema_uri_externalId_and_meta()
    {
        await Fixture.InitializeAsync();

        var json = $$$"""{"schemas":["{{{ScimGroupHttpClient.GroupSchemaUrn}}}","http://schemas.microsoft.com/2006/11/ResourceManagement/ADSCIM/2.0/Group"],"externalId":"8aa1a0c0-c4c3-4bc0-b4a5-2ef676900159","displayName":"CreateSecondSchemaExternalIdMeta","meta":{"resourceType":"Group"}}""";
        var response = await Fixture.GroupClient.PostAsync(
            ScimGroupHttpClient.GroupsRoute, new StringContent(json, System.Text.Encoding.UTF8, ScimGroupHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, "a group create with a second schema URI, externalId and meta is accepted");
    }

    private async Task ShouldNotExistAsync(string displayName)
    {
        var response = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?filter={Uri.EscapeDataString($"displayName eq \"{displayName}\"")}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(0);
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private async Task<List<string>> ReadAllMemberIdsAsync(string groupId, Ct ct)
    {
        var memberIds = new List<string>();
        var pageNumber = 1;
        QueryResult<MembershipGroupMemberListItem> page;
        do
        {
            page = await Fixture.MembershipAdmin.GetMembersInGroupAsync(GroupId.Create(groupId), DataRange.FromPage(pageNumber++, DataRangeSize.MaxValue), ct);
            memberIds.AddRange(page.Results.Select(member => member.SubjectId.Value));
        }
        while (page.HasNextResults);

        return memberIds;
    }
}
