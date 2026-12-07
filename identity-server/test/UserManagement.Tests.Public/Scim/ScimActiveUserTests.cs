// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.Platform.UserManagement.Fixtures;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.UserManagement;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Profiles.Internal.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimActiveUserTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private static readonly string SearchRoute = $"{ScimHttpClient.UsersRoute}/.search";

    private readonly ScimFixture Fixture = new(output, serverFixture);
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => Fixture.DisposeAsync();

    [Theory]
    [InlineData("post_false", false)]
    [InlineData("post_omitted", true)]
    [InlineData("put_omitted", true)]
    [InlineData("put_null", true)]
    [InlineData("put_false", false)]
    [InlineData("patch_remove", true)]
    [InlineData("patch_null", true)]
    [InlineData("patch_value_object_false", false)]
    [InlineData("patch_full_schema_path_false", false)]
    [InlineData("patch_value_object_full_schema_key_false", false)]
    public async Task Writes_set_the_native_active_state(string write, bool expected)
    {
        await Fixture.InitializeAsync();
        var (created, createdBody) = write == "post_omitted"
            ? await Fixture.Client.CreateUserAsync("alice")
            : await Fixture.Client.CreateUserAsync("alice", new { active = false });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createdBody);
        if (write == "patch_value_object_false")
        {
            await PatchAsync(id, new { op = "replace", path = "active", value = (object)true });
            await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");
        }

        var response = write switch
        {
            "post_false" or "post_omitted" => null,
            "put_omitted" => await PutAsync(id, new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "alice" }),
            "put_null" => await PutAsync(id, new Dictionary<string, object?>
            {
                ["schemas"] = new[] { ScimHttpClient.UserSchemaUrn },
                ["userName"] = "alice",
                ["active"] = null
            }),
            "put_false" => await PutAsync(id, new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "alice", active = false }),
            "patch_remove" => await PatchAsync(id, new { op = "remove", path = "active", value = (object?)null }),
            "patch_null" => await PatchAsync(id, new { op = "replace", path = "active", value = (object?)null }),
            "patch_value_object_false" => await PatchAsync(id, new { op = "replace", value = new { active = false, department = "engineering" } }),
            "patch_full_schema_path_false" => await PatchAsync(id, new
            {
                op = "replace",
                path = $"{ScimHttpClient.UserSchemaUrn}:active",
                value = (object)false
            }),
            "patch_value_object_full_schema_key_false" => await PatchAsync(id, new
            {
                op = "replace",
                value = new Dictionary<string, object?> { [$"{ScimHttpClient.UserSchemaUrn}:active"] = false }
            }),
            _ => throw new ArgumentOutOfRangeException(nameof(write))
        };

        using var written = response is null
            ? createdBody
            : await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        (response?.StatusCode ?? created.StatusCode).ShouldBeOneOf(HttpStatusCode.OK, HttpStatusCode.Created);
        written.RootElement.GetProperty("active").GetBoolean().ShouldBe(expected);
        if (write == "patch_value_object_false")
        {
            written.RootElement.GetProperty("department").GetString().ShouldBe("engineering");
        }

        response?.Dispose();

        using var get = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var read = await JsonDocument.ParseAsync(await get.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        read.RootElement.GetProperty("active").GetBoolean().ShouldBe(expected);
        (await UserAdmin.TryGetIsActiveAsync(UserSubjectId.Create(id), _ct)).ShouldBe(expected);
    }

    [Fact]
    public async Task Patch_active_without_path_add_merges_existing_complex_attribute_instead_of_replacing()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("dana", new
        {
            emails = new object[]
            {
                new { value = "dana@work.example", type = "work" },
                new { value = "dana@home.example", type = "home" }
            }
        });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        using var response = await PatchAsync(id, new
        {
            op = "add",
            value = new
            {
                active = false,
                emails = new object[] { new { value = "dana@other.example", type = "other" } }
            }
        });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var get = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var getBody = await JsonDocument.ParseAsync(await get.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        getBody.RootElement.GetProperty("active").GetBoolean().ShouldBeFalse();
        var emails = getBody.RootElement.GetProperty("emails").EnumerateArray()
            .Select(e => (Type: e.GetProperty("type").GetString(), Value: e.GetProperty("value").GetString()))
            .ToList();
        emails.Count.ShouldBe(3);
        emails.ShouldContain(e => e.Type == "work" && e.Value == "dana@work.example");
        emails.ShouldContain(e => e.Type == "home" && e.Value == "dana@home.example");
        emails.ShouldContain(e => e.Type == "other" && e.Value == "dana@other.example");
    }

    [Fact]
    public async Task Patch_password_without_path_add_merges_existing_complex_attribute_instead_of_replacing()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("erin", new
        {
            emails = new object[]
            {
                new { value = "erin@work.example", type = "work" },
                new { value = "erin@home.example", type = "home" }
            }
        });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);

        using var response = await PatchAsync(id, new
        {
            op = "add",
            value = new
            {
                password = "a-new-password-123!",
                emails = new object[] { new { value = "erin@other.example", type = "other" } }
            }
        });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var get = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var getBody = await JsonDocument.ParseAsync(await get.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        var emails = getBody.RootElement.GetProperty("emails").EnumerateArray()
            .Select(e => (Type: e.GetProperty("type").GetString(), Value: e.GetProperty("value").GetString()))
            .ToList();
        emails.Count.ShouldBe(3);
        emails.ShouldContain(e => e.Type == "work" && e.Value == "erin@work.example");
        emails.ShouldContain(e => e.Type == "home" && e.Value == "erin@home.example");
        emails.ShouldContain(e => e.Type == "other" && e.Value == "erin@other.example");
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task Patch_active_with_path_and_no_value_member_returns_400_invalid_value(string op)
    {
        await Fixture.InitializeAsync();
        var id = await Fixture.CreateUserAsync("frank");
        var subjectId = UserSubjectId.Create(id);

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}",
            ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                Operations = new object[] { new Dictionary<string, object?> { ["op"] = op, ["path"] = "active" } }
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        (await UserAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(true);
    }

    [Fact]
    public async Task Patch_of_an_unrelated_attribute_leaves_active_alone()
    {
        await Fixture.InitializeAsync();
        var id = await Fixture.CreateUserAsync("alice");
        var subjectId = UserSubjectId.Create(id);
        (await UserAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeTrue();

        using var response = await PatchAsync(id, new { op = "replace", path = "userName", value = "alice-patched" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await UserAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(false);
    }

    [Theory]
    [InlineData("active eq true", "alice,carol")]
    [InlineData("active eq false", "bob")]
    [InlineData("active ne true", "bob")]
    [InlineData("active ne false", "alice,carol")]
    [InlineData("not (active eq true)", "bob")]
    [InlineData("not (active eq false)", "alice,carol")]
    [InlineData("active pr", "alice,bob,carol")]
    [InlineData("not (active pr)", "")]
    public async Task List_and_search_filter_on_the_native_state_also_for_profiles_stored_before_the_upgrade(string filter, string expected)
    {
        await SeedAliceActiveBobInactiveAndCarolStoredBeforeTheUpgradeAsync();
        var expectedNames = expected.Length == 0 ? [] : expected.Split(',');

        using var list = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString(filter)}");
        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadUserNamesAsync(list)).Order(StringComparer.Ordinal).ShouldBe(expectedNames);

        using var search = await Fixture.Client.PostAsync(
            SearchRoute,
            ScimHttpClient.ScimJsonContent(new { schemas = new[] { ScimHttpClient.SearchRequestSchemaUrn }, filter }));
        search.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadUserNamesAsync(search)).Order(StringComparer.Ordinal).ShouldBe(expectedNames);
    }

    [Fact]
    public async Task Reads_and_sorting_return_the_native_state_and_ignore_a_missing_search_field_copy()
    {
        var carolId = await SeedAliceActiveBobInactiveAndCarolStoredBeforeTheUpgradeAsync();

        using var list = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?sortBy=active&sortOrder=ascending");
        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var listBody = await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        var users = listBody.RootElement.GetProperty("Resources").EnumerateArray()
            .Select(r => (Name: r.GetProperty("userName").GetString(), Active: r.GetProperty("active").GetBoolean()))
            .ToList();
        users.Select(u => u.Name).ShouldBe(["bob", "alice", "carol"]);
        users.Select(u => u.Active).ShouldBe([false, true, true]);

        using var get = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{carolId}");
        using var getBody = await JsonDocument.ParseAsync(await get.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        getBody.RootElement.GetProperty("active").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Sorting_descending_places_a_missing_search_field_copy_first()
    {
        // A profile saved before the "$user.active" copy existed has no value for that search field.
        // Storage sorts missing values first in descending order (RFC 7644 3.4.2.3), so it comes
        // before the active users, still ahead of every inactive user. See the sortBy=active note in
        // docs/technical/user-management.md.
        await SeedAliceActiveBobInactiveAndCarolStoredBeforeTheUpgradeAsync();

        using var list = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?sortBy=active&sortOrder=descending");
        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var listBody = await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        var names = listBody.RootElement.GetProperty("Resources").EnumerateArray()
            .Select(r => r.GetProperty("userName").GetString())
            .ToList();
        names.ShouldBe(["carol", "alice", "bob"]);
    }

    [Fact]
    public async Task Creating_a_profile_for_an_already_inactive_user_is_reflected_in_scim()
    {
        await Fixture.InitializeAsync();
        var subjectId = (await Fixture.AuthenticatorsAdmin.TryAddAsync(UserSubjectId.New(), [TestData.CreateOtpAddress()], [], _ct))
            .ShouldNotBeNull().SubjectId;
        (await UserAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeTrue();

        var emptyAttributes = new AttributeValueCollection(await Fixture.UserProfileAdmin.GetSchemaAsync(_ct));
        (await Fixture.UserProfileAdmin.CreateAsync(subjectId, emptyAttributes, _ct)).IsSuccess.ShouldBeTrue();

        using var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{subjectId}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var getBody = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        getBody.RootElement.GetProperty("active").GetBoolean().ShouldBeFalse();

        using var eqFalse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?filter=active eq false");
        eqFalse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using (var body = await JsonDocument.ParseAsync(await eqFalse.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct))
        {
            body.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(1);
        }

        using var eqTrue = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?filter=active eq true");
        eqTrue.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var trueBody = await JsonDocument.ParseAsync(await eqTrue.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        trueBody.RootElement.GetProperty("totalResults").GetInt32().ShouldBe(0);
    }

    private async Task<UserSubjectId> SeedAliceActiveBobInactiveAndCarolStoredBeforeTheUpgradeAsync()
    {
        await Fixture.InitializeAsync();

        _ = await Fixture.CreateUserAsync("alice");
        var bob = UserSubjectId.Create(await Fixture.CreateUserAsync("bob"));
        (await UserAdmin.TrySetIsActiveAsync(bob, false, _ct)).ShouldBeTrue();

        var carol = UserSubjectId.Create(await Fixture.CreateUserAsync("carol"));
        await SimulateProfileStoredBeforeTheUpgradeAsync(carol);
        return carol;
    }

    private async Task SimulateProfileStoredBeforeTheUpgradeAsync(UserSubjectId subjectId)
    {
        var sp = Fixture.Services;
        var profileRepo = sp.GetRequiredService<UserProfileRepository>();
        var factory = sp.GetRequiredService<IPartitionedStorageFactory>();

        var existing = await profileRepo.TryReadAsync(subjectId, _ct);
        var (profile, version, _) = existing!.Value;

        var dso = new UserProfileDso.V1(
            profile.Id.Uuid.Value,
            profile.SubjectId.Value,
            EavMapper.ToDsoList(profile.Schema, profile.Attributes.Values));

        var op = UpdateOperation.For(
            profile.Id.Uuid,
            dso,
            version,
            [DataStorageKey.Create(Duende.UserManagement.Profiles.Internal.Storage.UserSubjectIdDskV1.Create(profile.SubjectId))],
            SearchFieldCollection.Empty,
            Expiration.NoExpiration);

        var storage = await factory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        var result = await storage.ExecuteBatchAsync([op], [], _ct);
        result.Success.ShouldBeTrue();
    }

    [Fact]
    public async Task Registering_a_custom_active_profile_attribute_is_rejected()
    {
        await Fixture.InitializeAsync();
        var schemaAdmin = Fixture.Services.GetRequiredService<ISchemaAdmin>();

        var getResult = await schemaAdmin.GetAsync(SchemaId.UserProfile, _ct);
        var schema = getResult.Found ? getResult.Item! : new SchemaConfiguration { SchemaId = SchemaId.UserProfile };
        schema.AttributeDefinitions.Add(new AttributeDefinition
        {
            Code = AttributeCode.Create("active"),
            AttributeType = new ScalarAttributeType(ScalarDataType.Boolean),
            Description = AttributeDescription.Create("Custom active-like attribute")
        });

        var saveResult = getResult.Found
            ? await schemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, getResult.Version!.Value, _ct)
            : await schemaAdmin.CreateAsync(schema, _ct);

        saveResult.IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task Patch_of_an_unrelated_attribute_restores_inactive_state_when_the_profile_copy_disagrees()
    {
        await Fixture.InitializeAsync();
        var id = await Fixture.CreateUserAsync("alice");
        var subjectId = UserSubjectId.Create(id);
        (await UserAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeTrue();

        // The profile copy says active; the user record, the source of truth, says inactive.
        await WriteProfileActiveCopyDirectlyAsync(subjectId, isActive: true);

        using var response = await PatchAsync(id, new { op = "replace", path = "userName", value = "alice-patched" });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        (await UserAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(false);

        using var get = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        get.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var getBody = await JsonDocument.ParseAsync(await get.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        getBody.RootElement.GetProperty("active").GetBoolean().ShouldBeFalse();

        var profileRepo = Fixture.Services.GetRequiredService<UserProfileRepository>();
        var (profile, _, _) = (await profileRepo.TryReadAsync(subjectId, _ct))!.Value;
        profile.IsActive.ShouldBeFalse();
    }

    [Fact]
    public async Task Patch_value_path_filter_on_an_inactive_user_leaves_it_inactive_when_the_profile_copy_disagrees()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("bob", new
        {
            emails = new object[]
            {
                new { value = "bob@work.example", type = "work" },
                new { value = "bob@home.example", type = "home" }
            }
        });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimHttpClient.GetUserId(createBody);
        var subjectId = UserSubjectId.Create(id);
        (await UserAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeTrue();

        await WriteProfileActiveCopyDirectlyAsync(subjectId, isActive: true);

        using var response = await PatchAsync(id, new
        {
            op = "replace",
            path = "emails[type eq \"work\"].value",
            value = "bob-new@work.example"
        });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        (await UserAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(false);

        using var get = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var getBody = await JsonDocument.ParseAsync(await get.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        getBody.RootElement.GetProperty("active").GetBoolean().ShouldBeFalse();
        var emails = getBody.RootElement.GetProperty("emails").EnumerateArray()
            .Select(e => (Type: e.GetProperty("type").GetString(), Value: e.GetProperty("value").GetString()))
            .ToList();
        emails.ShouldContain(e => e.Type == "work" && e.Value == "bob-new@work.example");
        emails.ShouldContain(e => e.Type == "home" && e.Value == "bob@home.example");

        var profileRepo = Fixture.Services.GetRequiredService<UserProfileRepository>();
        var (profile, _, _) = (await profileRepo.TryReadAsync(subjectId, _ct))!.Value;
        profile.IsActive.ShouldBeFalse();
    }

    [Fact]
    public async Task Get_ignores_a_profile_copy_that_disagrees_with_the_user_record()
    {
        await Fixture.InitializeAsync();
        var id = await Fixture.CreateUserAsync("alice");
        var subjectId = UserSubjectId.Create(id);
        (await UserAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeTrue();

        // The profile copy says active; the user record, the source of truth, says inactive.
        await WriteProfileActiveCopyDirectlyAsync(subjectId, isActive: true);

        using var get = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        get.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var getBody = await JsonDocument.ParseAsync(await get.Content.ReadAsStreamAsync(_ct), cancellationToken: _ct);
        getBody.RootElement.GetProperty("active").GetBoolean().ShouldBeFalse();
    }

    private async Task WriteProfileActiveCopyDirectlyAsync(UserSubjectId subjectId, bool isActive)
    {
        var profileRepo = Fixture.Services.GetRequiredService<UserProfileRepository>();
        var existing = await profileRepo.TryReadAsync(subjectId, _ct);
        var (profile, version, _) = existing!.Value;
        profile.IsActive = isActive;

        var op = UserProfileRepository.UpdateAspectOnlyBatchOperation(profile, version);
        var factory = Fixture.Services.GetRequiredService<IPartitionedStorageFactory>();
        var storage = await factory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        var result = await storage.ExecuteBatchAsync([op], [], _ct);
        result.Success.ShouldBeTrue();
    }

    private IUserAdmin UserAdmin => Fixture.Services.GetRequiredService<IUserAdmin>();

    private static async Task<IEnumerable<string>> ReadUserNamesAsync(HttpResponseMessage response)
    {
        using var body = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken),
            cancellationToken: TestContext.Current.CancellationToken);
        return body.RootElement.GetProperty("Resources").EnumerateArray()
            .Select(r => r.GetProperty("userName").GetString()!)
            .ToList();
    }

    private Task<HttpResponseMessage> PutAsync(string id, object payload) =>
        Fixture.Client.PutAsync($"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

    private Task<HttpResponseMessage> PatchAsync(string id, object operation) =>
        Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}",
            ScimHttpClient.ScimJsonContent(new { schemas = new[] { ScimHttpClient.PatchOpSchemaUrn }, Operations = new[] { operation } }));
}
