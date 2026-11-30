// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.DataExtensions;

namespace Duende.Spaces;

public sealed class SpaceConfigurationTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

    private static SpaceConfiguration CreateConfiguration() => new()
    {
        Name = "Test Space",
        PoolId = 1,
        MatchPatterns = new List<SpaceMatchPattern>
        {
            new() { Origin = "https://a.example.com" }
        },
        Created = Now,
        LastUpdated = Now
    };

    [Fact]
    public void MatchPatterns_cannot_be_cast_back_to_a_mutable_list()
    {
        var config = CreateConfiguration();

        (config.MatchPatterns is List<SpaceMatchPattern>).ShouldBeFalse();
    }

    [Fact]
    public void MatchPatterns_is_not_affected_by_mutating_the_source_list_passed_at_construction()
    {
        var source = new List<SpaceMatchPattern> { new() { Origin = "https://a.example.com" } };
        var config = new SpaceConfiguration
        {
            Name = "Test Space",
            PoolId = 1,
            MatchPatterns = source,
            Created = Now,
            LastUpdated = Now
        };

        source.Add(new SpaceMatchPattern { Origin = "https://b.example.com" });

        config.MatchPatterns.Count.ShouldBe(1);
    }

    private static SpaceConfiguration CreateConfigurationWithExtendedProperties()
    {
        var extendedProperties = new AttributeValueCollection();
        extendedProperties.Set(AttributeCode.Create("company_id"), "acme");

        return new SpaceConfiguration
        {
            Name = "Test Space",
            PoolId = 1,
            MatchPatterns = new List<SpaceMatchPattern>
            {
                new() { Origin = "https://a.example.com" }
            },
            ExtendedProperties = extendedProperties,
            Created = Now,
            LastUpdated = Now
        };
    }

    [Fact]
    public void ToUpdate_mutating_the_result_does_not_change_the_source_configuration()
    {
        var config = CreateConfigurationWithExtendedProperties();

        var update = config.ToUpdate();
        update.MatchPatterns.Add(new SpaceMatchPattern { Origin = "https://extra.example.com" });
        update.ExtendedProperties.Set(AttributeCode.Create("company_id"), "other");

        config.MatchPatterns.Count.ShouldBe(1);
        config.ExtendedProperties.OfType<AttributeValue<string>>()
            .First(a => a.Code.Value == "company_id").TypedValue.ShouldBe("acme");
    }

    [Fact]
    public void ToCreate_mutating_the_result_does_not_change_the_source_configuration()
    {
        var config = CreateConfigurationWithExtendedProperties();

        var create = config.ToCreate();
        create.MatchPatterns.Add(new SpaceMatchPattern { Origin = "https://extra.example.com" });
        create.ExtendedProperties.Set(AttributeCode.Create("company_id"), "other");

        config.MatchPatterns.Count.ShouldBe(1);
        config.ExtendedProperties.OfType<AttributeValue<string>>()
            .First(a => a.Code.Value == "company_id").TypedValue.ShouldBe("acme");
    }
}
