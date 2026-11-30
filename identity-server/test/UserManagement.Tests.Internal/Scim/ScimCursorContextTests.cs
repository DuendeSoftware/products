// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Security.Claims;
using Duende.Spaces;
using Duende.UserManagement.Scim.Internal;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimCursorContextTests
{
    [Fact]
    public void Cursor_binding_includes_issuer_and_space_independently()
    {
        var principal = CreatePrincipal("https://issuer-one");
        ScimCursorContext.TryCreate(
            principal, "Users", null, null, null, null, null,
            new FakeSpaceContextAccessor(SpaceId.Default), out var original).ShouldBeTrue();

        ScimCursorContext.TryCreate(
            CreatePrincipal("https://issuer-two"), "Users", null, null, null, null, null,
            new FakeSpaceContextAccessor(SpaceId.Default), out var differentIssuer).ShouldBeTrue();
        ScimCursorContext.TryCreate(
            principal, "Users", null, null, null, null, null,
            new FakeSpaceContextAccessor(SpaceId.New()), out var differentSpace).ShouldBeTrue();

        original!.Matches(differentIssuer!).ShouldBeFalse();
        original.Matches(differentSpace!).ShouldBeFalse();
    }

    [Fact]
    public void Cursor_binding_keeps_authenticated_identity_claims_together_regardless_of_order()
    {
        var firstIdentity = new ClaimsIdentity(
            [new Claim("iss", "https://issuer-one")],
            authenticationType: "Bearer");
        var secondIdentity = new ClaimsIdentity(
            [
                new Claim("iss", "https://issuer-two"),
                new Claim("sub", "cursor-subject")
            ],
            authenticationType: "ApiKey");
        var thirdIdentity = new ClaimsIdentity(
            [
                new Claim("iss", "https://issuer-three"),
                new Claim("client_id", "cursor-client")
            ],
            authenticationType: "ApiKey");
        var unauthenticatedIdentity = new ClaimsIdentity(
            [new Claim("iss", "https://issuer-four"), new Claim("sub", "other-subject")]);

        ScimCursorContext.TryCreate(
            new ClaimsPrincipal([firstIdentity, secondIdentity, thirdIdentity, unauthenticatedIdentity]),
            "Users", null, null, null, null, null,
            new FakeSpaceContextAccessor(SpaceId.Default), out var context).ShouldBeTrue();

        ScimCursorContext.TryCreate(
            new ClaimsPrincipal([thirdIdentity, secondIdentity]),
            "Users", null, null, null, null, null,
            new FakeSpaceContextAccessor(SpaceId.Default), out var expected).ShouldBeTrue();

        context!.Matches(expected!).ShouldBeTrue();
    }

    private static ClaimsPrincipal CreatePrincipal(string issuer) =>
        new(new ClaimsIdentity(
        [
            new Claim("iss", issuer),
            new Claim("sub", "cursor-subject")
        ], authenticationType: "Bearer"));

    private sealed class FakeSpaceContextAccessor(SpaceId spaceId) : ISpaceContextAccessor
    {
        public SpaceId GetSpaceId() => spaceId;
        public bool IsSpaceIdConfigured() => true;
        public IDisposable SetSpace(SpaceId _) => throw new NotSupportedException();
    }
}
