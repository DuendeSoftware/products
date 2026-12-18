// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Duende.IdentityModel;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.IntegrationTests.Common;
using Duende.IdentityServer.Models;
using Microsoft.IdentityModel.Tokens;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

internal static class SigningAlgorithmPipeline
{
    public static Client AddClient(IdentityServerPipeline pipeline, string clientId, string grantType,
        params string[] identityTokenSigningAlgorithms)
    {
        var client = new Client
        {
            ClientId = clientId,
            RequireClientSecret = false,
            AllowedGrantTypes = { grantType },
            AllowAccessTokensViaBrowser = true,
            RequirePkce = false,
            RequireConsent = false,
            AllowedScopes = { "openid" },
            RedirectUris = { "https://client/callback" },
            PostLogoutRedirectUris = { "https://client/signout-callback" },
            BackChannelLogoutUri = "https://client/back-channel-logout",
            AllowedIdentityTokenSigningAlgorithms = new HashSet<string>(identityTokenSigningAlgorithms)
        };
        pipeline.Clients.Add(client);
        return client;
    }

    public static SecurityKey CreateSigningKey(string algorithm) => algorithm switch
    {
        _ when CryptoHelper.IsMlDsaAlgorithm(algorithm) => CryptoHelper.CreateMlDsaSecurityKey(algorithm),
        SecurityAlgorithms.EcdsaSha256 or SecurityAlgorithms.EcdsaSha384 or SecurityAlgorithms.EcdsaSha512 =>
            CryptoHelper.CreateECDsaSecurityKey(CryptoHelper.GetCurveNameFromSigningAlgorithm(algorithm)),
        _ => CryptoHelper.CreateRsaSecurityKey()
    };

    public static string AlterPayload(string token)
    {
        var parts = token.Split('.');
        var payload = JsonNode.Parse(Base64UrlEncoder.DecodeBytes(parts[1]))!.AsObject();
        payload[JwtClaimTypes.JwtId] = "altered";
        return $"{parts[0]}.{Base64UrlEncoder.Encode(payload.ToJsonString())}.{parts[2]}";
    }

    public static string LeftHalfOfHash(string value, string algorithm)
    {
        var octets = Encoding.ASCII.GetBytes(value);
        var hash = algorithm[^3..] switch
        {
            "256" => SHA256.HashData(octets),
            "384" => SHA384.HashData(octets),
            "512" => SHA512.HashData(octets),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm,
                "not an algorithm whose name ends in its hash size")
        };
        return Base64UrlEncoder.Encode(hash[..(hash.Length / 2)]);
    }
}
