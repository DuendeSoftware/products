// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text.Json.Nodes;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim.Compatibility;

public sealed class OktaTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private const string RecordedUserId = "7e3c1b5a-9d42-4f08-a6b1-c0d5e8f21a47";
    private const string RecordedGroupId = "3d8f5c1e-62a7-4b19-8e04-b7a9f6d2c350";
    private const string RecordedMemberZetaId = "5b2e9f47-1c83-4d6a-b0e7-94a1d8c3f6e2";
    private const string RecordedMemberEtaId = "c4a7e019-83bd-4f52-9a16-2e5d0b7f8c93";
    private const string AinoUserName = "aino.virtanen@example.test";
    private const string EngineeringGroupName = "Engineering Pushed";

    private readonly ScimFixture _fixture = new(output, serverFixture);

    private async Task StartAsync()
    {
        await _fixture.InitializeAsync();
        await _fixture.RegisterScimUserSchemaAsync();
    }

    private static object AinoAttributes() => new
    {
        active = true,
        name = new { givenName = "Aino", familyName = "Virtanen" },
        emails = new[] { new { primary = true, value = AinoUserName, type = "work" } }
    };

    [Fact(Skip =
        "Product rejects the placeholder password Okta sends on every create, even when password sync is off (8 characters in the fixture, Okta says its value is not relevant), with 400 \"Password must be at least 15 characters.\". Root cause: PasswordOptions.MinLength defaults to 15.")]
    public async Task when_okta_creates_a_user_with_a_placeholder_password_expect_the_profile_stored()
    {
        await StartAsync();
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "users-create.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var stored = await _fixture.GetUserAsync(body!["id"]!.GetValue<string>());
        stored!["userName"]!.GetValue<string>().ShouldBe(AinoUserName, "the posted userName is stored");
        stored["active"]!.GetValue<bool>().ShouldBeTrue("the posted active value is stored");
        stored["externalId"]!.GetValue<string>().ShouldBe("00uZZ9k2mqHn7Ds4Xe51", "the posted externalId is stored");
        stored["name"]!["givenName"]!.GetValue<string>().ShouldBe("Aino", "the posted givenName is stored");
        stored["displayName"]!.GetValue<string>().ShouldBe("Aino Virtanen", "the posted displayName is stored");
        stored["name"]!["familyName"]!.GetValue<string>().ShouldBe("Virtanen", "the posted familyName is stored");
        stored["emails"]![0]!["value"]!.GetValue<string>().ShouldBe(AinoUserName, "the posted work email is stored");
        stored["locale"]!.GetValue<string>().ShouldBe("fi-FI", "the posted locale is stored");
    }

    [Fact(Skip =
        "Product rejects the placeholder password Okta sends on every create, even when password sync is off (8 characters in the fixture, Okta says its value is not relevant), with 400 \"Password must be at least 15 characters.\". Root cause: PasswordOptions.MinLength defaults to 15.")]
    public async Task when_okta_creates_a_user_without_external_id_expect_the_created_user_returned()
    {
        await StartAsync();
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "users-create-without-external-id.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetUserAsync(body!["id"]!.GetValue<string>()))!["userName"]!.GetValue<string>()
            .ShouldBe(AinoUserName, "the created user is stored under the posted userName");
    }

    [Fact(Skip =
        "Product rejects the placeholder password Okta sends on every create, even when password sync is off (8 characters in the fixture, Okta says its value is not relevant), with 400 \"Password must be at least 15 characters.\". Root cause: PasswordOptions.MinLength defaults to 15.")]
    public async Task when_okta_creates_a_user_that_already_exists_expect_409_and_no_second_user()
    {
        await StartAsync();
        var existingUserId = await _fixture.CreateUserAsync(AinoUserName, AinoAttributes());
        var existingUserBefore = await _fixture.GetUserAsync(existingUserId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "users-create-conflict.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetUserAsync(existingUserId))!.ChangedSince(existingUserBefore!)
            .ShouldBeEmpty("the existing user is untouched");
        var allUsers = await _fixture.UserProfileAdmin.QueryAsync(new Duende.IdentityServer.Models.QueryRequest<Duende.UserManagement.Profiles.UserProfileFilter, Duende.UserManagement.Profiles.UserProfileSortField>(),
            TestContext.Current.CancellationToken);
        allUsers.TotalCount.ShouldBe(1, "the second create stores no second user");
    }

    [Fact]
    public async Task when_okta_finds_a_user_name_nobody_has_expect_an_empty_list()
    {
        await StartAsync();
        _ = await _fixture.CreateUserAsync("someone-else");
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "users-find-by-username-empty.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
    }

    [Fact]
    public async Task when_okta_finds_a_user_by_user_name_expect_the_matching_user()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync(AinoUserName, AinoAttributes());
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "users-find-by-username-match.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        body!["Resources"]![0]!["id"]!.GetValue<string>()
            .ShouldBe(userId, "the query finds the user with that userName");
    }

    [Fact]
    public async Task when_okta_gets_a_user_before_update_expect_the_stored_name()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync(AinoUserName,
            new { active = true, name = new { givenName = "Liisa", familyName = "Virtanen" } });
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "users-get-before-update.json")
            .WithId(RecordedUserId, userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
    }

    [Fact]
    public async Task when_okta_gets_a_user_expect_the_stored_user()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync(AinoUserName, AinoAttributes());
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "users-get.json").WithId(RecordedUserId, userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
    }

    [Fact]
    public async Task when_okta_lists_users_expect_integer_paging_values()
    {
        await StartAsync();
        _ = await _fixture.CreateUserAsync(AinoUserName, AinoAttributes());
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "users-list.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        body!["Resources"]!.AsArray().Count.ShouldBe(1, "the one stored resource is listed");
    }

    [Fact]
    public async Task
        when_okta_deactivates_a_user_with_pathless_replace_expect_active_false_stored_and_nothing_else_changed()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync(AinoUserName, AinoAttributes());
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "users-patch-deactivate.json")
            .WithId(RecordedUserId, userId);
        var before = await _fixture.GetUserAsync(userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var after = await _fixture.GetUserAsync(userId);
        after!.ChangedSince(before!)
            .ShouldBe(["active"], "only active may change when Okta deactivates a user");
        after!["active"]!.GetValue<bool>().ShouldBeFalse("the stored active value is the boolean false");
    }

    [Fact]
    public async Task when_okta_puts_a_user_with_read_only_attributes_expect_name_and_emails_replaced_only()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync(AinoUserName, AinoAttributes());
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "users-put.json").WithId(RecordedUserId, userId);
        var before = await _fixture.GetUserAsync(userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var after = await _fixture.GetUserAsync(userId);
        after!.ChangedSince(before!).ShouldBe(["emails", "name"], "only emails and name may change");
        JsonNode.DeepEquals(after!["name"],
                JsonNode.Parse("""{"givenName":"Liisa","middleName":"Rapid","familyName":"Virtanen"}"""))
            .ShouldBeTrue("name is replaced by the pushed name");
        JsonNode.DeepEquals(after["emails"],
                JsonNode.Parse(
                    """[{"primary":true,"value":"aino.virtanen@example.test","type":"work","display":"aino.virtanen@example.test"}]"""))
            .ShouldBeTrue($"the work email is replaced by the pushed email, found {after["emails"]!.ToJsonString()}");
    }

    [Fact(Skip =
        "Okta creates groups with an empty members list, and the recorded response has \"members\": []; the product omits the empty array. Root cause: BuildResourceAsync passes null when the group has no members and ScimGroupResource.Members is not written when null.")]
    public async Task when_okta_creates_a_group_expect_empty_members_returned_and_group_stored()
    {
        await StartAsync();
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "groups-create.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(body!["id"]!.GetValue<string>())).ShouldBe(
            new GroupSnapshot(EngineeringGroupName, null, ""),
            "the created group is stored with no members");
    }

    [Fact]
    public async Task when_okta_deletes_a_group_expect_only_that_group_removed()
    {
        await StartAsync();
        var memberId = await _fixture.CreateUserAsync(AinoUserName, AinoAttributes());
        var groupId = await _fixture.CreateGroupAsync(EngineeringGroupName, memberId);
        var otherGroupId = await _fixture.CreateGroupAsync("Other group", memberId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "groups-delete.json")
            .WithId(RecordedGroupId, groupId);
        var otherGroupBefore = await _fixture.GetGroupAsync(otherGroupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(groupId)).ShouldBeNull("the deleted group is gone");
        (await _fixture.GetGroupAsync(otherGroupId)).ShouldBe(otherGroupBefore, "the other group is untouched");
        (await _fixture.GetUserAsync(memberId)).ShouldNotBeNull("deleting a group does not delete its members");
    }

    [Fact]
    public async Task when_okta_finds_a_group_name_nobody_has_expect_an_empty_list()
    {
        await StartAsync();
        _ = await _fixture.CreateGroupAsync("Other group");
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "groups-find-by-displayname-empty.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
    }

    [Fact]
    public async Task when_okta_finds_a_group_by_display_name_expect_the_matching_group()
    {
        await StartAsync();
        _ = await _fixture.CreateGroupAsync("Other group");
        var groupId = await _fixture.CreateGroupAsync(EngineeringGroupName);
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "groups-find-by-displayname-match.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        body!["Resources"]![0]!["id"]!.GetValue<string>()
            .ShouldBe(groupId, "the query finds the group with that displayName");
    }

    [Fact]
    public async Task when_okta_gets_a_group_expect_its_members()
    {
        await StartAsync();
        var memberId = await _fixture.CreateUserAsync(AinoUserName, AinoAttributes());
        var groupId = await _fixture.CreateGroupAsync(EngineeringGroupName, memberId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "groups-get.json")
            .WithId(RecordedGroupId, groupId)
            .WithId(RecordedMemberZetaId, memberId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
    }

    [Fact]
    public async Task when_okta_lists_groups_expect_integer_paging_values()
    {
        await StartAsync();
        _ = await _fixture.CreateGroupAsync(EngineeringGroupName);
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "groups-list.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        body!["Resources"]!.AsArray().Count.ShouldBe(1, "the one stored resource is listed");
    }

    [Fact]
    public async Task when_okta_removes_then_adds_a_member_in_one_patch_expect_the_member_swapped()
    {
        await StartAsync();
        var removedMemberId = await _fixture.CreateUserAsync("member-eta");
        var addedMemberId = await _fixture.CreateUserAsync("member-zeta");
        var groupId = await _fixture.CreateGroupAsync(EngineeringGroupName, removedMemberId);
        var otherGroupId = await _fixture.CreateGroupAsync("Other group", removedMemberId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "groups-patch-membership.json")
            .WithId(RecordedGroupId, groupId)
            .WithId(RecordedMemberEtaId, removedMemberId)
            .WithId(RecordedMemberZetaId, addedMemberId);
        var otherGroupBefore = await _fixture.GetGroupAsync(otherGroupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(groupId)).ShouldBe(
            new GroupSnapshot(EngineeringGroupName, null, addedMemberId),
            "the removed member is replaced by the added member");
        (await _fixture.GetGroupAsync(otherGroupId)).ShouldBe(otherGroupBefore, "the other group is untouched");
    }

    [Fact]
    public async Task when_okta_renames_a_group_with_pathless_replace_expect_members_kept()
    {
        await StartAsync();
        var memberId = await _fixture.CreateUserAsync(AinoUserName, AinoAttributes());
        var groupId = await _fixture.CreateGroupAsync(EngineeringGroupName, memberId);
        var otherGroupId = await _fixture.CreateGroupAsync("Other group");
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "groups-patch-rename.json")
            .WithId(RecordedGroupId, groupId);
        var otherGroupBefore = await _fixture.GetGroupAsync(otherGroupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(groupId)).ShouldBe(
            new GroupSnapshot("Engineering Renamed", null, memberId),
            "the group has the new name and keeps its member");
        (await _fixture.GetGroupAsync(otherGroupId)).ShouldBe(otherGroupBefore, "the other group is untouched");
    }

    [Fact]
    public async Task when_okta_replaces_members_with_two_members_expect_exactly_those_two()
    {
        await StartAsync();
        var previousMemberId = await _fixture.CreateUserAsync("previous-member");
        var zetaId = await _fixture.CreateUserAsync("member-zeta");
        var etaId = await _fixture.CreateUserAsync("member-eta");
        var groupId = await _fixture.CreateGroupAsync(EngineeringGroupName, previousMemberId);
        var otherGroupId = await _fixture.CreateGroupAsync("Other group", previousMemberId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "groups-patch-replace-members.json")
            .WithId(RecordedGroupId, groupId)
            .WithId(RecordedMemberZetaId, zetaId)
            .WithId(RecordedMemberEtaId, etaId);
        var otherGroupBefore = await _fixture.GetGroupAsync(otherGroupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(groupId)).ShouldBe(
            new GroupSnapshot(EngineeringGroupName, null, GroupSnapshot.Members(zetaId, etaId)),
            "the group has exactly the two pushed members");
        (await _fixture.GetGroupAsync(otherGroupId)).ShouldBe(otherGroupBefore, "the other group is untouched");
        (await _fixture.GetUserAsync(previousMemberId)).ShouldNotBeNull("removing a member does not delete the user");
    }

    [Fact]
    public async Task when_okta_puts_a_group_expect_the_member_list_replaced()
    {
        await StartAsync();
        var previousMemberId = await _fixture.CreateUserAsync("previous-member");
        var zetaId = await _fixture.CreateUserAsync("member-zeta");
        var groupId = await _fixture.CreateGroupAsync(EngineeringGroupName, previousMemberId);
        var otherGroupId = await _fixture.CreateGroupAsync("Other group", previousMemberId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Okta, "groups-put-membership.json")
            .WithId(RecordedGroupId, groupId)
            .WithId(RecordedMemberZetaId, zetaId);
        var otherGroupBefore = await _fixture.GetGroupAsync(otherGroupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(groupId)).ShouldBe(
            new GroupSnapshot(EngineeringGroupName, null, zetaId),
            "the PUT replaces the member list");
        (await _fixture.GetGroupAsync(otherGroupId)).ShouldBe(otherGroupBefore, "the other group is untouched");
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();
}
