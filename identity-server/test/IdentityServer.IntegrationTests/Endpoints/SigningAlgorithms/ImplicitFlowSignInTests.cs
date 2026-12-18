// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityModel;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Test;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using static Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms.SigningAlgorithmPipeline;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

public class ImplicitFlowSignInTests
{
    private const string HashRequiredErrorDescription =
        "This client's ID tokens can be signed with an algorithm that can't produce the c_hash or at_hash this response type requires; use the code flow";

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithHashFunction), MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_the_id_token_algorithm_defines_a_hash_function_expect_s_hash_computed_with_it(
        string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.Implicit, algorithm);

        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(CreateSigningKey(algorithm), algorithm);

        pipeline.Initialize();
        pipeline.Options.EmitStateHash = true;

        await pipeline.LoginAsync("user");

        // act
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.IdToken, "openid", client.RedirectUris.Single(), state: "state",
            nonce: "nonce");

        // assert
        new JsonWebToken(authorization.IdentityToken).Alg.ShouldBe(algorithm,
            "an ID token signed with the algorithm its client names is a precondition");

        new JsonWebToken(authorization.IdentityToken).GetClaim(JwtClaimTypes.StateHash).Value.ShouldBe(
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

        var client = AddClient(pipeline, "client", GrantType.Implicit, algorithm);

        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(CreateSigningKey(algorithm), algorithm);

        pipeline.Initialize();
        pipeline.Options.EmitStateHash = true;

        await pipeline.LoginAsync("user");

        // act
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.IdToken, "openid", client.RedirectUris.Single(), state: "state",
            nonce: "nonce");

        // assert
        new JsonWebToken(authorization.IdentityToken).Claims.Select(c => c.Type).ShouldNotContain(
            JwtClaimTypes.StateHash,
            "an ID token alone needs no hash claim, so it is issued without s_hash when its algorithm defines no hash function");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithoutHashFunction),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_a_client_names_only_an_algorithm_without_a_hash_function_and_asks_for_id_token_token_expect_unsupported_response_type_before_sign_in(
            string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());

        var client = AddClient(pipeline, "client", GrantType.Implicit, algorithm);

        pipeline.Initialize();

        // act
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.IdTokenToken, "openid", client.RedirectUris.Single(), nonce: "nonce");

        // assert
        authorization.ShouldBeNull(
            "an ID token issued beside an access token must carry at_hash, which can't be computed without a hash function");
        pipeline.ErrorMessage.Error.ShouldBe(OidcConstants.AuthorizeErrors.UnsupportedResponseType,
            "the client is told the response type can't be served for it");
        pipeline.ErrorMessage.ErrorDescription.ShouldBe(HashRequiredErrorDescription,
            "the client learns which flow to use instead");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithoutHashFunction),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_a_client_lists_an_algorithm_without_a_hash_function_among_others_and_asks_for_id_token_token_expect_unsupported_response_type_before_sign_in(
            string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());

        var client = AddClient(pipeline, "client", GrantType.Implicit, SecurityAlgorithms.RsaSha256, algorithm);

        pipeline.Initialize();

        // act
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.IdTokenToken, "openid", client.RedirectUris.Single(), nonce: "nonce");

        // assert
        authorization.ShouldBeNull(
            "the key without a hash function may sign this client's ID token, which then can't carry the at_hash OpenID Connect requires here");
        pipeline.ErrorMessage.Error.ShouldBe(OidcConstants.AuthorizeErrors.UnsupportedResponseType,
            "the client is told the response type can't be served for it");
        pipeline.ErrorMessage.ErrorDescription.ShouldBe(HashRequiredErrorDescription,
            "the client learns which flow to use instead");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithoutHashFunction),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_a_client_names_no_algorithm_and_the_default_key_has_no_hash_function_and_asks_for_id_token_token_expect_unsupported_response_type_before_sign_in(
            string defaultAlgorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());

        var client = AddClient(pipeline, "client", GrantType.Implicit);

        pipeline.OnPreConfigureServices += services =>
            services.AddIdentityServerBuilder()
                .AddSigningCredential(CreateSigningKey(defaultAlgorithm), defaultAlgorithm);

        pipeline.Initialize();

        // act
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.IdTokenToken, "openid", client.RedirectUris.Single(), nonce: "nonce");

        // assert
        authorization.ShouldBeNull(
            "the default key signs this client's ID token, which then can't carry the at_hash OpenID Connect requires here");
        pipeline.ErrorMessage.Error.ShouldBe(OidcConstants.AuthorizeErrors.UnsupportedResponseType,
            "the client is told the response type can't be served for it");
        pipeline.ErrorMessage.ErrorDescription.ShouldBe(HashRequiredErrorDescription,
            "the client learns which flow to use instead");
    }
}
