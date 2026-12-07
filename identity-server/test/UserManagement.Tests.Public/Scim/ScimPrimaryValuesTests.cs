// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimPrimaryValuesTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private const string UserName = "pat";

    private readonly ScimFixture Fixture = new(output, serverFixture);

    public static TheoryData<string, string> EntryPointsAndAttributes()
    {
        var data = new TheoryData<string, string>();
        foreach (var entryPoint in new[]
                 {
                     "POST", "PUT", "PATCH replace by path", "PATCH replace by value object",
                     "PATCH add by path", "PATCH add by value object",
                     "Bulk POST", "Bulk PUT", "Bulk PATCH replace"
                 })
        {
            data.Add(entryPoint, "emails");
            data.Add(entryPoint, "phoneNumbers");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EntryPointsAndAttributes))]
    public async Task when_writing_a_whole_list_with_two_primary_entries_expect_400_invalid_value_and_nothing_stored(string entryPoint, string attribute)
    {
        var ct = TestContext.Current.CancellationToken;
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var (workValue, homeValue, otherValue) = attribute == "emails"
            ? ("pat@work.example.com", "pat@home.example.com", "pat@other.example.com")
            : ("+1-555-555-0100", "+1-555-555-0200", "+1-555-555-0300");
        object[] entriesWithTwoPrimaries =
        [
            new { value = workValue, type = "work", primary = true },
            new { value = homeValue, type = "home" },
            new { value = otherValue, type = "other", primary = true }
        ];

        var (userId, createdByWrite) = await WriteAsync(entryPoint, attribute, entriesWithTwoPrimaries, ct);

        if (userId is null)
        {
            return;
        }

        var stored = await ReadStoredEntriesAsync(userId, attribute, ct);
        stored.ShouldBeEmpty($"{entryPoint} rejects a request with two primary entries and changes nothing (RFC 7643 section 2.4)");
        createdByWrite.ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(EntryPointsAndAttributes))]
    public async Task when_writing_a_whole_list_with_one_primary_entry_expect_it_stored_as_sent(string entryPoint, string attribute)
    {
        var ct = TestContext.Current.CancellationToken;
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();
        var (workValue, homeValue) = attribute == "emails"
            ? ("pat@work.example.com", "pat@home.example.com")
            : ("+1-555-555-0100", "+1-555-555-0200");
        object[] entriesWithOnePrimary =
        [
            new { value = workValue, type = "work", primary = true },
            new { value = homeValue, type = "home" }
        ];

        var (userId, _) = await WriteAsync(entryPoint, attribute, entriesWithOnePrimary, ct, expectSuccess: true);

        var stored = await ReadStoredEntriesAsync(userId!, attribute, ct);
        stored.ShouldBe(
            [(workValue, "work", true), (homeValue, "home", null)],
            $"{entryPoint} stores a list with exactly one primary entry as sent");
    }

    public async ValueTask DisposeAsync() => await Fixture.DisposeAsync();

    private async Task<(string? UserId, bool Success)> WriteAsync(
        string entryPoint, string attribute, object[] entries, Ct ct, bool expectSuccess = false)
    {
        var user = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimHttpClient.UserSchemaUrn },
            ["userName"] = UserName,
            [attribute] = entries
        };
        var replaceByPath = new { op = "replace", path = attribute, value = entries };
        var replaceByValueObject = new { op = "replace", value = new Dictionary<string, object> { [attribute] = entries } };
        var addByPath = new { op = "add", path = attribute, value = entries };
        var addByValueObject = new { op = "add", value = new Dictionary<string, object> { [attribute] = entries } };

        switch (entryPoint)
        {
            case "POST":
            {
                using var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(user), ct);
                if (expectSuccess)
                {
                    response.StatusCode.ShouldBe(HttpStatusCode.Created, "the user is created");
                    using var createdBody = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                    return (ScimHttpClient.GetUserId(createdBody), true);
                }

                AssertRejected(response.StatusCode);
                return (null, false);
            }
            case "Bulk POST":
            {
                var (status, operation) = await SendBulkAsync(new { method = "POST", path = "/Users", bulkId = "pat", data = user }, expectSuccess ? "201" : null, ct);
                if (!expectSuccess)
                {
                    AssertRejectedBulkStatus(status);
                    return (null, false);
                }

                return (operation!.Value.GetProperty("location").GetString()!.Split('/')[^1], true);
            }
        }

        var userId = await CreateUserWithoutTheListAsync(ct);
        var userRoute = $"{ScimHttpClient.UsersRoute}/{userId}";
        switch (entryPoint)
        {
            case "PUT":
            {
                using var response = await Fixture.Client.PutAsync(userRoute, ScimHttpClient.ScimJsonContent(user), ct);
                if (expectSuccess)
                {
                    response.StatusCode.ShouldBe(HttpStatusCode.OK, "the user is replaced");
                }
                else
                {
                    AssertRejected(response.StatusCode);
                }

                break;
            }
            case "PATCH replace by path":
            case "PATCH replace by value object":
            case "PATCH add by path":
            case "PATCH add by value object":
            {
                var operation = entryPoint switch
                {
                    "PATCH replace by path" => (object)replaceByPath,
                    "PATCH replace by value object" => replaceByValueObject,
                    "PATCH add by path" => addByPath,
                    _ => addByValueObject
                };
                var patch = new { schemas = new[] { ScimHttpClient.PatchOpSchemaUrn }, Operations = new[] { operation } };
                using var response = await Fixture.Client.PatchAsync(userRoute, ScimHttpClient.ScimJsonContent(patch), ct);
                if (expectSuccess)
                {
                    response.StatusCode.ShouldBe(HttpStatusCode.OK, "the attribute is written");
                }
                else
                {
                    AssertRejected(response.StatusCode);
                }

                break;
            }
            case "Bulk PUT":
            {
                var (status, _) = await SendBulkAsync(new { method = "PUT", path = $"/Users/{userId}", data = user }, expectSuccess ? "200" : null, ct);
                if (!expectSuccess)
                {
                    AssertRejectedBulkStatus(status);
                }

                break;
            }
            case "Bulk PATCH replace":
            {
                var (status, _) = await SendBulkAsync(
                    new
                    {
                        method = "PATCH",
                        path = $"/Users/{userId}",
                        data = new { schemas = new[] { ScimHttpClient.PatchOpSchemaUrn }, Operations = new[] { replaceByPath } }
                    },
                    expectSuccess ? "200" : null,
                    ct);
                if (!expectSuccess)
                {
                    AssertRejectedBulkStatus(status);
                }

                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(entryPoint), entryPoint, "unknown entry point");
        }

        return (userId, expectSuccess);
    }

    private static void AssertRejected(HttpStatusCode statusCode) =>
        statusCode.ShouldBe(HttpStatusCode.BadRequest, "a request with two primary entries is rejected (RFC 7643 section 2.4)");

    private static void AssertRejectedBulkStatus(string? status) =>
        status.ShouldBe("400", "a bulk operation with two primary entries is rejected (RFC 7643 section 2.4)");

    private async Task<string> CreateUserWithoutTheListAsync(Ct ct)
    {
        var user = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = UserName };
        using var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, ScimHttpClient.ScimJsonContent(user), ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, "the user to write to exists");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return ScimHttpClient.GetUserId(body);
    }

    private async Task<(string Status, JsonElement? Operation)> SendBulkAsync(object operation, string? expectedStatus, Ct ct)
    {
        var bulk = new { schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn }, Operations = new[] { operation } };
        using var response = await Fixture.Client.PostAsync(ScimHttpClient.BulkRoute, ScimHttpClient.ScimJsonContent(bulk), ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, "the bulk request is accepted");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var result = body.RootElement.GetProperty("Operations")[0].Clone();
        var status = result.GetProperty("status").GetString()!;
        if (expectedStatus is not null)
        {
            status.ShouldBe(expectedStatus, "the bulk operation succeeds");
        }
        else
        {
            result.GetProperty("response").GetProperty("scimType").GetString().ShouldBe("invalidValue");
        }

        return (status, result);
    }

    private async Task<(string? Value, string? Type, bool? Primary)[]> ReadStoredEntriesAsync(string userId, string attribute, Ct ct)
    {
        using var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{userId}", ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, "the written user can be read");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return body.RootElement.TryGetProperty(attribute, out var attributeValue)
            ? attributeValue.EnumerateArray()
                .Select(entry => (
                    entry.GetProperty("value").GetString(),
                    entry.GetProperty("type").GetString(),
                    entry.TryGetProperty("primary", out var primary) ? primary.GetBoolean() : (bool?)null))
                .ToArray()
            : [];
    }
}
