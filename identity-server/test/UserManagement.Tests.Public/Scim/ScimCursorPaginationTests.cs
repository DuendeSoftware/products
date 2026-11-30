// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Duende.Platform.UserManagement.Scim.Groups;
using Duende.Storage;
using Duende.UserManagement;
using Duende.UserManagement.Membership;
using Duende.UserManagement.Membership.Internal.Storage;
using Duende.UserManagement.Scim;
using Duende.UserManagement.Scim.Internal;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimCursorPaginationTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private static readonly string UserSearchRoute = $"{ScimHttpClient.UsersRoute}/.search";
    private readonly ScimFixture Fixture = new(output, serverFixture);

    [Theory]
    [InlineData("/scim/Users")]
    [InlineData("/scim/Users/.search")]
    [InlineData("/scim/Groups")]
    [InlineData("/scim/Groups/.search")]
    public async Task Cursor_pages_traverse_first_middle_last_and_back_in_the_same_order(string route)
    {
        await Fixture.InitializeAsync();
        var createdIds = await CreateCursorResourcesAsync(route, 5);

        var first = await ReadCursorPageAsync(route, "");
        AssertCursorPage(first, 2, hasNext: true, hasPrevious: false);
        var middle = await ReadCursorPageAsync(route, first.GetProperty("nextCursor").GetString());
        AssertCursorPage(middle, 2, hasNext: true, hasPrevious: true);
        var last = await ReadCursorPageAsync(route, middle.GetProperty("nextCursor").GetString());
        AssertCursorPage(last, 1, hasNext: false, hasPrevious: true);

        GetResourceIds(first).Concat(GetResourceIds(middle)).Concat(GetResourceIds(last))
            .Order(StringComparer.Ordinal).ShouldBe(createdIds.Order(StringComparer.Ordinal));

        var previousMiddle = await ReadCursorPageAsync(route, last.GetProperty("previousCursor").GetString());
        AssertCursorPage(previousMiddle, 2, hasNext: true, hasPrevious: true);
        GetResourceIds(previousMiddle).ShouldBe(GetResourceIds(middle));
        var previousFirst = await ReadCursorPageAsync(route, previousMiddle.GetProperty("previousCursor").GetString());
        AssertCursorPage(previousFirst, 2, hasNext: true, hasPrevious: false);
        GetResourceIds(previousFirst).ShouldBe(GetResourceIds(first));
    }

    [Theory]
    [InlineData("/scim/Groups")]
    [InlineData("/scim/Groups/.search")]
    public async Task Group_cursor_without_sort_uses_storage_order_and_index_keeps_name_order(string route)
    {
        await Fixture.InitializeAsync();
        using var scope = Fixture.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<GroupRepository>();
        var ids = new List<string>();
        foreach (var (storeId, name) in new[]
                 {
                     ("01968712-737f-70bf-a185-2da272266bd4", "Zulu"),
                     ("01968713-737f-70bf-a185-2da272266bd4", "Bravo"),
                     ("01968714-737f-70bf-a185-2da272266bd4", "Alpha")
                 })
        {
            var groupId = GroupId.New();
            var group = Duende.UserManagement.Membership.Internal.Group.Load(
                UuidV7.From(Guid.Parse(storeId)), groupId, GroupName.Create(name), null, null);
            (await repository.CreateAsync(group, TestContext.Current.CancellationToken))
                .ShouldBe(Duende.Storage.Internal.Operations.CreateResult.Success);
            ids.Add(groupId.Value);
        }

        Fixture.GroupClient.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("group-order-client", "scim.read"));

        var first = await ReadCursorPageAsync(route, "");
        var last = await ReadCursorPageAsync(route, first.GetProperty("nextCursor").GetString());
        GetResourceIds(first).Concat(GetResourceIds(last)).ShouldBe(ids);

        using var indexResponse = route.EndsWith("/.search", StringComparison.Ordinal)
            ? await Fixture.GroupClient.PostAsync(route, ScimHttpClient.ScimJsonContent(new { }))
            : await Fixture.GroupClient.GetAsync(route);
        indexResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var indexBody = await JsonDocument.ParseAsync(await indexResponse.Content.ReadAsStreamAsync());
        GetResourceIds(indexBody.RootElement).ShouldBe(ids.AsEnumerable().Reverse());

        using var sortedResponse = route.EndsWith("/.search", StringComparison.Ordinal)
            ? await Fixture.GroupClient.PostAsync(route, ScimHttpClient.ScimJsonContent(new { cursor = "", sortBy = "displayName" }))
            : await Fixture.GroupClient.GetAsync($"{route}?cursor=&sortBy=displayName");
        sortedResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var sortedBody = await JsonDocument.ParseAsync(await sortedResponse.Content.ReadAsStreamAsync());
        GetResourceIds(sortedBody.RootElement).ShouldBe(ids.AsEnumerable().Reverse());
    }

    [Theory]
    [InlineData("/scim/Users")]
    [InlineData("/scim/Users/.search")]
    [InlineData("/scim/Groups")]
    [InlineData("/scim/Groups/.search")]
    public async Task Cursor_empty_results_omit_totals_and_both_cursors(string route)
    {
        await Fixture.InitializeAsync();
        _ = await CreateCursorResourcesAsync(route, 1);
        var attribute = route.StartsWith(ScimGroupHttpClient.GroupsRoute, StringComparison.Ordinal)
            ? "displayName"
            : "userName";

        var page = await ReadCursorPageAsync(route, null, $"{attribute} eq \"no-matching-resource\"");

        AssertCursorPage(page, 0, hasNext: false, hasPrevious: false);
    }

    [Fact]
    public async Task Cursor_get_search_continues_with_a_long_filter()
    {
        await Fixture.InitializeAsync();
        _ = await CreateCursorResourcesAsync(ScimHttpClient.UsersRoute, 2);
        var filter = $"userName pr or userName eq \"{new string('a', 3500)}\"";

        var first = await ReadCursorPageAsync(ScimHttpClient.UsersRoute, "", filter, count: 1);
        AssertCursorPage(first, 1, hasNext: true, hasPrevious: false);

        var second = await ReadCursorPageAsync(
            ScimHttpClient.UsersRoute, first.GetProperty("nextCursor").GetString(), filter, count: 1);
        AssertCursorPage(second, 1, hasNext: false, hasPrevious: true);
    }

    [Fact]
    public async Task Search_accepts_quoted_integer_counts_for_index_pagination()
    {
        await Fixture.InitializeAsync();
        _ = await CreateCursorResourcesAsync(ScimHttpClient.UsersRoute, 2);
        Fixture.GroupClient.SetBearerToken(ScimFixture.CreateAccessToken("scim"));
        _ = await CreateCursorResourcesAsync(ScimGroupHttpClient.GroupsRoute, 2);

        foreach (var (client, route) in new (HttpClient Client, string Route)[]
                 {
                     (Fixture.Client, UserSearchRoute),
                     (Fixture.GroupClient, $"{ScimGroupHttpClient.GroupsRoute}/.search")
                 })
        {
            using var response = await client.PostAsync(
                route,
                ScimHttpClient.ScimJsonContent(new { startIndex = 1, count = "2" }));

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            body.RootElement.GetProperty("itemsPerPage").GetInt32().ShouldBe(2);
        }
    }

    [Fact]
    public async Task Cursor_search_rejects_null_projection_entries_with_scim_errors()
    {
        await Fixture.InitializeAsync();
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("null-projection-client", "scim.read"));
        Fixture.GroupClient.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("null-projection-client", "scim.read"));

        foreach (var (client, route) in new (HttpClient Client, string Route)[]
                 {
                     (Fixture.Client, UserSearchRoute),
                     (Fixture.GroupClient, $"{ScimGroupHttpClient.GroupsRoute}/.search")
                 })
        {
            foreach (var projectionName in new[] { "attributes", "excludedAttributes" })
            {
                var request = new Dictionary<string, object?>
                {
                    ["cursor"] = "",
                    [projectionName] = new string?[] { null }
                };
                using var response = await client.PostAsync(route, ScimHttpClient.ScimJsonContent(request));

                response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
                using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
                body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
            }
        }
    }

    [Fact]
    public async Task Cursor_is_bound_to_count_query_resource_and_caller()
    {
        await Fixture.InitializeAsync();
        _ = await Fixture.Client.CreateUserAsync("cursor-security-1");
        _ = await Fixture.Client.CreateUserAsync("cursor-security-2");
        var callerToken = ScimFixture.CreateAccessTokenForCaller("cursor-security-client", "scim.read");
        Fixture.Client.SetBearerToken(callerToken);
        Fixture.GroupClient.SetBearerToken(callerToken);

        var firstResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor=&count=1");
        firstResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var first = await JsonDocument.ParseAsync(await firstResponse.Content.ReadAsStreamAsync());
        var cursor = first.RootElement.GetProperty("nextCursor").GetString()!;

        var tamperedCursor = (cursor[0] == 'A' ? "B" : "A") + cursor[1..];
        foreach (var invalidCursor in new[] { "malformed!", tamperedCursor })
        {
            using var invalidResponse = await Fixture.Client.GetAsync(
                $"{ScimHttpClient.UsersRoute}?cursor={Uri.EscapeDataString(invalidCursor)}&count=1");
            invalidResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            using var body = await JsonDocument.ParseAsync(await invalidResponse.Content.ReadAsStreamAsync());
            body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCursor");
        }

        var changedCount = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor={cursor}&count=2");
        changedCount.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var body = await JsonDocument.ParseAsync(await changedCount.Content.ReadAsStreamAsync()))
        {
            body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCount");
        }

        var changedFilter = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?cursor={cursor}&count=1&filter=userName%20eq%20%22cursor-security-1%22");
        changedFilter.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var body = await JsonDocument.ParseAsync(await changedFilter.Content.ReadAsStreamAsync()))
        {
            body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCursor");
        }

        var changedSort = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?cursor={cursor}&count=1&sortBy=userName&sortOrder=ascending");
        changedSort.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var body = await JsonDocument.ParseAsync(await changedSort.Content.ReadAsStreamAsync()))
        {
            body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCursor");
        }

        var changedProjection = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?cursor={cursor}&count=1&attributes=userName");
        changedProjection.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var body = await JsonDocument.ParseAsync(await changedProjection.Content.ReadAsStreamAsync()))
        {
            body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCursor");
        }

        var changedResource = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?cursor={cursor}&count=1");
        changedResource.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var body = await JsonDocument.ParseAsync(await changedResource.Content.ReadAsStreamAsync()))
        {
            body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCursor");
        }

        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("another-client", "scim.read"));
        var changedCaller = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor={cursor}&count=1");
        changedCaller.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var body = await JsonDocument.ParseAsync(await changedCaller.Content.ReadAsStreamAsync()))
        {
            body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCursor");
        }

        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));
        var missingCallerIdentity = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor=");
        missingCallerIdentity.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("attributes", "userName", "urn:ietf:params:scim:schemas:core:2.0:User:userName", true)]
    [InlineData("attributes", "urn:ietf:params:scim:schemas:core:2.0:User:userName", "userName", true)]
    [InlineData("excludedAttributes", "userName", "urn:ietf:params:scim:schemas:core:2.0:User:userName", false)]
    [InlineData("excludedAttributes", "urn:ietf:params:scim:schemas:core:2.0:User:userName", "userName", false)]
    public async Task Cursor_accepts_a_projection_name_given_in_its_other_form(
        string parameter, string firstPageName, string nextPageName, bool userNameReturned)
    {
        await Fixture.InitializeAsync();
        _ = await Fixture.Client.CreateUserAsync("cursor-projection-1");
        _ = await Fixture.Client.CreateUserAsync("cursor-projection-2");
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("cursor-projection-client", "scim.read"));

        using var firstResponse = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?cursor=&count=1&{parameter}={firstPageName}");
        firstResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var first = await JsonDocument.ParseAsync(await firstResponse.Content.ReadAsStreamAsync());
        var cursor = first.RootElement.GetProperty("nextCursor").GetString()!;

        using var nextResponse = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?cursor={cursor}&count=1&{parameter}={nextPageName}");

        nextResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var next = await JsonDocument.ParseAsync(await nextResponse.Content.ReadAsStreamAsync());
        next.RootElement.GetProperty("Resources").EnumerateArray().Single()
            .TryGetProperty("userName", out _).ShouldBe(userNameReturned);
    }

    [Fact]
    public async Task Cursor_does_not_grant_access_after_permissions_change()
    {
        await Fixture.InitializeAsync();
        _ = await Fixture.Client.CreateUserAsync("cursor-permission-1");
        _ = await Fixture.Client.CreateUserAsync("cursor-permission-2");
        Fixture.Client.SetBearerToken(
            ScimFixture.CreateAccessTokenForCaller("cursor-permission-client", "scim.read"));

        using var firstResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor=&count=1");
        firstResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var first = await JsonDocument.ParseAsync(await firstResponse.Content.ReadAsStreamAsync());
        var cursor = first.RootElement.GetProperty("nextCursor").GetString()!;

        Fixture.Client.SetBearerToken(
            ScimFixture.CreateAccessTokenForCaller("cursor-permission-client", "scim.write"));
        using var changedPermissions = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?cursor={cursor}&count=1");
        changedPermissions.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Cursor_is_bound_to_each_authenticated_identity()
    {
        Fixture.ConfigureServices = services =>
            services.AddTransient<IClaimsTransformation, AddTestIdentity>();
        await Fixture.InitializeAsync();
        _ = await Fixture.Client.CreateUserAsync("cursor-identity-1");
        _ = await Fixture.Client.CreateUserAsync("cursor-identity-2");
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("shared-client", "scim.read"));
        Fixture.Client.DefaultRequestHeaders.Add("X-Test-Issuer", "https://issuer-one");

        using var firstResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor=&count=1");
        firstResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var first = await JsonDocument.ParseAsync(await firstResponse.Content.ReadAsStreamAsync());
        var cursor = first.RootElement.GetProperty("nextCursor").GetString()!;

        Fixture.Client.DefaultRequestHeaders.Remove("X-Test-Issuer");
        Fixture.Client.DefaultRequestHeaders.Add("X-Test-Issuer", "https://issuer-two");
        using var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor={cursor}&count=1");
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCursor");
    }

    [Fact]
    public async Task Cursor_zero_and_negative_counts_return_only_a_total()
    {
        await Fixture.InitializeAsync();
        _ = await Fixture.Client.CreateUserAsync("cursor-count-zero-1");
        _ = await Fixture.Client.CreateUserAsync("cursor-count-zero-2");
        _ = await Fixture.GroupClient.CreateGroupAsync("cursor-count-zero-group");
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("cursor-count-client", "scim.read"));
        Fixture.GroupClient.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("cursor-count-client", "scim.read"));

        foreach (var (client, route) in new (HttpClient Client, string Route)[]
                 {
                     (Fixture.Client, ScimHttpClient.UsersRoute),
                     (Fixture.GroupClient, ScimGroupHttpClient.GroupsRoute)
                 })
        {
            foreach (var count in new[] { "0", "-2" })
            {
                using var getResponse = await client.GetAsync($"{route}?cursor=&count={count}");
                getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
                using var getBody = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
                getBody.RootElement.GetProperty("totalResults").GetInt32().ShouldBeGreaterThan(0);
                getBody.RootElement.GetProperty("itemsPerPage").GetInt32().ShouldBe(0);
                getBody.RootElement.GetProperty("Resources").GetArrayLength().ShouldBe(0);
                getBody.RootElement.TryGetProperty("nextCursor", out _).ShouldBeFalse();
                getBody.RootElement.TryGetProperty("previousCursor", out _).ShouldBeFalse();
                getBody.RootElement.TryGetProperty("startIndex", out _).ShouldBeFalse();

                using var postResponse = await client.PostAsync(
                    $"{route}/.search",
                    ScimHttpClient.ScimJsonContent(new
                    {
                        schemas = new[] { ScimHttpClient.SearchRequestSchemaUrn },
                        cursor = "",
                        count = int.Parse(count)
                    }));
                postResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
                using var postBody = await JsonDocument.ParseAsync(await postResponse.Content.ReadAsStreamAsync());
                postBody.RootElement.GetProperty("totalResults").GetInt32().ShouldBeGreaterThan(0);
                postBody.RootElement.GetProperty("itemsPerPage").GetInt32().ShouldBe(0);
                postBody.RootElement.GetProperty("Resources").GetArrayLength().ShouldBe(0);
                postBody.RootElement.TryGetProperty("nextCursor", out _).ShouldBeFalse();
                postBody.RootElement.TryGetProperty("previousCursor", out _).ShouldBeFalse();
                postBody.RootElement.TryGetProperty("startIndex", out _).ShouldBeFalse();
            }
        }
    }

    [Fact]
    public async Task Cursor_count_above_max_page_size_still_returns_invalid_count()
    {
        await Fixture.InitializeAsync();
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("cursor-count-client", "scim.read"));

        using var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor=&count=100000");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var getBody = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        getBody.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCount");
    }

    [Fact]
    public async Task Cursor_longer_than_the_length_limit_is_rejected()
    {
        await Fixture.InitializeAsync();
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("cursor-length-client", "scim.read"));
        Fixture.GroupClient.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("cursor-length-client", "scim.read"));
        var overLongCursor = new string('A', ScimPagination.MaxCursorLength + 1);

        foreach (var (client, route) in new (HttpClient Client, string Route)[]
                 {
                     (Fixture.Client, ScimHttpClient.UsersRoute),
                     (Fixture.GroupClient, ScimGroupHttpClient.GroupsRoute)
                 })
        {
            using var getResponse = await client.GetAsync(
                $"{route}?cursor={Uri.EscapeDataString(overLongCursor)}&count=1");
            getResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            using var getBody = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
            getBody.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCursor");

            using var postResponse = await client.PostAsync(
                $"{route}/.search",
                ScimHttpClient.ScimJsonContent(new
                {
                    schemas = new[] { ScimHttpClient.SearchRequestSchemaUrn },
                    cursor = overLongCursor,
                    count = 1
                }));
            postResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            using var postBody = await JsonDocument.ParseAsync(await postResponse.Content.ReadAsStreamAsync());
            postBody.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCursor");
        }
    }

    [Fact]
    public async Task Cursor_stays_within_length_limit_for_a_long_caller_client_id()
    {
        await Fixture.InitializeAsync();
        var longClientId = new string('c', 3000);
        _ = await Fixture.Client.CreateUserAsync("cursor-long-client-id-1");
        _ = await Fixture.Client.CreateUserAsync("cursor-long-client-id-2");
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller(longClientId, "scim.read"));

        var first = await ReadCursorPageAsync(ScimHttpClient.UsersRoute, "", count: 1);
        AssertCursorPage(first, 1, hasNext: true, hasPrevious: false);
        var cursor = first.GetProperty("nextCursor").GetString()!;
        cursor.Length.ShouldBeLessThan(ScimPagination.MaxCursorLength);

        var second = await ReadCursorPageAsync(ScimHttpClient.UsersRoute, cursor, count: 1);
        AssertCursorPage(second, 1, hasNext: false, hasPrevious: true);
    }

    [Fact]
    public async Task Cursor_and_start_index_cannot_be_combined()
    {
        await Fixture.InitializeAsync();
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("cursor-selector-client", "scim.read"));

        using var conflictingSelectors = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?cursor=&startIndex=1");
        conflictingSelectors.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var listError = await JsonDocument.ParseAsync(await conflictingSelectors.Content.ReadAsStreamAsync());
        listError.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");

        using var conflictingSearchSelectors = await Fixture.Client.PostAsync(
            UserSearchRoute,
            ScimHttpClient.ScimJsonContent(new { cursor = "", startIndex = 1 }));
        conflictingSearchSelectors.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var searchError = await JsonDocument.ParseAsync(await conflictingSearchSelectors.Content.ReadAsStreamAsync());
        searchError.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task Configured_max_results_applies_to_index_and_cursor_pages()
    {
        Fixture.ConfigureScimCapabilities = options => options.MaxResults = 1;
        await Fixture.InitializeAsync();
        _ = await Fixture.Client.CreateUserAsync("cursor-limit-1");
        _ = await Fixture.Client.CreateUserAsync("cursor-limit-2");
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("cursor-limit-client", "scim.read"));

        var configResponse = await Fixture.Client.GetAsync("/scim/ServiceProviderConfig");
        configResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using (var config = await JsonDocument.ParseAsync(await configResponse.Content.ReadAsStreamAsync()))
        {
            var pagination = config.RootElement.GetProperty("pagination");
            pagination.GetProperty("maxPageSize").GetInt32().ShouldBe(1);
            pagination.GetProperty("defaultPageSize").GetInt32().ShouldBe(1);
        }

        var indexResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?count=2");
        indexResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using (var indexPage = await JsonDocument.ParseAsync(await indexResponse.Content.ReadAsStreamAsync()))
        {
            indexPage.RootElement.GetProperty("itemsPerPage").GetInt32().ShouldBe(1);
            indexPage.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(2);
        }

        var defaultCursorResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor=");
        defaultCursorResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using (var defaultCursorPage =
               await JsonDocument.ParseAsync(await defaultCursorResponse.Content.ReadAsStreamAsync()))
        {
            defaultCursorPage.RootElement.GetProperty("itemsPerPage").GetInt32().ShouldBe(1);
            defaultCursorPage.RootElement.GetProperty("nextCursor").GetString().ShouldNotBeNullOrEmpty();
        }

        var cursorResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor=&count=2");
        cursorResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var cursorError = await JsonDocument.ParseAsync(await cursorResponse.Content.ReadAsStreamAsync());
        cursorError.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCount");

        using var invalidCount = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?cursor=&count=2147483648");
        invalidCount.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var invalidCountBody = await JsonDocument.ParseAsync(await invalidCount.Content.ReadAsStreamAsync());
        invalidCountBody.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCount");

        using var overflowingSearchCount = await Fixture.Client.PostAsync(
            UserSearchRoute,
            ScimHttpClient.ScimJsonContent(new { cursor = "", count = 2147483648L }));
        overflowingSearchCount.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var overflowingSearchCountBody =
            await JsonDocument.ParseAsync(await overflowingSearchCount.Content.ReadAsStreamAsync());
        overflowingSearchCountBody.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidCount");
    }

    [Theory]
    [InlineData(1.0, 1)]
    [InlineData(1.5, 2)]
    public async Task Cursor_expiration_uses_advertised_lifetime(double configuredSeconds, int advertisedSeconds)
    {
        var timeout = TimeSpan.FromSeconds(configuredSeconds);
        var timeProvider = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00.990Z"));
        Fixture.ConfigureServices = services => services.AddSingleton<TimeProvider>(timeProvider);
        Fixture.ConfigureScimCapabilities = options => options.CursorTimeout = timeout;
        await Fixture.InitializeAsync();
        _ = await Fixture.Client.CreateUserAsync("cursor-expire-1");
        _ = await Fixture.Client.CreateUserAsync("cursor-expire-2");
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("cursor-expire-client", "scim.read"));

        var firstResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor=&count=1");
        firstResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var first = await JsonDocument.ParseAsync(await firstResponse.Content.ReadAsStreamAsync());
        var cursor = first.RootElement.GetProperty("nextCursor").GetString()!;

        using var configResponse = await Fixture.Client.GetAsync("/scim/ServiceProviderConfig");
        configResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var config = await JsonDocument.ParseAsync(await configResponse.Content.ReadAsStreamAsync());
        config.RootElement.GetProperty("pagination").GetProperty("cursorTimeout").GetInt32()
            .ShouldBe(advertisedSeconds);

        timeProvider.Advance(TimeSpan.FromSeconds(advertisedSeconds) - TimeSpan.FromTicks(1));
        using var lastValidResponse = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?cursor={cursor}&count=1");
        lastValidResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        timeProvider.Advance(TimeSpan.FromTicks(1));
        var expiredResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor={cursor}&count=1");
        expiredResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var expired = await JsonDocument.ParseAsync(await expiredResponse.Content.ReadAsStreamAsync());
        expired.RootElement.GetProperty("scimType").GetString().ShouldBe("expiredCursor");
    }

    [Fact]
    public async Task Cursor_query_does_not_count_total_results()
    {
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        Fixture.ConfigureServices = services =>
            services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs)));
        await Fixture.InitializeAsync();
        _ = await Fixture.Client.CreateUserAsync("cursor-count-query-1");
        _ = await Fixture.Client.CreateUserAsync("cursor-count-query-2");
        _ = await Fixture.GroupClient.CreateGroupAsync("cursor-count-query-group");
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("cursor-query-client", "scim.read"));
        Fixture.GroupClient.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("cursor-query-client", "scim.read"));

        logs.Clear();
        using var cursorResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?cursor=&count=1");
        cursorResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertTotalCountQuery(logs, expected: false);

        logs.Clear();
        using var groupCursorResponse = await Fixture.GroupClient.GetAsync(
            $"{ScimGroupHttpClient.GroupsRoute}?cursor=&count=1");
        groupCursorResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertTotalCountQuery(logs, expected: false);

        logs.Clear();
        using var indexResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?count=1");
        indexResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertTotalCountQuery(logs, expected: true);
    }

    [Fact]
    public async Task Invalid_max_results_configuration_fails_options_validation()
    {
        Fixture.ConfigureScimCapabilities = options => options.MaxResults = 0;
        await Fixture.InitializeAsync();

        Should.Throw<OptionsValidationException>(() =>
            Fixture.Services.GetRequiredService<IOptions<ScimOptions>>().Value);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(2_147_483_648L)]
    public async Task Invalid_cursor_timeout_fails_options_validation(long seconds)
    {
        Fixture.ConfigureScimCapabilities = options => options.CursorTimeout = TimeSpan.FromSeconds(seconds);
        await Fixture.InitializeAsync();

        Should.Throw<OptionsValidationException>(() =>
            Fixture.Services.GetRequiredService<IOptions<ScimOptions>>().Value);
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private sealed class AddTestIdentity(IHttpContextAccessor accessor) : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            var issuer = accessor.HttpContext?.Request.Headers["X-Test-Issuer"].ToString();
            if (!string.IsNullOrEmpty(issuer))
            {
                principal.AddIdentity(new ClaimsIdentity(
                    [new Claim("iss", issuer), new Claim("sub", "same-subject")],
                    authenticationType: "test"));
            }

            return Task.FromResult(principal);
        }
    }

    private async Task<List<string>> CreateCursorResourcesAsync(string route, int count)
    {
        var ids = new List<string>();
        for (var index = 0; index < count; index++)
        {
            if (route.StartsWith(ScimGroupHttpClient.GroupsRoute, StringComparison.Ordinal))
            {
                var (response, body) = await Fixture.GroupClient.CreateGroupAsync($"cursor-group-{index}");
                using (response)
                using (body)
                {
                    response.StatusCode.ShouldBe(HttpStatusCode.Created);
                    ids.Add(ScimGroupHttpClient.GetGroupId(body));
                }
            }
            else
            {
                ids.Add(await Fixture.CreateUserAsync($"cursor-user-{index}"));
            }
        }

        var token = ScimFixture.CreateAccessTokenForCaller("cursor-pagination-client", "scim.read");
        Fixture.Client.SetBearerToken(token);
        Fixture.GroupClient.SetBearerToken(token);
        return ids;
    }

    private async Task<JsonElement> ReadCursorPageAsync(
        string route,
        string? cursor,
        string? filter = null,
        int count = 2)
    {
        HttpClient client = route.StartsWith(ScimGroupHttpClient.GroupsRoute, StringComparison.Ordinal)
            ? Fixture.GroupClient
            : Fixture.Client;
        using var response = route.EndsWith("/.search", StringComparison.Ordinal)
            ? await client.PostAsync(route, ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.SearchRequestSchemaUrn },
                cursor,
                count,
                filter
            }))
            : await client.GetAsync(
                $"{route}?cursor={Uri.EscapeDataString(cursor ?? "")}&count={count}&filter={Uri.EscapeDataString(filter ?? "")}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.Clone();
    }

    private static void AssertCursorPage(JsonElement page, int count, bool hasNext, bool hasPrevious)
    {
        page.GetProperty("itemsPerPage").GetInt32().ShouldBe(count);
        page.GetProperty("Resources").GetArrayLength().ShouldBe(count);
        page.TryGetProperty("startIndex", out _).ShouldBeFalse();
        page.TryGetProperty("totalResults", out _).ShouldBeFalse();
        page.TryGetProperty("nextCursor", out var next).ShouldBe(hasNext);
        page.TryGetProperty("previousCursor", out var previous).ShouldBe(hasPrevious);
        if (hasNext)
        {
            next.GetString()!.ShouldMatch("^[A-Za-z0-9._~-]+$");
        }

        if (hasPrevious)
        {
            previous.GetString()!.ShouldMatch("^[A-Za-z0-9._~-]+$");
        }
    }

    private static string[] GetResourceIds(JsonElement page) =>
        page.GetProperty("Resources").EnumerateArray()
            .Select(resource => resource.GetProperty("id").GetString()!).ToArray();

    private static void AssertTotalCountQuery(FakeLogCollector logs, bool expected)
    {
        // SQLite embeds index totals in the paging SQL, so operation metrics cannot detect this count.
        // Observe its SQL logs with a positive index control, without depending on aliases or formatting.
        var queries = logs.GetSnapshot()
            .Where(record =>
                record.Category?.StartsWith("Duende.Storage.Sqlite.", StringComparison.Ordinal) == true &&
                record.Id.Name is "ExecutingQuery" or "ExecutingSql")
            .ToArray();
        queries.ShouldNotBeEmpty();
        queries.Any(record => Regex.IsMatch(
            record.Message, @"\bCOUNT\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            .ShouldBe(expected);
    }
}
