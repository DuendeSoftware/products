// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Microsoft.IdentityModel.Tokens;

namespace Duende.IdentityServer.IntegrationTests.Endpoints.SigningAlgorithms;

public static class SupportedSigningAlgorithms
{
    private static readonly string[] WithHashFunctionList =
    [
        SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSha384, SecurityAlgorithms.RsaSha512,
        SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.RsaSsaPssSha384, SecurityAlgorithms.RsaSsaPssSha512,
        SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.EcdsaSha384, SecurityAlgorithms.EcdsaSha512
    ];

    private static readonly string[] WithoutHashFunctionList =
    [
        SecurityAlgorithms.MlDsa44, SecurityAlgorithms.MlDsa65, SecurityAlgorithms.MlDsa87
    ];

    private static readonly string[] OnePerFamilyList =
    [
        SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.MlDsa65
    ];

    public static TheoryData<string> All => [.. WithHashFunctionList, .. WithoutHashFunctionList];

    public static TheoryData<string> WithHashFunction => [.. WithHashFunctionList];

    public static TheoryData<string> WithoutHashFunction => [.. WithoutHashFunctionList];

    public static TheoryData<string> OnePerFamily => [.. OnePerFamilyList];

    public static TheoryData<string, string> ClassicalAndPostQuantumEachWayRound => new()
    {
        { SecurityAlgorithms.RsaSha256, SecurityAlgorithms.MlDsa65 },
        { SecurityAlgorithms.MlDsa65, SecurityAlgorithms.RsaSha256 }
    };

    public static TheoryData<string> OnePerFamilyOtherThanTheDeveloperKey =>
    [
        SecurityAlgorithms.RsaSha384, SecurityAlgorithms.RsaSsaPssSha256, SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.MlDsa65
    ];
}
