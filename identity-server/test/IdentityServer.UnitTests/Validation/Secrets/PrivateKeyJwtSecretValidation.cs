// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Duende.IdentityModel;
using Duende.IdentityServer;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Stores;
using Duende.IdentityServer.Validation;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using UnitTests.Common;
using UnitTests.Services.Default;
using UnitTests.Validation.Setup;

namespace UnitTests.Validation.Secrets;

public class PrivateKeyJwtSecretValidation
{
    private readonly PrivateKeyJwtSecretValidator _validator;
    private readonly IClientStore _clients;
    private readonly IdentityServerOptions _options;
    private readonly FakeTimeProvider _timeProvider;
    private readonly DefaultReplayCache _replayCache;
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    public PrivateKeyJwtSecretValidation()
    {
        _options = new IdentityServerOptions();
        _timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
        _replayCache = new DefaultReplayCache(new TestCache());

        _validator = new PrivateKeyJwtSecretValidator(
            new TestIssuerNameService("https://idsrv.com"),
            _replayCache,
            new MockServerUrls() { Origin = "https://idsrv.com" },
            _options,
            _timeProvider,
            new LoggerFactory().CreateLogger<PrivateKeyJwtSecretValidator>());

        _clients = new InMemoryClientStore(ClientValidationTestClients.Get());
    }

    private JwtSecurityToken CreateToken(string clientId, string aud = "https://idsrv.com/", DateTime? nowOverride = null, Typ typ = Typ.None, TimeSpan? lifetime = null) =>
        CreateTokenHelper(clientId, new Claim(JwtClaimTypes.Audience, aud), nowOverride, typ, lifetime);

    private JwtSecurityToken CreateToken(string clientId, string[] audiences, DateTime? nowOverride = null, Typ typ = Typ.None, TimeSpan? lifetime = null) =>
        CreateTokenHelper(clientId, new Claim(JwtClaimTypes.Audience, JsonSerializer.Serialize(audiences), JsonClaimValueTypes.JsonArray), nowOverride, typ, lifetime);

    public enum Typ
    {
        None,
        JWT,
        ClientAuthentication
    }

    private JwtSecurityToken CreateTokenHelper(string clientId, Claim aud = null, DateTime? nowOverride = null, Typ jwtTyp = Typ.None, TimeSpan? lifetime = null)
    {
        var certificate = TestCert.Load();
        var now = nowOverride ?? DateTime.UtcNow;
        var tokenLifetime = lifetime ?? TimeSpan.FromMinutes(1);
        aud ??= new Claim("aud", "https://idsrv.com");

        var handler = new JwtSecurityTokenHandler();

        var token = new JwtSecurityToken(
            issuer: clientId,
            audience: null,
            claims: new List<Claim>()
            {
                new("jti", Guid.NewGuid().ToString()),
                new(JwtClaimTypes.Subject, clientId),
                new(JwtClaimTypes.IssuedAt, new DateTimeOffset(now).ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64),
                aud
            },
            notBefore: now,
            expires: now.Add(tokenLifetime),
            signingCredentials: new SigningCredentials(
                new X509SecurityKey(certificate),
                SecurityAlgorithms.RsaSha256
            )
        );

        if (jwtTyp == Typ.ClientAuthentication)
        {
            token.Header["typ"] = "client-authentication+jwt";
        }
        else if (jwtTyp == Typ.JWT)
        {
            token.Header["typ"] = "JWT";
        }
        else
        {
            token.Header.Remove("typ");
        }

        return token;
    }

    [Fact]
    public async Task Invalid_Certificate_X5t_Only_Requires_Full_Certificate()
    {
        var clientId = "certificate_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var token = CreateToken(clientId);
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(token),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Invalid_Certificate_Thumbprint()
    {
        var clientId = "certificate_invalid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId)),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Valid_Certificate_Base64()
    {
        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId)),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeTrue();
    }

