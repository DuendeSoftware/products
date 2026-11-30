// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text;
using System.Text.Json;
using Duende.UserManagement.Scim.Internal;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimLogRedactorTests
{
    private static string Redact(string json) => ScimLogRedactor.Redact(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Structure_preserves_nested_properties_arrays_and_json_types_without_values()
    {
        var json = """
            {"userName":"alice","password":"p@ss","active":true,"count":42,"other":null,
             "emails":[{"value":"alice@example.com","primary":false}],
             "mixed":["True",true,1,null,[],{}],"empty":[]}
            """;

        var structure = ScimLogRedactor.Describe(Encoding.UTF8.GetBytes(json));

        using var actual = JsonDocument.Parse(structure);
        using var expected = JsonDocument.Parse("""
            {"userName":"string","password":"string","active":"boolean","count":"number","other":"null",
             "emails":[{"value":"string","primary":"boolean"}],
             "mixed":["string","boolean","number","null",[],{}],"empty":[]}
            """);

        JsonElement.DeepEquals(actual.RootElement, expected.RootElement).ShouldBeTrue();
    }

    [Fact]
    public void Filter_expression_is_kept_alongside_other_search_values()
    {
        const string sentinel = "FilterSentinel";
        var json = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],
             "filter":"userName eq \"{{sentinel}}\"","sortBy":"userName","count":7}
            """;

        var redacted = ScimLogRedactor.Redact(Encoding.UTF8.GetBytes(json));

        redacted.ShouldContain(sentinel);
        redacted.ShouldContain("\"sortBy\":\"userName\"");
        redacted.ShouldContain("\"count\":7");
    }

    [Fact]
    public void Filter_named_resource_value_is_kept_outside_search_requests()
    {
        const string filterValue = "custom resource value";
        var redacted = Redact($$"""{"filter":"{{filterValue}}"}""");

        redacted.ShouldContain($"\"filter\":\"{filterValue}\"");
    }

    [Theory]
    [InlineData("top-level attribute", """{"userName":"alice","password":"p@ss"}""")]
    [InlineData("nested in a bulk operation", """{"Operations":[{"method":"POST","data":{"password":"p@ss"}}]}""")]
    [InlineData("patch with password path", """{"Operations":[{"op":"replace","path":"password","value":"p@ss"}]}""")]
    [InlineData("patch with mixed-case password path", """{"Operations":[{"op":"replace","path":"PaSsWoRd","value":"p@ss"}]}""")]
    [InlineData("patch with schema-qualified path", """{"Operations":[{"op":"replace","path":"urn:ietf:params:scim:schemas:core:2.0:User:password","value":"p@ss"}]}""")]
    [InlineData("patch with malformed password path", """{"Operations":[{"op":"replace","path":" password.invalid ","value":"p@ss"}]}""")]
    [InlineData("bulk patch with missing op", """{"Operations":[{"method":"PATCH","path":"/Users/123","data":{"Operations":[{"value":"p@ss"}]}}]}""")]
    [InlineData("patch with duplicate mixed-case paths", """{"Operations":[{"op":"replace","path":"displayName","PATH":null,"value":"p@ss"}]}""")]
    [InlineData("bulk patch with duplicate mixed-case paths", """{"Operations":[{"method":"PATCH","path":"/Users/123","data":{"Operations":[{"op":"replace","path":"displayName","PATH":null,"value":"p@ss"}]}}]}""")]
    [InlineData("patch value object without path", """{"Operations":[{"op":"replace","value":{"Password":"p@ss","active":true}}]}""")]
    [InlineData("top-level attribute with a padded name", """{"userName":"alice"," password":"p@ss"}""")]
    [InlineData("patch value object with a padded password key", """{"Operations":[{"op":"replace","value":{" password":"p@ss","active":true}}]}""")]
    [InlineData("patch scalar without path", """{"Operations":[{"op":"replace","value":"p@ss"}]}""")]
    [InlineData("patch array with a null path", """{"Operations":[{"op":"replace","path":null,"value":["p@ss"]}]}""")]
    public void Password_values_are_removed(string scenario, string json)
    {
        _ = scenario;

        var redacted = Redact(json);

        redacted.ShouldNotContain("p@ss");
        redacted.ShouldContain(ScimLogRedactor.RedactedValue);
    }

    [Theory]
    [InlineData("named path", """{"Operations":[{"op":"replace","path":"displayName","value":"Alice"}]}""", "\"value\":\"Alice\"")]
    [InlineData("object without a path", """{"Operations":[{"op":"replace","value":{"password":"p@ss","displayName":"Alice"}}]}""", "\"displayName\":\"Alice\"")]
    public void Non_password_values_are_kept(string scenario, string json, string expected)
    {
        _ = scenario;
        var redacted = Redact(json);

        redacted.ShouldContain(expected);
    }

    [Fact]
    public void Body_at_the_logging_depth_limit_is_logged_and_redacted()
    {
        var json = string.Concat(Enumerable.Repeat("{\"nested\":", 63)) +
            "{\"password\":\"p@ss\",\"displayName\":\"Alice\"}" + new string('}', 63);

        var redacted = ScimLogRedactor.Redact(
            Encoding.UTF8.GetBytes(json),
            serializerOptions: new JsonSerializerOptions { MaxDepth = 128 });

        redacted.ShouldContain("\"displayName\":\"Alice\"");
        redacted.ShouldContain(ScimLogRedactor.RedactedValue);
        redacted.ShouldNotContain("p@ss");
    }

    [Theory]
    [InlineData("scalar", "\"p@ss\"")]
    [InlineData("array", """["p@ss"]""")]
    public void Non_object_body_is_not_logged(string scenario, string json)
    {
        _ = scenario;

        var redacted = Redact(json);

        redacted.ShouldNotContain("p@ss");
        redacted.ShouldStartWith("[non-object body");
    }

    [Theory]
    [InlineData("UTF-8", false)]
    [InlineData("UTF-16", true)]
    public void Bodies_with_a_byte_order_mark_are_redacted(string scenario, bool useUtf16)
    {
        _ = scenario;
        var encoding = useUtf16 ? Encoding.Unicode : Encoding.UTF8;
        var body = encoding.GetPreamble()
            .Concat(encoding.GetBytes("""{"userName":"alice","password":"p@ss"}"""))
            .ToArray();

        var redacted = ScimLogRedactor.Redact(body, $"application/scim+json; charset={encoding.WebName}");

        redacted.ShouldContain("\"userName\":\"alice\"");
        redacted.ShouldContain(ScimLogRedactor.RedactedValue);
        redacted.ShouldNotContain("p@ss");
    }

    [Theory]
    [InlineData("truncated", """{"password":"p@ss" """)]
    [InlineData("duplicate keys", """{"password":"a","password":"p@ss"}""")]
    public void Unparseable_body_is_not_logged(string scenario, string json)
    {
        _ = scenario;

        var redacted = Redact(json);

        redacted.ShouldNotContain("p@ss");
        redacted.ShouldStartWith("[unparseable body");
    }
}
