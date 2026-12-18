// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityModel;
using Duende.IdentityModel.Client;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Test;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using static Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms.SigningAlgorithmPipeline;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

public class AccessTokenSigningAlgorithmTests
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamilyOtherThanTheDeveloperKey),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_an_api_resource_names_a_signing_algorithm_expect_its_access_tokens_signed_with_it(
        string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        pipeline.ApiScopes.Add(new ApiScope("api"));
        pipeline.ApiResources.Add(new ApiResource("api")
            { Scopes = { "api" }, AllowedAccessTokenSigningAlgorithms = { algorithm } });

        var client = AddClient(pipeline, "client", GrantType.AuthorizationCode);
        client.AllowedScopes.Add("api");

        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(CreateSigningKey(algorithm), algorithm);

        pipeline.Initialize();

        await pipeline.LoginAsync("user");
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.Code, "openid api", client.RedirectUris.Single(), nonce: "nonce");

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
        new JsonWebToken(tokenResponse.AccessToken).Alg.ShouldBe(algorithm,
            "the access token is signed with the algorithm its API names");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamilyOtherThanTheDeveloperKey),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_an_access_token_signed_with_the_api_resources_algorithm_is_sent_to_userinfo_expect_it_accepted(
            string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        pipeline.ApiScopes.Add(new ApiScope("api"));
        pipeline.ApiResources.Add(new ApiResource("api")
            { Scopes = { "api" }, AllowedAccessTokenSigningAlgorithms = { algorithm } });

        var client = AddClient(pipeline, "client", GrantType.AuthorizationCode);
        client.AllowedScopes.Add("api");

        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(CreateSigningKey(algorithm), algorithm);

        pipeline.Initialize();

        await pipeline.LoginAsync("user");
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.Code, "openid api", client.RedirectUris.Single(), nonce: "nonce");
        var tokenResponse = await pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(
            new AuthorizationCodeTokenRequest
            {
                Address = IdentityServerPipeline.TokenEndpoint,
                ClientId = client.ClientId,
                Code = authorization.Code,
                RedirectUri = client.RedirectUris.Single()
            }, _ct);

        var userInfoRequest = new UserInfoRequest
            { Address = IdentityServerPipeline.UserInfoEndpoint, Token = tokenResponse.AccessToken };

        new JsonWebToken(tokenResponse.AccessToken).Alg.ShouldBe(algorithm,
            "an access token signed with the algorithm its API names is a precondition");

        // act
        var userInfoResponse = await pipeline.BackChannelClient.GetUserInfoAsync(userInfoRequest, _ct);

        // assert
        userInfoResponse.IsError.ShouldBeFalse(
            $"IdentityServer verifies the access token it signed when the userinfo endpoint receives it: {userInfoResponse.Error}");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamilyOtherThanTheDeveloperKey),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_an_access_token_signed_with_the_api_resources_algorithm_is_altered_and_sent_to_userinfo_expect_it_refused(
            string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        pipeline.ApiScopes.Add(new ApiScope("api"));
        pipeline.ApiResources.Add(new ApiResource("api")
            { Scopes = { "api" }, AllowedAccessTokenSigningAlgorithms = { algorithm } });

        var client = AddClient(pipeline, "client", GrantType.AuthorizationCode);
        client.AllowedScopes.Add("api");

        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(CreateSigningKey(algorithm), algorithm);

        pipeline.Initialize();

        await pipeline.LoginAsync("user");
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.Code, "openid api", client.RedirectUris.Single(), nonce: "nonce");
        var tokenResponse = await pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(
            new AuthorizationCodeTokenRequest
            {
                Address = IdentityServerPipeline.TokenEndpoint,
                ClientId = client.ClientId,
                Code = authorization.Code,
                RedirectUri = client.RedirectUris.Single()
            }, _ct);

        var userInfoRequest = new UserInfoRequest
            { Address = IdentityServerPipeline.UserInfoEndpoint, Token = AlterPayload(tokenResponse.AccessToken) };

        new JsonWebToken(tokenResponse.AccessToken).Alg.ShouldBe(algorithm,
            "an access token signed with the algorithm its API names is a precondition");

        // act
        var userInfoResponse = await pipeline.BackChannelClient.GetUserInfoAsync(userInfoRequest, _ct);

        // assert
        userInfoResponse.IsError.ShouldBeTrue(
            "IdentityServer refuses an access token whose payload no longer matches its signature");
    }
}
