// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Fields;

namespace Duende.Storage.Internal.Querying;

public sealed class ProjectionFieldValidatorTests
{
    [Fact]
    public void accepts_fields_with_distinct_paths() =>
        Should.NotThrow(() => ProjectionFieldValidator.ValidateNoCasingCollisions(
        [
            new StringField("name"),
            new StringField("email"),
        ]));

    [Fact]
    public void accepts_the_same_field_requested_twice() =>
        Should.NotThrow(() => ProjectionFieldValidator.ValidateNoCasingCollisions(
        [
            new StringField("name", casing: StringCasing.Sensitive),
            new StringField("name", casing: StringCasing.Sensitive),
        ]));

    [Fact]
    public void rejects_the_same_path_requested_sensitive_and_insensitive()
    {
        var ex = Should.Throw<ArgumentException>(() => ProjectionFieldValidator.ValidateNoCasingCollisions(
        [
            new StringField("name", casing: StringCasing.Sensitive),
            new StringField("name", casing: StringCasing.Insensitive),
        ]));

        ex.ParamName.ShouldBe("fields");
        ex.Message.ShouldContain("NAME");
        ex.Message.ShouldContain("different casing");
    }

    [Fact]
    public void rejects_the_same_path_regardless_of_which_field_type_declares_each_casing()
    {
        var ex = Should.Throw<ArgumentException>(() => ProjectionFieldValidator.ValidateNoCasingCollisions(
        [
            new ExactMatchField("apiKey", casing: StringCasing.Sensitive),
            new ExactMatchField("apiKey", casing: StringCasing.Insensitive),
        ]));

        ex.Message.ShouldContain("APIKEY");
    }

    [Fact]
    public void accepts_an_empty_collection() =>
        Should.NotThrow(() => ProjectionFieldValidator.ValidateNoCasingCollisions([]));
}
