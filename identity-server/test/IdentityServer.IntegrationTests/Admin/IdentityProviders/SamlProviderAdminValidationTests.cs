// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.IdentityProviders;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Stores.Storage.IdentityProviders;
using Duende.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.IntegrationTests.Admin.IdentityProviders;

public sealed class SamlProviderAdminValidationTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private ServiceProvider? _provider;
    private IServiceScope? _scope;

    private IIdentityProviderAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IIdentityProviderAdmin>();
    private IIdentityProviderStore Store => _scope!.ServiceProvider.GetRequiredService<IIdentityProviderStore>();

    [Theory]
    [InlineData(SamlAuthnContextComparison.Exact)]
    [InlineData(SamlAuthnContextComparison.Minimum)]
    [InlineData(SamlAuthnContextComparison.Maximum)]
    [InlineData(SamlAuthnContextComparison.Better)]
    public async Task create_saml_provider_accepts_each_defined_requested_authn_context_comparison(
        SamlAuthnContextComparison comparison)
    {
        var provider = CreateProvider();
        provider.ExtendedProperties.Set(
            DefaultSamlProviderSchema.RequestedAuthnContextClassRef,
            "urn:example:staff");
        provider.ExtendedProperties.Set(
            DefaultSamlProviderSchema.RequestedAuthnContextComparison,
            comparison.ToString());

        var createResult = await Admin.CreateAsync(provider, _ct);

        createResult.IsSuccess.ShouldBeTrue();
        var stored = await Store.GetBySchemeAsync(provider.Scheme, _ct);
        stored.ShouldBeOfType<SamlProvider>().RequestedAuthnContextComparison.ShouldBe(comparison);
    }

    [Fact]
    public async Task create_saml_provider_rejects_unknown_comparison_without_echoing_it()
    {
        const string rawComparison = "configured-unknown-comparison";
        var provider = CreateProvider();
        provider.ExtendedProperties.Set(
            DefaultSamlProviderSchema.RequestedAuthnContextClassRef,
            "urn:example:staff");
        provider.ExtendedProperties.Set(
            DefaultSamlProviderSchema.RequestedAuthnContextComparison,
            rawComparison);

        var result = await Admin.CreateAsync(provider, _ct);

        result.IsSuccess.ShouldBeFalse();
        var message = ValidationMessage(result);
        message.ShouldContain("RequestedAuthnContextComparison");
        message.ShouldNotContain(rawComparison);
    }

    [Fact]
    public async Task create_saml_provider_rejects_comparison_without_class_ref_without_echoing_it()
    {
        var provider = CreateProvider();
        provider.ExtendedProperties.Set(
            DefaultSamlProviderSchema.RequestedAuthnContextComparison,
            nameof(SamlAuthnContextComparison.Exact));

        var result = await Admin.CreateAsync(provider, _ct);

        result.IsSuccess.ShouldBeFalse();
        var message = ValidationMessage(result);
        message.ShouldContain("RequestedAuthnContextComparison");
        message.ShouldNotContain(nameof(SamlAuthnContextComparison.Exact));
    }

    [Fact]
    public async Task create_saml_provider_rejects_relative_class_ref_without_echoing_it()
    {
        const string classRef = "configured-relative-class-ref";
        var provider = CreateProvider();
        provider.ExtendedProperties.Set(DefaultSamlProviderSchema.RequestedAuthnContextClassRef, classRef);

        var result = await Admin.CreateAsync(provider, _ct);

        result.IsSuccess.ShouldBeFalse();
        var message = ValidationMessage(result);
        message.ShouldContain("RequestedAuthnContextClassRef");
        message.ShouldNotContain(classRef);
    }

    [Fact]
    public async Task create_saml_provider_rejects_over_limit_class_ref_without_echoing_it()
    {
        var classRef = $"urn:{new string('a', 497)}"; // 501 characters
        var provider = CreateProvider();
        provider.ExtendedProperties.Set(DefaultSamlProviderSchema.RequestedAuthnContextClassRef, classRef);

        var result = await Admin.CreateAsync(provider, _ct);

        result.IsSuccess.ShouldBeFalse();
        var message = ValidationMessage(result);
        message.ShouldContain("RequestedAuthnContextClassRef");
        message.ShouldNotContain(classRef);
    }

    [Fact]
    public async Task create_saml_provider_accepts_class_ref_at_500_character_limit()
    {
        var provider = CreateProvider();
        provider.ExtendedProperties.Set(
            DefaultSamlProviderSchema.RequestedAuthnContextClassRef,
            $"urn:{new string('a', 496)}");

        var result = await Admin.CreateAsync(provider, _ct);

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task validating_store_ignores_invalid_persisted_requested_authn_context_comparison()
    {
        var scheme = $"saml_{Guid.NewGuid():N}";
        await SeedProvider(scheme,
            ("IdpEntityId", "https://idp.example.com/saml"),
            ("SingleSignOnServiceUrl", "https://idp.example.com/sso"),
            ("RequestedAuthnContextClassRef", "urn:example:staff"),
            ("RequestedAuthnContextComparison", "invalid-comparison"));

        var loaded = await Store.GetBySchemeAsync(scheme, _ct);

        var saml = loaded.ShouldBeOfType<SamlProvider>();
        saml.RequestedAuthnContextComparison.ShouldBeNull();
    }

    [Fact]
    public async Task validating_store_still_rejects_other_invalid_saml_settings()
    {
        var scheme = $"saml_{Guid.NewGuid():N}";
        await SeedProvider(scheme,
            ("IdpEntityId", "https://idp.example.com/saml"),
            ("SingleSignOnServiceUrl", "https://idp.example.com/sso"),
            ("BindingType", "soap"));

        var loaded = await Store.GetBySchemeAsync(scheme, _ct);

        loaded.ShouldBeNull();
    }

    public async ValueTask InitializeAsync()
    {
        _provider = await StorageTestFixture.CreateProviderAsync(
            builder =>
            {
                builder.AddSamlDynamicProvider();
                builder.AddIdentityProviderStore<IdentityProviderStore>();
            },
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

    private static CreateIdentityProvider CreateProvider()
    {
        var provider = new CreateIdentityProvider
        {
            Scheme = $"saml_{Guid.NewGuid():N}",
            Type = "saml"
        };
        provider.ExtendedProperties.Set(
            DefaultSamlProviderSchema.IdpEntityId,
            "https://idp.example.com/saml");
        provider.ExtendedProperties.Set(
            DefaultSamlProviderSchema.SingleSignOnServiceUrl,
            "https://idp.example.com/sso");
        return provider;
    }

    private async Task SeedProvider(string scheme, params (string Name, string Value)[] properties)
    {
        var id = UuidV7.New();
        var dso = new IdentityProviderDso.V1
        {
            Id = id.Value,
            Scheme = scheme,
            Enabled = true,
            Type = "saml",
            ExtendedAttributeValues = properties
                .Select(property => new AttributeValueDso.V1(property.Name, property.Value))
                .ToList()
        };
        var repository = _scope!.ServiceProvider.GetRequiredService<IdentityProviderRepository>();

        var result = await repository.CreateAsync(id, dso, _ct);

        result.Kind.ShouldBe(IdentityProviderBatchOutcomeKind.Success);
    }

    private static string ValidationMessage(SaveResult<IdentityProviderId> result)
    {
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(error => error.Code == "validation_failed");
        return string.Join(" ", result.Errors.Select(error => error.Message));
    }
}
