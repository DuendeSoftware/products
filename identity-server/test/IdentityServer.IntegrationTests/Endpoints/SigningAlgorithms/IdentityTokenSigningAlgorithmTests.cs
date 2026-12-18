// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityModel;
using Duende.IdentityModel.Client;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Test;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using static Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms.SigningAlgorithmPipeline;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

public class IdentityTokenSigningAlgorithmTests
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamilyOtherThanTheDeveloperKey),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_a_client_names_a_signing_algorithm_expect_its_id_token_signed_with_it(string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.AuthorizationCode, algorithm);

        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(CreateSigningKey(algorithm), algorithm);

        pipeline.Initialize();

        await pipeline.LoginAsync("user");
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.Code, "openid", client.RedirectUris.Single(), nonce: "nonce");

        var tokenRequest = new AuthorizationCodeTokenRequest
        {
            Address = IdentityServerPipeline.TokenEndpoint,
            ClientId = client.ClientId,
            Code = authorization.Code,
            RedirectUri = client.RedirectUris.Single()
        };

        // act
        var tokenResponse = await pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(tokenRequest, _ct);

        // assert
        new JsonWebToken(tokenResponse.IdentityToken).Alg.ShouldBe(algorithm,
            "the ID token is signed with the algorithm its client names");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamilyOtherThanTheDeveloperKey),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_a_client_names_no_signing_algorithm_expect_its_id_token_signed_with_the_default_key(
        string defaultAlgorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.AuthorizationCode);

        pipeline.OnPreConfigureServices += services =>
            services.AddIdentityServerBuilder()
                .AddSigningCredential(CreateSigningKey(defaultAlgorithm), defaultAlgorithm);

        pipeline.Initialize();

        await pipeline.LoginAsync("user");
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.Code, "openid", client.RedirectUris.Single(), nonce: "nonce");

        var tokenRequest = new AuthorizationCodeTokenRequest
        {
            Address = IdentityServerPipeline.TokenEndpoint,
            ClientId = client.ClientId,
            Code = authorization.Code,
            RedirectUri = client.RedirectUris.Single()
        };

        // act
        var tokenResponse = await pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(tokenRequest, _ct);

        // assert
        new JsonWebToken(tokenResponse.IdentityToken).Alg.ShouldBe(defaultAlgorithm,
            "a client that names no algorithm gets an ID token signed with the default key, the first one registered");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.All), MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_a_client_verifies_its_id_token_against_the_published_keys_expect_a_valid_signature(
        string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.AuthorizationCode, algorithm);

        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(CreateSigningKey(algorithm), algorithm);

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

        new JsonWebToken(tokenResponse.IdentityToken).Alg.ShouldBe(algorithm,
            "an ID token signed with the algorithm its client names is a precondition");

        // act
        var validation =
            await new JsonWebTokenHandler().ValidateTokenAsync(tokenResponse.IdentityToken, validationParameters);

        // assert
        validation.IsValid.ShouldBeTrue(
            $"a client verifies the ID token with a key from the published JWKS: {validation.Exception?.Message}");
    }
}
