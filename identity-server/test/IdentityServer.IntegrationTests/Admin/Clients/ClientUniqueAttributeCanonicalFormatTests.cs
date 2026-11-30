// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.Clients;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Validation;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.IntegrationTests.Admin.Clients;

/// <summary>
/// A unique attribute value is written and looked up in one canonical form per scalar type, so two values
/// that mean the same number or instant collide as a duplicate and a lookup finds the holder regardless of
/// how the value was originally written (decimal scale, or a <see cref="DateTimeOffset"/>'s offset).
/// </summary>
public sealed class ClientUniqueAttributeCanonicalFormatTests : IAsyncLifetime
{
    private static readonly AttributeCode Balance = AttributeCode.Create("balance");
    private static readonly AttributeCode Stamp = AttributeCode.Create("stamp");

    private static readonly SchemaConfiguration Schema = new()
    {
        SchemaId = SchemaId.Client,
        AttributeDefinitions =
        [
            new AttributeDefinition { Code = Balance, AttributeType = new ScalarAttributeType(ScalarDataType.Decimal), IsUnique = true },
            new AttributeDefinition { Code = Stamp, AttributeType = new ScalarAttributeType(ScalarDataType.DateTime), IsUnique = true },
        ],
    };

    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private ServiceProvider? _provider;
    private IServiceScope? _scope;

    private IClientAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IClientAdmin>();

    [Fact]
    public async Task Decimal_values_with_different_scales_are_treated_as_equal()
    {
        var first = new CreateClient { ClientId = "decimal-a" };
        first.ExtendedProperties.Set(Balance, 1.00m);
        (await Admin.CreateAsync(first, _ct)).IsSuccess.ShouldBeTrue();

        // A query filter value "1" and a lookup with 1.0m both mean the same number as the stored 1.00m.
        var query = await Admin.QueryAsync(new() { Filter = SearchExpression.Create("balance eq 1") }, _ct);
        query.Results.ShouldHaveSingleItem().ClientId.ShouldBe("decimal-a");

        var lookup = await Admin.GetByAttributeAsync(Balance, 1.0m, _ct);
        lookup.Found.ShouldBeTrue();
        lookup.Item!.ClientId.ShouldBe("decimal-a");

        var second = new CreateClient { ClientId = "decimal-b" };
        second.ExtendedProperties.Set(Balance, 1.0m);
        var result = await Admin.CreateAsync(second, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "duplicate_value" &&
            e.PropertyNames != null && e.PropertyNames.Contains("ExtendedProperties.balance"));
    }

    [Fact]
    public async Task Decimal_lookup_converts_an_int_value_to_the_attribute_schema_type()
    {
        var client = new CreateClient { ClientId = "decimal-c" };
        client.ExtendedProperties.Set(Balance, 1.00m);
        (await Admin.CreateAsync(client, _ct)).IsSuccess.ShouldBeTrue();

        var lookup = await Admin.GetByAttributeAsync(Balance, 1, _ct);

        lookup.Found.ShouldBeTrue();
        lookup.Item!.ClientId.ShouldBe("decimal-c");
    }

    [Fact]
    public async Task Distinct_date_times_less_than_a_second_apart_are_both_created_and_each_found_by_its_own_lookup()
    {
        var firstTime = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero).AddMilliseconds(100);
        var secondTime = firstTime.AddMilliseconds(800);

        var first = new CreateClient { ClientId = "stamp-a" };
        first.ExtendedProperties.Set(Stamp, firstTime);
        (await Admin.CreateAsync(first, _ct)).IsSuccess.ShouldBeTrue();

        var second = new CreateClient { ClientId = "stamp-b" };
        second.ExtendedProperties.Set(Stamp, secondTime);
        (await Admin.CreateAsync(second, _ct)).IsSuccess.ShouldBeTrue();

        var foundFirst = await Admin.GetByAttributeAsync(Stamp, firstTime, _ct);
        var foundSecond = await Admin.GetByAttributeAsync(Stamp, secondTime, _ct);

        foundFirst.Item!.ClientId.ShouldBe("stamp-a");
        foundSecond.Item!.ClientId.ShouldBe("stamp-b");
    }

    [Fact]
    public async Task Same_instant_with_a_different_offset_is_treated_as_a_duplicate()
    {
        var utc = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
        var first = new CreateClient { ClientId = "stamp-c" };
        first.ExtendedProperties.Set(Stamp, utc);
        (await Admin.CreateAsync(first, _ct)).IsSuccess.ShouldBeTrue();

        var sameInstantDifferentOffset = utc.ToOffset(TimeSpan.FromHours(2));
        var lookup = await Admin.GetByAttributeAsync(Stamp, sameInstantDifferentOffset, _ct);
        lookup.Item!.ClientId.ShouldBe("stamp-c");

        var second = new CreateClient { ClientId = "stamp-d" };
        second.ExtendedProperties.Set(Stamp, sameInstantDifferentOffset);
        var result = await Admin.CreateAsync(second, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "duplicate_value" &&
            e.PropertyNames != null && e.PropertyNames.Contains("ExtendedProperties.stamp"));
    }

    public async ValueTask InitializeAsync()
    {
        _provider = await StorageTestFixture.CreateProviderAsync(
            builder => builder
                .AddClientConfigurationValidator<NopClientConfigurationValidator>()
                .AddInMemoryDataExtensionSchemas([Schema]),
            _ct);
        _scope = _provider.CreateScope();
    }

    public async ValueTask DisposeAsync()
    {
        _scope?.Dispose();
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
    }
}
