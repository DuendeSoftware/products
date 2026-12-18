// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityModel;
using Duende.IdentityModel.Client;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Test;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using static Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms.SigningAlgorithmPipeline;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

public class SignOutTests
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamily), MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_an_id_token_identity_server_signed_comes_back_as_an_end_session_hint_expect_its_client_and_user_identified(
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

        var endSessionUrl = $"{IdentityServerPipeline.EndSessionEndpoint}?id_token_hint={tokenResponse.IdentityToken}";

        new JsonWebToken(tokenResponse.IdentityToken).Alg.ShouldBe(algorithm,
            "an ID token signed with the algorithm its client names is a precondition");

        // act
        await pipeline.BrowserClient.GetAsync(endSessionUrl, _ct);

        // assert
        pipeline.LogoutRequest.ClientId.ShouldBe("client",
            "IdentityServer verifies the ID token it signed and learns from it which client the user signs out of");
        pipeline.LogoutRequest.SubjectId.ShouldBe("user", "the verified hint belongs to the signed-in user");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamily), MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_an_end_session_hint_was_altered_after_signing_expect_a_sign_out_prompt_without_its_client(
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

        var endSessionUrl =
            $"{IdentityServerPipeline.EndSessionEndpoint}?id_token_hint={AlterPayload(tokenResponse.IdentityToken)}";

        new JsonWebToken(tokenResponse.IdentityToken).Alg.ShouldBe(algorithm,
            "an ID token signed with the algorithm its client names is a precondition");

        // act
        await pipeline.BrowserClient.GetAsync(endSessionUrl, _ct);

        // assert
        pipeline.LogoutRequest.ClientId.ShouldBeNull(
            "IdentityServer refuses a hint whose payload was changed after it was signed, so no client is named");
        pipeline.LogoutRequest.ShowSignoutPrompt.ShouldBeTrue(
            "nothing shows who asks for the sign-out, so the user is asked to confirm it");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamilyOtherThanTheDeveloperKey),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_a_client_names_a_signing_algorithm_expect_its_logout_token_signed_with_it(string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.Implicit, algorithm);

        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(CreateSigningKey(algorithm), algorithm);

        pipeline.Initialize();

        await pipeline.LoginAsync("user");
        await pipeline.RequestAuthorizationEndpointAsync(client.ClientId, OidcConstants.ResponseTypes.IdToken, "openid",
            client.RedirectUris.Single(), nonce: "nonce");

        string logoutToken = null;
        pipeline.BackChannelMessageHandler.OnInvoke = async request =>
            logoutToken =
                QueryHelpers.ParseQuery(await request.Content.ReadAsStringAsync(_ct))[
                    OidcConstants.BackChannelLogoutRequest.LogoutToken];

        // act
        await pipeline.BrowserClient.GetAsync(IdentityServerPipeline.EndSessionEndpoint, _ct);

        // assert
        logoutToken.ShouldNotBeNull(
            "IdentityServer posts a logout token to the client's back-channel logout URI when the user signs out");
        new JsonWebToken(logoutToken).Alg.ShouldBe(algorithm,
            "the logout token is signed with the algorithm its client names, not with the default RSA key");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamilyOtherThanTheDeveloperKey),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_a_client_names_no_signing_algorithm_expect_its_logout_token_signed_with_the_default_key(
        string defaultAlgorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.Implicit);

        pipeline.OnPreConfigureServices += services =>
            services.AddIdentityServerBuilder()
                .AddSigningCredential(CreateSigningKey(defaultAlgorithm), defaultAlgorithm);

        pipeline.Initialize();

        await pipeline.LoginAsync("user");
        await pipeline.RequestAuthorizationEndpointAsync(client.ClientId, OidcConstants.ResponseTypes.IdToken, "openid",
            client.RedirectUris.Single(), nonce: "nonce");

        string logoutToken = null;
        pipeline.BackChannelMessageHandler.OnInvoke = async request =>
            logoutToken =
                QueryHelpers.ParseQuery(await request.Content.ReadAsStringAsync(_ct))[
                    OidcConstants.BackChannelLogoutRequest.LogoutToken];

        // act
        await pipeline.BrowserClient.GetAsync(IdentityServerPipeline.EndSessionEndpoint, _ct);

        // assert
        logoutToken.ShouldNotBeNull(
            "IdentityServer posts a logout token to the client's back-channel logout URI when the user signs out");
        new JsonWebToken(logoutToken).Alg.ShouldBe(defaultAlgorithm,
            "a client that names no algorithm gets a logout token signed with the default key, the first one registered");
    }

    [Fact]
    public async Task
        when_a_client_names_only_an_algorithm_without_a_signing_key_expect_only_that_client_to_miss_its_logout_token()
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.ApiScopes.Add(new ApiScope("api"));
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.Implicit);
        var misconfiguredClient = AddClient(pipeline, "misconfigured.client", GrantType.Implicit,
            SecurityAlgorithms.EcdsaSha256);
        misconfiguredClient.AllowedScopes.Add("api");

        pipeline.Initialize();

        await pipeline.LoginAsync("user");
        await pipeline.RequestAuthorizationEndpointAsync(client.ClientId, OidcConstants.ResponseTypes.IdToken, "openid",
            client.RedirectUris.Single(), nonce: "nonce");
        var misconfiguredAuthorization = await pipeline.RequestAuthorizationEndpointAsync(misconfiguredClient.ClientId,
            OidcConstants.ResponseTypes.Token, "api", misconfiguredClient.RedirectUris.Single(), nonce: "nonce");

        var logoutTokenAudiences = new List<string>();
        pipeline.BackChannelMessageHandler.OnInvoke = async request =>
            logoutTokenAudiences.Add(
                new JsonWebToken(
                    QueryHelpers.ParseQuery(await request.Content.ReadAsStringAsync(_ct))[
                        OidcConstants.BackChannelLogoutRequest.LogoutToken]).GetClaim(JwtClaimTypes.Audience).Value);

        misconfiguredAuthorization.AccessToken.ShouldNotBeNull(
            "the misconfigured client gets into the session through a sign-in that builds no ID token");

        // act
        await pipeline.BrowserClient.GetAsync(IdentityServerPipeline.EndSessionEndpoint, _ct);

        // assert
        logoutTokenAudiences.ShouldBe(["client"],
            "only the misconfigured client misses its logout token; the other client in the session still gets one");
    }

    [Fact]
    public async Task when_a_logout_token_cannot_be_signed_expect_the_user_still_signed_out()
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.ApiScopes.Add(new ApiScope("api"));
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.Implicit);
        var misconfiguredClient = AddClient(pipeline, "misconfigured.client", GrantType.Implicit,
            SecurityAlgorithms.EcdsaSha256);
        misconfiguredClient.AllowedScopes.Add("api");

        pipeline.Initialize();

        await pipeline.LoginAsync("user");
        var misconfiguredAuthorization = await pipeline.RequestAuthorizationEndpointAsync(misconfiguredClient.ClientId,
            OidcConstants.ResponseTypes.Token, "api", misconfiguredClient.RedirectUris.Single(), nonce: "nonce");
        pipeline.LoginWasCalled = false;

        misconfiguredAuthorization.AccessToken.ShouldNotBeNull(
            "the misconfigured client gets into the session through a sign-in that builds no ID token");

        // act
        await pipeline.BrowserClient.GetAsync(IdentityServerPipeline.EndSessionEndpoint, _ct);

        // assert
        await pipeline.BrowserClient.GetAsync(
            pipeline.CreateAuthorizeUrl(client.ClientId, OidcConstants.ResponseTypes.IdToken, "openid",
                client.RedirectUris.Single(), nonce: "nonce"), _ct);
        pipeline.LoginWasCalled.ShouldBeTrue(
            "the user is signed out of IdentityServer, so the next sign-in asks for credentials");
    }
}
