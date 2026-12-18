// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Duende.IdentityModel;
using Duende.IdentityModel.Client;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Endpoints.Results;
using Duende.IdentityServer.Extensions;
using Duende.IdentityServer.Hosting;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using JsonWebKey = Microsoft.IdentityModel.Tokens.JsonWebKey;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.Discovery;

public class DiscoveryEndpointTests
{
    private const string Category = "Discovery endpoint";

    private readonly Ct _ct = TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", Category)]
    public async Task Issuer_uri_should_be_lowercase()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize("/ROOT");

        var result = await pipeline.BackChannelClient.GetAsync("HTTPS://SERVER/ROOT/.WELL-KNOWN/OPENID-CONFIGURATION");

        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        data["issuer"].GetString().ShouldBe("https://server/root");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task when_lower_case_issuer_option_disabled_issuer_uri_should_be_preserved()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize("/ROOT");

        pipeline.Options.LowerCaseIssuerUri = false;

        var result = await pipeline.BackChannelClient.GetAsync("HTTPS://SERVER/ROOT/.WELL-KNOWN/OPENID-CONFIGURATION");

        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        data["issuer"].GetString().ShouldBe("https://server/ROOT");
    }

    private void Pipeline_OnPostConfigureServices(IServiceCollection obj) => throw new System.NotImplementedException();

    [Fact]
    [Trait("Category", Category)]
    public async Task IdToken_signing_algorithms_supported_should_match_signing_key()
    {
        var key = CryptoHelper.CreateECDsaSecurityKey(JsonWebKeyECTypes.P256);
        var expectedAlgorithm = SecurityAlgorithms.EcdsaSha256;

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            // add key to standard RSA key
            services.AddIdentityServerBuilder()
                .AddSigningCredential(key, expectedAlgorithm);
        };
        pipeline.Initialize();

        var result = await pipeline.BackChannelClient.GetDiscoveryDocumentAsync("https://server/.well-known/openid-configuration");

        var algorithmsSupported = result.TryGetStringArray("id_token_signing_alg_values_supported");

        algorithmsSupported.Count().ShouldBe(2);
        algorithmsSupported.ShouldContain(SecurityAlgorithms.RsaSha256);
        algorithmsSupported.ShouldContain(SecurityAlgorithms.EcdsaSha256);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task UserInfo_signing_algorithms_supported_should_match_signing_key()
    {
        var key = CryptoHelper.CreateECDsaSecurityKey(JsonWebKeyECTypes.P256);
        var expectedAlgorithm = SecurityAlgorithms.EcdsaSha256;

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            // add key to standard RSA key
            services.AddIdentityServerBuilder()
                .AddSigningCredential(key, expectedAlgorithm);
        };
        pipeline.Initialize();

        var result = await pipeline.BackChannelClient.GetDiscoveryDocumentAsync("https://server/.well-known/openid-configuration");

        var algorithmsSupported = result.UserInfoSigningAlgorithmsSupported;

        algorithmsSupported.Count().ShouldBe(2);
        algorithmsSupported.ShouldContain(SecurityAlgorithms.RsaSha256);
        algorithmsSupported.ShouldContain(SecurityAlgorithms.EcdsaSha256);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task UserInfo_signing_algorithms_supported_should_not_be_present_if_userinfo_endpoint_disabled()
    {
        var key = CryptoHelper.CreateECDsaSecurityKey(JsonWebKeyECTypes.P256);
        var expectedAlgorithm = SecurityAlgorithms.EcdsaSha256;

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            // add key to standard RSA key
            services.AddIdentityServerBuilder()
                .AddSigningCredential(key, expectedAlgorithm);
        };
        pipeline.Initialize();
        pipeline.Options.Endpoints.EnableUserInfoEndpoint = false;

        var result = await pipeline.BackChannelClient.GetDiscoveryDocumentAsync("https://server/.well-known/openid-configuration");

        result.UserInfoSigningAlgorithmsSupported.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task Introspection_signing_algorithms_supported_should_match_signing_key()
    {
        var key = CryptoHelper.CreateECDsaSecurityKey(JsonWebKeyECTypes.P256);
        var expectedAlgorithm = SecurityAlgorithms.EcdsaSha256;

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            // add key to standard RSA key
            services.AddIdentityServerBuilder()
                .AddSigningCredential(key, expectedAlgorithm);
        };
        pipeline.Initialize();

        var result = await pipeline.BackChannelClient.GetDiscoveryDocumentAsync("https://server/.well-known/openid-configuration");

        var algorithmsSupported = result.IntrospectionSigningAlgorithmsSupported;

        algorithmsSupported.Count().ShouldBe(2);
        algorithmsSupported.ShouldContain(SecurityAlgorithms.RsaSha256);
        algorithmsSupported.ShouldContain(SecurityAlgorithms.EcdsaSha256);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task Introspection_signing_algorithms_supported_should_not_be_present_if_introspection_endpoint_disabled()
    {
        var key = CryptoHelper.CreateECDsaSecurityKey(JsonWebKeyECTypes.P256);
        var expectedAlgorithm = SecurityAlgorithms.EcdsaSha256;

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            // add key to standard RSA key
            services.AddIdentityServerBuilder()
                .AddSigningCredential(key, expectedAlgorithm);
        };
        pipeline.Initialize();
        pipeline.Options.Endpoints.EnableIntrospectionEndpoint = false;

        var result = await pipeline.BackChannelClient.GetDiscoveryDocumentAsync("https://server/.well-known/openid-configuration");

        result.IntrospectionSigningAlgorithmsSupported.ShouldBeEmpty();
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task Jwks_entries_should_countain_crv()
    {
        var ecdsaKey = CryptoHelper.CreateECDsaSecurityKey(JsonWebKeyECTypes.P256);
        var parameters = ecdsaKey.ECDsa.ExportParameters(true);

        var pipeline = new IdentityServerPipeline();

        var jsonWebKeyFromECDsa = new JsonWebKey()
        {
            Kty = JsonWebAlgorithmsKeyTypes.EllipticCurve,
            Use = "sig",
            Kid = ecdsaKey.KeyId,
            KeyId = ecdsaKey.KeyId,
            X = Base64UrlEncoder.Encode(parameters.Q.X),
            Y = Base64UrlEncoder.Encode(parameters.Q.Y),
            D = Base64UrlEncoder.Encode(parameters.D),
            Crv = JsonWebKeyECTypes.P256,
            Alg = SecurityAlgorithms.EcdsaSha256
        };
        pipeline.OnPostConfigureServices += services =>
        {
            // add ECDsa as JsonWebKey
            services.AddIdentityServerBuilder()
                .AddSigningCredential(jsonWebKeyFromECDsa, SecurityAlgorithms.EcdsaSha256);
        };

        pipeline.Initialize("/ROOT");

        var result = await pipeline.BackChannelClient.GetAsync("https://server/root/.well-known/openid-configuration/jwks");

        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);

        var keys = data["keys"].EnumerateArray().ToList();
        keys.Count.ShouldBe(2);

        var key = keys[1];
        var crv = key.TryGetValue("crv");
        crv.GetString().ShouldBe(JsonWebKeyECTypes.P256);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task Jwks_entries_should_contain_alg()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize("/ROOT");

        var result = await pipeline.BackChannelClient.GetAsync("https://server/root/.well-known/openid-configuration/jwks");

        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);

        var keys = data["keys"];
        var key = keys[0];

        var alg = key.TryGetValue("alg");
        alg.GetString().ShouldBe(Constants.SigningAlgorithms.RSA_SHA_256);
    }

    [Theory]
    [InlineData(JsonWebKeyECTypes.P256, SecurityAlgorithms.EcdsaSha256)]
    [InlineData(JsonWebKeyECTypes.P384, SecurityAlgorithms.EcdsaSha384)]
    [InlineData(JsonWebKeyECTypes.P521, SecurityAlgorithms.EcdsaSha512)]
    [Trait("Category", Category)]
    public async Task Jwks_with_ecdsa_should_have_parsable_key(string crv, string alg)
    {
        var key = CryptoHelper.CreateECDsaSecurityKey(crv);

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            services.AddIdentityServerBuilder()
                .AddSigningCredential(key, alg);
        };
        pipeline.Initialize("/ROOT");

        var result = await pipeline.BackChannelClient.GetAsync("https://server/root/.well-known/openid-configuration/jwks");

        var json = await result.Content.ReadAsStringAsync();
        var jwks = new JsonWebKeySet(json);
        var parsedKeys = jwks.GetSigningKeys();

        var matchingKey = parsedKeys.FirstOrDefault(x => x.KeyId == key.KeyId);
        matchingKey.ShouldNotBeNull();
        matchingKey.ShouldBeOfType<ECDsaSecurityKey>();
    }

    [Theory]
    [InlineData(SecurityAlgorithms.MlDsa44)]
    [InlineData(SecurityAlgorithms.MlDsa65)]
    [InlineData(SecurityAlgorithms.MlDsa87)]
    [Trait("Category", Category)]
    public async Task when_requesting_the_jwks_with_an_ml_dsa_signing_key_expect_an_entry_clients_parse_as_an_ml_dsa_key(string alg)
    {
        var key = CryptoHelper.CreateMlDsaSecurityKey(alg);

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            services.AddIdentityServerBuilder()
                .AddSigningCredential(key, alg);
        };
        pipeline.Initialize("/ROOT");

        var result = await pipeline.BackChannelClient.GetAsync("https://server/root/.well-known/openid-configuration/jwks", _ct);

        var json = await result.Content.ReadAsStringAsync(_ct);
        var jwks = new JsonWebKeySet(json);
        var parsedKeys = jwks.GetSigningKeys();

        var matchingKey = parsedKeys.FirstOrDefault(x => x.KeyId == key.KeyId);
        matchingKey.ShouldNotBeNull("a client reading the JWKS finds the ML-DSA signing key by its kid");
        matchingKey.ShouldBeOfType<MlDsaSecurityKey>("a client reading the JWKS gets an ML-DSA key it can verify signatures with");
    }

    [Fact]
    public async Task Jwks_with_two_key_using_different_algs_expect_different_alg_values()
    {
        var ecdsaKey = CryptoHelper.CreateECDsaSecurityKey();
        var rsaKey = CryptoHelper.CreateRsaSecurityKey();

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            services.AddIdentityServerBuilder()
                .AddSigningCredential(ecdsaKey, "ES256")
                .AddValidationKey(new SecurityKeyInfo { Key = rsaKey, SigningAlgorithm = "RS256" });
        };
        pipeline.Initialize("/ROOT");

        var result = await pipeline.BackChannelClient.GetAsync("https://server/root/.well-known/openid-configuration/jwks");

        var json = await result.Content.ReadAsStringAsync();
        var jwks = new JsonWebKeySet(json);

        jwks.Keys.ShouldContain(x => x.KeyId == ecdsaKey.KeyId && x.Alg == "ES256");
        jwks.Keys.ShouldContain(x => x.KeyId == rsaKey.KeyId && x.Alg == "RS256");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task Jwks_x5c_should_not_escape_plus_character()
    {
        var cert = TestCert.Load();

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            services.AddIdentityServerBuilder()
                .AddSigningCredential(cert);
        };
        pipeline.Initialize();

        var result = await pipeline.BackChannelClient.GetAsync("https://server/.well-known/openid-configuration/jwks");
        var json = await result.Content.ReadAsStringAsync();

        // The x5c property contains base64-encoded certificate data which commonly has '+' characters.
        // These should not be escaped as \u002B in the JSON response.
        json.ShouldNotContain("\\u002B");
        json.ShouldContain('+');
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task Jwks_x5t_should_not_escape_base64url_encoded_characters()
    {
        var cert = TestCert.Load();

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            services.AddIdentityServerBuilder()
                .AddSigningCredential(cert);
        };
        pipeline.Initialize();

        var result = await pipeline.BackChannelClient.GetAsync("https://server/.well-known/openid-configuration/jwks");
        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);

        var keys = data["keys"].EnumerateArray().ToList();
        var keyWithX5t = keys.First(k => k.TryGetProperty("x5t", out _));
        var x5t = keyWithX5t.GetProperty("x5t").GetString();

        // The x5t property is a base64url-encoded SHA-1 thumbprint (per RFC 7517).
        // Base64url encoding uses '-' and '_' instead of '+' and '/', so '+' and '/' must not appear.
        x5t.ShouldNotContain("+");
        x5t.ShouldNotContain("/");
        x5t.ShouldContain("_"); // The cert we are using happens to contain '_' but not '-' in its thumbprint

        // Verify the value matches the expected base64url-encoded thumbprint
        var expectedThumbprint = Base64UrlEncoder.Encode(cert.GetCertHash());
        x5t.ShouldBe(expectedThumbprint);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task Unicode_values_in_url_should_be_processed_correctly()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize();

        var result = await pipeline.BackChannelClient.GetDiscoveryDocumentAsync(new DiscoveryDocumentRequest
        {
            Address = "https://грант.рф",
            Policy =
            {
                ValidateIssuerName = false,
                ValidateEndpoints = false,
                RequireHttps = false,
                RequireKeySet = false
            }
        });

        result.Issuer.ShouldBe("https://грант.рф");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task prompt_values_supported_should_contain_defaults()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize();

        var result = await pipeline.BackChannelClient.GetAsync("https://server/.well-known/openid-configuration");

        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        var prompts = data["prompt_values_supported"].EnumerateArray()
            .Select(x => x.GetString()).ToList();
        prompts.ShouldBe(["none", "login", "consent", "select_account"]);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task createaccount_options_should_include_create_in_prompt_values_supported()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            services.PostConfigure<IdentityServerOptions>(opts =>
            {
                opts.UserInteraction.CreateAccountUrl = "/account/create";
            });
        };
        pipeline.Initialize();


        var result = await pipeline.BackChannelClient.GetAsync("https://server/.well-known/openid-configuration");

        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        var prompts = data["prompt_values_supported"].EnumerateArray()
            .Select(x => x.GetString()).ToList();
        prompts.ShouldContain("create");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task prompt_values_supported_should_be_absent_if_no_authorize_endpoint_enabled()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize();
        pipeline.Options.Endpoints.EnableAuthorizeEndpoint = false;

        var result = await pipeline.BackChannelClient.GetAsync("https://server/.well-known/openid-configuration");

        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        data.ContainsKey("prompt_values_supported").ShouldBeFalse();
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task discovery_document_is_cached_when_distributed_cache_is_registered()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<IDistributedCache>(sp => new FakeDistributedCache(sp.GetRequiredService<TimeProvider>()));
        };
        pipeline.Initialize("/root");

        pipeline.Options.Discovery.EnableDiscoveryDocumentCache = true;
        pipeline.Options.Discovery.DiscoveryDocumentCacheDuration = TimeSpan.FromSeconds(1);

        // cache
        _ = await pipeline.BackChannelClient.GetAsync("https://server/root/.well-known/openid-configuration");

        // add new entry
        pipeline.Options.Discovery.CustomEntries = new() {
            { "after_cache_key", "test_value" }
        };

        // get cached document
        var result = await pipeline.BackChannelClient.GetAsync("https://server/root/.well-known/openid-configuration");

        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);

        // we got a result back
        data.ContainsKey("after_cache_key").ShouldBeFalse();
    }

    [Fact]
    [Trait("Category", Category)]
    public void Cannot_set_entries_for_document_discovery_cache_if_enabled()
    {
        var result = new DiscoveryDocumentResult("{}", null);

        Should.Throw<InvalidOperationException>(() =>
            result.Entries = new Dictionary<string, object>());
    }

    [Fact]
    [Trait("Category", Category)]
    public void Cannot_get_entries_for_document_discovery_cache_if_enabled()
    {
        var result = new DiscoveryDocumentResult("{}", null);

        Should.Throw<InvalidOperationException>(() =>
            result.Entries.Add("Joe", "Good Stuff"));
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task discovery_can_be_configured_via_CustomEntries_option_regardless_of_caching()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize();
        pipeline.Options.Discovery.CustomEntries.Add("foo", "bar");

        var result = await pipeline.BackChannelClient.GetDiscoveryDocumentAsync("https://server/.well-known/openid-configuration");

        result.TryGetString("foo").ShouldBe("bar");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task discovery_can_be_customized_via_modifying_entries_collection_when_caching_disabled()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            services.AddSingleton<IHttpResponseWriter<DiscoveryDocumentResult>, DiscoCustomizaztion>();
        };
        pipeline.Initialize();

        var response = await pipeline.BackChannelClient.GetAsync("https://server/.well-known/openid-configuration");
        var json = await response.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);

        data.ShouldContainKey("foo");
        data["foo"].GetString().ShouldBe("bar");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task discovery_cannot_be_customized_via_modifying_entries_collection_when_caching_enabled()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
        {
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<IDistributedCache>(sp => new FakeDistributedCache(sp.GetRequiredService<TimeProvider>()));
            services.AddSingleton<IHttpResponseWriter<DiscoveryDocumentResult>, DiscoCustomizaztion>();
        };
        pipeline.Initialize();
        pipeline.Options.Discovery.EnableDiscoveryDocumentCache = true;

        var result = await pipeline.BackChannelClient.GetDiscoveryDocumentAsync("https://server/.well-known/openid-configuration");

        result.IsError.ShouldBeTrue();
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task par_is_included_in_mtls_aliases()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize();

        pipeline.Options.MutualTls.Enabled = true;


        var result = await pipeline.BackChannelClient.GetDiscoveryDocumentAsync("https://server/.well-known/openid-configuration");
        result.MtlsEndpointAliases.PushedAuthorizationRequestEndpoint.ShouldNotBeNull();
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task mtls_endpoint_aliases_preserve_non_default_path_base()
    {
        // IdentityServerPipeline.Initialize supports a non-default PathBase directly, which is
        // sufficient to exercise the same BasePath-preservation behavior that a Spaces
        // path-resolved tenant would rely on, without needing the Spaces fixture in this file.
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize("/tenant-a");

        pipeline.Options.MutualTls.Enabled = true;
        pipeline.Options.Endpoints.EnablePushedAuthorizationEndpoint = true;

        var result = await pipeline.BackChannelClient.GetDiscoveryDocumentAsync("https://server/tenant-a/.well-known/openid-configuration");

        result.Issuer.ShouldBe("https://server/tenant-a");
        result.MtlsEndpointAliases.ShouldNotBeNull();
        result.MtlsEndpointAliases.TokenEndpoint.ShouldBe("https://server/tenant-a/connect/mtls/token");
        result.MtlsEndpointAliases.IntrospectionEndpoint.ShouldBe("https://server/tenant-a/connect/mtls/introspect");
        result.MtlsEndpointAliases.PushedAuthorizationRequestEndpoint.ShouldBe("https://server/tenant-a/connect/mtls/par");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task registration_endpoint_should_be_custom_when_static_type_and_custom_endpoint_set()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize();
        pipeline.Options.Discovery.DynamicClientRegistration.RegistrationEndpointMode = RegistrationEndpointMode.Static;
        pipeline.Options.Discovery.DynamicClientRegistration.StaticRegistrationEndpoint = new Uri("https://custom.example.com/register");

        var result = await pipeline.BackChannelClient.GetAsync("https://server/.well-known/openid-configuration");
        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        data.ShouldContainKey(OidcConstants.Discovery.RegistrationEndpoint);
        data[OidcConstants.Discovery.RegistrationEndpoint].GetString().ShouldBe("https://custom.example.com/register");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task registration_endpoint_should_be_default_when_dynamic_type()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize();
        pipeline.Options.Discovery.DynamicClientRegistration.RegistrationEndpointMode = RegistrationEndpointMode.Inferred;

        var result = await pipeline.BackChannelClient.GetAsync("https://server/.well-known/openid-configuration");
        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        data.ShouldContainKey(OidcConstants.Discovery.RegistrationEndpoint);
        data[OidcConstants.Discovery.RegistrationEndpoint].GetString().ShouldBe("https://server/connect/dcr");
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task registration_endpoint_should_not_be_present_when_none_type()
    {
        var pipeline = new IdentityServerPipeline();
        pipeline.Initialize();
        pipeline.Options.Discovery.DynamicClientRegistration.RegistrationEndpointMode = RegistrationEndpointMode.None;

        var result = await pipeline.BackChannelClient.GetAsync("https://server/.well-known/openid-configuration");
        var json = await result.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        data.ShouldNotContainKey(OidcConstants.Discovery.RegistrationEndpoint);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task when_requesting_the_jwks_with_an_ml_dsa_json_web_key_expect_its_public_key_published()
    {
        using var mlDsa = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var mlDsaJsonWebKey = new JsonWebKey
        {
            Kty = "AKP",
            Alg = SecurityAlgorithms.MlDsa65,
            Kid = "ml-dsa-65-json-web-key",
            Pub = Base64UrlEncoder.Encode(mlDsa.ExportMLDsaPublicKey()),
            Priv = Base64UrlEncoder.Encode(mlDsa.ExportMLDsaPrivateSeed())
        };

        var pipeline = new IdentityServerPipeline();
        pipeline.OnPostConfigureServices += services =>
            services.AddIdentityServerBuilder().AddSigningCredential(mlDsaJsonWebKey, SecurityAlgorithms.MlDsa65);
        pipeline.Initialize();

        var jwksResponse = await pipeline.BackChannelClient.GetAsync(IdentityServerPipeline.DiscoveryKeysEndpoint, _ct);

        var jwks = new JsonWebKeySet(await jwksResponse.Content.ReadAsStringAsync(_ct));
        var publishedKey = jwks.Keys.Single(k => k.Kid == mlDsaJsonWebKey.Kid);
        publishedKey.Pub.ShouldBe(mlDsaJsonWebKey.Pub, "an ML-DSA key registered as a JSON web key is published with its public key");
    }
}

class DiscoCustomizaztion : IHttpResponseWriter<DiscoveryDocumentResult>
{
    public Task WriteHttpResponse(DiscoveryDocumentResult result, HttpContext context)
    {
        result.Entries.Add("foo", "bar");
        return context.Response.WriteJsonAsync(ObjectSerializer.ToString(result.Entries));
    }
}
