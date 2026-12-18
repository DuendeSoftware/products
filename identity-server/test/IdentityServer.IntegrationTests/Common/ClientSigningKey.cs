// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Models;
using Microsoft.IdentityModel.Tokens;

namespace Duende.IdentityServer.IntegrationTests.Common;

internal static class ClientSigningKey
{
    public static (SigningCredentials SigningCredentials, Secret PublicKey) Create(string algorithm)
    {
        SecurityKey signingKey = algorithm switch
        {
            "ES256" => CryptoHelper.CreateECDsaSecurityKey(JsonWebKeyECTypes.P256),
            "ES384" => CryptoHelper.CreateECDsaSecurityKey(JsonWebKeyECTypes.P384),
            "ES512" => CryptoHelper.CreateECDsaSecurityKey(JsonWebKeyECTypes.P521),
            "ML-DSA-44" or "ML-DSA-65" or "ML-DSA-87" => CryptoHelper.CreateMlDsaSecurityKey(algorithm),
            _ => CryptoHelper.CreateRsaSecurityKey()
        };
        var publicJwk = signingKey switch
        {
            RsaSecurityKey rsaKey => JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(rsaKey.Rsa.ExportParameters(includePrivateParameters: false))),
            ECDsaSecurityKey ecdsaKey => JsonWebKeyConverter.ConvertFromECDsaSecurityKey(new ECDsaSecurityKey(ECDsa.Create(ecdsaKey.ECDsa.ExportParameters(includePrivateParameters: false)))),
            _ => new Microsoft.IdentityModel.Tokens.JsonWebKey
            {
                Kty = JsonWebAlgorithmsKeyTypes.Akp,
                Alg = algorithm,
                Pub = Base64UrlEncoder.Encode(((MlDsaSecurityKey)signingKey).MLDsa.ExportMLDsaPublicKey())
            }
        };
        var publicKey = new Secret
        {
            Type = IdentityServerConstants.SecretTypes.JsonWebKey,
            Value = JsonSerializer.Serialize(publicJwk)
        };

        return (new SigningCredentials(signingKey, algorithm), publicKey);
    }
}
