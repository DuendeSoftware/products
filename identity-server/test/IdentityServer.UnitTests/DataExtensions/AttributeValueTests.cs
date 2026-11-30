// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using Duende.IdentityServer.DataExtensions;

namespace IdentityServer.UnitTests.DataExtensions;

public static class AttributeValueTests
{
    private static AttributeCode Code(string code) => AttributeCode.Create(code);

    [Fact]
    public static void load_with_case_colliding_keys_builds_without_error_and_keeps_both_values()
    {
        var value = new Dictionary<string, object> { ["foo"] = "first", ["FOO"] = "second" };

        var attribute = AttributeValue.Load<IReadOnlyDictionary<string, object>>(Code("name"), value);

        attribute.TypedValue["foo"].ShouldBe("first");
        attribute.TypedValue["FOO"].ShouldBe("second");
    }

    [Fact]
    public static void load_with_non_colliding_keys_is_looked_up_case_insensitively()
    {
        var value = new Dictionary<string, object> { ["givenName"] = "Alice" };

        var attribute = AttributeValue.Load<IReadOnlyDictionary<string, object>>(Code("name"), value);

        attribute.TypedValue["GIVENNAME"].ShouldBe("Alice");
        attribute.TypedValue["givenname"].ShouldBe("Alice");
    }
}
