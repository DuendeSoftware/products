// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Security.Claims;
using Duende.IdentityModel;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Validation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using static Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms.SigningAlgorithmPipeline;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

public class CIBASignInTests
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.All), MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task
        when_a_backchannel_request_carries_a_signed_id_token_hint_expect_it_to_fit_the_default_length_limit(
            string algorithm)
    {
        // arrange
        var signingKey = CreateSigningKey(algorithm);
        var cibaUserValidator = new MockCibaUserValidator
        {
            Result = new BackchannelAuthenticationUserValidationResult
            {
                Subject = new ClaimsPrincipal(new ClaimsIdentity([new Claim(JwtClaimTypes.Subject, "user")], "ciba"))
            }
        };

        var pipeline = new IdentityServerPipeline();
        pipeline.IdentityScopes.Add(new IdentityResources.OpenId());

        AddClient(pipeline, "client", OidcConstants.GrantTypes.Ciba);

        pipeline.OnPostConfigureServices += services =>
        {
            services.AddSingleton<IBackchannelAuthenticationUserValidator>(cibaUserValidator);
            services.AddSingleton<IBackchannelAuthenticationUserNotificationService>(
                new MockCibaUserNotificationService());
            services.AddIdentityServerBuilder().AddSigningCredential(signingKey, algorithm);
        };

        pipeline.Initialize();
        pipeline.Options.IssuerUri = IdentityServerPipeline.BaseUrl;

        var identityTokenHint = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = IdentityServerPipeline.BaseUrl,
            Audience = "client",
            Claims = new Dictionary<string, object> { [JwtClaimTypes.Subject] = "user" },
            SigningCredentials = new SigningCredentials(signingKey, algorithm)
        });
        var request = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            { "client_id", "client" },
            { "scope", "openid" },
            { "id_token_hint", identityTokenHint },
            { "binding_message", "binding" }
        });

        // act
        var response =
            await pipeline.BackChannelClient.PostAsync(IdentityServerPipeline.BackchannelAuthenticationEndpoint,
                request, _ct);

        // assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK,
            $"an id_token_hint signed with {algorithm} fits the default length limit and validates");
    }
}
