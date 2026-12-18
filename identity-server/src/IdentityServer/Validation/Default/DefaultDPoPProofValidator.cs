// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Duende.IdentityModel;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Extensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Duende.Shared;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Duende.IdentityServer.Validation;

/// <summary>
/// Default implementation of IDPoPProofValidator
/// </summary>
public class DefaultDPoPProofValidator : IDPoPProofValidator
{
    private const string ReplayCachePurpose = "DPoPReplay-jti-";
    private const string DataProtectorPurpose = "DPoPProofValidation-nonce";

    /// <summary>
    /// The options
    /// </summary>
    protected readonly IdentityServerOptions Options;

    /// <summary>
    /// The time provider
    /// </summary>
    protected readonly TimeProvider TimeProvider;

    /// <summary>
    /// The replay cache
    /// </summary>
    protected IReplayCache ReplayCache;

    /// <summary>
    /// The data protection provider
    /// </summary>
    protected IDataProtector DataProtector { get; }

    /// <summary>
    /// The logger
    /// </summary>
    protected readonly ILogger Logger;

    /// <summary>
    /// ctor
    /// </summary>
    public DefaultDPoPProofValidator(
        IdentityServerOptions options,
        IReplayCache replayCache,
        TimeProvider timeProvider,
        IDataProtectionProvider dataProtectionProvider,
        ILogger<DefaultDPoPProofValidator> logger)
    {
        Options = options;
        TimeProvider = timeProvider;
        ReplayCache = replayCache;
        DataProtector = dataProtectionProvider.CreateProtector(DataProtectorPurpose);
        Logger = logger;
    }

    /// <inheritdoc/>
    public async Task<DPoPProofValidationResult> ValidateAsync(DPoPProofValidationContext context, Ct ct)
    {
        var result = new DPoPProofValidationResult() { IsError = false };

        try
        {
            if (string.IsNullOrEmpty(context?.ProofToken))
            {
                result.IsError = true;
                result.ErrorDescription = "Missing DPoP proof value.";
                return result;
            }

            // Enforce the length restriction before the proof is parsed, so that an
            // over-long proof cannot force JWT parsing work. Callers are expected to check
            // this too (and to report their own error), but this is the last line of defense
            // for any caller that does not.
            if (context.ProofToken.Length > Options.InputLengthRestrictions.DPoPProofToken)
            {
                Logger.DPoPProofTokenIsTooLong();
                result.IsError = true;
                result.ErrorDescription = "DPoP proof token is too long.";
                return result;
            }

            await ValidateHeaderAsync(context, result);
            if (result.IsError)
            {
                Logger.FailedToValidateDPoPHeader();
                return result;
            }

            await ValidateSignatureAsync(context, result);
            if (result.IsError)
            {
                Logger.FailedToValidateDPoPSignature();
                return result;
            }

            await ValidatePayloadAsync(context, result, ct);
            if (result.IsError)
            {
                Logger.FailedToValidateDPoPPayload();
                return result;
            }

            Logger.SuccessfullyValidatedDPoPProofTokenWithThumbprint(result.JsonWebKeyThumbprint);
            result.IsError = false;
        }
        finally
        {
            if (result.IsError && result.Error.IsMissing())
            {
                result.Error = OidcConstants.TokenErrors.InvalidDPoPProof;
            }
        }

        return result;
    }

