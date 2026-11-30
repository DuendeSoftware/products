// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.Storage.Internal;
using Duende.Spaces.Internal.Storage;
using Duende.UserManagement.Membership;
using Duende.UserManagement.Membership.Internal.Storage;

namespace IdentityServer.UnitTests.DataExtensions.Storage;

/// <summary>
///     Verifies that data storage keys declared <c>[CaseInsensitive]</c> fold to the same hash
///     regardless of the casing of the input value.
/// </summary>
public class CaseInsensitiveKeyFoldingTests
{
    [Fact]
    public void Schema_id_key_hashes_the_same_regardless_of_casing()
    {
        var lower = DataStorageKey.Create(SchemaIdDskV1.Create(SchemaId.Create("user-profile")));
        var upper = DataStorageKey.Create(SchemaIdDskV1.Create(SchemaId.Create("USER-PROFILE")));

        upper.Value.ShouldBe(lower.Value);
    }

    [Fact]
    public void Group_id_key_hashes_the_same_regardless_of_casing()
    {
        var lower = DataStorageKey.Create(GroupIdDskV1.Create(GroupId.Create("group-1")));
        var upper = DataStorageKey.Create(GroupIdDskV1.Create(GroupId.Create("GROUP-1")));

        upper.Value.ShouldBe(lower.Value);
    }

    [Fact]
    public void Group_name_key_hashes_the_same_regardless_of_casing()
    {
        var lower = DataStorageKey.Create(GroupNameDskV1.Create(GroupName.Create("engineering")));
        var upper = DataStorageKey.Create(GroupNameDskV1.Create(GroupName.Create("ENGINEERING")));

        upper.Value.ShouldBe(lower.Value);
    }

    [Fact]
    public void Role_id_key_hashes_the_same_regardless_of_casing()
    {
        var lower = DataStorageKey.Create(RoleIdDskV1.Create(RoleId.Create("role-1")));
        var upper = DataStorageKey.Create(RoleIdDskV1.Create(RoleId.Create("ROLE-1")));

        upper.Value.ShouldBe(lower.Value);
    }

    [Fact]
    public void Role_name_key_hashes_the_same_regardless_of_casing()
    {
        var lower = DataStorageKey.Create(RoleNameDskV1.Create(RoleName.Create("admin")));
        var upper = DataStorageKey.Create(RoleNameDskV1.Create(RoleName.Create("ADMIN")));

        upper.Value.ShouldBe(lower.Value);
    }

    [Fact]
    public void Space_match_pattern_key_hashes_the_same_regardless_of_casing()
    {
        var lower = DataStorageKey.Create(SpaceMatchPatternDskV1.Create("https://acme.example.com", "/path"));
        var upper = DataStorageKey.Create(SpaceMatchPatternDskV1.Create("HTTPS://ACME.EXAMPLE.COM", "/PATH"));

        upper.Value.ShouldBe(lower.Value);
    }
}
