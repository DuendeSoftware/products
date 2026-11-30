// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim.Groups;

public sealed class ScimListGroupsEndpointTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);

    [Fact]
    public async Task ListGroupsReturnsAllGroups()
    {
        await Fixture.InitializeAsync();

        var (r1, _) = await Fixture.GroupClient.CreateGroupAsync("GroupA");
        var (r2, _) = await Fixture.GroupClient.CreateGroupAsync("GroupB");
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.GroupClient.GetAsync(ScimGroupHttpClient.GroupsRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(2);
        _ = body.RootElement.GetProperty("Resources");
    }

    [Fact]
    public async Task ListGroupsWithPagination()
    {
        await Fixture.InitializeAsync();

        var (r1, _) = await Fixture.GroupClient.CreateGroupAsync("Page1");
        var (r2, _) = await Fixture.GroupClient.CreateGroupAsync("Page2");
        var (r3, _) = await Fixture.GroupClient.CreateGroupAsync("Page3");
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);
        r3.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}?startIndex=2&count=1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("startIndex").GetInt32().ShouldBe(2);
        body.RootElement.GetProperty("itemsPerPage").GetInt32().ShouldBe(1);
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(3);
        body.RootElement.GetProperty("Resources").GetArrayLength().ShouldBe(1);
    }

    [Theory]
    [InlineData("displayName")]
    [InlineData(ScimGroupHttpClient.GroupSchemaUrn + ":displayName")]
    public async Task ListGroupsWithDisplayNameFilter(string attribute)
    {
        await Fixture.InitializeAsync();

        var (r1, _) = await Fixture.GroupClient.CreateGroupAsync("Engineers");
        var (r2, _) = await Fixture.GroupClient.CreateGroupAsync("Marketing");
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);

        var filter = Uri.EscapeDataString($"{attribute} eq \"Engineers\"");
        var response = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?filter={filter}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(1);
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources[0].GetProperty("displayName").GetString().ShouldBe("Engineers");
    }

    [Fact]
    public async Task ListGroupsWithContainsFilter()
    {
        await Fixture.InitializeAsync();

        var (r1, _) = await Fixture.GroupClient.CreateGroupAsync("Engineers");
        var (r2, _) = await Fixture.GroupClient.CreateGroupAsync("Marketing");
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?filter=displayName co \"Eng\"");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBeGreaterThanOrEqualTo(1);
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.ShouldContain(r => r.GetProperty("displayName").GetString()!.Contains("Eng"));
    }

    [Fact]
    public async Task ListGroupsEmptyResultReturnsZeroTotalResults()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.GroupClient.GetAsync(ScimGroupHttpClient.GroupsRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(0);
        body.RootElement.GetProperty("Resources").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task ListGroupsDoesNotIncludeMembers()
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("member1");
        var (createResponse, _) = await Fixture.GroupClient.CreateGroupAsync("TeamC", new[] { userId });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.GroupClient.GetAsync(ScimGroupHttpClient.GroupsRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Count.ShouldBeGreaterThanOrEqualTo(1);
        foreach (var resource in resources)
        {
            resource.TryGetProperty("members", out _).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task ListGroupsIncludesMembersWhenRequested()
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("attr-member");
        var (createResponse, createBody) = await Fixture.GroupClient.CreateGroupAsync("AttrTeam", new[] { userId });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var groupId = createBody.RootElement.GetProperty("id").GetString();

        var response = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?attributes=members");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Count.ShouldBeGreaterThanOrEqualTo(1);
        var group = resources.Single(r => r.GetProperty("id").GetString() == groupId);
        group.TryGetProperty("members", out var members).ShouldBeTrue();
        members.GetArrayLength().ShouldBe(1);
        members[0].GetProperty("value").GetString().ShouldBe(userId);
    }

    [Theory]
    [InlineData("attributes", true)]
    [InlineData("excludedAttributes", false)]
    public async Task ListGroupsProjectionAcceptsNamesWithTheGroupSchemaUrn(string parameter, bool displayNameReturned)
    {
        await Fixture.InitializeAsync();
        await CreateGroupsAsync("UrnProjection");

        var response = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?{parameter}={ScimGroupHttpClient.GroupSchemaUrn}:displayName");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resource = body.RootElement.GetProperty("Resources").EnumerateArray().Single();
        resource.TryGetProperty("displayName", out _).ShouldBe(displayNameReturned);
    }

    [Theory]
    [InlineData("ascending", new[] { "Alpha", "Bravo", "Charlie", "Delta" })]
    [InlineData("descending", new[] { "Delta", "Charlie", "Bravo", "Alpha" })]
    [InlineData("ASCENDING", new[] { "Alpha", "Bravo", "Charlie", "Delta" })]
    [InlineData("Descending", new[] { "Delta", "Charlie", "Bravo", "Alpha" })]
    public async Task List_groups_sorted_by_displayName_returns_groups_in_requested_order(string sortOrder, string[] expected)
    {
        await Fixture.InitializeAsync();
        await CreateGroupsAsync("Charlie", "Alpha", "Delta", "Bravo");

        var response = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?sortBy=displayName&sortOrder={sortOrder}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadDisplayNamesAsync(response)).ShouldBe(expected);
    }

    [Fact]
    public async Task List_groups_sorted_by_schema_qualified_displayName_returns_groups_in_displayName_order()
    {
        await Fixture.InitializeAsync();
        await CreateGroupsAsync("Charlie", "Alpha", "Delta", "Bravo");

        var response = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?sortBy={ScimGroupHttpClient.GroupSchemaUrn}:displayName&sortOrder=descending");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadDisplayNamesAsync(response)).ShouldBe(["Delta", "Charlie", "Bravo", "Alpha"]);
    }

    [Fact]
    public async Task List_groups_filtered_by_attribute_named_with_the_user_schema_returns_400_invalidFilter()
    {
        await Fixture.InitializeAsync();
        await CreateGroupsAsync("Engineers");

        var filter = Uri.EscapeDataString($"{ScimHttpClient.UserSchemaUrn}:displayName eq \"Engineers\"");
        var response = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}?filter={filter}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter");
    }

    [Fact]
    public async Task List_groups_filtered_with_a_bracket_filter_returns_400_invalidFilter()
    {
        await Fixture.InitializeAsync();
        await CreateGroupsAsync("Engineers");

        var filter = Uri.EscapeDataString("members[value eq \"x\"]");
        var response = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}?filter={filter}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter");
    }

    [Theory]
    [InlineData("id")]
    [InlineData("externalId")]
    [InlineData("doesNotExist")]
    [InlineData(ScimHttpClient.UserSchemaUrn + ":displayName")]
    public async Task List_groups_sorted_by_unsupported_attribute_returns_400_invalidValue(string sortBy)
    {
        await Fixture.InitializeAsync();
        await CreateGroupsAsync("Alpha");

        var response = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}?sortBy={Uri.EscapeDataString(sortBy)}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Theory]
    [InlineData("desc")]
    [InlineData("asc")]
    [InlineData("foo")]
    [InlineData("descendingg")]
    [InlineData("")]
    public async Task List_groups_with_unsupported_sort_order_returns_400_invalid_value(string sortOrder)
    {
        await Fixture.InitializeAsync();
        await CreateGroupsAsync("Alpha");

        var response = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}?sortOrder={sortOrder}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task List_groups_with_sort_by_and_no_sort_order_sorts_ascending()
    {
        await Fixture.InitializeAsync();
        await CreateGroupsAsync("Charlie", "Alpha", "Delta", "Bravo");

        var response = await Fixture.GroupClient.GetAsync($"{ScimGroupHttpClient.GroupsRoute}?sortBy=displayName");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadDisplayNamesAsync(response)).ShouldBe(["Alpha", "Bravo", "Charlie", "Delta"]);
    }

    private async Task CreateGroupsAsync(params string[] displayNames)
    {
        foreach (var displayName in displayNames)
        {
            var (response, _) = await Fixture.GroupClient.CreateGroupAsync(displayName);
            response.StatusCode.ShouldBe(HttpStatusCode.Created);
        }
    }

    private static async Task<List<string?>> ReadDisplayNamesAsync(HttpResponseMessage response)
    {
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.GetProperty("Resources").EnumerateArray()
            .Select(r => r.GetProperty("displayName").GetString())
            .ToList();
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
