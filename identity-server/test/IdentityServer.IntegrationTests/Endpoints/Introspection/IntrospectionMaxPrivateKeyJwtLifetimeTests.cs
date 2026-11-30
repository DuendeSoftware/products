// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using Duende.IdentityModel;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Events;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Stores;
using Duende.IdentityServer.Validation;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.Introspection;

/// <summary>
/// Covers the global <c>MaxPrivateKeyJwtLifetime</c> option for API resources authenticating at the
/// introspection endpoint.
/// </summary>
/// <remarks>
/// These tests exercise <see cref="ApiSecretValidator"/> directly with the real <see cref="SecretValidator"/>
/// and <see cref="PrivateKeyJwtSecretValidator"/>, rather than going through the full introspection endpoint
/// pipeline. The shared <c>Startup</c> for <see cref="IntrospectionTests"/> builds one host per test class
/// instance from static client/scope lists, so the two tests here (one with the limit set, one without) would
/// need two different global option values from the same <c>Startup</c>. Testing at the validator level keeps
/// the two cases independent and still proves the global limit reaches API resources through
/// <see cref="ApiSecretValidator"/>, exactly as it would at the real endpoint.
/// </remarks>
public class IntrospectionMaxPrivateKeyJwtLifetimeTests
{
    private const string ApiResourceName = "introspection-api-max-lifetime";
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    private static ApiSecretValidator CreateValidator(IdentityServerOptions options)
    {
        var resources = new InMemoryResourcesStore(
            [],
            [
                new ApiResource
                {
                    Name = ApiResourceName,
                    ApiSecrets =
                    {
                        new Secret
                        {
                            Type = IdentityServerConstants.SecretTypes.X509CertificateBase64,
                            Value = Convert.ToBase64String(TestCert.Load().Export(X509ContentType.Cert))
                        }
                    },
                    Scopes = { "scope1" }
                }
            ],
            [new ApiScope("scope1")]);

        var secretValidators = new List<ISecretValidator>
        {
            new PrivateKeyJwtSecretValidator(
                new StaticIssuerNameService(),
                new DefaultReplayCache(new InMemoryDistributedCache()),
                new StaticServerUrls(),
                options,
                TimeProvider.System,
                new LoggerFactory().CreateLogger<PrivateKeyJwtSecretValidator>())
        };

        var secretValidator = new SecretValidator(TimeProvider.System, secretValidators, new LoggerFactory().CreateLogger<SecretValidator>());

        return new ApiSecretValidator(resources, CreateParser(options), secretValidator, new NoopEventService(), new LoggerFactory().CreateLogger<ApiSecretValidator>());
    }

    private static ISecretsListParser CreateParser(IdentityServerOptions options)
    {
        var parsers = new List<ISecretParser>
        {
            new JwtBearerClientAssertionSecretParser(options, new LoggerFactory().CreateLogger<JwtBearerClientAssertionSecretParser>())
        };

        return new SecretParser(parsers, new LoggerFactory().CreateLogger<SecretParser>());
    }

    private static HttpContext CreateHttpContext(string assertion)
    {
        var context = new DefaultHttpContext();
        var body = $"client_assertion_type={OidcConstants.ClientAssertionTypes.JwtBearer}&client_assertion={assertion}";
        context.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body));
        context.Request.ContentType = "application/x-www-form-urlencoded";
        return context;
    }

    private static string CreateAssertion(TimeSpan lifetime)
    {
        var certificate = TestCert.Load();
        var now = DateTime.UtcNow;

        var token = new JwtSecurityToken(
            ApiResourceName,
            "https://idsvr4",
            new List<Claim>
            {
                new("jti", Guid.NewGuid().ToString()),
                new(JwtClaimTypes.Subject, ApiResourceName),
                new(JwtClaimTypes.IssuedAt, new DateTimeOffset(now).ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)
            },
            now,
            now.Add(lifetime),
            new SigningCredentials(new X509SecurityKey(certificate), SecurityAlgorithms.RsaSha256));

        token.Header["typ"] = JwtClaimTypes.JwtTypes.ClientAuthentication;

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    [Fact]
    public async Task Api_resource_assertion_beyond_global_max_lifetime_is_rejected_at_introspection()
    {
        var options = new IdentityServerOptions { MaxPrivateKeyJwtLifetime = 60 };
        var validator = CreateValidator(options);
        var assertion = CreateAssertion(TimeSpan.FromMinutes(10));

        var result = await validator.ValidateAsync(CreateHttpContext(assertion), _ct);

        result.IsError.ShouldBeTrue();
    }

    [Fact]
    public async Task Api_resource_assertion_succeeds_when_no_max_lifetime_is_set()
    {
        var options = new IdentityServerOptions { MaxPrivateKeyJwtLifetime = null };
        var validator = CreateValidator(options);
        var assertion = CreateAssertion(TimeSpan.FromMinutes(10));

        var result = await validator.ValidateAsync(CreateHttpContext(assertion), _ct);

        result.IsError.ShouldBeFalse();
        result.Resource.Name.ShouldBe(ApiResourceName);
    }

    private sealed class StaticIssuerNameService : IIssuerNameService
    {
        public Task<string> GetCurrentAsync(Ct ct) => Task.FromResult("https://idsvr4");
    }

    private sealed class StaticServerUrls : IServerUrls
    {
        public string Origin { get; set; } = "https://idsvr4";
        public string BasePath { get; set; } = "";
    }

    private sealed class NoopEventService : IEventService
    {
        public Task RaiseAsync(Event evt, Ct ct) => Task.CompletedTask;

        public bool CanRaiseEventType(EventTypes evtType) => true;
    }

    private sealed class InMemoryDistributedCache : IDistributedCache
    {
        private readonly Dictionary<string, byte[]> _entries = [];

        public byte[] Get(string key) => _entries.GetValueOrDefault(key);

        public Task<byte[]> GetAsync(string key, Ct ct = default) => Task.FromResult(Get(key));

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => _entries[key] = value;

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, Ct ct = default)
        {
            Set(key, value, options);
            return Task.CompletedTask;
        }

        public void Refresh(string key)
        {
        }

        public Task RefreshAsync(string key, Ct ct = default) => Task.CompletedTask;

        public void Remove(string key) => _entries.Remove(key);

        public Task RemoveAsync(string key, Ct ct = default)
        {
            Remove(key);
            return Task.CompletedTask;
        }
    }
}
