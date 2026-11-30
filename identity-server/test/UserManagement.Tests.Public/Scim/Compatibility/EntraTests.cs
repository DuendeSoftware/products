// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json.Nodes;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim.Compatibility;

public sealed class EntraTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture _fixture = new(output, serverFixture);

    private async Task StartAsync()
    {
        await _fixture.InitializeAsync();
        await _fixture.RegisterScimUserSchemaAsync();
    }

    [Fact]
    public async Task when_entra_disables_a_user_with_a_string_boolean_and_capitalised_op_expect_active_false_stored()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync("alice",
            new { active = true, displayName = "Alice Example", nickName = "Ally" });
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-patch-disable-legacy.json")
            .WithId("{id}", userId);
        var before = await _fixture.GetUserAsync(userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var after = await _fixture.GetUserAsync(userId);
        after!.ChangedSince(before!).ShouldBe(["active"], "only active may change when Entra disables a user");
        after!["active"]!.GetValue<bool>().ShouldBeFalse("the stored active value is the boolean false");
    }

    [Fact]
    public async Task when_entra_disables_a_user_with_a_boolean_and_lowercase_op_expect_active_false_stored()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync("alice",
            new { active = true, displayName = "Alice Example", nickName = "Ally" });
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-patch-disable-flagged.json")
            .WithId("{id}", userId);
        var before = await _fixture.GetUserAsync(userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var after = await _fixture.GetUserAsync(userId);
        after!.ChangedSince(before!).ShouldBe(["active"], "only active may change when Entra disables a user");
        after!["active"]!.GetValue<bool>().ShouldBeFalse("the stored active value is the boolean false");
    }

    [Fact]
    public async Task when_entra_disables_a_user_with_a_boolean_and_capitalised_op_expect_active_false_stored()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync("alice",
            new { active = true, displayName = "Alice Example", nickName = "Ally" });
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-patch-disable.json")
            .WithId("5171a35d82074e068ce2", userId);
        var before = await _fixture.GetUserAsync(userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var after = await _fixture.GetUserAsync(userId);
        after!.ChangedSince(before!).ShouldBe(["active"], "only active may change when Entra disables a user");
        after!["active"]!.GetValue<bool>().ShouldBeFalse("the stored active value is the boolean false");
    }

    [Fact]
    public async Task when_entra_creates_a_user_twice_expect_attributes_stored_and_second_create_409()
    {
        await StartAsync();
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-create.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var userId = body!["id"]!.GetValue<string>();
        var stored = await _fixture.GetUserAsync(userId);
        stored!["userName"]!.GetValue<string>().ShouldBe("Test_User_00aa00aa-bb11-cc22-dd33-44ee44ee44ee",
            "the posted userName is stored");
        stored["active"]!.GetValue<bool>().ShouldBeTrue("the posted active value is stored");
        stored["name"]!["givenName"]!.GetValue<string>().ShouldBe("givenName", "the posted givenName is stored");
        stored["name"]!["familyName"]!.GetValue<string>().ShouldBe("familyName", "the posted familyName is stored");
        stored["externalId"]!.GetValue<string>()
            .ShouldBe("0a21f0f2-8d2a-4f8e-bf98-7363c4aed4ef", "the posted externalId is stored");
        stored["emails"]![0]!["value"]!.GetValue<string>()
            .ShouldBe("Test_User_11bb11bb-cc22-dd33-ee44-55ff55ff55ff@testuser.com", "the posted work email is stored");

        var (secondResponse, secondBody) = await _fixture.SendAsync(recording);

        (await _fixture.GetUserAsync(userId))!.ChangedSince(stored!)
            .ShouldBeEmpty("the rejected second create leaves the existing user untouched");
        var allUsers = await _fixture.UserProfileAdmin.QueryAsync(new Duende.IdentityServer.Models.QueryRequest<Duende.UserManagement.Profiles.UserProfileFilter, Duende.UserManagement.Profiles.UserProfileSortField>(),
            TestContext.Current.CancellationToken);
        allUsers.TotalCount.ShouldBe(1, "the rejected second create stores no second user");

        secondResponse.StatusCode.ShouldBe(HttpStatusCode.Conflict,
            "a second create with the same userName is a conflict");
        secondBody!["schemas"]![0]!.GetValue<string>().ShouldBe("urn:ietf:params:scim:api:messages:2.0:Error",
            "the conflict body uses the SCIM Error schema");
        secondBody["detail"].ShouldNotBeNull("the conflict body has a detail, as Microsoft's Postman collection checks");
    }

    [Fact]
    public async Task when_entra_deletes_a_user_expect_only_that_user_removed()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync("alice");
        var otherUserId = await _fixture.CreateUserAsync("bob", new { displayName = "Bob Example" });
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-delete.json")
            .WithId("5171a35d82074e068ce2", userId);
        var otherUserBefore = await _fixture.GetUserAsync(otherUserId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetUserAsync(userId)).ShouldBeNull("the deleted user is gone");
        (await _fixture.GetUserAsync(otherUserId))!.ChangedSince(otherUserBefore!)
            .ShouldBeEmpty("the other user is untouched");
    }

    [Fact]
    public async Task when_entra_queries_a_user_by_user_name_expect_that_user_found()
    {
        await StartAsync();
        _ = await _fixture.CreateUserAsync("someone-else");
        var userId = await _fixture.CreateUserAsync("Test_User_00aa00aa-bb11-cc22-dd33-44ee44ee44ee");
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-get-by-query.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        body!["Resources"]![0]!["id"]!.GetValue<string>()
            .ShouldBe(userId, "the query finds the user with that userName");
    }

    [Fact]
    public async Task when_entra_gets_a_user_that_does_not_exist_expect_404_with_status_as_a_string()
    {
        await StartAsync();
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-get-not-found.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
    }

    [Fact]
    public async Task when_entra_gets_a_user_expect_the_stored_user()
    {
        await StartAsync();
        var userId =
            await _fixture.CreateUserAsync("Test_User_00aa00aa-bb11-cc22-dd33-44ee44ee44ee", new { active = true });
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-get.json")
            .WithId("5d48a0a8e9f04aa38008", userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
    }

    [Fact]
    public async Task when_entra_queries_a_user_name_nobody_has_expect_an_empty_list()
    {
        await StartAsync();
        _ = await _fixture.CreateUserAsync("alice");
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-query-zero-results.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
    }

    [Fact]
    public async Task when_entra_replaces_the_user_name_expect_new_user_name_stored_and_nothing_else_changed()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync("alice", new { active = true, displayName = "Alice Example" });
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-patch-singlevalued.json")
            .WithId("5171a35d82074e068ce2", userId);
        var before = await _fixture.GetUserAsync(userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var after = await _fixture.GetUserAsync(userId);
        after!.ChangedSince(before!).ShouldBe(["userName"], "only userName may change");
        after!["userName"]!.GetValue<string>().ShouldBe("5b50642d-79fc-4410-9e90-4c077cdd1a59@testuser.com",
            "the replaced userName is stored");
    }

    [Fact]
    public async Task when_entra_replaces_work_email_and_family_name_expect_only_those_two_values_changed()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync("alice", new
        {
            emails = new[]
            {
                new { type = "work", value = "alice@work.example", primary = true },
                new { type = "home", value = "alice@home.example", primary = false }
            },
            name = new { givenName = "Alice", familyName = "Example" }
        });
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-patch-multivalued.json")
            .WithId("6764549bef60420686bc", userId);
        var before = await _fixture.GetUserAsync(userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var after = await _fixture.GetUserAsync(userId);
        after!.ChangedSince(before!).ShouldBe(["emails", "name"], "only emails and name may change");
        var expectedName = before!["name"]!.DeepClone();
        expectedName["familyName"] = "updatedFamilyName";
        JsonNode.DeepEquals(after!["name"], expectedName)
            .ShouldBeTrue($"only familyName is replaced in name, found {after["name"]!.ToJsonString()}");
        var expectedEmails = before["emails"]!.DeepClone();
        expectedEmails.AsArray().Single(email => email!["type"]!.GetValue<string>() == "work")!["value"] =
            "updatedEmail@microsoft.com";
        JsonNode.DeepEquals(after["emails"], expectedEmails)
            .ShouldBeTrue($"only the work email value is replaced in emails, found {after["emails"]!.ToJsonString()}");
    }

    [Theory]
    [InlineData("users-patch-add-nickname-legacy.json")]
    [InlineData("users-patch-add-nickname-flagged.json")]
    public async Task when_entra_adds_a_nickname_expect_nickname_stored_and_nothing_else_changed(string fixtureFile)
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync("alice", new { active = true, displayName = "Alice Example" });
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, fixtureFile).WithId("{id}", userId);
        var before = await _fixture.GetUserAsync(userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var after = await _fixture.GetUserAsync(userId);
        after!.ChangedSince(before!).ShouldBe(["nickName"], "only nickName may change");
        after!["nickName"]!.GetValue<string>().ShouldBe("Babs", "the added nickName is stored");
    }

    [Fact(Skip =
        "Product rejects the enterprise extension attribute in the same PATCH with 400 invalidPath: \"Invalid attribute path: 'urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:employeeNumber'\". Root cause: a path containing a dot (the \"2.0\" in the URN) goes to ApplyDotNotationAttributeValue, which cannot parse the URN as an attribute code. Once fixed, also assert the stored enterprise employeeNumber and add it to the changed attributes.")]
    public async Task when_entra_legacy_replaces_six_attributes_expect_each_value_stored()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync("alice", new
        {
            displayName = "Alice Example",
            emails = new[] { new { type = "work", value = "alice@work.example" } },
            name = new { givenName = "Alice", familyName = "Example" },
            externalId = "ext-1"
        });
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-patch-replace-multiple-legacy.json")
            .WithId("{id}", userId);
        var before = await _fixture.GetUserAsync(userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var after = await _fixture.GetUserAsync(userId);
        after!.ChangedSince(before!).ShouldBe(["displayName", "emails", "externalId", "name"],
            "only displayName, emails, externalId and name may change");
        after!["displayName"]!.GetValue<string>().ShouldBe("Pvlo", "the replaced displayName is stored");
        after["externalId"]!.GetValue<string>().ShouldBe("Eqpj", "the replaced externalId is stored");
        after["name"]!["givenName"]!.GetValue<string>().ShouldBe("Gtfd", "the replaced givenName is stored");
        after["name"]!["familyName"]!.GetValue<string>().ShouldBe("Pkqf", "the replaced familyName is stored");
        after["emails"]![0]!["value"]!.GetValue<string>()
            .ShouldBe("TestBcwqnm@test.microsoft.com", "the replaced work email value is stored");
    }

    [Fact(Skip =
        "Product rejects the enterprise extension attribute in the same PATCH with 400 invalidPath: \"Invalid attribute path: 'urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:employeeNumber'\". Root cause: a path containing a dot (the \"2.0\" in the URN) goes to ApplyDotNotationAttributeValue, which cannot parse the URN as an attribute code. Once fixed, also assert the stored enterprise employeeNumber and add it to the changed attributes.")]
    public async Task when_entra_flagged_replaces_with_dotted_keys_expect_each_value_stored()
    {
        await StartAsync();
        var userId = await _fixture.CreateUserAsync("alice", new
        {
            displayName = "Alice Example",
            emails = new[] { new { type = "work", value = "alice@work.example" } },
            name = new { givenName = "Alice", familyName = "Example" }
        });
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "users-patch-replace-multiple-flagged.json")
            .WithId("{id}", userId);
        var before = await _fixture.GetUserAsync(userId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var after = await _fixture.GetUserAsync(userId);
        after!.ChangedSince(before!)
            .ShouldBe(["displayName", "emails", "name"], "only displayName, emails and name may change");
        after!["displayName"]!.GetValue<string>().ShouldBe("Bjfe", "the replaced displayName is stored");
        after["name"]!["givenName"]!.GetValue<string>().ShouldBe("Kkom", "the replaced givenName is stored");
        after["name"]!["familyName"]!.GetValue<string>().ShouldBe("Unua", "the replaced familyName is stored");
        after["emails"]![0]!["value"]!.GetValue<string>()
            .ShouldBe("TestMhvaes@test.microsoft.com", "the replaced work email value is stored");
    }

    [Fact(Skip =
        "Entra creates groups with an empty members list, and the recorded response has \"members\": []; the product omits the empty array. Root cause: BuildResourceAsync passes null when the group has no members and ScimGroupResource.Members is not written when null.")]
    public async Task when_entra_creates_a_group_expect_empty_members_returned_and_group_stored()
    {
        await StartAsync();
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "groups-create.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        var stored = await _fixture.GetGroupAsync(body!["id"]!.GetValue<string>());
        stored.ShouldBe(new GroupSnapshot("displayName", "8aa1a0c0-c4c3-4bc0-b4a5-2ef676900159", ""),
            "the created group is stored with its externalId and no members");
    }

    [Fact]
    public async Task when_entra_deletes_a_group_expect_only_that_group_removed()
    {
        await StartAsync();
        var memberId = await _fixture.CreateUserAsync("alice");
        var groupId = await _fixture.CreateGroupAsync("to delete", memberId);
        var otherGroupId = await _fixture.CreateGroupAsync("to keep", memberId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "groups-delete.json")
            .WithId("cdb1ce18f65944079d37", groupId);
        var otherGroupBefore = await _fixture.GetGroupAsync(otherGroupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(groupId)).ShouldBeNull("the deleted group is gone");
        (await _fixture.GetGroupAsync(otherGroupId)).ShouldBe(otherGroupBefore,
            "the other group and its members are untouched");
        (await _fixture.GetUserAsync(memberId)).ShouldNotBeNull("deleting a group does not delete its members");
    }

    [Fact]
    public async Task when_entra_gets_a_group_by_display_name_expect_that_group_found()
    {
        await StartAsync();
        var memberId = await _fixture.CreateUserAsync("alice");
        _ = await _fixture.CreateGroupAsync("another group");
        var groupId = await _fixture.CreateGroupAsync("displayName", memberId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "groups-get-by-displayname.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        body!["Resources"]![0]!["id"]!.GetValue<string>()
            .ShouldBe(groupId, "the query finds the group with that displayName");
    }

    [Fact]
    public async Task when_entra_gets_a_group_excluding_members_expect_members_omitted()
    {
        await StartAsync();
        var memberId = await _fixture.CreateUserAsync("alice");
        var groupId = await _fixture.CreateGroupAsync("displayName", memberId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "groups-get.json")
            .WithId("40734ae655284ad3abcc", groupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        body!.AsObject().ContainsKey("members")
            .ShouldBeFalse("excludedAttributes=members removes members from the response");
    }

    [Fact]
    public async Task when_entra_adds_a_member_to_a_group_expect_only_that_member_added()
    {
        await StartAsync();
        var existingMemberId = await _fixture.CreateUserAsync("alice");
        var newMemberId = await _fixture.CreateUserAsync("bob");
        var groupId = await _fixture.CreateGroupAsync("displayName", existingMemberId);
        var otherGroupId = await _fixture.CreateGroupAsync("other group");
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "groups-patch-add-member.json")
            .WithId("a99962b9f99d4c4fac67", groupId)
            .WithId("f648f8d5ea4e4cd38e9c", newMemberId);
        var otherGroupBefore = await _fixture.GetGroupAsync(otherGroupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(groupId)).ShouldBe(
            new GroupSnapshot("displayName", null, GroupSnapshot.Members(existingMemberId, newMemberId)),
            "the group has its old member and the added member");
        (await _fixture.GetGroupAsync(otherGroupId)).ShouldBe(otherGroupBefore, "the other group is untouched");
    }

    [Fact]
    public async Task when_entra_replaces_a_group_display_name_expect_members_kept()
    {
        await StartAsync();
        var memberId = await _fixture.CreateUserAsync("alice");
        var groupId = await _fixture.CreateGroupAsync("displayName", memberId);
        var otherGroupId = await _fixture.CreateGroupAsync("other group");
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "groups-patch-nonmember.json")
            .WithId("fa2ce26709934589afc5", groupId);
        var otherGroupBefore = await _fixture.GetGroupAsync(otherGroupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(groupId)).ShouldBe(
            new GroupSnapshot("1879db59-3bdf-4490-ad68-ab880a269474updatedDisplayName", null, memberId),
            "the group has the new name and keeps its member");
        (await _fixture.GetGroupAsync(otherGroupId)).ShouldBe(otherGroupBefore, "the other group is untouched");
    }

    [Fact]
    public async Task when_entra_removes_a_member_with_capitalised_op_and_value_list_expect_only_that_member_removed()
    {
        await StartAsync();
        var removedMemberId = await _fixture.CreateUserAsync("alice");
        var keptMemberId = await _fixture.CreateUserAsync("bob");
        var groupId = await _fixture.CreateGroupAsync("displayName", removedMemberId, keptMemberId);
        var otherGroupId = await _fixture.CreateGroupAsync("other group", removedMemberId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "groups-patch-remove-member.json")
            .WithId("a99962b9f99d4c4fac67", groupId)
            .WithId("f648f8d5ea4e4cd38e9c", removedMemberId);
        var otherGroupBefore = await _fixture.GetGroupAsync(otherGroupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(groupId)).ShouldBe(new GroupSnapshot("displayName", null, keptMemberId),
            "only the kept member remains in the group");
        (await _fixture.GetGroupAsync(otherGroupId)).ShouldBe(otherGroupBefore, "the other group is untouched");
        (await _fixture.GetUserAsync(removedMemberId)).ShouldNotBeNull("removing a member does not delete the user");
    }

    [Fact]
    public async Task when_entra_legacy_removes_a_member_with_value_list_expect_only_that_member_removed()
    {
        await StartAsync();
        var removedMemberId = await _fixture.CreateUserAsync("alice");
        var keptMemberId = await _fixture.CreateUserAsync("bob");
        var groupId = await _fixture.CreateGroupAsync("displayName", removedMemberId, keptMemberId);
        var otherGroupId = await _fixture.CreateGroupAsync("other group", removedMemberId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "groups-patch-remove-member-legacy.json")
            .WithId("{id}", groupId)
            .WithId("u1091", removedMemberId);
        var otherGroupBefore = await _fixture.GetGroupAsync(otherGroupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(groupId)).ShouldBe(new GroupSnapshot("displayName", null, keptMemberId),
            "only the kept member remains in the group");
        (await _fixture.GetGroupAsync(otherGroupId)).ShouldBe(otherGroupBefore, "the other group is untouched");
    }

    [Fact]
    public async Task when_entra_flagged_removes_a_member_with_filter_path_expect_only_that_member_removed()
    {
        await StartAsync();
        var removedMemberId = await _fixture.CreateUserAsync("alice");
        var keptMemberId = await _fixture.CreateUserAsync("bob");
        var groupId = await _fixture.CreateGroupAsync("displayName", removedMemberId, keptMemberId);
        var otherGroupId = await _fixture.CreateGroupAsync("other group", removedMemberId);
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "groups-patch-remove-member-flagged.json")
            .WithId("{id}", groupId)
            .WithId("7f4bc1a3-285e-48ae-8202-5accb43efb0e", removedMemberId);
        var otherGroupBefore = await _fixture.GetGroupAsync(otherGroupId);

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
        (await _fixture.GetGroupAsync(groupId)).ShouldBe(new GroupSnapshot("displayName", null, keptMemberId),
            "only the kept member remains in the group");
        (await _fixture.GetGroupAsync(otherGroupId)).ShouldBe(otherGroupBefore, "the other group is untouched");
    }

    [Fact(Skip =
        "Product lists 2 schemas (User, Group); the Entra tutorial lists 3 including the enterprise user extension. Root cause: SchemasEndpoint.BuildSchemasAsync adds only the User and Group schemas.")]
    public async Task when_entra_discovers_schemas_expect_user_group_and_enterprise_user_listed()
    {
        await StartAsync();
        var recording = RecordedScimRequest.Load(IdentityProvider.Entra, "schemas-discover.json");

        var (response, body) = await _fixture.SendAsync(recording);

        recording.AssertExpectedResponse(response, body);
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();
}
