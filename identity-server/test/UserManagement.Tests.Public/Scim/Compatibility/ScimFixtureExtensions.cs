// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Duende.IdentityServer.Models;
using Duende.Platform.UserManagement.Scim.Groups;
using Duende.UserManagement;
using Duende.UserManagement.Membership;

namespace Duende.Platform.UserManagement.Scim.Compatibility;

internal static class ScimFixtureExtensions
{
    public static async Task<(HttpResponseMessage Response, JsonNode? Body)> SendAsync(this ScimFixture fixture,
        RecordedScimRequest recordedScimRequest)
    {
        using var request = recordedScimRequest.CreateRequest();
        request.RequestUri =
            new Uri(ScimRoute(recordedScimRequest.Provider, request.RequestUri!.OriginalString), UriKind.Relative);

        var response = await fixture.Client.SendAsync(request, TestContext.Current.CancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return (response, responseText.Length == 0 ? null : JsonNode.Parse(responseText));
    }

    private static string ScimRoute(IdentityProvider provider, string recordedPath) => provider switch
    {
        IdentityProvider.Okta => recordedPath.Replace("/scim/v2/", "/scim/", StringComparison.Ordinal),
        _ => "/scim" + recordedPath
    };

    extension(ScimFixture fixture)
    {
        public async Task<string> CreateUserAsync(string userName,
            object? attributes = null)
        {
            var (response, body) = attributes is null
                ? await fixture.Client.CreateUserAsync(userName)
                : await fixture.Client.CreateUserAsync(userName, attributes);
            response.StatusCode.ShouldBe(HttpStatusCode.Created, "seeding a user is a precondition");
            return ScimHttpClient.GetUserId(body);
        }

        public async Task<string> CreateGroupAsync(string displayName,
            params string[] memberIds)
        {
            var (response, body) = await fixture.GroupClient.CreateGroupAsync(displayName, memberIds);
            response.StatusCode.ShouldBe(HttpStatusCode.Created, "seeding a group is a precondition");
            return ScimGroupHttpClient.GetGroupId(body);
        }

        public async Task<UserSnapshot?> GetUserAsync(string userId)
        {
            var ct = TestContext.Current.CancellationToken;
            var subjectId = UserSubjectId.Create(userId);
            var result = await fixture.UserProfileAdmin.GetAsync(subjectId, ct);
            if (result.Item is not { } profile)
            {
                return null;
            }

            var attributes = profile.Attributes.ToDictionary(
                attribute => attribute.Key.Value,
                attribute => JsonSerializer.SerializeToNode(attribute.Value.UntypedValue));

            // active is a property of the user, not a profile attribute.
            var active = await fixture.UserAdmin.TryGetIsActiveAsync(subjectId, ct);
            attributes["active"] = active is null ? null : JsonValue.Create(active.Value);

            return new UserSnapshot(attributes);
        }

        public async Task<GroupSnapshot?> GetGroupAsync(string groupId)
        {
            var ct = TestContext.Current.CancellationToken;
            var group = await fixture.GroupAdmin.GetAsync(GroupId.Create(groupId), ct);
            if (!group.Found)
            {
                return null;
            }

            var memberIds = new List<string>();
            var pageNumber = 1;
            QueryResult<MembershipGroupMemberListItem> page;
            do
            {
                page = await fixture.MembershipAdmin.GetMembersInGroupAsync(
                    GroupId.Create(groupId), DataRange.FromPage(pageNumber++, DataRangeSize.MaxValue), ct);
                memberIds.AddRange(page.Results.Select(member => member.SubjectId.Value));
            } while (page.HasNextResults);

            return new GroupSnapshot(
                group.Item!.Name,
                group.Item.ExternalId,
                GroupSnapshot.Members(memberIds));
        }
    }
}
