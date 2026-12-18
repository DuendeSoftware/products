// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityModel;
using Duende.IdentityModel.Client;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores;
using Duende.IdentityServer.Test;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using static Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms.SigningAlgorithmPipeline;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

public class KeyManagementSigningAlgorithmTests : IDisposable
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private readonly string _keyPath = Path.Combine(Path.GetTempPath(), $"is_keys_{Guid.NewGuid():N}");

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.All), MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_key_management_creates_a_key_expect_tokens_it_signs_to_verify_against_the_published_keys(
        string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.AuthorizationCode, algorithm);

        UseKeyManagement(pipeline, new SigningAlgorithmOptions(algorithm));

        pipeline.Initialize();

        await pipeline.LoginAsync("user");
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.Code, "openid", client.RedirectUris.Single(), nonce: "nonce");
        var tokenResponse = await pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(
            new AuthorizationCodeTokenRequest
            {
                Address = IdentityServerPipeline.TokenEndpoint,
                ClientId = client.ClientId,
                Code = authorization.Code,
                RedirectUri = client.RedirectUris.Single()
            }, _ct);

        var jwksResponse = await pipeline.BackChannelClient.GetAsync(IdentityServerPipeline.DiscoveryKeysEndpoint, _ct);
        var validationParameters = new TokenValidationParameters
        {
            ValidIssuer = IdentityServerPipeline.BaseUrl,
            ValidateAudience = false,
            IssuerSigningKeys = new JsonWebKeySet(await jwksResponse.Content.ReadAsStringAsync(_ct)).GetSigningKeys()
        };

        tokenResponse.IsError.ShouldBeFalse(
            $"the token endpoint issuing an ID token is a precondition: {tokenResponse.Error}");

        // act
        var validation =
            await new JsonWebTokenHandler().ValidateTokenAsync(tokenResponse.IdentityToken, validationParameters);

        // assert
        validation.IsValid.ShouldBeTrue(
            $"a client verifies the ID token with the managed key's entry in the published JWKS: {validation.Exception?.Message}");
    }

    [Fact]
    public async Task
        when_key_management_is_configured_to_wrap_a_key_that_cannot_be_wrapped_in_a_certificate_expect_the_first_request_that_loads_keys_to_fail()
    {
        // arrange
        var pipeline = new IdentityServerPipeline();

        UseKeyManagement(pipeline,
            new SigningAlgorithmOptions(SecurityAlgorithms.MlDsa65) { UseX509Certificate = true });

        pipeline.Initialize();

        // act
        var exception = await Record.ExceptionAsync(() =>
            pipeline.BackChannelClient.GetAsync(IdentityServerPipeline.DiscoveryKeysEndpoint, _ct));

        // assert
        exception.ShouldNotBeNull(
            "the host starts, and the configuration is refused when IdentityServer first loads its keys");
        exception.Message.ShouldBe(
            "UseX509Certificate not currently supported for EC or ML-DSA keys. Signing algorithm(s): 'ML-DSA-65'.",
            "the operator learns that a managed ML-DSA key can't be wrapped in an X.509 certificate");
    }

    public void Dispose()
    {
        if (Directory.Exists(_keyPath))
        {
            Directory.Delete(_keyPath, recursive: true);
        }
    }

    private void UseKeyManagement(IdentityServerPipeline pipeline, SigningAlgorithmOptions signingAlgorithm) =>
        pipeline.OnPostConfigureServices += services =>
        {
            services.RemoveAll<ISigningCredentialStore>();
            services.RemoveAll<IValidationKeysStore>();
            services.Configure<IdentityServerOptions>(options =>
            {
                options.KeyManagement.Enabled = true;
                options.KeyManagement.KeyPath = _keyPath;
                options.KeyManagement.InitializationSynchronizationDelay = TimeSpan.FromMilliseconds(1);
                // Every request reads the keys back from the store and unprotects them, instead of signing with the ones just created
                options.KeyManagement.KeyCacheDuration = TimeSpan.Zero;
                options.KeyManagement.SigningAlgorithms = [signingAlgorithm];
            });
        };
}
