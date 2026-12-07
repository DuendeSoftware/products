// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Security.Cryptography.X509Certificates;
using Duende.IdentityServer.Hosting.FederatedSignOut;
using Duende.IdentityServer.Internal.Saml.Sp;
using Duende.IdentityServer.Internal.Saml.Sp.AspNetCore;
using Duende.IdentityServer.Internal.Saml.Sp.Bindings;
using Duende.IdentityServer.Internal.Saml.Sp.Configuration;
using Duende.IdentityServer.Internal.Saml.Sp.Metadata;
using Duende.IdentityServer.Licensing;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Saml;
using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SpIdentityProvider = Duende.IdentityServer.Internal.Saml.Sp.IdentityProvider;

namespace Duende.IdentityServer.Hosting.DynamicProviders;

internal sealed class SamlConfigureOptions : ConfigureAuthenticationOptions<Saml2Options, SamlProvider>
{
    // Stored separately because the base class field is private and we need
    // HttpContext.RequestServices in ResolvePublicOptions.
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IIssuerNameService _issuerNameService;
    private readonly TimeProvider _timeProvider;
    private readonly IdentityServerLicenseValidator _licenseValidator;

    public SamlConfigureOptions(
        IHttpContextAccessor httpContextAccessor,
        IIssuerNameService issuerNameService,
        IdentityServerLicenseValidator licenseValidator,
        TimeProvider timeProvider,
        ILogger<SamlConfigureOptions> logger)
        : base(httpContextAccessor, logger)
    {
        _httpContextAccessor = httpContextAccessor;
        _issuerNameService = issuerNameService ?? throw new ArgumentNullException(nameof(issuerNameService));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _licenseValidator = licenseValidator;
    }

    protected override void Configure(ConfigureAuthenticationContext<Saml2Options, SamlProvider> context)
    {
        var provider = context.IdentityProvider;
        var options = context.AuthenticationOptions;

        // Resolve the public SamlAuthenticationOptions (triggers customer pipeline)
        var publicOptions = ResolvePublicOptions(context.IdentityProvider.Scheme);

        // SignInScheme / SignOutScheme: customer override > DynamicProviderOptions default
        options.SignInScheme = publicOptions?.SignInScheme ?? context.DynamicProviderOptions.SignInScheme;
        options.SignOutScheme = publicOptions?.SignOutScheme ?? context.DynamicProviderOptions.SignOutScheme;

        // Set the SP module path to the dynamic provider path prefix + /Saml2
        // so the handler intercepts paths like /federation/{scheme}/Saml2/Acs
        options.SPOptions.ModulePath = context.PathPrefix + "/Saml2";
        options.SPOptions.TimeProvider = _timeProvider;

        // Set SP entity ID: customer override > provider config > IdentityServer issuer
        var entityId = publicOptions?.SpEntityId
            ?? (!string.IsNullOrWhiteSpace(provider.SpEntityId) ? provider.SpEntityId : null)
            ?? _issuerNameService.GetCurrentAsync(default).GetAwaiter().GetResult();

        options.SPOptions.EntityId = new EntityId(entityId);
        options.SPOptions.RequestedAuthnContext = RequestedAuthnContextMapper.Map(
            publicOptions?.RequestedAuthnContextClassRef ?? provider.RequestedAuthnContextClassRef,
            publicOptions?.RequestedAuthnContextComparison ?? provider.RequestedAuthnContextComparison,
            provider.Scheme);

        // Configure the signing algorithm: customer override > provider config
        var outboundSigningAlgorithm = publicOptions?.OutboundSigningAlgorithm
            ?? provider.OutboundSigningAlgorithm;
        options.SPOptions.OutboundSigningAlgorithm = outboundSigningAlgorithm;

        // WantAssertionsSigned: customer override > provider config
        options.SPOptions.WantAssertionsSigned = publicOptions?.WantAssertionsSigned
            ?? provider.WantAssertionsSigned;

        // AuthnRequestSigningBehavior: customer override > provider config
        var effectiveBehavior = publicOptions?.AuthnRequestSigningBehavior ?? provider.AuthnRequestSigningBehavior;
        options.SPOptions.AuthenticateRequestSigningBehavior = AuthnRequestSigningBehaviorMapper.Map(effectiveBehavior);
        if (effectiveBehavior == AuthnRequestSigningBehavior.Always
            && string.IsNullOrWhiteSpace(provider.SpSigningCertificateBase64))
        {
            throw new InvalidOperationException(
                $"AuthnRequestSigningBehavior is set to Always for provider '{provider.Scheme}', but no SpSigningCertificateBase64 is configured.");
        }

        // IdpInitiatedCallbackUrl: customer override > provider config
        var idpInitiatedCallbackUrl = publicOptions?.IdpInitiatedCallbackUrl
            ?? provider.IdpInitiatedCallbackUrl;
        if (!string.IsNullOrWhiteSpace(idpInitiatedCallbackUrl))
        {
            // Reject scheme-relative URLs (e.g., "//evil.example.com") which browsers
            // treat as external redirects.
            if (idpInitiatedCallbackUrl.StartsWith("//", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"IdpInitiatedCallbackUrl must not be a scheme-relative URL for provider '{provider.Scheme}'.");
            }

            var returnUri = new Uri(idpInitiatedCallbackUrl, UriKind.RelativeOrAbsolute);
            if (returnUri.IsAbsoluteUri && returnUri.Scheme != "http" && returnUri.Scheme != "https")
            {
                throw new InvalidOperationException(
                    $"IdpInitiatedCallbackUrl must use http or https scheme, but got '{returnUri.Scheme}' for provider '{provider.Scheme}'.");
            }

            options.SPOptions.IdpInitiatedCallbackUrl = returnUri;
        }

        // MaxRelayStateLength: customer override > provider config
        var maxRelayStateLength = publicOptions?.MaxRelayStateLength
            ?? provider.MaxRelayStateLength;
        if (maxRelayStateLength < 0)
        {
            throw new InvalidOperationException(
                $"MaxRelayStateLength must be non-negative for provider '{provider.Scheme}'.");
        }
        options.SPOptions.MaxRelayStateLength = maxRelayStateLength;

        if (publicOptions?.MaxXmlNestingDepth is { } maxXmlNestingDepth)
        {
            options.SPOptions.MaxXmlNestingDepth = maxXmlNestingDepth;
        }

        // Wire up the LogoutResponseCreated notification so the AuthenticationRequestHandlerWrapper
        // can intercept IdP-initiated logout and trigger federated sign-out for downstream clients.
        var httpContextAccessor = _httpContextAccessor;
        var existingLogoutResponseCreated = options.Notifications.LogoutResponseCreated;
        options.Notifications.LogoutResponseCreated = (response, request, user, idp) =>
        {
            existingLogoutResponseCreated?.Invoke(response, request, user, idp);

            var bindingUri = idp.SingleLogoutServiceBinding switch
            {
                Saml2BindingType.HttpRedirect => SamlConstants.Bindings.HttpRedirect,
                Saml2BindingType.HttpPost => SamlConstants.Bindings.HttpPost,
                _ => idp.SingleLogoutServiceBinding.ToString()
            };

            SamlSpLogoutContext.SetFromNotification(
                httpContextAccessor.HttpContext,
                idp.EntityId.Id,
                request.Id.Value,
                response.RelayState,
                bindingUri,
                idp.SingleLogoutServiceResponseUrl);
        };

        // Add SP signing certificate if configured
        if (!string.IsNullOrWhiteSpace(provider.SpSigningCertificateBase64))
        {
            var certBytes = Convert.FromBase64String(provider.SpSigningCertificateBase64);
            var password = provider.SpSigningCertificatePassword;
            var cert = X509CertificateLoader.LoadPkcs12(certBytes, password);
            options.SPOptions.ServiceCertificates.Add(new ServiceCertificate
            {
                Certificate = cert,
                Use = CertificateUse.Signing
            });
        }

        // Build and register the remote IdP
        if (!string.IsNullOrWhiteSpace(provider.IdpEntityId))
        {
            _licenseValidator.ValidateSamlIdp(provider.IdpEntityId);
            var allowUnsolicited = publicOptions?.AllowUnsolicitedAuthnResponse ?? provider.AllowUnsolicitedAuthnResponse;
            var idp = BuildIdentityProvider(provider, options.SPOptions, _timeProvider, outboundSigningAlgorithm, allowUnsolicited);
            options.IdentityProviders.Add(idp);
        }
    }

