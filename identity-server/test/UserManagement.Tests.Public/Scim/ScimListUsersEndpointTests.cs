// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimListUsersEndpointTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);

    [Fact]
    public async Task List_users_returns_200_with_list_response_shape()
    {
        await Fixture.InitializeAsync();
        var (created, _) = await Fixture.Client.CreateUserAsync("alice");
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(ScimHttpClient.UsersRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var schemas = body.RootElement.GetProperty("schemas").EnumerateArray()
            .Select(e => e.GetString()).ToList();
        schemas.ShouldContain(ScimHttpClient.ListResponseSchemaUrn);
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBeGreaterThanOrEqualTo(1);
        body.RootElement.GetProperty("startIndex").GetInt32().ShouldBe(1);
        _ = body.RootElement.GetProperty("itemsPerPage");
        _ = body.RootElement.GetProperty("Resources");
    }

    [Fact]
    public async Task List_users_returns_empty_list_when_no_users()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync(ScimHttpClient.UsersRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(0);
        body.RootElement.GetProperty("Resources").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task List_users_with_filter_by_custom_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (a, _) = await Fixture.Client.CreateUserAsync("alice", new { department = "engineering" });
        var (b, _) = await Fixture.Client.CreateUserAsync("bob", new { department = "marketing" });
        a.StatusCode.ShouldBe(HttpStatusCode.Created);
        b.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter=department eq \"engineering\"");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(1);
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources[0].GetProperty("department").GetString().ShouldBe("engineering");
    }

    [Fact]
    public async Task List_users_filtered_by_case_exact_attribute_with_different_casing_returns_no_match()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync(
            "externalRef",
            new ScalarAttributeType(ScalarDataType.String, Casing: AttributeCasing.Sensitive),
            "External reference");
        var (created, _) = await Fixture.Client.CreateUserAsync("alice", new { externalRef = "Ref-ABC" });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("externalRef eq \"REF-ABC\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task List_users_filtered_by_case_exact_attribute_with_exact_casing_returns_match()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync(
            "externalRef",
            new ScalarAttributeType(ScalarDataType.String, Casing: AttributeCasing.Sensitive),
            "External reference");
        var (created, _) = await Fixture.Client.CreateUserAsync("alice", new { externalRef = "Ref-ABC" });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("externalRef eq \"Ref-ABC\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(1);
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources[0].GetProperty("externalRef").GetString().ShouldBe("Ref-ABC");
    }

    [Fact]
    public async Task List_users_filtered_by_case_exact_attribute_starts_with_different_casing_returns_no_match()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync(
            "externalRef",
            new ScalarAttributeType(ScalarDataType.String, Casing: AttributeCasing.Sensitive),
            "External reference");
        var (created, _) = await Fixture.Client.CreateUserAsync("alice", new { externalRef = "Ref-ABC" });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("externalRef sw \"ref-\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task List_users_filtered_by_case_exact_attribute_contains_different_casing_returns_no_match()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync(
            "externalRef",
            new ScalarAttributeType(ScalarDataType.String, Casing: AttributeCasing.Sensitive),
            "External reference");
        var (created, _) = await Fixture.Client.CreateUserAsync("alice", new { externalRef = "Ref-ABC" });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("externalRef co \"abc\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task List_users_filtered_by_non_case_exact_attribute_ignores_case()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");
        var (created, _) = await Fixture.Client.CreateUserAsync("alice", new { department = "Engineering" });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("department eq \"ENGINEERING\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(1);
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources[0].GetProperty("department").GetString().ShouldBe("Engineering");
    }

    [Fact]
    public async Task List_users_filtered_by_case_exact_complex_sub_attribute_with_different_casing_returns_no_match()
    {
        await Fixture.InitializeAsync();
        var entryType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("code")] = ComplexAttributeProperty.Of(
                new ScalarAttributeType(ScalarDataType.String, Casing: AttributeCasing.Sensitive))
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("entry", entryType, "Entry");
        var (created, _) = await Fixture.Client.CreateUserAsync(
            "alice", new { entry = new { code = "Code-1" } });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("entry.code eq \"CODE-1\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task List_users_filtered_by_case_exact_complex_sub_attribute_with_exact_casing_returns_match()
    {
        await Fixture.InitializeAsync();
        var entryType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("code")] = ComplexAttributeProperty.Of(
                new ScalarAttributeType(ScalarDataType.String, Casing: AttributeCasing.Sensitive))
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("entry", entryType, "Entry");
        var (created, _) = await Fixture.Client.CreateUserAsync(
            "alice", new { entry = new { code = "Code-1" } });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("entry.code eq \"Code-1\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task List_users_filtered_by_case_exact_user_name_with_different_casing_returns_no_match()
    {
        await Fixture.InitializeAsync();
        await Fixture.MakeUserNameCaseExactAsync();
        var (created, _) = await Fixture.Client.CreateUserAsync("Alice-Smith");
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("userName eq \"alice-smith\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task List_users_filtered_by_case_exact_user_name_with_exact_casing_returns_match()
    {
        await Fixture.InitializeAsync();
        await Fixture.MakeUserNameCaseExactAsync();
        var (created, _) = await Fixture.Client.CreateUserAsync("Alice-Smith");
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("userName eq \"Alice-Smith\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(1);
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources[0].GetProperty("userName").GetString().ShouldBe("Alice-Smith");
    }

    [Fact]
    public async Task List_users_with_invalid_filter_returns_400()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?filter=!!!invalid");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter");
    }

    [Fact]
    public async Task List_users_with_pagination_startIndex_and_count()
    {
        await Fixture.InitializeAsync();
        var (r1, _) = await Fixture.Client.CreateUserAsync("user1");
        var (r2, _) = await Fixture.Client.CreateUserAsync("user2");
        var (r3, _) = await Fixture.Client.CreateUserAsync("user3");
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);
        r3.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?startIndex=2&count=1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("startIndex").GetInt32().ShouldBe(2);
        body.RootElement.GetProperty("itemsPerPage").GetInt32().ShouldBe(1);
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task List_users_with_count_zero_is_clamped_to_1()
    {
        await Fixture.InitializeAsync();
        var (r, _) = await Fixture.Client.CreateUserAsync("alice");
        r.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?count=0");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("itemsPerPage").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task List_users_with_sortBy_custom_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (r1, _) = await Fixture.Client.CreateUserAsync("charlie", new { department = "zebra" });
        var (r2, _) = await Fixture.Client.CreateUserAsync("alice", new { department = "alpha" });
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?sortBy=department&sortOrder=ascending");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Count.ShouldBeGreaterThanOrEqualTo(2);
        var first = resources[0].GetProperty("department").GetString()!;
        var second = resources[1].GetProperty("department").GetString()!;
        string.CompareOrdinal(first, second).ShouldBeLessThanOrEqualTo(0);
    }

    [Fact]
    public async Task List_users_sorted_by_externalId_without_backing_definition_returns_400_invalidValue()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?sortBy=externalId");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task List_users_sorted_by_externalId_with_mixed_case_backing_definition_orders_results()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("ExternalId", ScalarDataType.String, "SCIM externalId");

        var (r1, _) = await Fixture.Client.CreateUserAsync("charlie", "ext-b");
        var (r2, _) = await Fixture.Client.CreateUserAsync("alice", "ext-a");
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?sortBy=externalId&sortOrder=ascending");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var externalIds = body.RootElement.GetProperty("Resources").EnumerateArray()
            .Select(r => r.GetProperty("externalId").GetString())
            .ToList();
        externalIds.ShouldBe(["ext-a", "ext-b"]);
    }

    [Fact]
    public async Task List_users_filtered_by_externalId_without_backing_definition_returns_400_invalidFilter()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("externalId eq \"x\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter");
    }

    [Fact]
    public async Task List_users_filtered_by_externalId_with_default_scim_user_schema_returns_match()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (r1, _) = await Fixture.Client.CreateUserAsync("charlie", "ext-b");
        var (r2, _) = await Fixture.Client.CreateUserAsync("alice", "ext-a");
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("externalId eq \"ext-a\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Count.ShouldBe(1);
        resources[0].GetProperty("externalId").GetString().ShouldBe("ext-a");
    }

    [Fact]
    public async Task List_users_filtered_by_externalId_ignores_case()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (r1, _) = await Fixture.Client.CreateUserAsync("charlie", "ext-b");
        var (r2, _) = await Fixture.Client.CreateUserAsync("alice", "ext-a");
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString("externalId eq \"EXT-A\"")}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Count.ShouldBe(1);
        resources[0].GetProperty("externalId").GetString().ShouldBe("ext-a");
    }

    [Fact]
    public async Task List_users_with_sortOrder_descending()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (r1, _) = await Fixture.Client.CreateUserAsync("alice", new { department = "alpha" });
        var (r2, _) = await Fixture.Client.CreateUserAsync("charlie", new { department = "zebra" });
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?sortBy=department&sortOrder=descending");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Count.ShouldBeGreaterThanOrEqualTo(2);
        var first = resources[0].GetProperty("department").GetString()!;
        var second = resources[1].GetProperty("department").GetString()!;
        string.CompareOrdinal(first, second).ShouldBeGreaterThanOrEqualTo(0);
    }

    [Theory]
    [InlineData("ASCENDING", new[] { "alpha", "zebra" })]
    [InlineData("Descending", new[] { "zebra", "alpha" })]
    public async Task List_users_with_sort_order_in_any_letter_case(string sortOrder, string[] expected)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (r1, _) = await Fixture.Client.CreateUserAsync("alice", new { department = "alpha" });
        var (r2, _) = await Fixture.Client.CreateUserAsync("charlie", new { department = "zebra" });
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?sortBy=department&sortOrder={sortOrder}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("Resources").EnumerateArray()
            .Select(r => r.GetProperty("department").GetString())
            .ShouldBe(expected);
    }

    [Fact]
    public async Task List_users_sorted_descending_by_custom_attribute_puts_users_without_the_attribute_first()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (rAlice, _) = await Fixture.Client.CreateUserAsync("alice", new { department = "alpha" });
        var (rBob, _) = await Fixture.Client.CreateUserAsync("bob", new { department = "bravo" });
        var (rCharlie, _) = await Fixture.Client.CreateUserAsync("charlie", new { department = "charlie-dept" });
        var (rDave, _) = await Fixture.Client.CreateUserAsync("dave");
        var (rErin, _) = await Fixture.Client.CreateUserAsync("erin");
        rAlice.StatusCode.ShouldBe(HttpStatusCode.Created);
        rBob.StatusCode.ShouldBe(HttpStatusCode.Created);
        rCharlie.StatusCode.ShouldBe(HttpStatusCode.Created);
        rDave.StatusCode.ShouldBe(HttpStatusCode.Created);
        rErin.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?sortBy=department&sortOrder=descending&count=100");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var userNames = body.RootElement.GetProperty("Resources").EnumerateArray()
            .Select(r => r.GetProperty("userName").GetString())
            .ToList();

        // RFC 7644 3.4.2.3: descending puts users without the attribute (NULL) first, in any order between them.
        userNames.Count.ShouldBe(5);
        userNames.Take(2).ShouldBe(["dave", "erin"], ignoreOrder: true);
        userNames.Skip(2).ShouldBe(["charlie", "bob", "alice"]);
    }

    [Fact]
    public async Task List_users_sorted_ascending_by_custom_attribute_puts_users_without_the_attribute_last()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (rAlice, _) = await Fixture.Client.CreateUserAsync("alice", new { department = "alpha" });
        var (rBob, _) = await Fixture.Client.CreateUserAsync("bob", new { department = "bravo" });
        var (rCharlie, _) = await Fixture.Client.CreateUserAsync("charlie", new { department = "charlie-dept" });
        var (rDave, _) = await Fixture.Client.CreateUserAsync("dave");
        var (rErin, _) = await Fixture.Client.CreateUserAsync("erin");
        rAlice.StatusCode.ShouldBe(HttpStatusCode.Created);
        rBob.StatusCode.ShouldBe(HttpStatusCode.Created);
        rCharlie.StatusCode.ShouldBe(HttpStatusCode.Created);
        rDave.StatusCode.ShouldBe(HttpStatusCode.Created);
        rErin.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?sortBy=department&sortOrder=ascending&count=100");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var userNames = body.RootElement.GetProperty("Resources").EnumerateArray()
            .Select(r => r.GetProperty("userName").GetString())
            .ToList();

        // RFC 7644 3.4.2.3: ascending puts users without the attribute (NULL) last, in any order between them.
        userNames.Count.ShouldBe(5);
        userNames.Take(3).ShouldBe(["alice", "bob", "charlie"]);
        userNames.Skip(3).ShouldBe(["dave", "erin"], ignoreOrder: true);
    }

    [Fact]
    public async Task List_users_sorted_descending_by_custom_attribute_with_page_number_paging_returns_each_user_once()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (rAlice, _) = await Fixture.Client.CreateUserAsync("alice", new { department = "alpha" });
        var (rBob, _) = await Fixture.Client.CreateUserAsync("bob", new { department = "bravo" });
        var (rCharlie, _) = await Fixture.Client.CreateUserAsync("charlie", new { department = "charlie-dept" });
        var (rDave, _) = await Fixture.Client.CreateUserAsync("dave");
        var (rErin, _) = await Fixture.Client.CreateUserAsync("erin");
        rAlice.StatusCode.ShouldBe(HttpStatusCode.Created);
        rBob.StatusCode.ShouldBe(HttpStatusCode.Created);
        rCharlie.StatusCode.ShouldBe(HttpStatusCode.Created);
        rDave.StatusCode.ShouldBe(HttpStatusCode.Created);
        rErin.StatusCode.ShouldBe(HttpStatusCode.Created);

        var userNames = new List<string>();
        for (var startIndex = 1; ; startIndex += 2)
        {
            var response = await Fixture.Client.GetAsync(
                $"{ScimHttpClient.UsersRoute}?sortBy=department&sortOrder=descending&startIndex={startIndex}&count=2");
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
            if (resources.Count == 0)
            {
                break;
            }

            userNames.AddRange(resources.Select(r => r.GetProperty("userName").GetString()!));
        }

        userNames.Count.ShouldBe(5);
        userNames.Distinct().Count().ShouldBe(5);
        userNames.ToHashSet().SetEquals(["alice", "bob", "charlie", "dave", "erin"]).ShouldBeTrue();

        // RFC 7644 3.4.2.3: descending puts users without the attribute (NULL) first, in any order between them.
        userNames.Take(2).ShouldBe(["dave", "erin"], ignoreOrder: true);
        userNames.Skip(2).ShouldBe(["charlie", "bob", "alice"]);
    }

    [Fact]
    public async Task List_users_sorted_descending_by_custom_attribute_with_cursor_paging_returns_each_user_once()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (rAlice, _) = await Fixture.Client.CreateUserAsync("alice", new { department = "alpha" });
        var (rBob, _) = await Fixture.Client.CreateUserAsync("bob", new { department = "bravo" });
        var (rCharlie, _) = await Fixture.Client.CreateUserAsync("charlie", new { department = "charlie-dept" });
        var (rDave, _) = await Fixture.Client.CreateUserAsync("dave");
        var (rErin, _) = await Fixture.Client.CreateUserAsync("erin");
        rAlice.StatusCode.ShouldBe(HttpStatusCode.Created);
        rBob.StatusCode.ShouldBe(HttpStatusCode.Created);
        rCharlie.StatusCode.ShouldBe(HttpStatusCode.Created);
        rDave.StatusCode.ShouldBe(HttpStatusCode.Created);
        rErin.StatusCode.ShouldBe(HttpStatusCode.Created);

        // Cursor paging binds each cursor to the caller, so the request needs a caller identity.
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessTokenForCaller("descending-cursor-client", "scim.read"));

        var userNames = new List<string>();
        var cursor = "";
        while (cursor != null)
        {
            var response = await Fixture.Client.GetAsync(
                $"{ScimHttpClient.UsersRoute}?sortBy=department&sortOrder=descending&cursor={cursor}&count=2");
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
            userNames.AddRange(resources.Select(r => r.GetProperty("userName").GetString()!));
            cursor = body.RootElement.TryGetProperty("nextCursor", out var nextCursor) && nextCursor.ValueKind == JsonValueKind.String
                ? nextCursor.GetString()
                : null;
        }

        userNames.Count.ShouldBe(5);
        userNames.Distinct().Count().ShouldBe(5);
        userNames.ToHashSet().SetEquals(["alice", "bob", "charlie", "dave", "erin"]).ShouldBeTrue();

        // RFC 7644 3.4.2.3: descending puts users without the attribute (NULL) first, in any order between them.
        userNames.Take(2).ShouldBe(["dave", "erin"], ignoreOrder: true);
        userNames.Skip(2).ShouldBe(["charlie", "bob", "alice"]);
    }

    [Theory]
    [InlineData("desc")]
    [InlineData("asc")]
    [InlineData("foo")]
    [InlineData("descendingg")]
    [InlineData("")]
    public async Task List_users_with_unsupported_sort_order_returns_400_invalid_value(string sortOrder)
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?sortOrder={sortOrder}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task List_users_with_sort_by_and_no_sort_order_sorts_ascending()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var (r1, _) = await Fixture.Client.CreateUserAsync("charlie", new { department = "zebra" });
        var (r2, _) = await Fixture.Client.CreateUserAsync("alice", new { department = "alpha" });
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        r2.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?sortBy=department");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Count.ShouldBeGreaterThanOrEqualTo(2);
        var first = resources[0].GetProperty("department").GetString()!;
        var second = resources[1].GetProperty("department").GetString()!;
        string.CompareOrdinal(first, second).ShouldBeLessThanOrEqualTo(0);
    }

    [Fact]
    public async Task List_users_with_attributes_projection()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "SCIM externalId");

        var (r, _) = await Fixture.Client.CreateUserAsync("alice", "ext-proj");
        r.StatusCode.ShouldBe(HttpStatusCode.Created);

        // Project only externalId; other custom attributes should be excluded
        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?attributes=externalId");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Count.ShouldBeGreaterThanOrEqualTo(1);
        // id and schemas are always returned; externalId was requested
        _ = resources[0].GetProperty("id");
        _ = resources[0].GetProperty("schemas");
    }

    [Fact]
    public async Task List_users_with_excludedAttributes_projection()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "SCIM externalId");

        var (r, createBody) = await Fixture.Client.CreateUserAsync("bob", "ext-999");
        r.StatusCode.ShouldBe(HttpStatusCode.Created);
        var createdId = ScimHttpClient.GetUserId(createBody);

        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?excludedAttributes=externalId");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.Count.ShouldBeGreaterThanOrEqualTo(1);
        var bobResource = resources.FirstOrDefault(r2 => r2.GetProperty("id").GetString() == createdId);
        bobResource.ValueKind.ShouldNotBe(JsonValueKind.Undefined);
        bobResource.TryGetProperty("externalId", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("attributes", true)]
    [InlineData("excludedAttributes", false)]
    public async Task List_users_projection_accepts_names_with_the_user_schema_urn(string parameter, bool userNameReturned)
    {
        await Fixture.InitializeAsync();
        var (created, _) = await Fixture.Client.CreateUserAsync("urn-projection");
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?{parameter}={ScimHttpClient.UserSchemaUrn}:userName");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var resource = body.RootElement.GetProperty("Resources").EnumerateArray().Single();
        resource.TryGetProperty("userName", out _).ShouldBe(userNameReturned);
    }

    [Fact]
    public async Task List_users_response_content_type_is_scim_json()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync(ScimHttpClient.UsersRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(ScimHttpClient.ScimContentType);
    }

    [Fact]
    public async Task List_users_returns_complex_attributes_in_resources()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (created, _) = await Fixture.Client.CreateUserAsync(
            "alice",
            new
            {
                name = new { givenName = "Alice", familyName = "Smith" }
            });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var response = await Fixture.Client.GetAsync(ScimHttpClient.UsersRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var list = await response.Content.ReadFromJsonAsync<ScimListResponse>();
        _ = list.ShouldNotBeNull();
        var alice = list.Resources.ShouldNotBeNull()
            .FirstOrDefault(r => r.UserName == "alice");
        _ = alice.ShouldNotBeNull();
        alice.Name.ShouldBeEquivalentTo(new ScimName
        {
            GivenName = "Alice",
            FamilyName = "Smith"
        });
    }

    [Fact]
    public async Task List_users_returns_the_schema_spelling_after_a_casing_only_schema_change()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("nickname", ScalarDataType.String, "Nickname");
        await Fixture.RegisterComplexAttributeDefinitionAsync("address", AddressType("street"), "Address");
        var (created, _) = await Fixture.Client.CreateUserAsync(
            "alice", new { nickname = "ally", address = new { street = "Main" } });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        await Fixture.ReplaceAttributeDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("nickName"),
            AttributeType = new ScalarAttributeType(ScalarDataType.String)
        });
        await Fixture.ReplaceAttributeDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("address"),
            AttributeType = AddressType("Street")
        });

        var response = await Fixture.Client.GetAsync(ScimHttpClient.UsersRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var alice = body.RootElement.GetProperty("Resources").EnumerateArray().ShouldHaveSingleItem();
        var names = alice.EnumerateObject().Select(p => p.Name).ToList();
        names.ShouldContain("nickName");
        names.ShouldNotContain("nickname");
        alice.GetProperty("nickName").GetString().ShouldBe("ally");
        var address = alice.GetProperty("address").EnumerateObject().ShouldHaveSingleItem();
        address.Name.ShouldBe("Street");
        address.Value.GetString().ShouldBe("Main");

        static ComplexAttributeType AddressType(string street) =>
            new(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [AttributeCode.Create(street)] = ComplexAttributeProperty.Of(ScalarDataType.String)
            });
    }

    [Fact]
    public async Task List_users_returns_each_stored_property_once_with_the_first_stored_value()
    {
        await Fixture.InitializeAsync();
        var valueType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("contact", valueType, "Contact");
        await Fixture.RegisterComplexAttributeDefinitionAsync("contacts", new ListAttributeType(valueType), "Contacts");
        _ = await Fixture.StoreProfileDirectlyAsync(
            new AttributeValueDso.V1("username", "alice"),
            new AttributeValueDso.V1("contact", new Dictionary<string, object> { ["value"] = "first", ["VALUE"] = "second" }),
            new AttributeValueDso.V1("contacts", new List<object> { new Dictionary<string, object> { ["VALUE"] = "first", [" value "] = "second" } }));

        var response = await Fixture.Client.GetAsync(ScimHttpClient.UsersRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var alice = body.RootElement.GetProperty("Resources").EnumerateArray().ShouldHaveSingleItem();
        foreach (var value in new[] { alice.GetProperty("contact"), alice.GetProperty("contacts").EnumerateArray().ShouldHaveSingleItem() })
        {
            var property = value.EnumerateObject().ShouldHaveSingleItem();
            property.Name.ShouldBe("value");
            property.Value.GetString().ShouldBe("first");
        }
    }

    [Theory]
    [InlineData("userName")]
    [InlineData(ScimHttpClient.UserSchemaUrn + ":userName")]
    public async Task List_users_filtered_and_sorted_by_userName_returns_matching_users_in_order(string attribute)
    {
        await Fixture.InitializeAsync();
        foreach (var userName in new[] { "alice", "bob", "anna" })
        {
            var (created, _) = await Fixture.Client.CreateUserAsync(userName);
            created.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        var filter = Uri.EscapeDataString($"{attribute} sw \"a\"");
        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={filter}&sortBy={Uri.EscapeDataString(attribute)}&sortOrder=descending");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var list = await response.Content.ReadFromJsonAsync<ScimListResponse>();
        list.ShouldNotBeNull().Resources.ShouldNotBeNull()
            .Select(r => r.UserName).ShouldBe(["anna", "alice"]);
    }

    [Theory]
    [InlineData("emails")]
    [InlineData(ScimHttpClient.UserSchemaUrn + ":emails")]
    public async Task List_users_with_value_filter_on_complex_list_returns_matching_users(string attribute)
    {
        await Fixture.InitializeAsync();
        var email = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("type")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("emails", new ListAttributeType(email), "Emails");
        var (a, _) = await Fixture.Client.CreateUserAsync(
            "alice", new { emails = new[] { new { value = "alice@example.com", type = "work" } } });
        var (b, _) = await Fixture.Client.CreateUserAsync(
            "bob", new { emails = new[] { new { value = "bob@example.com", type = "home" } } });
        a.StatusCode.ShouldBe(HttpStatusCode.Created);
        b.StatusCode.ShouldBe(HttpStatusCode.Created);

        var filter = Uri.EscapeDataString($"{attribute}[type eq \"work\"]");
        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?filter={filter}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var list = await response.Content.ReadFromJsonAsync<ScimListResponse>();
        list.ShouldNotBeNull().Resources.ShouldNotBeNull()
            .Select(r => r.UserName).ShouldBe(["alice"]);
    }

    [Theory]
    [InlineData("filter", ScimHttpClient.GroupSchemaUrn + ":displayName eq \"alice\"", "invalidFilter")]
    [InlineData("sortBy", ScimHttpClient.GroupSchemaUrn + ":displayName", "invalidValue")]
    public async Task List_users_naming_an_attribute_with_the_group_schema_returns_400(
        string parameter, string value, string expectedScimType)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?{parameter}={Uri.EscapeDataString(value)}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe(expectedScimType);
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private sealed record ScimListResponse
    {
        [JsonPropertyName("Resources")]
        public ScimUserResource[]? Resources { get; init; }
    }

    private sealed record ScimUserResource
    {
        [JsonPropertyName("userName")]
        public string? UserName { get; init; }

        [JsonPropertyName("name")]
        public ScimName? Name { get; init; }
    }

    private sealed record ScimName
    {
        [JsonPropertyName("givenName")]
        public string? GivenName { get; init; }

        [JsonPropertyName("familyName")]
        public string? FamilyName { get; init; }
    }
}
