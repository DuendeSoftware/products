// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim.Groups;

public sealed class ScimSearchGroupsEndpointTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);
    private static readonly string SearchRoute = $"{ScimGroupHttpClient.GroupsRoute}/.search";

    [Theory]
    [InlineData("displayName")]
    [InlineData(ScimGroupHttpClient.GroupSchemaUrn + ":displayName")]
    public async Task SearchGroupsWithFilterReturnsMatchingGroups(string attribute)
    {
        await Fixture.InitializeAsync();

        var (r1, _) = await Fixture.GroupClient.CreateGroupAsync("SearchEngineers");
        var (r2, _) = await Fixture.GroupClient.CreateGroupAsync("SearchMarketing");
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
            filter = $"{attribute} eq \"SearchEngineers\""
        };
        var response = await Fixture.GroupClient.PostAsync(SearchRoute, ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(1);
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources[0].GetProperty("displayName").GetString().ShouldBe("SearchEngineers");
    }

    [Fact]
    public async Task SearchGroupsWithPagination()
    {
        await Fixture.InitializeAsync();

        var (r1, _) = await Fixture.GroupClient.CreateGroupAsync("SearchPage1");
        var (r2, _) = await Fixture.GroupClient.CreateGroupAsync("SearchPage2");
        var (r3, _) = await Fixture.GroupClient.CreateGroupAsync("SearchPage3");
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);
        r3.StatusCode.ShouldBe(HttpStatusCode.Created);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
            startIndex = 2,
            count = 1
        };
        var response = await Fixture.GroupClient.PostAsync(SearchRoute, ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("startIndex").GetInt32().ShouldBe(2);
        body.RootElement.GetProperty("itemsPerPage").GetInt32().ShouldBe(1);
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(3);
        body.RootElement.GetProperty("Resources").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task SearchGroupsWithInvalidFilterReturns400()
    {
        await Fixture.InitializeAsync();

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
            filter = "!!!"
        };
        var response = await Fixture.GroupClient.PostAsync(SearchRoute, ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter");
    }

    [Fact]
    public async Task search_groups_with_a_bracket_filter_returns_400_invalidFilter()
    {
        await Fixture.InitializeAsync();

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
            filter = "members[value eq \"x\"]"
        };
        var response = await Fixture.GroupClient.PostAsync(SearchRoute, ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter");
    }

    [Fact]
    public async Task SearchGroupsIncludesMembersWhenRequested()
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("search-member");
        var (createResponse, _) = await Fixture.GroupClient.CreateGroupAsync("SearchAttrTeam", new[] { userId });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
            filter = "displayName eq \"SearchAttrTeam\"",
            attributes = new[] { "members" }
        };
        var response = await Fixture.GroupClient.PostAsync(SearchRoute, ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Count.ShouldBe(1);
        var group = resources[0];
        group.TryGetProperty("members", out var members).ShouldBeTrue();
        members.GetArrayLength().ShouldBe(1);
        members[0].GetProperty("value").GetString().ShouldBe(userId);
    }

    [Theory]
    [InlineData("attributes", true)]
    [InlineData("excludedAttributes", false)]
    public async Task SearchGroupsProjectionAcceptsNamesWithTheGroupSchemaUrn(string parameter, bool displayNameReturned)
    {
        await Fixture.InitializeAsync();
        var (createResponse, _) = await Fixture.GroupClient.CreateGroupAsync("UrnProjection");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);

        var payload = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
            [parameter] = new[] { $"{ScimGroupHttpClient.GroupSchemaUrn}:displayName" }
        };
        var response = await Fixture.GroupClient.PostAsync(SearchRoute, ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resource = body.RootElement.GetProperty("Resources").EnumerateArray().Single();
        resource.TryGetProperty("displayName", out _).ShouldBe(displayNameReturned);
    }

    [Theory]
    [InlineData("attributes", false)]
    [InlineData("attributes", true)]
    [InlineData("excludedAttributes", false)]
    [InlineData("excludedAttributes", true)]
    public async Task Search_groups_projection_with_a_null_entry_returns_400_invalid_value(string parameter, bool withAttributeName)
    {
        await Fixture.InitializeAsync();

        var payload = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
            [parameter] = withAttributeName ? new[] { null, "displayName" } : new string?[] { null }
        };
        var response = await Fixture.GroupClient.PostAsync(SearchRoute, ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task SearchGroupsDoesNotIncludeMembersByDefault()
    {
        await Fixture.InitializeAsync();

        var userId = await Fixture.CreateUserAsync("search-no-member");
        var (createResponse, _) = await Fixture.GroupClient.CreateGroupAsync("SearchNoMemTeam", new[] { userId });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
            filter = "displayName eq \"SearchNoMemTeam\""
        };
        var response = await Fixture.GroupClient.PostAsync(SearchRoute, ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Count.ShouldBe(1);
        resources[0].TryGetProperty("members", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("displayName", "ascending", new[] { "Alpha", "Bravo", "Charlie", "Delta" })]
    [InlineData("displayName", "descending", new[] { "Delta", "Charlie", "Bravo", "Alpha" })]
    [InlineData(ScimGroupHttpClient.GroupSchemaUrn + ":displayName", "descending", new[] { "Delta", "Charlie", "Bravo", "Alpha" })]
    [InlineData("displayName", "ASCENDING", new[] { "Alpha", "Bravo", "Charlie", "Delta" })]
    [InlineData("displayName", "Descending", new[] { "Delta", "Charlie", "Bravo", "Alpha" })]
    public async Task Search_groups_sorted_by_displayName_returns_groups_in_requested_order(string sortBy, string sortOrder, string[] expected)
    {
        await Fixture.InitializeAsync();
        foreach (var displayName in new[] { "Charlie", "Alpha", "Delta", "Bravo" })
        {
            var (created, _) = await Fixture.GroupClient.CreateGroupAsync(displayName);
            created.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
            sortBy,
            sortOrder
        };
        var response = await Fixture.GroupClient.PostAsync(SearchRoute, ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("Resources").EnumerateArray()
            .Select(r => r.GetProperty("displayName").GetString())
            .ShouldBe(expected);
    }

    [Fact]
    public async Task Search_groups_sorted_by_unsupported_attribute_returns_400_invalidValue()
    {
        await Fixture.InitializeAsync();
        var (created, _) = await Fixture.GroupClient.CreateGroupAsync("Alpha");
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
            sortBy = "externalId"
        };
        var response = await Fixture.GroupClient.PostAsync(SearchRoute, ScimGroupHttpClient.ScimJsonContent(payload));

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
    public async Task Search_groups_with_unsupported_sort_order_returns_400_invalid_value(string sortOrder)
    {
        await Fixture.InitializeAsync();
        var (created, _) = await Fixture.GroupClient.CreateGroupAsync("Alpha");
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var payload = new
        {
            schemas = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
            sortOrder
        };
        var response = await Fixture.GroupClient.PostAsync(SearchRoute, ScimGroupHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
