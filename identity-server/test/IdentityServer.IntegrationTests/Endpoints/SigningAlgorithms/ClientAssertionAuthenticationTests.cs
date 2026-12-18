// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Duende.IdentityModel;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

public class ClientAssertionAuthenticationTests
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamily), MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_a_client_authenticates_with_an_assertion_signed_with_an_enabled_algorithm_expect_it_authenticated(
            string algorithm)
    {
        // arrange
        var (signingCredentials, publicKey) = ClientSigningKey.Create(algorithm);

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices +=
            services => services.AddIdentityServerBuilder().AddJwtBearerClientAuthentication();
        pipeline.ApiScopes.Add(new ApiScope("api"));

        AddClient(pipeline, "client", publicKey);

        pipeline.Initialize();
        pipeline.Options.SupportedClientAssertionSigningAlgorithms = [algorithm];

        var request = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [OidcConstants.TokenRequest.GrantType] = OidcConstants.GrantTypes.ClientCredentials,
            [OidcConstants.TokenRequest.Scope] = "api",
            [OidcConstants.TokenRequest.ClientAssertionType] = OidcConstants.ClientAssertionTypes.JwtBearer,
            [OidcConstants.TokenRequest.ClientAssertion] = CreateAssertion("client", signingCredentials)
        });

        // act
        var response = await pipeline.BackChannelClient.PostAsync(IdentityServerPipeline.TokenEndpoint, request, _ct);

        // assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK,
            $"a client whose registered key is a {algorithm} key authenticates with a {algorithm} assertion once the algorithm is enabled");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamily), MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_an_assertion_signature_was_altered_expect_invalid_client(string algorithm)
    {
        // arrange
        var (signingCredentials, publicKey) = ClientSigningKey.Create(algorithm);

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices +=
            services => services.AddIdentityServerBuilder().AddJwtBearerClientAuthentication();
        pipeline.ApiScopes.Add(new ApiScope("api"));

        AddClient(pipeline, "client", publicKey);

        pipeline.Initialize();
        pipeline.Options.SupportedClientAssertionSigningAlgorithms = [algorithm];

        var assertion = CreateAssertion("client", signingCredentials);
        var signatureStart = assertion.LastIndexOf('.') + 1;
        var assertionWithAlteredSignature = assertion[..signatureStart] +
                                            (assertion[signatureStart] == 'A' ? 'B' : 'A') +
                                            assertion[(signatureStart + 1)..];
        var request = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [OidcConstants.TokenRequest.GrantType] = OidcConstants.GrantTypes.ClientCredentials,
            [OidcConstants.TokenRequest.Scope] = "api",
            [OidcConstants.TokenRequest.ClientAssertionType] = OidcConstants.ClientAssertionTypes.JwtBearer,
            [OidcConstants.TokenRequest.ClientAssertion] = assertionWithAlteredSignature
        });

        // act
        var response = await pipeline.BackChannelClient.PostAsync(IdentityServerPipeline.TokenEndpoint, request, _ct);

        // assert
        (await ReadErrorAsync(response)).ShouldBe(OidcConstants.TokenErrors.InvalidClient,
            $"IdentityServer refuses a {algorithm} assertion whose signature no longer matches its content");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.ClassicalAndPostQuantumEachWayRound),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_a_client_registers_keys_for_two_algorithms_expect_an_assertion_signed_with_either_to_authenticate_it(
            string signingAlgorithm, string otherAlgorithm)
    {
        // arrange
        var (_, otherPublicKey) = ClientSigningKey.Create(otherAlgorithm);
        var (signingCredentials, signingPublicKey) = ClientSigningKey.Create(signingAlgorithm);

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices +=
            services => services.AddIdentityServerBuilder().AddJwtBearerClientAuthentication();
        pipeline.ApiScopes.Add(new ApiScope("api"));

        AddClient(pipeline, "client", otherPublicKey, signingPublicKey);

        pipeline.Initialize();
        pipeline.Options.SupportedClientAssertionSigningAlgorithms = [signingAlgorithm, otherAlgorithm];

        var request = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [OidcConstants.TokenRequest.GrantType] = OidcConstants.GrantTypes.ClientCredentials,
            [OidcConstants.TokenRequest.Scope] = "api",
            [OidcConstants.TokenRequest.ClientAssertionType] = OidcConstants.ClientAssertionTypes.JwtBearer,
            [OidcConstants.TokenRequest.ClientAssertion] = CreateAssertion("client", signingCredentials)
        });

        // act
        var response = await pipeline.BackChannelClient.PostAsync(IdentityServerPipeline.TokenEndpoint, request, _ct);

        // assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK,
            $"a client that registered a {otherAlgorithm} key and then a {signingAlgorithm} key authenticates with its {signingAlgorithm} key, so it can move between algorithms without a gap");
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.ClassicalAndPostQuantumEachWayRound),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_the_server_enables_two_algorithms_expect_a_client_with_a_key_for_only_one_to_authenticate(
        string keyAlgorithm, string otherEnabledAlgorithm)
    {
        // arrange
        var (signingCredentials, publicKey) = ClientSigningKey.Create(keyAlgorithm);

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices +=
            services => services.AddIdentityServerBuilder().AddJwtBearerClientAuthentication();
        pipeline.ApiScopes.Add(new ApiScope("api"));

        AddClient(pipeline, "client", publicKey);

        pipeline.Initialize();
        pipeline.Options.SupportedClientAssertionSigningAlgorithms = [otherEnabledAlgorithm, keyAlgorithm];

        var request = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [OidcConstants.TokenRequest.GrantType] = OidcConstants.GrantTypes.ClientCredentials,
            [OidcConstants.TokenRequest.Scope] = "api",
            [OidcConstants.TokenRequest.ClientAssertionType] = OidcConstants.ClientAssertionTypes.JwtBearer,
            [OidcConstants.TokenRequest.ClientAssertion] = CreateAssertion("client", signingCredentials)
        });

        // act
        var response = await pipeline.BackChannelClient.PostAsync(IdentityServerPipeline.TokenEndpoint, request, _ct);

        // assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK,
            $"a client that registered only a {keyAlgorithm} key authenticates on a server that enables {otherEnabledAlgorithm} and then {keyAlgorithm}, for clients moving at different times");
    }

    private static void AddClient(IdentityServerPipeline pipeline, string clientId, params Secret[] publicKeys) =>
        pipeline.Clients.Add(new Client
        {
            ClientId = clientId,
            AllowedGrantTypes = GrantTypes.ClientCredentials,
            ClientSecrets = publicKeys,
            AllowedScopes = { "api" }
        });

    private static string CreateAssertion(string clientId, SigningCredentials signingCredentials) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = clientId,
            Audience = IdentityServerPipeline.BaseUrl,
            Claims = new Dictionary<string, object>
            {
                [JwtClaimTypes.Subject] = clientId,
                [JwtClaimTypes.JwtId] = CryptoRandom.CreateUniqueId()
            },
            SigningCredentials = signingCredentials
        });

    private async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        var body = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync(_ct));
        return body.TryGetProperty(OidcConstants.TokenResponse.Error, out var error) ? error.GetString() : null;
    }
}