    /// <summary>
    /// Validates the header.
    /// </summary>
    protected virtual Task ValidateHeaderAsync(DPoPProofValidationContext context, DPoPProofValidationResult result)
    {
        JsonWebToken token;
        var handler = new JsonWebTokenHandler();

        try
        {
            token = handler.ReadJsonWebToken(context.ProofToken);
        }
        catch (Exception ex)
        {
            Logger.ErrorParsingDPoPToken(ex.Message);
            result.IsError = true;
            result.ErrorDescription = "Malformed DPoP token.";
            return Task.CompletedTask;
        }

        if (!token.TryGetHeaderValue<string>(JwtClaimTypes.TokenType, out var typ) || typ != JwtClaimTypes.JwtTypes.DPoPProofToken)
        {
            result.IsError = true;
            result.ErrorDescription = "Invalid 'typ' value.";
            return Task.CompletedTask;
        }

        if (!token.TryGetHeaderValue<string>(JwtClaimTypes.Algorithm, out var alg) || !Options.DPoP.SupportedDPoPSigningAlgorithms.Contains(alg))
        {
            result.IsError = true;
            result.ErrorDescription = "Invalid 'alg' value.";
            return Task.CompletedTask;
        }

        if (!token.TryGetHeaderValue<JsonElement>(JwtClaimTypes.JsonWebKey, out var jwkValues))
        {
            result.IsError = true;
            result.ErrorDescription = "Invalid 'jwk' value.";
            return Task.CompletedTask;
        }

        var jwkJson = JsonSerializer.Serialize(jwkValues);

        Microsoft.IdentityModel.Tokens.JsonWebKey jwk;
        try
        {
            jwk = new Microsoft.IdentityModel.Tokens.JsonWebKey(jwkJson);
        }
        catch (Exception ex)
        {
            Logger.ErrorParsingDPoPJwkValue(ex.Message);
            result.IsError = true;
            result.ErrorDescription = "Invalid 'jwk' value.";
            return Task.CompletedTask;
        }

        if (jwk.HasPrivateKey)
        {
            result.IsError = true;
            result.ErrorDescription = "'jwk' value contains a private key.";
            return Task.CompletedTask;
        }

        var publicKey = CreatePublicKey(jwk);
        if (publicKey is null)
        {
            result.IsError = true;
            result.ErrorDescription = "Invalid 'jwk' value.";
            return Task.CompletedTask;
        }

        result.JsonWebKey = jwkJson;
        result.JsonWebKeyThumbprint = publicKey.CreateThumbprint();

        if (context.ValidateAccessToken)
        {
            var cnf = context.AccessTokenClaims.FirstOrDefault(c => c.Type == JwtClaimTypes.Confirmation);
            if (cnf is not { Value.Length: > 0 })
            {
                result.IsError = true;
                result.ErrorDescription = "Missing 'cnf' value.";
                return Task.CompletedTask;
            }
            try
            {
                var cnfJson = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(cnf.Value);
                if (cnfJson == null)
                {
                    Logger.NullCnfValueInDPoPAccessToken();
                    result.IsError = true;
                    result.ErrorDescription = "Missing 'cnf' value.";
                    return Task.CompletedTask;
                }
                else if (cnfJson.TryGetValue(JwtClaimTypes.ConfirmationMethods.JwkThumbprint, out var jktJson))
                {
                    var accessTokenJkt = jktJson.ToString();
                    if (accessTokenJkt == result.JsonWebKeyThumbprint)
                    {
                        result.Confirmation = cnf.Value;
                    }
                    else
                    {
                        Logger.JktInDPoPAccessTokenDoesNotMatch();
                    }
                }
                else
                {
                    Logger.JktMemberMissingFromCnfClaimInDPoP();
                }
            }
            catch (JsonException e)
            {
                Logger.FailedToParseDPoPCnfClaim(e.Message);
            }

            if (result.Confirmation == null)
            {
                result.IsError = true;
                result.ErrorDescription = "Invalid 'cnf' value.";
            }
        }
        else
        {
            // The ValidateAccessToken == false case occurs when we are generating tokens. The confirmation value here
            // ultimately is put into the generated token's cnf claim.
            result.Confirmation = jwk.CreateThumbprintCnf();
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Creates a key from only the members that RFC 7638 uses for the thumbprint, so the proof signature is
    /// checked against the key that the thumbprint names. Microsoft.IdentityModel uses an RSA key's x5c
    /// certificate instead of its n and e when both are present.
    /// </summary>
    private static Microsoft.IdentityModel.Tokens.JsonWebKey CreatePublicKey(Microsoft.IdentityModel.Tokens.JsonWebKey jwk) => jwk.Kty switch
    {
        Microsoft.IdentityModel.Tokens.JsonWebAlgorithmsKeyTypes.RSA => new Microsoft.IdentityModel.Tokens.JsonWebKey { Kty = jwk.Kty, N = jwk.N, E = jwk.E },
        Microsoft.IdentityModel.Tokens.JsonWebAlgorithmsKeyTypes.EllipticCurve => new Microsoft.IdentityModel.Tokens.JsonWebKey { Kty = jwk.Kty, Crv = jwk.Crv, X = jwk.X, Y = jwk.Y },
        Microsoft.IdentityModel.Tokens.JsonWebAlgorithmsKeyTypes.Akp when jwk.CanComputeJwkThumbprint() =>
            new Microsoft.IdentityModel.Tokens.JsonWebKey { Kty = jwk.Kty, Alg = jwk.Alg, Pub = jwk.Pub },
        _ => null
    };

    /// <summary>
    /// Validates the signature.
    /// </summary>
    protected virtual async Task ValidateSignatureAsync(DPoPProofValidationContext context, DPoPProofValidationResult result)
    {
        Microsoft.IdentityModel.Tokens.TokenValidationResult tokenValidationResult;

        try
        {
            var key = CreatePublicKey(new Microsoft.IdentityModel.Tokens.JsonWebKey(result.JsonWebKey));
            var tvp = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
            {
#pragma warning disable CA5404 // DPoP proof tokens (RFC 9449) are self-issued by clients with no issuer/audience; freshness is validated separately in ValidatePayloadAsync/ValidateFreshnessAsync
                ValidateAudience = false,
                ValidateIssuer = false,
                ValidateLifetime = false,
#pragma warning restore CA5404
                IssuerSigningKey = key,
            };

            var handler = new NonCachedJsonWebTokenHandler();
            tokenValidationResult = await handler.ValidateTokenAsync(context.ProofToken, tvp);
        }
        catch (Exception ex)
        {
            Logger.ErrorParsingDPoPTokenDefaultDPoPProofValidator(ex.Message);
            result.IsError = true;
            result.ErrorDescription = "Invalid signature on DPoP token.";
            return;
        }

        if (tokenValidationResult.Exception != null)
        {
            Logger.ErrorParsingDPoPTokenDefaultDPoPProofValidator2(tokenValidationResult.Exception.Message);
            result.IsError = true;
            result.ErrorDescription = "Invalid signature on DPoP token.";
            return;
        }

        result.Payload = tokenValidationResult.Claims;
    }

    /// <summary>
    /// Validates the payload.
    /// </summary>
    protected virtual async Task ValidatePayloadAsync(DPoPProofValidationContext context, DPoPProofValidationResult result, Ct ct)
    {
        if (context.ValidateAccessToken)
        {
            if (result.Payload.TryGetValue(JwtClaimTypes.DPoPAccessTokenHash, out var ath))
            {
                result.AccessTokenHash = ath as string;
            }

            if (string.IsNullOrEmpty(result.AccessTokenHash))
            {
                result.IsError = true;
                result.ErrorDescription = "Invalid 'ath' value.";
                return;
            }

            var bytes = Encoding.UTF8.GetBytes(context.AccessToken);
            var hash = SHA256.HashData(bytes);

            var accessTokenHash = Base64Url.EncodeToString(hash);
            if (accessTokenHash != result.AccessTokenHash)
            {
                result.IsError = true;
                result.ErrorDescription = "Invalid 'ath' value.";
                return;
            }
        }

        if (result.Payload.TryGetValue(JwtClaimTypes.JwtId, out var jti))
        {
            result.TokenId = jti as string;
        }

        if (string.IsNullOrEmpty(result.TokenId))
        {
            result.IsError = true;
            result.ErrorDescription = "Invalid 'jti' value.";
            return;
        }

        if (!result.Payload.TryGetValue(JwtClaimTypes.DPoPHttpMethod, out var htm) || context.Method?.Equals(htm) == false)
        {
            result.IsError = true;
            result.ErrorDescription = "Invalid 'htm' value.";
            return;
        }

        if (!result.Payload.TryGetValue(JwtClaimTypes.DPoPHttpUrl, out var htu) || !IsHtuMatch(context.Url, htu as string))
        {
            result.IsError = true;
            result.ErrorDescription = "Invalid 'htu' value.";
            return;
        }

        if (result.Payload.TryGetValue(JwtClaimTypes.IssuedAt, out var iat))
        {
            if (iat is int)
            {
                result.IssuedAt = (int)iat;
            }
            if (iat is long)
            {
                result.IssuedAt = (long)iat;
            }
        }

        if (!result.IssuedAt.HasValue)
        {
            result.IsError = true;
            result.ErrorDescription = "Missing 'iat' value.";
            return;
        }

        if (result.Payload.TryGetValue(JwtClaimTypes.Nonce, out var nonce))
        {
            result.Nonce = nonce as string;
        }

        await ValidateFreshnessAsync(context, result);
        if (result.IsError)
        {
            Logger.FailedToValidateDPoPTokenFreshness();
            return;
        }

        // we do replay at the end so we only add to the reply cache if everything else is ok
        await ValidateReplayAsync(context, result, ct);
        if (result.IsError)
        {
            result.ErrorDescription = "Detected replay of DPoP proof token.";
            return;
        }
    }

    /// <summary>
    /// Validates if the token has been replayed.
    /// </summary>
    protected virtual async Task ValidateReplayAsync(DPoPProofValidationContext context, DPoPProofValidationResult result, Ct ct)
    {
        if (await ReplayCache.ExistsAsync(ReplayCachePurpose, result.TokenId, ct))
        {
            Logger.DetectedDPoPProofTokenReplayForJti(result.TokenId);
            result.IsError = true;
            return;
        }

        // get largest skew based on how client's freshness is validated
        var validateIat = (context.ExpirationValidationMode & DPoPTokenExpirationValidationMode.Iat) == DPoPTokenExpirationValidationMode.Iat;
        var validateNonce = (context.ExpirationValidationMode & DPoPTokenExpirationValidationMode.Nonce) == DPoPTokenExpirationValidationMode.Nonce;
        var skew = TimeSpan.Zero;
        if (validateIat && context.ClientClockSkew > skew)
        {
            skew = context.ClientClockSkew;
        }
        if (validateNonce && Options.DPoP.ServerClockSkew > skew)
        {
            skew = Options.DPoP.ServerClockSkew;
        }

        // we do x2 here because clock might be might be before or after, so we're making cache duration
        // longer than the likelyhood of proof token expiration, which is done before replay
        skew *= 2;
        var cacheDuration = Options.DPoP.ProofTokenValidityDuration + skew;

        if (Logger.IsEnabled(LogLevel.Debug))
        {
            Logger.AddingProofTokenWithJtiToReplayCache(result.TokenId, cacheDuration);
        }

        await ReplayCache.AddAsync(ReplayCachePurpose, result.TokenId, TimeProvider.GetUtcNow().Add(cacheDuration), ct);
    }

    /// <summary>
    /// Validates the freshness.
    /// </summary>
    protected virtual async Task ValidateFreshnessAsync(DPoPProofValidationContext context, DPoPProofValidationResult result)
    {
        var validateIat = (context.ExpirationValidationMode & DPoPTokenExpirationValidationMode.Iat) == DPoPTokenExpirationValidationMode.Iat;
        if (validateIat)
        {
            await ValidateIatAsync(context, result);
            if (result.IsError)
            {
                return;
            }
        }

        var validateNonce = (context.ExpirationValidationMode & DPoPTokenExpirationValidationMode.Nonce) == DPoPTokenExpirationValidationMode.Nonce;
        if (validateNonce)
        {
            await ValidateNonceAsync(context, result);
            if (result.IsError)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Validates the freshness of the iat value.
    /// </summary>
    protected virtual Task ValidateIatAsync(DPoPProofValidationContext context, DPoPProofValidationResult result)
    {
        if (IsExpired(context, result, context.ClientClockSkew, result.IssuedAt.Value))
        {
            result.IsError = true;
            result.ErrorDescription = "Invalid 'iat' value.";
            return Task.CompletedTask;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Validates the freshness of the nonce value.
    /// </summary>
    protected virtual async Task ValidateNonceAsync(DPoPProofValidationContext context, DPoPProofValidationResult result)
    {
        if (result.Nonce.IsMissing())
        {
            result.IsError = true;
            result.Error = OidcConstants.TokenErrors.UseDPoPNonce;
            result.ErrorDescription = "Missing 'nonce' value.";
            result.ServerIssuedNonce = CreateNonce(context, result);
            return;
        }

        var time = await GetUnixTimeFromNonceAsync(context, result);
        if (time <= 0)
        {
            Logger.InvalidTimeValueReadFromTheNonceValue();

            result.IsError = true;
            result.Error = OidcConstants.TokenErrors.UseDPoPNonce;
            result.ErrorDescription = "Invalid 'nonce' value.";
            result.ServerIssuedNonce = CreateNonce(context, result);
            return;
        }

        if (IsExpired(context, result, Options.DPoP.ServerClockSkew, time))
        {
            Logger.DPoPNonceExpirationFailedItSPossibleThat();

            result.IsError = true;
            result.Error = OidcConstants.TokenErrors.UseDPoPNonce;
            result.ErrorDescription = "Invalid 'nonce' value.";
            result.ServerIssuedNonce = CreateNonce(context, result);
            return;
        }
    }

    /// <summary>
    /// Creates a nonce value to return to the client.
    /// </summary>
    /// <returns></returns>
    protected virtual string CreateNonce(DPoPProofValidationContext context, DPoPProofValidationResult result)
    {
        var now = TimeProvider.GetUtcNow().ToUnixTimeSeconds();
        return DataProtector.Protect(now.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Reads the time the nonce was created.
    /// </summary>
    /// <returns></returns>
    protected virtual ValueTask<long> GetUnixTimeFromNonceAsync(DPoPProofValidationContext context, DPoPProofValidationResult result)
    {
        try
        {
            var value = DataProtector.Unprotect(result.Nonce);
            if (long.TryParse(value, out var iat))
            {
                return ValueTask.FromResult(iat);
            }
        }
        catch (Exception ex)
        {
            if (Logger.IsEnabled(LogLevel.Debug))
            {
                Logger.ErrorParsingDPoPNonceValue(ex.ToString());
            }
        }

        return ValueTask.FromResult<long>(0);
    }

    /// <summary>
    /// Validates the expiration of the DPoP proof.
    /// Returns true if the time is beyond the allowed limits, false otherwise.
    /// </summary>
    protected virtual bool IsExpired(DPoPProofValidationContext context, DPoPProofValidationResult result, TimeSpan clockSkew, long issuedAtTime)
    {
        var now = TimeProvider.GetUtcNow().ToUnixTimeSeconds();
        var start = now + (int)clockSkew.TotalSeconds;
        if (start < issuedAtTime)
        {
            var diff = issuedAtTime - now;
            if (Logger.IsEnabled(LogLevel.Debug))
            {
                Logger.ExpirationCheckFailedCreationTimeWasTooFar(issuedAtTime, now, diff);
            }
            return true;
        }

        var expiration = issuedAtTime + (int)Options.DPoP.ProofTokenValidityDuration.TotalSeconds;
        var end = now - (int)clockSkew.TotalSeconds;
        if (expiration < end)
        {
            var diff = now - expiration;
            if (Logger.IsEnabled(LogLevel.Debug))
            {
                Logger.ExpirationCheckFailedExpirationHasAlreadyHappenedThe(expiration, now, diff);
            }
            return true;
        }

        return false;
    }

    /// <summary>
    /// Compares the expected URL with the htu claim value, ignoring query and fragment
    /// components as required by RFC 9449 §4.3 step 9. Applies syntax-based and scheme-based
    /// normalization per RFC 3986 §6.2.2 and §6.2.3 as recommended by RFC 9449 §4.3.
    /// </summary>
    private static bool IsHtuMatch(string expectedUrl, string htu)
    {
        if (!Uri.TryCreate(expectedUrl, UriKind.Absolute, out var expectedUri) ||
            !Uri.TryCreate(htu, UriKind.Absolute, out var htuUri))
        {
            return false;
        }

        // Scheme and host are case-insensitive per RFC 3986 §6.2.2.1
        // Path is case-sensitive per RFC 3986 §6.2.2.1
        // Query and fragment are ignored per RFC 9449 §4.3 step 9
        // Default ports are normalized per RFC 3986 §6.2.3
        return string.Equals(expectedUri.Scheme, htuUri.Scheme, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(expectedUri.Host, htuUri.Host, StringComparison.OrdinalIgnoreCase) &&
               expectedUri.Port == htuUri.Port &&
               string.Equals(expectedUri.AbsolutePath, htuUri.AbsolutePath, StringComparison.Ordinal);
    }
}
