// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


using System.Security.Cryptography;
using Duende.IdentityServer.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Duende.IdentityServer.Services.KeyManagement;

/// <summary>
/// Container class for MlDsaSecurityKey. Holds the 32-byte private seed (RFC 9964), from which the key is rebuilt.
/// </summary>
internal class MlDsaKeyContainer : KeyContainer
{
    public MlDsaKeyContainer() : base()
    {
    }

    public MlDsaKeyContainer(MlDsaSecurityKey key, string algorithm, DateTime created)
        : base(key.KeyId, algorithm, created) => Seed = key.MLDsa.ExportMLDsaPrivateSeed();

    public byte[] Seed { get; set; }

#pragma warning disable CA2000 // The key doesn't dispose the MLDsa it wraps; like RSA and ECDSA keys, it is left to the garbage collector
    public override AsymmetricSecurityKey ToSecurityKey() => new MlDsaSecurityKey(MLDsa.ImportMLDsaPrivateSeed(CryptoHelper.GetMlDsaAlgorithm(Algorithm), Seed))
#pragma warning restore CA2000
    {
        KeyId = Id
    };
}
