// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Duende.Platform.UserManagement.Scim.Groups;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim.Compatibility;

public sealed class OktaSpecTests(ITestOutputHelper output, WebServerFixture serverFixture) : IAsyncLifetime
{
    private const string UserName = "River.Chen@example.test";
    private readonly ScimFixture _fixture = new(output, serverFixture);
    private static Ct Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await _fixture.RegisterScimUserSchemaAsync();
        _fixture.Client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(ScimHttpClient.ScimContentType));
    }

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static object Profile => new
    {
        schemas = new[] { ScimHttpClient.UserSchemaUrn },
        userName = UserName,
        name = new { givenName = "River", familyName = "Chen" },
        emails = new[] { new { primary = true, value = UserName, type = "work" } },
        displayName = "River Chen",
        active = true
    };

    [Fact]
    public async Task Listed_user_can_be_retrieved_by_the_returned_id()
    {
        var seededId = await _fixture.CreateUserAsync(UserName, Profile);
        using var page = await _fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?count=1&startIndex=1", Ct);
        var list = await ReadAsync(page, HttpStatusCode.OK);
        var listed = AssertList(list, 1).EnumerateArray().Single();
        AssertProfile(listed);
        var id = listed.GetProperty("id").GetString();
        id.ShouldBe(seededId);

        using var get = await _fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}", Ct);
        var user = await ReadAsync(get, HttpStatusCode.OK);
        AssertProfile(user);
        user.GetProperty("id").GetString().ShouldBe(id);
    }

    [Fact]
    public async Task Missing_username_returns_an_empty_list()
    {
        _ = await _fixture.CreateUserAsync(UserName);
        await AssertMissingUserAsync("absent@example.test");
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData(ScimHttpClient.ScimContentType)]
    public async Task Created_user_persists_and_remains_the_only_case_insensitive_match(string contentType)
    {
        await AssertMissingUserAsync(UserName);

        var json = JsonSerializer.Serialize(Profile);
        using var content = new StringContent(json, Encoding.UTF8, contentType);
        using var create = await _fixture.Client.PostAsync(ScimHttpClient.UsersRoute, content, Ct);
        var created = await ReadAsync(create, HttpStatusCode.Created);
        AssertProfile(created);
        var id = created.GetProperty("id").GetString();
        id.ShouldNotBeNullOrWhiteSpace();

        using var get = await _fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}", Ct);
        var stored = await ReadAsync(get, HttpStatusCode.OK);
        AssertProfile(stored);
        stored.GetProperty("id").GetString().ShouldBe(id);

        using var duplicateContent = new StringContent(json, Encoding.UTF8, contentType);
        using var duplicate = await _fixture.Client.PostAsync(ScimHttpClient.UsersRoute, duplicateContent, Ct);
        var conflict = await ReadAsync(duplicate, HttpStatusCode.Conflict);
        AssertSchema(conflict, ScimHttpClient.ErrorSchemaUrn);
        conflict.GetProperty("status").GetString().ShouldBe("409");

        using var lookup = await _fixture.Client.GetAsync(Filter(UserName.ToUpperInvariant()), Ct);
        var match = AssertList(await ReadAsync(lookup, HttpStatusCode.OK), 1).EnumerateArray().Single();
        match.GetProperty("userName").GetString().ShouldBe(UserName);
        match.GetProperty("id").GetString().ShouldBe(id);
    }

    [Fact]
    public async Task Groups_can_be_listed_without_a_filter()
    {
        var id = await _fixture.CreateGroupAsync("Engineering");
        using var get = await _fixture.Client.GetAsync(ScimGroupHttpClient.GroupsRoute, Ct);
        var group = AssertList(await ReadAsync(get, HttpStatusCode.OK), 1).EnumerateArray().Single();
        AssertSchema(group, ScimHttpClient.GroupSchemaUrn);
        group.GetProperty("id").GetString().ShouldBe(id);
    }

    [Theory]
    [InlineData("010101001010101011001010101011")]
    [InlineData("00919288221112222")]
    public async Task Invalid_user_id_returns_a_generic_not_found_error(string id)
    {
        using var get = await _fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}", Ct);
        AssertError(await ReadAsync(get, HttpStatusCode.NotFound), "404", id);
    }

    [Fact]
    public async Task Malformed_authorization_returns_a_generic_unauthorized_error()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Filter(UserName.ToUpperInvariant()));
        request.Headers.Authorization = new AuthenticationHeaderValue("non-token");
        using var response = await _fixture.Client.SendAsync(request, Ct);
        AssertError(await ReadAsync(response, HttpStatusCode.Unauthorized), "401", "non-token");
    }

    private async Task AssertMissingUserAsync(string userName)
    {
        using var get = await _fixture.Client.GetAsync(Filter(userName), Ct);
        _ = AssertList(await ReadAsync(get, HttpStatusCode.OK), 0);
    }

    private static string Filter(string userName) =>
        $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString($"userName eq \"{userName}\"")}";

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe(ScimHttpClient.ScimContentType);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static void AssertSchema(JsonElement body, string schema) =>
        body.GetProperty("schemas").EnumerateArray().Select(item => item.GetString()).ShouldContain(schema);

    private static JsonElement AssertList(JsonElement list, int count)
    {
        AssertSchema(list, ScimHttpClient.ListResponseSchemaUrn);
        list.GetProperty("startIndex").GetInt32().ShouldBe(1);
        list.GetProperty("totalResults").GetInt32().ShouldBe(count);
        list.GetProperty("itemsPerPage").GetInt32().ShouldBe(count);
        var resources = list.GetProperty("Resources");
        resources.GetArrayLength().ShouldBe(count);
        return resources;
    }

    private static void AssertProfile(JsonElement user)
    {
        AssertSchema(user, ScimHttpClient.UserSchemaUrn);
        user.GetProperty("userName").GetString().ShouldBe(UserName);
        user.GetProperty("active").GetBoolean().ShouldBeTrue();
        user.GetProperty("displayName").GetString().ShouldBe("River Chen");
        var name = user.GetProperty("name");
        name.GetProperty("givenName").GetString().ShouldBe("River");
        name.GetProperty("familyName").GetString().ShouldBe("Chen");
        var email = user.GetProperty("emails").EnumerateArray().Single();
        email.GetProperty("value").GetString().ShouldBe(UserName);
        email.GetProperty("primary").GetBoolean().ShouldBeTrue();
        email.GetProperty("type").GetString().ShouldBe("work");
    }

    private static void AssertError(JsonElement error, string status, string rejectedInput)
    {
        AssertSchema(error, ScimHttpClient.ErrorSchemaUrn);
        error.GetProperty("status").GetString().ShouldBe(status);
        var detail = error.GetProperty("detail").GetString();
        detail.ShouldNotBeNullOrWhiteSpace();
        detail.ShouldNotContain(rejectedInput);
    }
}