    [Fact]
    public async Task Valid_Certificate_Base64_strict_mode()
    {
        _options.StrictClientAssertionAudienceValidation = true;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, typ: Typ.ClientAuthentication)),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeTrue();
    }

    [Theory]
    [InlineData("https://idsrv.com", Typ.None)]
    [InlineData("https://idsrv.com/", Typ.None)]
    [InlineData("https://idsrv.com/connect/token", Typ.None)]
    [InlineData("https://idsrv.com/connect/ciba", Typ.None)]
    [InlineData("https://idsrv.com/connect/par", Typ.None)]
    [InlineData("https://idsrv.com", Typ.JWT)]
    [InlineData("https://idsrv.com/", Typ.JWT)]
    [InlineData("https://idsrv.com/connect/token", Typ.JWT)]
    [InlineData("https://idsrv.com/connect/ciba", Typ.JWT)]
    [InlineData("https://idsrv.com/connect/par", Typ.JWT)]
    public async Task Strict_audience_disabled_and_no_typ_header_or_JWT_typ_header_allows_legacy_aud_values(string aud, Typ typ)
    {
        _options.StrictClientAssertionAudienceValidation = false;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, aud: aud, typ: typ)),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeTrue();
    }

    [Theory]
    [InlineData("https://idsrv.com", true)]
    [InlineData("https://idsrv.com/", true)]
    [InlineData("https://idsrv.com/connect/token", false)]
    [InlineData("https://idsrv.com/connect/ciba", false)]
    [InlineData("", false)]
    [InlineData("https://idsrv.com/connect/par", false)]
    public async Task Strict_audience_from_options_validates_audience(string aud, bool expectSuccess)
    {
        _options.StrictClientAssertionAudienceValidation = true;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, aud: aud, typ: Typ.ClientAuthentication)),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBe(expectSuccess, result.Error);
    }

    [Theory]
    [InlineData("https://idsrv.com", true)]
    [InlineData("https://idsrv.com/", true)]
    [InlineData("https://idsrv.com/connect/token", false)]
    [InlineData("https://idsrv.com/connect/ciba", false)]
    [InlineData("", false)]
    [InlineData("https://idsrv.com/connect/par", false)]
    public async Task Strict_audience_from_typ_header_validates_audience(string aud, bool expectSuccess)
    {
        _options.StrictClientAssertionAudienceValidation = false;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, aud: aud, typ: Typ.ClientAuthentication)),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBe(expectSuccess, result.Error);
    }

    [Theory]
    [InlineData(Typ.ClientAuthentication, true, true)]
    [InlineData(Typ.ClientAuthentication, false, true)]
    [InlineData(Typ.None, true, false)]
    [InlineData(Typ.None, false, true)]
    [InlineData(Typ.JWT, true, false)]
    [InlineData(Typ.JWT, false, true)]
    public async Task Strict_audience_allows_single_valued_arrays(Typ typ, bool setStrictOption, bool expectedResult)
    {
        _options.StrictClientAssertionAudienceValidation = setStrictOption;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(
            clientId,
            audiences: ["https://idsrv.com"],
            typ: typ));

        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBe(expectedResult);
    }

    [Theory]
    [InlineData(Typ.ClientAuthentication, true, false)]
    [InlineData(Typ.ClientAuthentication, false, false)]
    [InlineData(Typ.None, true, false)]
    [InlineData(Typ.None, false, true)]
    [InlineData(Typ.JWT, true, false)]
    [InlineData(Typ.JWT, false, true)]
    public async Task Strict_audience_does_not_allow_multi_valued_arrays(Typ typ, bool setStrictOption, bool expectedResult)
    {
        _options.StrictClientAssertionAudienceValidation = setStrictOption;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(
            clientId,
            audiences: ["https://idsrv.com", "https://idsrv.com/"],
            typ: typ));

        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBe(expectedResult);
    }

    [Theory]
    [InlineData(Typ.ClientAuthentication, true, true)]
    [InlineData(Typ.ClientAuthentication, false, true)]
    [InlineData(Typ.None, true, false)]
    [InlineData(Typ.None, false, true)]
    [InlineData(Typ.JWT, true, false)]
    [InlineData(Typ.JWT, false, true)]
    public async Task Strict_audience_only_allows_correct_type(Typ typ, bool enforceStrict, bool expectedResult)
    {
        _options.StrictClientAssertionAudienceValidation = enforceStrict;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, typ: typ));

        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);
        result.Success.ShouldBe(expectedResult);
    }

    [Fact]
    public async Task Invalid_Replay()
    {
        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId));
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);
        result.Success.ShouldBeTrue();

        result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);
        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Invalid_Certificate_Base64()
    {
        var clientId = "certificate_base64_invalid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId)),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Invalid_Issuer()
    {
        var clientId = "certificate_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var token = CreateToken(clientId);
        token.Payload.Remove(JwtClaimTypes.Issuer);
        token.Payload.Add(JwtClaimTypes.Issuer, "invalid");
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(token),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Invalid_Subject()
    {
        var clientId = "certificate_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var token = CreateToken(clientId);
        token.Payload.Remove(JwtClaimTypes.Subject);
        token.Payload.Add(JwtClaimTypes.Subject, "invalid");
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(token),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Invalid_Expired_Token()
    {
        var clientId = "certificate_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var token = CreateToken(clientId, nowOverride: DateTime.UtcNow.AddHours(-1));
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(token),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Invalid_Unsigned_Token()
    {
        var clientId = "certificate_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var token = CreateToken(clientId);
        token.Header.Remove("alg");
        token.Header.Add("alg", "none");
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(token),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Invalid_Not_Yet_Valid_Token()
    {
        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var token = CreateToken(clientId, nowOverride: DateTime.UtcNow.AddSeconds(30));
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(token),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        _options.JwtValidationClockSkew = TimeSpan.FromSeconds(5);

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Signing_Algorithm_Not_Allowed_By_Configuration()
    {
        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);

        var token = CreateToken(clientId);
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(token),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        _options.SupportedClientAssertionSigningAlgorithms = ["Test"];

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Assertion_within_global_max_lifetime_is_accepted()
    {
        _options.MaxPrivateKeyJwtLifetime = 300;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, lifetime: TimeSpan.FromMinutes(1)));
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, new SecretValidationContext { Client = client }, _ct);

        result.Success.ShouldBeTrue();
    }

    [Fact]
    public async Task Assertion_with_exp_beyond_global_max_lifetime_is_rejected()
    {
        _options.MaxPrivateKeyJwtLifetime = 60;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, lifetime: TimeSpan.FromMinutes(10)));
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, new SecretValidationContext { Client = client }, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Assertion_with_long_exp_is_accepted_when_no_max_lifetime_is_set()
    {
        _options.MaxPrivateKeyJwtLifetime = null;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, lifetime: TimeSpan.FromHours(1)));
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, new SecretValidationContext { Client = client }, _ct);

        result.Success.ShouldBeTrue();
    }

    [Fact]
    public async Task Client_max_lifetime_tighter_than_global_rejects_assertion()
    {
        _options.MaxPrivateKeyJwtLifetime = 3600;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        client.MaxPrivateKeyJwtLifetime = 60;
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, lifetime: TimeSpan.FromMinutes(10)));
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, new SecretValidationContext { Client = client }, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Client_max_lifetime_looser_than_global_accepts_assertion()
    {
        _options.MaxPrivateKeyJwtLifetime = 60;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        client.MaxPrivateKeyJwtLifetime = 3600;
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, lifetime: TimeSpan.FromMinutes(10)));
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, new SecretValidationContext { Client = client }, _ct);

        result.Success.ShouldBeTrue();
    }

    [Fact]
    public async Task Global_max_lifetime_applies_when_context_has_no_client()
    {
        _options.MaxPrivateKeyJwtLifetime = 60;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, lifetime: TimeSpan.FromMinutes(10)));
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, new SecretValidationContext(), _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Old_overload_applies_global_max_lifetime()
    {
        _options.MaxPrivateKeyJwtLifetime = 60;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, lifetime: TimeSpan.FromMinutes(10)));
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, _ct);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public async Task Rejected_assertion_does_not_add_jti_to_replay_cache()
    {
        _options.MaxPrivateKeyJwtLifetime = 60;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var token = CreateToken(clientId, lifetime: TimeSpan.FromMinutes(10));
        var jti = token.Id;
        var tokenString = new JwtSecurityTokenHandler().WriteToken(token);
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = tokenString,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, new SecretValidationContext { Client = client }, _ct);
        result.Success.ShouldBeFalse();

        (await _replayCache.ExistsAsync(nameof(PrivateKeyJwtSecretValidator), jti, _ct)).ShouldBeFalse();

        _options.MaxPrivateKeyJwtLifetime = null;

        result = await _validator.ValidateAsync(client.ClientSecrets, secret, new SecretValidationContext { Client = client }, _ct);
        result.Success.ShouldBeTrue();
    }

    [Fact]
    public async Task Assertion_with_exp_exactly_at_max_lifetime_is_accepted()
    {
        _options.MaxPrivateKeyJwtLifetime = 60;

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var tokenNow = new DateTime(_timeProvider.GetUtcNow().UtcDateTime.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, DateTimeKind.Utc).AddSeconds(1);
        _timeProvider.SetUtcNow(tokenNow);
        var token = CreateToken(clientId, nowOverride: tokenNow, lifetime: TimeSpan.FromSeconds(60));
        var exp = token.ValidTo;
        _timeProvider.SetUtcNow(exp.AddSeconds(-60));

        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = new JwtSecurityTokenHandler().WriteToken(token),
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, new SecretValidationContext { Client = client }, _ct);

        result.Success.ShouldBeTrue();
    }

    [Fact]
    public async Task Assertion_beyond_max_lifetime_but_within_clock_skew_is_rejected()
    {
        _options.MaxPrivateKeyJwtLifetime = 60;
        _options.JwtValidationClockSkew = TimeSpan.FromMinutes(5);

        var clientId = "certificate_base64_valid";
        var client = await _clients.FindEnabledClientByIdAsync(clientId, _ct);
        var token = new JwtSecurityTokenHandler().WriteToken(CreateToken(clientId, lifetime: TimeSpan.FromSeconds(90)));
        var secret = new ParsedSecret
        {
            Id = clientId,
            Credential = token,
            Type = IdentityServerConstants.ParsedSecretTypes.JwtBearer
        };

        var result = await _validator.ValidateAsync(client.ClientSecrets, secret, new SecretValidationContext { Client = client }, _ct);

        result.Success.ShouldBeFalse();
    }
}
