// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityModel;
using Duende.IdentityModel.Client;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores;
using Duende.IdentityServer.Test;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using static Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms.SigningAlgorithmPipeline;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

public class CodeFlowSignInTests
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithHashFunction), MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_the_id_token_algorithm_defines_a_hash_function_expect_at_hash_computed_with_it(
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
            "an ID token signed with the algorithm its client names is a precondition");

        new JsonWebToken(tokenResponse.IdentityToken).GetClaim(JwtClaimTypes.AccessTokenHash).Value.ShouldBe(
            LeftHalfOfHash(tokenResponse.AccessToken, algorithm),
            "at_hash is the left half of the access token's hash, with the hash function the ID token's algorithm defines");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithoutHashFunction),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_the_id_token_algorithm_defines_no_hash_function_expect_no_at_hash(string algorithm)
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
        new JsonWebToken(tokenResponse.IdentityToken).Claims.Select(c => c.Type).ShouldNotContain(
            JwtClaimTypes.AccessTokenHash,
            "OpenID Connect makes at_hash optional for ID tokens from the token endpoint, so it is left out when there's no hash function to compute it");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithHashFunction), MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_the_id_token_algorithm_defines_a_hash_function_expect_s_hash_computed_with_it(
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
        pipeline.Options.EmitStateHash = true;

        await pipeline.LoginAsync("user");
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.Code, "openid", client.RedirectUris.Single(), state: "state", nonce: "nonce");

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
            "an ID token signed with the algorithm its client names is a precondition");

        new JsonWebToken(tokenResponse.IdentityToken).GetClaim(JwtClaimTypes.StateHash).Value.ShouldBe(
            LeftHalfOfHash("state", algorithm),
            "s_hash is the left half of the state's hash, with the hash function the ID token's algorithm defines");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithoutHashFunction),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_the_id_token_algorithm_defines_no_hash_function_expect_no_s_hash(string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.AuthorizationCode, algorithm);

        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(CreateSigningKey(algorithm), algorithm);

        pipeline.Initialize();
        pipeline.Options.EmitStateHash = true;

        await pipeline.LoginAsync("user");
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.Code, "openid", client.RedirectUris.Single(), state: "state", nonce: "nonce");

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
        new JsonWebToken(tokenResponse.IdentityToken).Claims.Select(c => c.Type).ShouldNotContain(
            JwtClaimTypes.StateHash,
            "the state isn't hashed into the ID token when its algorithm defines no hash function");
    }

    [Fact]
    public async Task when_a_client_starts_sign_in_while_the_signing_keys_are_unavailable_expect_the_login_page()
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());

        var client = AddClient(pipeline, "client", GrantType.AuthorizationCode);

        pipeline.OnPreConfigureServices += services =>
            services.AddSingleton<ISigningCredentialStore, UnavailableSigningCredentialStore>();

        pipeline.Initialize();

        var authorizeUrl = pipeline.CreateAuthorizeUrl(client.ClientId, OidcConstants.ResponseTypes.Code, "openid",
            client.RedirectUris.Single());

        // act
        await pipeline.BrowserClient.GetAsync(authorizeUrl, _ct);

        // assert
        pipeline.LoginWasCalled.ShouldBeTrue(
            "validating a code flow request reads no signing key, so the user is sent to sign in although no key can be read");
    }

    private sealed class UnavailableSigningCredentialStore : ISigningCredentialStore
    {
        public Task<SigningCredentials> GetSigningCredentialsAsync(Ct ct) =>
            throw new InvalidOperationException("The signing keys are unavailable.");
    }
}
