// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Security.Claims;
using Duende.IdentityModel;
using Duende.IdentityServer.IntegrationTests.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using static Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms.SigningAlgorithmPipeline;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

public class HostIssuedTokenTests
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms.OnePerFamilyOtherThanTheDeveloperKey),
        MemberType = typeof(SupportedSigningAlgorithms))]
    public async Task when_the_host_issues_a_jwt_expect_it_signed_with_the_default_key(string defaultAlgorithm)
    {
        // arrange
        var pipeline = new IdentityServerPipeline();

        pipeline.OnPreConfigureServices += services =>
            services.AddIdentityServerBuilder()
                .AddSigningCredential(CreateSigningKey(defaultAlgorithm), defaultAlgorithm);

        pipeline.Initialize();

        // act
        var jwt = await pipeline.Resolve<IIdentityServerTools>().IssueJwtAsync(600, IdentityServerPipeline.BaseUrl,
            [new Claim(JwtClaimTypes.Subject, "user")], _ct);

        // assert
        new JsonWebToken(jwt).Alg.ShouldBe(defaultAlgorithm,
            "a JWT the host issues names no algorithm, so it is signed with the default key, the first one registered");
    }
}