    private SamlAuthenticationOptions? ResolvePublicOptions(string? scheme)
    {
        if (string.IsNullOrWhiteSpace(scheme))
        {
            return null;
        }

        var optionsFactory = _httpContextAccessor.HttpContext?.RequestServices
            .GetService<IOptionsFactory<SamlAuthenticationOptions>>();

        return optionsFactory?.Create(scheme);
    }

    private static SpIdentityProvider BuildIdentityProvider(SamlProvider provider, SPOptions spOptions, TimeProvider timeProvider, string? outboundSigningAlgorithm, bool allowUnsolicited)
    {
        var idp = new SpIdentityProvider(new EntityId(provider.IdpEntityId!), spOptions, timeProvider)
        {
            AllowUnsolicitedAuthnResponse = allowUnsolicited,
            WantAuthnRequestsSigned = false,
            DisableOutboundLogoutRequests = string.IsNullOrWhiteSpace(provider.SingleLogoutServiceUrl),
            OutboundSigningAlgorithm = outboundSigningAlgorithm,
        };

        // Set binding type
        idp.Binding = provider.BindingType.Equals("post", StringComparison.OrdinalIgnoreCase)
            ? Saml2BindingType.HttpPost
            : Saml2BindingType.HttpRedirect;

        // Set SSO URL
        if (!string.IsNullOrWhiteSpace(provider.SingleSignOnServiceUrl))
        {
            idp.SingleSignOnServiceUrl = new Uri(provider.SingleSignOnServiceUrl);
        }

        // Set SLO URL if provided
        if (!string.IsNullOrWhiteSpace(provider.SingleLogoutServiceUrl))
        {
            idp.SingleLogoutServiceUrl = new Uri(provider.SingleLogoutServiceUrl);
        }

        // Add signing certificate if provided
        if (!string.IsNullOrWhiteSpace(provider.SigningCertificateBase64))
        {
            var certBytes = Convert.FromBase64String(provider.SigningCertificateBase64);
            var cert = X509CertificateLoader.LoadCertificate(certBytes);
            idp.SigningKeys.AddConfiguredKey(cert);
        }

        return idp;
    }
}
