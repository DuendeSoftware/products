// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace UnitTests.Configuration;

public class IdentityServerOptionsValidatorTests
{
    private const string Category = "IdentityServerOptionsValidator Tests";

    private static ValidateOptionsResult Validate(int? maxPrivateKeyJwtLifetime)
    {
        var validator = new IdentityServerOptionsValidator();
        var options = new IdentityServerOptions
        {
            MaxPrivateKeyJwtLifetime = maxPrivateKeyJwtLifetime
        };

        return validator.Validate(name: null, options);
    }

    [Fact]
    [Trait("Category", Category)]
    public void Validator_fails_for_zero_max_private_key_jwt_lifetime()
    {
        var result = Validate(0);

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("MaxPrivateKeyJwtLifetime");
    }

    [Fact]
    [Trait("Category", Category)]
    public void Validator_fails_for_negative_max_private_key_jwt_lifetime()
    {
        var result = Validate(-1);

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("MaxPrivateKeyJwtLifetime");
    }

    [Fact]
    [Trait("Category", Category)]
    public void Validator_succeeds_for_null_and_positive_max_private_key_jwt_lifetime()
    {
        Validate(null).Succeeded.ShouldBeTrue();
        Validate(60).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("Category", Category)]
    public void Resolving_options_fails_when_max_private_key_jwt_lifetime_is_not_positive()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddIdentityServer(o => o.MaxPrivateKeyJwtLifetime = 0);

        using var app = builder.Build();

        Should.Throw<OptionsValidationException>(() => app.Services.GetRequiredService<IdentityServerOptions>());
    }

    [Fact]
    [Trait("Category", Category)]
    public void Configure_delegate_runs_once_and_options_instances_are_the_same()
    {
        var configureCount = 0;
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddIdentityServer(_ => configureCount++);

        using var app = builder.Build();

        var directOptions = app.Services.GetRequiredService<IdentityServerOptions>();
        var wrappedOptions = app.Services.GetRequiredService<IOptions<IdentityServerOptions>>().Value;

        configureCount.ShouldBe(1);
        ReferenceEquals(directOptions, wrappedOptions).ShouldBeTrue();
    }
}
