// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Models;
using Duende.Spaces;
using Microsoft.AspNetCore.DataProtection;

namespace Duende.IdentityServer.Services.KeyManagement;

/// <summary>
/// Implementation of IKeyProtector based on ASP.NET Core's data protection feature.
/// </summary>
/// <remarks>
/// Signing keys are shared across spaces, so this protector uses the unpartitioned provider
/// (see <see cref="Duende.Spaces.IUnpartitionedDataProtectionSource"/>). Never create a protector
/// with the <c>nameof(DataProtectionKeyProtector)</c> purpose through a space-partitioned provider.
/// </remarks>
public class DataProtectionKeyProtector : ISigningKeyProtector
{
    private readonly KeyManagementOptions _options;
    private readonly IDataProtector _dataProtectionProvider;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Constructor for DataProtectionKeyProtector.
    /// </summary>
    /// <param name="options"></param>
    /// <param name="dataProtectionProvider"></param>
    /// <param name="timeProvider"></param>
    public DataProtectionKeyProtector(KeyManagementOptions options, IDataProtectionProvider dataProtectionProvider, TimeProvider timeProvider)
    {
        _options = options;
        _dataProtectionProvider = dataProtectionProvider.GetUnpartitioned().CreateProtector(nameof(DataProtectionKeyProtector));
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public SerializedKey Protect(KeyContainer key)
    {
        var data = KeySerializer.Serialize(key);

        if (_options.DataProtectKeys)
        {
            data = _dataProtectionProvider.Protect(data);
        }

        return new SerializedKey
        {
            Version = 1,
            Created = _timeProvider.GetUtcNow().UtcDateTime,
            Id = key.Id,
            Algorithm = key.Algorithm,
            IsX509Certificate = key.HasX509Certificate,
            Data = data,
            DataProtected = _options.DataProtectKeys,
        };
    }

    /// <inheritdoc/>
    public KeyContainer Unprotect(SerializedKey key)
    {
        var data = key.DataProtected ?
            _dataProtectionProvider.Unprotect(key.Data) :
            key.Data;

        if (key.IsX509Certificate)
        {
            return KeySerializer.Deserialize<X509KeyContainer>(data);
        }

        if (key.Algorithm.StartsWith('R') || key.Algorithm.StartsWith('P'))
        {
            return KeySerializer.Deserialize<RsaKeyContainer>(data);
        }

        if (key.Algorithm.StartsWith('E'))
        {
            return KeySerializer.Deserialize<EcKeyContainer>(data);
        }

        if (CryptoHelper.IsMlDsaAlgorithm(key.Algorithm))
        {
            return KeySerializer.Deserialize<MlDsaKeyContainer>(data);
        }

        throw new Exception($"Invalid Algorithm: {key.Algorithm} for kid: {key.Id}");
    }
}
