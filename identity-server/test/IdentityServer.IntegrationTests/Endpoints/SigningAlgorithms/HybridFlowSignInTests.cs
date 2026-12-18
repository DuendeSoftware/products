// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using Duende.IdentityModel;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Test;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using static Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms.SigningAlgorithmPipeline;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

public class HybridFlowSignInTests
{
    private const string HashRequiredErrorDescription =
        "This client's ID tokens can be signed with an algorithm that can't produce the c_hash or at_hash this response type requires; use the code flow";

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithHashFunction), MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_the_id_token_algorithm_defines_a_hash_function_expect_c_hash_computed_with_it(
        string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.Hybrid, algorithm);

        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(CreateSigningKey(algorithm), algorithm);

        pipeline.Initialize();

        await pipeline.LoginAsync("user");

        // act
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.CodeIdToken, "openid", client.RedirectUris.Single(), nonce: "nonce");

        // assert
        new JsonWebToken(authorization.IdentityToken).Alg.ShouldBe(algorithm,
            "an ID token signed with the algorithm its client names is a precondition");

        new JsonWebToken(authorization.IdentityToken).GetClaim(JwtClaimTypes.AuthorizationCodeHash).Value.ShouldBe(
            LeftHalfOfHash(authorization.Code, algorithm),
            "c_hash is the left half of the code's hash, with the hash function the ID token's algorithm defines");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithoutHashFunction),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_a_client_names_only_an_algorithm_without_a_hash_function_expect_unsupported_response_type_before_sign_in(
            string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());

        var client = AddClient(pipeline, "client", GrantType.Hybrid, algorithm);

        pipeline.Initialize();

        // act
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.CodeIdToken, "openid",
            client.RedirectUris.Single(), nonce: "nonce");

        // assert
        authorization.ShouldBeNull(
            "a hybrid ID token must carry c_hash, which can't be computed without a hash function");
        pipeline.ErrorMessage.Error.ShouldBe(OidcConstants.AuthorizeErrors.UnsupportedResponseType,
            "the client is told the response type can't be served for it");
        pipeline.ErrorMessage.ErrorDescription.ShouldBe(HashRequiredErrorDescription,
            "the client learns which flow to use instead");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithoutHashFunction),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_a_client_lists_an_algorithm_without_a_hash_function_among_others_expect_unsupported_response_type_before_sign_in(
            string algorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());

        var client = AddClient(pipeline, "client", GrantType.Hybrid, SecurityAlgorithms.RsaSha256, algorithm);

        pipeline.Initialize();

        // act
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.CodeIdToken, "openid",
            client.RedirectUris.Single(), nonce: "nonce");

        // assert
        authorization.ShouldBeNull(
            "the key without a hash function may sign this client's ID token, which then can't carry the c_hash OpenID Connect requires");
        pipeline.ErrorMessage.Error.ShouldBe(OidcConstants.AuthorizeErrors.UnsupportedResponseType,
            "the client is told the response type can't be served for it");
        pipeline.ErrorMessage.ErrorDescription.ShouldBe(HashRequiredErrorDescription,
            "the client learns which flow to use instead");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithoutHashFunction),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_a_client_names_no_algorithm_and_the_default_key_has_no_hash_function_expect_unsupported_response_type_before_sign_in(
            string defaultAlgorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());

        var client = AddClient(pipeline, "client", GrantType.Hybrid);

        pipeline.OnPreConfigureServices += services =>
            services.AddIdentityServerBuilder()
                .AddSigningCredential(CreateSigningKey(defaultAlgorithm), defaultAlgorithm);

        pipeline.Initialize();

        // act
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.CodeIdToken, "openid",
            client.RedirectUris.Single(), nonce: "nonce");

        // assert
        authorization.ShouldBeNull(
            "the default key signs this client's ID token, which then can't carry the c_hash OpenID Connect requires");
        pipeline.ErrorMessage.Error.ShouldBe(OidcConstants.AuthorizeErrors.UnsupportedResponseType,
            "the client is told the response type can't be served for it");
        pipeline.ErrorMessage.ErrorDescription.ShouldBe(HashRequiredErrorDescription,
            "the client learns which flow to use instead");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithoutHashFunction),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_a_client_names_no_algorithm_and_the_default_key_has_no_hash_function_expect_its_pushed_request_refused(
            string defaultAlgorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());

        var client = AddClient(pipeline, "client", GrantType.Hybrid);

        pipeline.OnPreConfigureServices += services =>
            services.AddIdentityServerBuilder()
                .AddSigningCredential(CreateSigningKey(defaultAlgorithm), defaultAlgorithm);

        pipeline.Initialize();

        var pushedRequest = new Dictionary<string, string>
        {
            { "client_id", client.ClientId },
            { "response_type", OidcConstants.ResponseTypes.CodeIdToken },
            { "scope", "openid" },
            { "redirect_uri", client.RedirectUris.Single() },
            { "nonce", "nonce" }
        };

        // act
        var (parResponse, parStatusCode) = await pipeline.PushAuthorizationRequestAsync(pushedRequest);

        // assert
        parStatusCode.ShouldBe(HttpStatusCode.BadRequest,
            "a hybrid request whose ID token would be signed without a hash function, so without c_hash, is refused when it is pushed");
        parResponse.RootElement.GetProperty("error").GetString().ShouldBe(
            OidcConstants.AuthorizeErrors.UnsupportedResponseType,
            "the client is told the response type can't be served for it");
        parResponse.RootElement.GetProperty("error_description").GetString().ShouldBe(HashRequiredErrorDescription,
            "the client learns which flow to use instead");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.WithoutHashFunction),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_a_client_names_no_algorithm_and_a_key_without_a_hash_function_is_added_after_the_default_expect_an_id_token_with_c_hash(
            string addedAlgorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());
        pipeline.Users.Add(new TestUser { SubjectId = "user", Username = "user" });

        var client = AddClient(pipeline, "client", GrantType.Hybrid);

        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(CreateSigningKey(addedAlgorithm), addedAlgorithm);

        pipeline.Initialize();

        await pipeline.LoginAsync("user");

        // act
        var authorization = await pipeline.RequestAuthorizationEndpointAsync(client.ClientId,
            OidcConstants.ResponseTypes.CodeIdToken, "openid", client.RedirectUris.Single(), nonce: "nonce");

        // assert
        authorization.ShouldNotBeNull(
            "a client that names no algorithm keeps using the hybrid flow when a key without a hash function is added after the default key");
        new JsonWebToken(authorization.IdentityToken).GetClaim(JwtClaimTypes.AuthorizationCodeHash).Value.ShouldBe(
            LeftHalfOfHash(authorization.Code, SecurityAlgorithms.RsaSha256),
            "its ID token is signed with the default RSA key and carries the c_hash OpenID Connect requires");
    }

    [Fact]
    public async Task when_a_request_is_pushed_for_an_algorithm_without_a_signing_key_expect_it_accepted()
    {
        // arrange
        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());

        var client = AddClient(pipeline, "client", GrantType.Hybrid, SecurityAlgorithms.EcdsaSha256);

        pipeline.Initialize();

        var pushedRequest = new Dictionary<string, string>
        {
            { "client_id", client.ClientId },
            { "response_type", OidcConstants.ResponseTypes.CodeIdToken },
            { "scope", "openid" },
            { "redirect_uri", client.RedirectUris.Single() },
            { "nonce", "nonce" }
        };

        // act
        var (_, parStatusCode) = await pipeline.PushAuthorizationRequestAsync(pushedRequest);

        // assert
        parStatusCode.ShouldBe(HttpStatusCode.Created,
            "authorize validation reads the client's ID token signing algorithms, not the signing keys, so a hybrid request is accepted although no key exists for the algorithm");
    }
}
