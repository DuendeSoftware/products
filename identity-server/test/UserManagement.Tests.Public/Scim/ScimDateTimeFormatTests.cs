// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Globalization;
using System.Net;
using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.UserManagement;

namespace Duende.Platform.UserManagement.Scim;

/// <summary>
/// One Date and DateTime text format for SCIM output and input, independent of the server's
/// local time zone and the caller's culture, following xsd:dateTime (RFC 7643 section 2.3.5).
/// </summary>
public sealed class ScimDateTimeFormatTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);

    [Fact]
    public async Task Get_shows_a_top_level_and_nested_datetime_of_the_same_instant_in_the_canonical_format()
    {
        await RegisterEventTypeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "gerald",
            new
            {
                registered_at = "2026-01-01T00:00:00Z",
                events = new[] { new { label = "A", on = "2026-01-01", at = "2026-01-01T00:00:00Z" } }
            });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "creating the user is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);

        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("registered_at").GetString().ShouldBe(
            "2026-01-01T00:00:00+00:00", "the top-level value uses the canonical text with no fraction");
        var entry = body.RootElement.GetProperty("events").EnumerateArray().Single();
        entry.GetProperty("at").GetString().ShouldBe(
            "2026-01-01T00:00:00+00:00", "the nested value uses the same canonical text");
    }

    [Theory]
    [InlineData("2026-01-01T00:00:00.1234567Z", "2026-01-01T00:00:00.1234567+00:00")]
    [InlineData("2026-01-01T00:00:00.5Z", "2026-01-01T00:00:00.5+00:00")]
    public async Task Get_preserves_a_trimmed_fraction(string inputText, string expectedText)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "harriet", new { registered_at = inputText });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "creating the user is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);

        var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");

        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("registered_at").GetString().ShouldBe(expectedText);
    }

    [Theory]
    [InlineData("2026-01-01T10:00:00.1234567Z", "2026-01-01T10:00:00.1234567+00:00")]
    [InlineData("2026-01-01T10:00:00.123456700Z", "2026-01-01T10:00:00.1234567+00:00")]
    [InlineData("2026-01-01T10:00:00.12345678Z", "2026-01-01T10:00:00.1234568+00:00")]
    [InlineData("2026-01-01T10:00:00.123456789Z", "2026-01-01T10:00:00.1234568+00:00")]
    [InlineData("2026-01-01T10:00:00.123456700+02:00", "2026-01-01T10:00:00.1234567+02:00")]
    [InlineData("2026-01-01T10:00:00.123456700", "2026-01-01T10:00:00.1234567+00:00")]
    public async Task Post_accepts_more_than_7_fractional_digits_rounded_to_7(string inputText, string expectedText)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "ulla", new { registered_at = inputText });

        createResponse.StatusCode.ShouldBe(
            HttpStatusCode.Created, "xsd:dateTime places no limit on fractional digits (RFC 7643 section 2.3.5)");
        createBody.RootElement.GetProperty("registered_at").GetString().ShouldBe(expectedText);
    }

    [Theory]
    [InlineData("2026-01-01T10:00:00.12345678Z", "2026-01-01T10:00:00.1234568+00:00")]
    [InlineData("2026-01-01T10:00:00.123456789Z", "2026-01-01T10:00:00.1234568+00:00")]
    public async Task Patch_replace_accepts_more_than_7_fractional_digits_rounded_to_7(string inputText, string expectedText)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("vera");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "creating the user is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "registered_at", value = inputText } }
        };
        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "xsd:dateTime places no limit on fractional digits");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("registered_at").GetString().ShouldBe(expectedText);
    }

    [Fact]
    public async Task Patch_replace_sub_value_accepts_more_than_7_fractional_digits_rounded_to_7()
    {
        var id = await CreateUserWithEventsAsync("wanda", new { label = "A", on = "2026-01-01", at = "2026-01-01T00:00:00Z" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "events[label eq \"A\"].at", value = "2026-01-01T10:00:00.123456789Z" } }
        };

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "xsd:dateTime places no limit on fractional digits for nested values either");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var entry = body.RootElement.GetProperty("events").EnumerateArray().Single();
        entry.GetProperty("at").GetString().ShouldBe("2026-01-01T10:00:00.1234568+00:00");
    }

    [Theory]
    [InlineData("2026-01-01T10:00:00Z", "2026-01-01T10:00:00+00:00")]
    [InlineData("2026-01-01T12:00:00+02:00", "2026-01-01T12:00:00+02:00")]
    [InlineData("2026-01-01T10:00:00", "2026-01-01T10:00:00+00:00")]
    public async Task Post_accepts_xsd_datetime_with_z_offset_or_no_offset(string inputText, string expectedText)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "ingrid", new { registered_at = inputText });

        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "xsd:dateTime without an offset is valid input (RFC 7643 section 2.3.5)");
        createBody.RootElement.GetProperty("registered_at").GetString().ShouldBe(
            expectedText, "an explicit offset is kept as given; no offset is read as UTC, never the server's local offset");
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public async Task Post_without_an_offset_is_read_as_utc_regardless_of_the_current_culture(string cultureName)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

            await Fixture.InitializeAsync();
            await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");

            var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
                "judith", new { registered_at = "2026-01-01T10:00:00" });

            createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, $"a {cultureName} current culture must not change parsing");
            createBody.RootElement.GetProperty("registered_at").GetString().ShouldBe("2026-01-01T10:00:00+00:00");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public async Task Post_without_an_offset_is_read_as_utc_regardless_of_the_local_time_zone()
    {
        // TimeZoneInfo.Local can't be overridden in-process (see AttributeDateFormatsTests);
        // this documents that the SCIM input path, like the helper it calls, never reads it.
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");

        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(
            "karen", new { registered_at = "2026-01-01T10:00:00" });

        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        createBody.RootElement.GetProperty("registered_at").GetString().ShouldBe("2026-01-01T10:00:00+00:00");
    }

    [Theory]
    [InlineData("01/23/2008")]
    [InlineData("2026-13-01T00:00:00")]
    [InlineData("not-a-datetime")]
    public async Task Post_rejects_a_value_that_is_not_xsd_datetime(string invalidText)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");

        var (response, body) = await Fixture.Client.CreateUserAsync("laura", new { registered_at = invalidText });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task Post_rejects_a_value_that_rounds_past_the_largest_representable_datetime()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");

        var (response, body) = await Fixture.Client.CreateUserAsync(
            "lola", new { registered_at = "9999-12-31T23:59:59.99999999Z" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Fact]
    public async Task Post_rejects_a_value_that_is_not_xsd_datetime_naming_the_expected_format()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");

        var (response, body) = await Fixture.Client.CreateUserAsync("lena", new { registered_at = "not-a-datetime" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
        var detail = body.RootElement.GetProperty("detail").GetString();
        detail.ShouldNotBeNull();
        detail.ShouldContain("xsd:dateTime", Case.Insensitive);
        detail.ShouldContain("ISO 8601");
        detail.ShouldNotContain("not-a-datetime");
    }

    [Theory]
    [InlineData("2026-01-01T10:00:00Z", "2026-01-01T10:00:00+00:00")]
    [InlineData("2026-01-01T12:00:00+02:00", "2026-01-01T12:00:00+02:00")]
    [InlineData("2026-01-01T10:00:00", "2026-01-01T10:00:00+00:00")]
    public async Task Put_accepts_xsd_datetime_with_z_offset_or_no_offset(string inputText, string expectedText)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("maria");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "creating the user is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "maria", registered_at = inputText };
        using var response = await Fixture.Client.PutAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "xsd:dateTime without an offset is valid input");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("registered_at").GetString().ShouldBe(expectedText);
    }

    [Fact]
    public async Task Put_rejects_a_value_that_is_not_xsd_datetime()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("nadia");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "creating the user is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "nadia", registered_at = "01/23/2008" };
        using var response = await Fixture.Client.PutAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Theory]
    [InlineData("2026-01-01T10:00:00Z", "2026-01-01T10:00:00+00:00")]
    [InlineData("2026-01-01T12:00:00+02:00", "2026-01-01T12:00:00+02:00")]
    [InlineData("2026-01-01T10:00:00", "2026-01-01T10:00:00+00:00")]
    public async Task Patch_replace_accepts_xsd_datetime_with_z_offset_or_no_offset(string inputText, string expectedText)
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("olga");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "creating the user is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "registered_at", value = inputText } }
        };
        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "xsd:dateTime without an offset is valid input");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("registered_at").GetString().ShouldBe(expectedText);
    }

    [Fact]
    public async Task Patch_replace_rejects_a_value_that_is_not_xsd_datetime()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync("petra");
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "creating the user is a precondition");
        var id = ScimHttpClient.GetUserId(createBody);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "registered_at", value = "2026-13-01T00:00:00" } }
        };
        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidValue");
    }

    [Theory]
    [InlineData("2026-01-01T10:00:00Z", "2026-01-01T10:00:00+00:00")]
    [InlineData("2026-01-01T12:00:00+02:00", "2026-01-01T12:00:00+02:00")]
    [InlineData("2026-01-01T10:00:00", "2026-01-01T10:00:00+00:00")]
    public async Task Patch_replace_sub_value_accepts_xsd_datetime_with_z_offset_or_no_offset(string inputText, string expectedText)
    {
        var id = await CreateUserWithEventsAsync("rosa", new { label = "A", on = "2026-01-01", at = "2026-01-01T00:00:00Z" });
        var payload = new
        {
            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
            Operations = new[] { new { op = "replace", path = "events[label eq \"A\"].at", value = inputText } }
        };

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "xsd:dateTime without an offset is valid sub-attribute input");
        var stored = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{id}");
        using var body = await JsonDocument.ParseAsync(await stored.Content.ReadAsStreamAsync());
        var entry = body.RootElement.GetProperty("events").EnumerateArray().Single();
        entry.GetProperty("at").GetString().ShouldBe(expectedText);
    }

    [Fact]
    public async Task A_profile_stored_with_the_old_top_level_o_text_reads_back_the_same_instant_and_is_rewritten_on_save()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("registered_at", ScalarDataType.DateTime, "Registered at");

        var subjectId = await Fixture.StoreProfileDirectlyAsync(
            new AttributeValueDso.V1("username", "quinn"),
            new AttributeValueDso.V1("registered_at", "2024-01-15T10:30:00.0000000+00:00"));

        var getResponse = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}/{subjectId.Value}");
        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK, "a profile with the old top-level text reads successfully");
        using var getBody = await JsonDocument.ParseAsync(await getResponse.Content.ReadAsStreamAsync());
        getBody.RootElement.GetProperty("registered_at").GetString().ShouldBe(
            "2024-01-15T10:30:00+00:00", "the same instant is returned, in the new canonical text");

        // An unchanged save rewrites the stored text in the new format.
        var putPayload = new
        {
            schemas = new[] { ScimHttpClient.UserSchemaUrn },
            userName = "quinn",
            registered_at = "2024-01-15T10:30:00+00:00"
        };
        using var putResponse = await Fixture.Client.PutAsync(
            $"{ScimHttpClient.UsersRoute}/{subjectId.Value}", ScimHttpClient.ScimJsonContent(putPayload));
        putResponse.StatusCode.ShouldBe(HttpStatusCode.OK, await putResponse.Content.ReadAsStringAsync());

        var stored = await Fixture.ReadStoredProfileAttributesAsync(subjectId);
        var storedText = stored.Single(kvp =>
            string.Equals(kvp.Key, "registered_at", StringComparison.OrdinalIgnoreCase)).Value.GetString();
        storedText.ShouldBe("2024-01-15T10:30:00+00:00", "the next save rewrites the old text in the new format");
    }

    private async Task RegisterEventTypeAsync()
    {
        await Fixture.InitializeAsync();
        var eventType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("label")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("on")] = ComplexAttributeProperty.Of(ScalarDataType.Date),
            [AttributeCode.Create("at")] = ComplexAttributeProperty.Of(ScalarDataType.DateTime)
        });
        await Fixture.RegisterComplexAttributeDefinitionAsync("events", new ListAttributeType(eventType), "Events");
    }

    private async Task<string> CreateUserWithEventsAsync(string userName, params object[] events)
    {
        await RegisterEventTypeAsync();
        var (createResponse, createBody) = await Fixture.Client.CreateUserAsync(userName, new { events });
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created, "the user with events is a precondition");
        return ScimHttpClient.GetUserId(createBody);
    }

    public ValueTask DisposeAsync() => Fixture.DisposeAsync();
}
