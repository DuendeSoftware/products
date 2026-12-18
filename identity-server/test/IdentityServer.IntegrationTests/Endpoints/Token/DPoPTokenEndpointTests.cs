// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Duende.IdentityModel;
using Duende.IdentityModel.Client;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Extensions;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Validation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.Token;

public class DPoPTokenEndpointTests : DPoPEndpointTestBase
{
    public DPoPTokenEndpointTests() => InitializePipeline();

    protected const string Category = "DPoP Token endpoint";

    private ClientCredentialsTokenRequest CreateClientCredentialsTokenRequest(
        string proofToken = null, bool omitDPoPProof = false)
    {
        var request = new ClientCredentialsTokenRequest()
        {
            Address = IdentityServerPipeline.TokenEndpoint,
            ClientId = "client1",
            ClientSecret = "secret",
            Scope = "scope1",
        };
        if (!omitDPoPProof)
        {
            proofToken ??= CreateDPoPProofToken();
            request.Headers.Add("DPoP", proofToken);
        }
        return request;
    }

    private RefreshTokenRequest CreateRefreshTokenRequest(
        TokenResponse codeResponse, string clientId = "client1", bool omitDPoPProof = false)
    {
        var rtRequest = new RefreshTokenRequest
        {
            Address = IdentityServerPipeline.TokenEndpoint,
            ClientId = clientId,
            ClientSecret = "secret",
            RefreshToken = codeResponse.RefreshToken
        };
        if (!omitDPoPProof)
        {
            rtRequest.Headers.Add("DPoP", CreateDPoPProofToken());
        }
        return rtRequest;
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task valid_dpop_request_should_return_bound_access_token()
    {
        var request = CreateClientCredentialsTokenRequest();

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request);

        response.IsError.ShouldBeFalse();
        response.TokenType.ShouldBe("DPoP");
        var jkt = GetJKTFromAccessToken(response);
        jkt.ShouldBe(JKT);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task valid_dpop_request_with_unusual_but_valid_proof_token_should_return_bound_access_token()
    {
        // The point here is to have an array in the payload, to exercise
        // the json serialization
        Payload.Add("key_ops", new string[] { "sign", "verify" });
        var request = CreateClientCredentialsTokenRequest();

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request);

        response.IsError.ShouldBeFalse();
        response.TokenType.ShouldBe("DPoP");
        var jkt = GetJKTFromAccessToken(response);
        jkt.ShouldBe(JKT);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task dpop_proof_token_too_long_should_fail()
    {
        Payload.Add("foo", new string('x', 8300));
        var request = CreateClientCredentialsTokenRequest();

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request);

        response.IsError.ShouldBeTrue();
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task dpop_proof_token_longer_than_configured_limit_should_fail()
    {
        Pipeline.Options.InputLengthRestrictions.DPoPProofToken = 4000;
        Payload.Add("foo", new string('x', 3000));
        var request = CreateClientCredentialsTokenRequest();

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request, TestContext.Current.CancellationToken);

        response.Error.ShouldBe(OidcConstants.TokenErrors.InvalidDPoPProof, "an operator's own DPoP proof limit wins over the default");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task replayed_dpop_token_should_fail()
    {
        // Shared proof used throughout
        var dpopToken = CreateDPoPProofToken();

        // Initial request succeeds
        var firstRequest = CreateClientCredentialsTokenRequest(dpopToken);
        var firstResponse = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(firstRequest);
        firstResponse.IsError.ShouldBeFalse();
        firstResponse.TokenType.ShouldBe("DPoP");
        var jkt = GetJKTFromAccessToken(firstResponse);
        jkt.ShouldBe(JKT);

        // Second request fails
        var secondRequest = CreateClientCredentialsTokenRequest(dpopToken);
        secondRequest.Headers.Add("DPoP", dpopToken);
        var secondResponse = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(secondRequest);
        secondResponse.IsError.ShouldBeTrue();
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task invalid_dpop_request_should_fail()
    {
        var request = CreateClientCredentialsTokenRequest(proofToken: "malformed");

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request);

        response.IsError.ShouldBeTrue();
        response.Error.ShouldBe("invalid_dpop_proof");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task missing_dpop_token_when_required_should_fail()
    {
        ConfidentialClient.RequireDPoP = true;
        var request = CreateClientCredentialsTokenRequest(omitDPoPProof: true);

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request);

        response.IsError.ShouldBeTrue();
        response.Error.ShouldBe("invalid_request");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task multiple_dpop_tokens_should_fail()
    {
        var request = CreateClientCredentialsTokenRequest(omitDPoPProof: true);
        var dpopToken = CreateDPoPProofToken();
        request.Headers.Add("DPoP", dpopToken);
        request.Headers.Add("DPoP", dpopToken);

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request);

        response.IsError.ShouldBeTrue();
        response.Error.ShouldBe("invalid_request");
    }

    [Theory]
    [ClassData(typeof(ParModes))]
    [Trait("Category", Category)]
    public async Task valid_dpop_request_should_return_bound_refresh_token(ParMode parMode)
    {
        var codeRequest = await CreateAuthCodeTokenRequestAsync(parMode: parMode);
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.ShouldHaveDPoPThumbprint(JKT);

        var rtRequest = CreateRefreshTokenRequest(codeResponse);
        var rtResponse = await Pipeline.BackChannelClient.RequestRefreshTokenAsync(rtRequest);
        rtResponse.ShouldHaveDPoPThumbprint(JKT);
    }

    [Theory]
    [ClassData(typeof(ParModes))]
    [Trait("Category", Category)]
    public async Task confidential_client_dpop_proof_should_be_required_on_renewal(ParMode parMode)
    {
        var codeRequest = await CreateAuthCodeTokenRequestAsync(parMode: parMode);
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.ShouldHaveDPoPThumbprint(JKT);

        var rtRequest = CreateRefreshTokenRequest(codeResponse, omitDPoPProof: true);
        var rtResponse = await Pipeline.BackChannelClient.RequestRefreshTokenAsync(rtRequest);
        rtResponse.IsError.ShouldBeTrue();
        rtResponse.Error.ShouldBe("invalid_request");
    }

    [Theory]
    [ClassData(typeof(ParModes))]
    [Trait("Category", Category)]
    public async Task public_client_dpop_proof_should_be_required_on_renewal(ParMode parMode)
    {
        var codeRequest = await CreateAuthCodeTokenRequestAsync(clientId: "client2", parMode: parMode);
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.ShouldHaveDPoPThumbprint(JKT);

        var rtRequest = CreateRefreshTokenRequest(codeResponse, clientId: "client2", omitDPoPProof: true);
        var rtResponse = await Pipeline.BackChannelClient.RequestRefreshTokenAsync(rtRequest);
        rtResponse.IsError.ShouldBeTrue();
        rtResponse.Error.ShouldBe("invalid_request");
    }

    [Theory]
    [InlineData(ParMode.Unused)]
    [InlineData(ParMode.NoBinding)]
    [Trait("Category", Category)]
    public async Task dpop_should_not_be_able_to_start_on_renewal(ParMode parMode)
    {
        // Initial code flow doesn't use dpop
        var codeRequest = await CreateAuthCodeTokenRequestAsync(omitDPoPProofAtTokenEndpoint: true, parMode: parMode);
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.IsError.ShouldBeFalse();

        // Subsequent refresh token request tries to use dpop
        var rtRequest = CreateRefreshTokenRequest(codeResponse, omitDPoPProof: false);

        var rtResponse = await Pipeline.BackChannelClient.RequestRefreshTokenAsync(rtRequest);
        rtResponse.IsError.ShouldBeTrue();
    }

    [Theory]
    [ClassData(typeof(ParModes))]
    [Trait("Category", Category)]
    public async Task confidential_client_should_be_able_to_use_different_dpop_key_for_refresh_token_request(ParMode parMode)
    {
        var codeRequest = await CreateAuthCodeTokenRequestAsync(parMode: parMode);
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.ShouldHaveDPoPThumbprint(JKT);

        CreateNewRSAKey();
        var rtRequest = CreateRefreshTokenRequest(codeResponse);

        var rtResponse = await Pipeline.BackChannelClient.RequestRefreshTokenAsync(rtRequest);
        rtResponse.ShouldHaveDPoPThumbprint(JKT);
    }

    [Theory]
    [ClassData(typeof(ParModes))]
    [Trait("Category", Category)]
    public async Task public_client_should_not_be_able_to_use_different_dpop_key_for_refresh_token_request(ParMode parMode)
    {
        var codeRequest = await CreateAuthCodeTokenRequestAsync(clientId: "client2", parMode: parMode);
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.ShouldHaveDPoPThumbprint(JKT);

        CreateNewRSAKey();
        var rtRequest = CreateRefreshTokenRequest(codeResponse, clientId: "client2");

        var rtResponse = await Pipeline.BackChannelClient.RequestRefreshTokenAsync(rtRequest);
        rtResponse.IsError.ShouldBeTrue();
        rtResponse.Error.ShouldBe("invalid_dpop_proof");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task public_client_should_not_be_able_to_use_different_ml_dsa_key_for_refresh_token_request()
    {
        Pipeline.Options.DPoP.SupportedDPoPSigningAlgorithms.Add("ML-DSA-65");
        var clientKey = CreateNewMlDsaKey("ML-DSA-65");
        var codeRequest = await CreateAuthCodeTokenRequestAsync(clientId: "client2", omitDPoPProofAtTokenEndpoint: true);
        codeRequest.Headers.Add("DPoP", CreateDPoPProofToken("ML-DSA-65", clientKey));
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest, TestContext.Current.CancellationToken);

        codeResponse.ShouldHaveDPoPThumbprint(JKT);

        var otherKey = CreateNewMlDsaKey("ML-DSA-65");
        var rtRequest = CreateRefreshTokenRequest(codeResponse, clientId: "client2", omitDPoPProof: true);
        rtRequest.Headers.Add("DPoP", CreateDPoPProofToken("ML-DSA-65", otherKey));

        var rtResponse = await Pipeline.BackChannelClient.RequestRefreshTokenAsync(rtRequest, TestContext.Current.CancellationToken);

        rtResponse.Error.ShouldBe(OidcConstants.TokenErrors.InvalidDPoPProof);
        rtResponse.ErrorDescription.ShouldBe("The DPoP proof token in the refresh token request does not match the original used.", "a public client's refresh token is bound to the ML-DSA key of its first proof, so a valid proof from another ML-DSA key can't refresh it");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task public_client_should_not_be_able_to_refresh_with_proof_signed_by_x5c_key_instead_of_bound_key()
    {
        CreateNewRSAKey();
        var codeRequest = await CreateAuthCodeTokenRequestAsync(clientId: "client2");
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.ShouldHaveDPoPThumbprint(JKT);
        using var attackerKey = RSA.Create(2048);
        using var attackerCertificate = new CertificateRequest("CN=attacker", attackerKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        ((Dictionary<string, object>)Header["jwk"]).Add("x5c", new[] { Convert.ToBase64String(attackerCertificate.RawData) });
        var algorithmTheClientHasNotUsed = SecurityAlgorithms.RsaSsaPssSha256;
        var forgedRequest = CreateRefreshTokenRequest(codeResponse, clientId: "client2", omitDPoPProof: true);
        forgedRequest.Headers.Add("DPoP", CreateDPoPProofToken(algorithmTheClientHasNotUsed, new RsaSecurityKey(attackerKey)));

        var forgedResponse = await Pipeline.BackChannelClient.RequestRefreshTokenAsync(forgedRequest);

        forgedResponse.IsError.ShouldBeTrue();
        forgedResponse.Error.ShouldBe("invalid_dpop_proof");
    }

    [Theory]
    [ClassData(typeof(ParModes))]
    [Trait("Category", Category)]
    public async Task public_client_using_same_dpop_key_for_refresh_token_request_should_succeed(ParMode parMode)
    {
        var codeRequest = await CreateAuthCodeTokenRequestAsync(clientId: "client2", parMode: parMode);
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.ShouldHaveDPoPThumbprint(JKT);

        var firstRefreshRequest = CreateRefreshTokenRequest(codeResponse, clientId: "client2");
        var firstRefreshResponse = await Pipeline.BackChannelClient.RequestRefreshTokenAsync(firstRefreshRequest);
        firstRefreshResponse.ShouldHaveDPoPThumbprint(JKT);

        var secondRefreshRequest = CreateRefreshTokenRequest(codeResponse, clientId: "client2");
        var secondRefreshResponse = await Pipeline.BackChannelClient.RequestRefreshTokenAsync(secondRefreshRequest);
        secondRefreshResponse.ShouldHaveDPoPThumbprint(JKT);
    }


    [Theory]
    [ClassData(typeof(ParModes))]
    [Trait("Category", Category)]
    public async Task missing_proof_token_when_required_on_refresh_token_request_should_fail(ParMode parMode)
    {
        ConfidentialClient.RequireDPoP = true;

        var codeRequest = await CreateAuthCodeTokenRequestAsync(parMode: parMode);
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.ShouldHaveDPoPThumbprint(JKT);

        var rtRequest = CreateRefreshTokenRequest(codeResponse, omitDPoPProof: true);
        var rtResponse = await Pipeline.BackChannelClient.RequestRefreshTokenAsync(rtRequest);
        rtResponse.IsError.ShouldBeTrue();
        rtResponse.Error.ShouldBe("invalid_request");
    }

    [Theory]
    [InlineData(AccessTokenType.Reference)]
    [InlineData(AccessTokenType.Jwt)]
    [Trait("Category", Category)]
    public async Task valid_dpop_request_at_introspection_should_return_binding_information(AccessTokenType accessTokenType)
    {
        ConfidentialClient.AccessTokenType = accessTokenType;
        var codeRequest = await CreateAuthCodeTokenRequestAsync();
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);

        var introspectionRequest = new TokenIntrospectionRequest
        {
            Address = IdentityServerPipeline.IntrospectionEndpoint,
            ClientId = "api1",
            ClientSecret = "secret",
            Token = codeResponse.AccessToken,
        };
        var introspectionResponse = await Pipeline.BackChannelClient.IntrospectTokenAsync(introspectionRequest);
        introspectionResponse.IsError.ShouldBeFalse();
        GetJKTFromCnfClaim(introspectionResponse.Claims).ShouldBe(JKT);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task matching_dpop_key_thumbprint_on_authorize_endpoint_and_token_endpoint_should_succeed()
    {
        var codeRequest = await CreateAuthCodeTokenRequestAsync(dpopJkt: JKT);

        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.ShouldHaveDPoPThumbprint(JKT);
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms))]
    [Trait("Category", Category)]
    public async Task dpop_proof_at_par_should_bind_the_code_to_its_key(string alg, KeyType keyType)
    {
        Pipeline.Options.DPoP.SupportedDPoPSigningAlgorithms.Add(alg);
        var signingKey = CreateNewKey(alg, keyType);
        var parProofToken = CreateDPoPProofToken(alg, signingKey, htu: IdentityServerPipeline.ParEndpoint);
        var codeRequest = await CreateAuthCodeTokenRequestAsync(omitDPoPProofAtTokenEndpoint: true, dpopProof: parProofToken, parMode: ParMode.DpopHeader);
        codeRequest.Headers.Add("DPoP", CreateDPoPProofToken(alg, signingKey));

        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest, TestContext.Current.CancellationToken);

        codeResponse.ShouldHaveDPoPThumbprint(JKT);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task dpop_key_thumbprint_too_long_should_fail()
    {
        var url = Pipeline.CreateAuthorizeUrl(
            clientId: "client1",
            responseType: "code",
            responseMode: "query",
            scope: "openid scope1 offline_access",
            redirectUri: "https://client1/callback",
            extra: new
            {
                dpop_jkt = new string('x', 101)
            });
        await Pipeline.BrowserClient.GetAsync(url);

        Pipeline.ErrorWasCalled.ShouldBeTrue();
    }

    [Theory]
    [InlineData(ParMode.Unused)]
    [InlineData(ParMode.DpopJktParameter)]
    [InlineData(ParMode.DpopHeader)]
    [InlineData(ParMode.Both)]
    [Trait("Category", Category)]
    public async Task mismatched_dpop_key_thumbprint_on_authorize_endpoint_and_token_endpoint_should_fail(ParMode parMode)
    {
        var oldJkt = JKT;
        var oldProof = CreateDPoPProofToken(htu: IdentityServerPipeline.ParEndpoint);
        CreateNewRSAKey();
        JKT.ShouldNotBe(oldJkt);
        var codeRequest = await CreateAuthCodeTokenRequestAsync(parMode: parMode, dpopJkt: oldJkt, dpopProof: oldProof);

        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.IsError.ShouldBeTrue();
        codeResponse.Error.ShouldBe("invalid_dpop_proof");
    }

    [Theory]
    [ClassData(typeof(ParModes))]
    [Trait("Category", Category)]
    public async Task server_issued_nonce_should_be_emitted(ParMode parMode)
    {
        var expectedNonce = "nonce";

        Pipeline.OnPostConfigureServices += services =>
        {
            services.AddSingleton<MockDPoPProofValidator>();
            services.AddSingleton<IDPoPProofValidator>(sp =>
            {
                var mockValidator = sp.GetRequiredService<MockDPoPProofValidator>();
                mockValidator.ServerIssuedNonce = expectedNonce;
                return mockValidator;
            });
        };
        Pipeline.Initialize();

        var codeRequest = await CreateAuthCodeTokenRequestAsync(parMode: parMode, expectedDpopNonce: expectedNonce);

        if (parMode is ParMode.DpopHeader or ParMode.Both)
        {
            return;
        }
        var codeResponse = await Pipeline.BackChannelClient.RequestAuthorizationCodeTokenAsync(codeRequest);
        codeResponse.IsError.ShouldBeTrue();
        codeResponse.Error.ShouldBe(OidcConstants.TokenErrors.UseDPoPNonce);
        codeResponse.DPoPNonce.ShouldBe(expectedNonce);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task token_request_when_using_mtls_for_client_authentication_should_succeed()
    {
        var clientId = "mtls_client";
        var clientCert = TestCert.Load();
        var client = new Client
        {
            ClientId = clientId,
            ClientSecrets =
            {
                new Secret
                {
                    Type = IdentityServerConstants.SecretTypes.X509CertificateThumbprint,
                    Value = clientCert.Thumbprint
                }
            },
            AllowedGrantTypes = GrantTypes.ClientCredentials,
            AllowedScopes = { "scope1" },
            RequireDPoP = true
        };

        Pipeline.Clients.Add(client);
        Pipeline.Initialize();
        Pipeline.SetClientCertificate(clientCert);

        var tokenClient = Pipeline.GetMtlsClient();
        tokenClient.DefaultRequestHeaders.Add("DPoP", CreateDPoPProofToken(htu: IdentityServerPipeline.TokenMtlsEndpoint));
        var formParams = new Dictionary<string, string>
        {
            { "grant_type", "client_credentials" },
            { "client_id", clientId },
            { "scope", "scope1" }
        };

        var form = new FormUrlEncodedContent(formParams);
        var response = await tokenClient.PostAsync(IdentityServerPipeline.TokenMtlsEndpoint, form);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        json.ShouldContain("access_token");
        json.ShouldContain("\"token_type\":\"DPoP\"");
    }

    internal class MockDPoPProofValidator : DefaultDPoPProofValidator
    {
        public MockDPoPProofValidator(IdentityServerOptions options, IReplayCache replayCache, TimeProvider timeProvider, Microsoft.AspNetCore.DataProtection.IDataProtectionProvider dataProtectionProvider, ILogger<DefaultDPoPProofValidator> logger) : base(options, replayCache, timeProvider, dataProtectionProvider, logger)
        {
        }

        public string ServerIssuedNonce { get; set; }

        protected override async Task ValidateFreshnessAsync(DPoPProofValidationContext context, DPoPProofValidationResult result)
        {
            if (ServerIssuedNonce.IsPresent())
            {
                result.ServerIssuedNonce = ServerIssuedNonce;
                result.IsError = true;
                result.Error = OidcConstants.TokenErrors.UseDPoPNonce;
                return;
            }

            await base.ValidateFreshnessAsync(context, result);
        }
    }

    public enum KeyType { RSA, EC, MlDsa }

    public static TheoryData<string, KeyType> SupportedSigningAlgorithms => new()
    {
        { "RS256", KeyType.RSA },
        { "RS384", KeyType.RSA },
        { "RS512", KeyType.RSA },
        { "PS256", KeyType.RSA },
        { "PS384", KeyType.RSA },
        { "PS512", KeyType.RSA },
        { "ES256", KeyType.EC },
        { "ES384", KeyType.EC },
        { "ES512", KeyType.EC },
        { "ML-DSA-44", KeyType.MlDsa },
        { "ML-DSA-65", KeyType.MlDsa },
        { "ML-DSA-87", KeyType.MlDsa },
    };

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms))]
    [Trait("Category", Category)]
    public async Task all_supported_signing_algorithms_should_work(string alg, KeyType keyType)
    {
        Pipeline.Options.DPoP.SupportedDPoPSigningAlgorithms.Add(alg);
        var signingKey = CreateNewKey(alg, keyType);

        var proofToken = CreateDPoPProofToken(alg, signingKey);
        var request = CreateClientCredentialsTokenRequest(proofToken);

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request);

        response.IsError.ShouldBeFalse();
        response.TokenType.ShouldBe("DPoP");
        var jkt = GetJKTFromAccessToken(response);
        jkt.ShouldBe(JKT);
    }

    [Theory]
    [MemberData(nameof(SupportedSigningAlgorithms))]
    [Trait("Category", Category)]
    public async Task altered_dpop_proof_should_fail(string alg, KeyType keyType)
    {
        Pipeline.Options.DPoP.SupportedDPoPSigningAlgorithms.Add(alg);
        var signingKey = CreateNewKey(alg, keyType);
        var proofToken = CreateDPoPProofToken(alg, signingKey);

        var signatureStart = proofToken.LastIndexOf('.') + 1;
        var alteredProofToken = proofToken[..signatureStart] + (proofToken[signatureStart] == 'A' ? 'B' : 'A') + proofToken[(signatureStart + 1)..];
        var request = CreateClientCredentialsTokenRequest(alteredProofToken);

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request, TestContext.Current.CancellationToken);

        response.Error.ShouldBe(OidcConstants.TokenErrors.InvalidDPoPProof);
        response.ErrorDescription.ShouldBe("Invalid signature on DPoP token.", "a proof whose signature doesn't match its content is refused");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task ml_dsa_proof_should_fail_with_default_algorithms()
    {
        var signingKey = CreateNewMlDsaKey("ML-DSA-65");
        var request = CreateClientCredentialsTokenRequest(CreateDPoPProofToken("ML-DSA-65", signingKey));

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request, TestContext.Current.CancellationToken);

        response.Error.ShouldBe(OidcConstants.TokenErrors.InvalidDPoPProof);
        response.ErrorDescription.ShouldBe("Invalid 'alg' value.", "the default DPoP algorithms don't include ML-DSA, so a host accepts ML-DSA proofs only when the operator lists the algorithm");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task akp_jwk_with_private_key_should_fail()
    {
        Pipeline.Options.DPoP.SupportedDPoPSigningAlgorithms.Add("ML-DSA-65");
        var signingKey = CreateNewMlDsaKey("ML-DSA-65");

        var jwkWithPrivateSeed = JsonSerializer.Deserialize<Dictionary<string, string>>(PublicJWK);
        jwkWithPrivateSeed["priv"] = Base64UrlEncoder.Encode(signingKey.MLDsa.ExportMLDsaPrivateSeed());
        CreateHeaderValuesFromPublicKey(JsonSerializer.Serialize(jwkWithPrivateSeed));
        var request = CreateClientCredentialsTokenRequest(CreateDPoPProofToken("ML-DSA-65", signingKey));

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request, TestContext.Current.CancellationToken);

        response.Error.ShouldBe(OidcConstants.TokenErrors.InvalidDPoPProof);
        response.ErrorDescription.ShouldBe("'jwk' value contains a private key.", "a proof's jwk must never carry the client's private key");
    }

    [Theory]
    [InlineData("RS256", KeyType.RSA, "ML-DSA-65")]
    [InlineData("ML-DSA-65", KeyType.MlDsa, "RS256")]
    [InlineData("ML-DSA-44", KeyType.MlDsa, "ML-DSA-65")]
    [Trait("Category", Category)]
    public async Task dpop_proof_whose_alg_does_not_fit_its_jwk_should_fail(string keyAlg, KeyType keyType, string proofAlg)
    {
        Pipeline.Options.DPoP.SupportedDPoPSigningAlgorithms.Add("ML-DSA-44");
        Pipeline.Options.DPoP.SupportedDPoPSigningAlgorithms.Add("ML-DSA-65");
        var signingKey = CreateNewKey(keyAlg, keyType);

        var header = Base64UrlEncoder.Encode(JsonSerializer.Serialize(new Dictionary<string, object>(Header) { ["alg"] = proofAlg }));
        var payload = Base64UrlEncoder.Encode(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["jti"] = CryptoRandom.CreateUniqueId(),
            ["htm"] = "POST",
            ["htu"] = IdentityServerPipeline.TokenEndpoint,
            ["iat"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        }));
        var signatureByTheJwkKey = signingKey.CryptoProviderFactory.CreateForSigning(signingKey, keyAlg).Sign(Encoding.ASCII.GetBytes(header + "." + payload));
        var proofWhoseAlgDoesNotFitItsJwk = header + "." + payload + "." + Base64UrlEncoder.Encode(signatureByTheJwkKey);
        var request = CreateClientCredentialsTokenRequest(proofWhoseAlgDoesNotFitItsJwk);

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request, TestContext.Current.CancellationToken);

        response.Error.ShouldBe(OidcConstants.TokenErrors.InvalidDPoPProof);
        response.ErrorDescription.ShouldBe("Invalid signature on DPoP token.", "a key verifies only proofs made with the algorithm it belongs to, so a proof whose alg names another algorithm or ML-DSA strength than its jwk is refused");
    }

    [Theory]
    [InlineData("alg")]
    [InlineData("pub")]
    [Trait("Category", Category)]
    public async Task akp_jwk_without_alg_or_pub_should_fail(string missingMember)
    {
        Pipeline.Options.DPoP.SupportedDPoPSigningAlgorithms.Add("ML-DSA-65");
        var signingKey = CreateNewMlDsaKey("ML-DSA-65");

        var jwkWithoutMember = JsonSerializer.Deserialize<Dictionary<string, string>>(PublicJWK);
        jwkWithoutMember.Remove(missingMember);
        CreateHeaderValuesFromPublicKey(JsonSerializer.Serialize(jwkWithoutMember));
        var request = CreateClientCredentialsTokenRequest(CreateDPoPProofToken("ML-DSA-65", signingKey));

        var response = await Pipeline.BackChannelClient.RequestClientCredentialsTokenAsync(request, TestContext.Current.CancellationToken);

        response.Error.ShouldBe(OidcConstants.TokenErrors.InvalidDPoPProof);
        response.ErrorDescription.ShouldBe("Invalid 'jwk' value.", "an AKP jwk without alg or pub names no key that a token can be bound to");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task mtls_and_dpop_request_should_succeed()
    {
        var clientId = "mtls_dpop_client";
        var clientCert = TestCert.Load();

        // Add a client that requires mTLS and supports DPoP
        var client = new Client
        {
            ClientId = clientId,
            ClientSecrets =
            {
                new Secret
                {
                    Type = IdentityServerConstants.SecretTypes.X509CertificateThumbprint,
                    Value = clientCert.Thumbprint
                }
            },
            AllowedGrantTypes = GrantTypes.ClientCredentials,
            AllowedScopes = { "scope1" },
            RequireDPoP = true
        };

        Pipeline.Clients.Add(client);
        Pipeline.Initialize();

        // Set the client certificate in the pipeline
        Pipeline.SetClientCertificate(clientCert);

        var tokenClient = Pipeline.GetMtlsClient();
        var formParams = new Dictionary<string, string>
        {
            { "grant_type", "client_credentials" },
            { "client_id", clientId },
            { "scope", "scope1" }
        };
        var form = new FormUrlEncodedContent(formParams);
        tokenClient.DefaultRequestHeaders.Add("DPoP", CreateDPoPProofToken(htu: IdentityServerPipeline.TokenMtlsEndpoint));

        var response = await tokenClient.PostAsync(IdentityServerPipeline.TokenMtlsEndpoint, form);

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);

        var json = await response.Content.ReadAsStringAsync();
        json.ShouldContain("access_token");
        json.ShouldContain("\"token_type\":\"DPoP\"");
    }

    private SecurityKey CreateNewKey(string alg, KeyType keyType)
    {
        switch (keyType)
        {
            case KeyType.RSA:
                CreateNewRSAKey();
                return new Microsoft.IdentityModel.Tokens.JsonWebKey(PrivateJWK);
            case KeyType.EC:
                CreateNewECKey();
                return new Microsoft.IdentityModel.Tokens.JsonWebKey(PrivateJWK);
            default:
                return CreateNewMlDsaKey(alg);
        }
    }
}

public class ParModes : TheoryData<ParMode>
{
    public ParModes()
    {
        Add(ParMode.Unused);
        Add(ParMode.NoBinding);
        Add(ParMode.DpopHeader);
        Add(ParMode.DpopJktParameter);
        Add(ParMode.Both);
    }
}
