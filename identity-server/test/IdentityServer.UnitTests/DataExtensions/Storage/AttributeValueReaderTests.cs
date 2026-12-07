// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Stores.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace IdentityServer.UnitTests.DataExtensions.Storage;

public class AttributeValueReaderTests
{
    private const string StoredSecretValue = "top-secret-stored-value";

    private static readonly StoredAttributeOwner Owner =
        new("client", "my-client", SchemaId.Client);

    private static AttributeSchema SchemaWith(params AttributeDefinition[] definitions) =>
        AttributeSchema.Load(definitions);

    private static AttributeDefinition ScalarDef(string code, ScalarDataType dataType) => new()
    {
        Code = AttributeCode.Create(code),
        AttributeType = new ScalarAttributeType(dataType),
        Description = AttributeDescription.Create("test")
    };

    [Fact]
    public void Read_logs_one_warning_listing_every_skipped_path()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.Integer));
        var dsos = new[]
        {
            new AttributeValueDso.V1("name", StoredSecretValue),
            new AttributeValueDso.V1("undefined_one", "x"),
            new AttributeValueDso.V1("undefined_two", "y"),
        };
        var logger = new FakeLogger<AttributeValueReader>();
        var reader = new AttributeValueReader(logger);

        var result = reader.Read(dsos, schema, Owner);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBe(["name", "undefined_one", "undefined_two"]);
        var warnings = logger.Collector.GetSnapshot().Where(r => r.Level == LogLevel.Warning).ToList();
        warnings.Count.ShouldBe(1);
    }

    [Fact]
    public void Read_logs_the_exact_message_with_natural_key_schema_and_paths()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.Integer));
        var dsos = new[] { new AttributeValueDso.V1("name", "not-a-number") };
        var logger = new FakeLogger<AttributeValueReader>();
        var reader = new AttributeValueReader(logger);

        _ = reader.Read(dsos, schema, Owner);

        var record = logger.Collector.GetSnapshot().Single();
        record.Id.Name.ShouldBe("StoredAttributeValuesSkipped");
        record.Message.ShouldBe(
            "Data for entity client with ID my-client no longer matches schema client. The values [name] are no longer valid and are skipped when reading. Writing this entity back will permanently remove the invalid values.");
    }

    [Fact]
    public void Read_caps_the_path_list_at_twenty_and_appends_and_n_more()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var dsos = Enumerable.Range(0, 23)
            .Select(i => new AttributeValueDso.V1($"undefined_{i:D2}", "value"))
            .ToArray();
        var logger = new FakeLogger<AttributeValueReader>();
        var reader = new AttributeValueReader(logger);

        _ = reader.Read(dsos, schema, Owner);

        var record = logger.Collector.GetSnapshot().Single();
        var expectedPaths = string.Join(", ", Enumerable.Range(0, 20).Select(i => $"undefined_{i:D2}"));
        record.Message.ShouldContain($"[{expectedPaths}, and 3 more]");
    }

    [Fact]
    public void Read_logs_invalid_name_placeholder_for_a_stored_name_that_is_not_a_valid_attribute_code()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var dsos = new[] { new AttributeValueDso.V1("not a valid code!", "value") };
        var logger = new FakeLogger<AttributeValueReader>();
        var reader = new AttributeValueReader(logger);

        var result = reader.Read(dsos, schema, Owner);

        result.InvalidPaths.ShouldBe(["<invalid-name>"]);
        logger.Collector.GetSnapshot().Single().Message.ShouldContain("[<invalid-name>]");
    }

    [Fact]
    public void Read_lists_an_attribute_the_schema_no_longer_defines()
    {
        var schema = SchemaWith(ScalarDef("kept", ScalarDataType.String));
        var dsos = new[] { new AttributeValueDso.V1("removed", "value") };
        var logger = new FakeLogger<AttributeValueReader>();
        var reader = new AttributeValueReader(logger);

        var result = reader.Read(dsos, schema, Owner);

        result.InvalidPaths.ShouldBe(["removed"]);
        logger.Collector.GetSnapshot().Single().Message.ShouldContain("[removed]");
    }

    [Fact]
    public void Read_does_not_list_or_warn_about_a_stored_null()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var dsos = new[] { new AttributeValueDso.V1("name", null) };
        var logger = new FakeLogger<AttributeValueReader>();
        var reader = new AttributeValueReader(logger);

        var result = reader.Read(dsos, schema, Owner);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBeEmpty();
        logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    public void Read_does_not_log_when_nothing_is_skipped()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var dsos = new[] { new AttributeValueDso.V1("name", "Alice") };
        var logger = new FakeLogger<AttributeValueReader>();
        var reader = new AttributeValueReader(logger);

        var result = reader.Read(dsos, schema, Owner);

        result.Values.ShouldHaveSingleItem();
        logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    public void Read_does_not_log_when_the_schema_is_null()
    {
        var dsos = new[] { new AttributeValueDso.V1("name", "Alice") };
        var logger = new FakeLogger<AttributeValueReader>();
        var reader = new AttributeValueReader(logger);

        var result = reader.Read(dsos, null, Owner);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBeEmpty();
        logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    public void ReadSilently_never_logs()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.Integer));
        var dsos = new[]
        {
            new AttributeValueDso.V1("name", StoredSecretValue),
            new AttributeValueDso.V1("undefined", "value"),
        };

        var result = AttributeValueReader.ReadSilently(dsos, schema);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBe(["name", "undefined"]);
    }

    [Fact]
    public void Read_never_puts_a_stored_value_in_the_log()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.Integer));
        var dsos = new[] { new AttributeValueDso.V1("name", StoredSecretValue) };
        var logger = new FakeLogger<AttributeValueReader>();
        var reader = new AttributeValueReader(logger);

        _ = reader.Read(dsos, schema, Owner);

        logger.Collector.GetSnapshot().ShouldAllBe(r => !r.Message.Contains(StoredSecretValue));
    }
}
