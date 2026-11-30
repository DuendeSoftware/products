// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.Platform.UserManagement.Passkeys.Fixtures;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.UserManagement;
using Duende.UserManagement.Authentication;
using Duende.UserManagement.Authentication.External;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Membership;
using Duende.UserManagement.Profiles;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Platform.UserManagement;

public sealed class UserDsoIntegrationTests : IAsyncDisposable
{
    private readonly ServiceProvider _serviceProvider;
    private readonly UserRepository _userRepository;
    private readonly IUserAuthenticatorsSelfService _authSelfService;
    private readonly IExternalAuthenticator _externalAuthenticator;
    private readonly IUserProfileSelfService _profileSelfService;
    private readonly IUserAdmin _userAdmin;
    private readonly IGroupAdmin _groupAdmin;
    private readonly IMembershipAdmin _membershipAdmin;
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    public UserDsoIntegrationTests()
    {
        _serviceProvider = UsersServiceProviderFactory.CreateAsync().GetAwaiter().GetResult();
        _userRepository = _serviceProvider.GetRequiredService<UserRepository>();
        _authSelfService = _serviceProvider.GetRequiredService<IUserAuthenticatorsSelfService>();
        _externalAuthenticator = _serviceProvider.GetRequiredService<IExternalAuthenticator>();
        _profileSelfService = _serviceProvider.GetRequiredService<IUserProfileSelfService>();
        _userAdmin = _serviceProvider.GetRequiredService<IUserAdmin>();
        _groupAdmin = _serviceProvider.GetRequiredService<IGroupAdmin>();
        _membershipAdmin = _serviceProvider.GetRequiredService<IMembershipAdmin>();
    }

    public ValueTask DisposeAsync() => _serviceProvider.DisposeAsync();

    private static ExternalAuthenticatorAddress TestExternalAuthenticatorAddress() =>
        new(ExternalAuthenticatorName.Create("test"), OpaqueSubjectId.Create("sub-test"));

    [Fact]
    public async Task creating_authenticators_also_creates_user_dso()
    {
        var subjectId = (await _externalAuthenticator.TryAuthenticateAsync(TestExternalAuthenticatorAddress(), _ct)).ShouldBeOfType<ExternalAuthenticationResult.Success>().UserSubjectId;

        var user = await _userRepository.TryReadAsync(subjectId, _ct);

        _ = user.ShouldNotBeNull();
        user!.Value.User.SubjectId.ShouldBe(subjectId.Value);
    }

    [Fact]
    public async Task creating_profile_also_creates_user_dso()
    {
        var subjectId = UserSubjectId.New();
        _ = (await _profileSelfService.TryCreateAsync(subjectId, new AttributeValueCollection(AttributeSchemaFactory.Empty).Validate(), _ct)).ShouldNotBeNull();

        var user = await _userRepository.TryReadAsync(subjectId, _ct);

        _ = user.ShouldNotBeNull();
        user!.Value.User.SubjectId.ShouldBe(subjectId.Value);
    }

    [Fact]
    public async Task creating_authenticators_records_aspect_ref_in_user_dso()
    {
        var subjectId = (await _externalAuthenticator.TryAuthenticateAsync(TestExternalAuthenticatorAddress(), _ct)).ShouldBeOfType<ExternalAuthenticationResult.Success>().UserSubjectId;

        var user = await _userRepository.TryReadAsync(subjectId, _ct);

        _ = user.ShouldNotBeNull();
        user!.Value.User.Aspects.ShouldContain(a => a.AspectEntityTypeId == 1000u);
    }

    [Fact]
    public async Task creating_profile_records_aspect_ref_in_user_dso()
    {
        var subjectId = UserSubjectId.New();
        _ = (await _profileSelfService.TryCreateAsync(subjectId, new AttributeValueCollection(AttributeSchemaFactory.Empty).Validate(), _ct)).ShouldNotBeNull();

        var user = await _userRepository.TryReadAsync(subjectId, _ct);

        _ = user.ShouldNotBeNull();
        user!.Value.User.Aspects.ShouldContain(a => a.AspectEntityTypeId == 1500u);
    }

    [Fact]
    public async Task deleting_user_also_deletes_user_dso()
    {
        var subjectId = UserSubjectId.New();
        _ = (await _profileSelfService.TryCreateAsync(subjectId, new AttributeValueCollection(AttributeSchemaFactory.Empty).Validate(), _ct)).ShouldNotBeNull();

        (await _userAdmin.TryRemoveAsync(subjectId, _ct)).ShouldBeTrue();

        var user = await _userRepository.TryReadAsync(subjectId, _ct);
        user.ShouldBeNull();
    }

    [Fact]
    public async Task assigning_group_creates_user_dso_if_not_exists()
    {
        var subjectId = UserSubjectId.New();
        var groupName = $"group-{Guid.NewGuid():N}";
        var groupResult = await _groupAdmin.CreateAsync(new CreateGroup { Name = groupName }, _ct);
        groupResult.IsSuccess.ShouldBeTrue();

        (await _membershipAdmin.AssignGroupAsync(subjectId, groupResult.Id!.Value, _ct)).IsSuccess.ShouldBeTrue();

        var user = await _userRepository.TryReadAsync(subjectId, _ct);

        _ = user.ShouldNotBeNull();
        user!.Value.User.SubjectId.ShouldBe(subjectId.Value);
    }

    [Fact]
    public async Task existing_v1_user_is_read_as_active()
    {
        var subjectId = UserSubjectId.New();
        var id = UuidV7.New();
        var factory = _serviceProvider.GetRequiredService<IPartitionedStorageFactory>();
        var storage = await factory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        var created = await storage.CreateAsync(
            id,
            new UserDso.V1(id.Value, subjectId.Value, []),
            [DataStorageKey.Create(UserSubjectIdDskV1.Create(subjectId))],
            [],
            Expiration.NoExpiration,
            [],
            _ct);
        created.ShouldBe(CreateResult.Success);

        (await _userAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(true);
        (await _userRepository.TryReadAsync(subjectId, _ct))!.Value.User.IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task v1_user_is_rewritten_as_v2_when_active_state_changes()
    {
        var subjectId = UserSubjectId.New();
        var id = UuidV7.New();
        var factory = _serviceProvider.GetRequiredService<IPartitionedStorageFactory>();
        var storage = await factory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        _ = await storage.CreateAsync(
            id,
            new UserDso.V1(id.Value, subjectId.Value, []),
            [DataStorageKey.Create(UserSubjectIdDskV1.Create(subjectId))],
            [],
            Expiration.NoExpiration,
            [],
            _ct);

        (await _userAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeTrue();

        var stored = await storage.TryReadAsync(UserDso.EntityType, DataStorageKey.Create(UserSubjectIdDskV1.Create(subjectId)), _ct);
        stored.Dso.ShouldBeOfType<UserDso.V2>().IsActive.ShouldBeFalse();
    }

    [Fact]
    public async Task profile_and_authenticator_writes_preserve_inactive_state()
    {
        var subjectId = UserSubjectId.New();
        _ = (await _profileSelfService.TryCreateAsync(subjectId, new AttributeValueCollection(AttributeSchemaFactory.Empty).Validate(), _ct)).ShouldNotBeNull();
        (await _userAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeTrue();

        // Profile update rewrites the user DSO
        _ = (await _profileSelfService.TryUpdateAsync(subjectId, new AttributeValueCollection(AttributeSchemaFactory.Empty).Validate(), _ct)).ShouldNotBeNull();
        (await _userAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(false);

        // Creating authenticators for an existing user rewrites the user DSO
        _ = (await _userAdmin.Authenticators.TryAddAsync(subjectId, [TestData.CreateOtpAddress()], [], _ct)).ShouldNotBeNull();
        (await _userAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(false);

        // Updating authenticators rewrites the user DSO again
        (await _userAdmin.Authenticators.TryAddOtpAddressesAsync(subjectId, [TestData.CreateOtpAddress()], _ct)).ShouldBeTrue();
        (await _userAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(false);
        var user = (await _userRepository.TryReadAsync(subjectId, _ct))!.Value.User;
        user.IsActive.ShouldBeFalse();
        user.Aspects.Count.ShouldBe(2);
    }

    [Fact]
    public async Task user_with_no_user_record_is_treated_as_inactive()
    {
        // Authenticators are kept, but the user DSO itself is gone (for example, deleted directly
        // in storage outside IUserAdmin.TryRemoveAsync, which would also remove the authenticators).
        var address = TestExternalAuthenticatorAddress();
        var subjectId = (await _externalAuthenticator.TryAuthenticateAsync(address, _ct)).ShouldBeOfType<ExternalAuthenticationResult.Success>().UserSubjectId;
        (await _userRepository.TryReadAsync(subjectId, _ct)).ShouldNotBeNull();

        var factory = _serviceProvider.GetRequiredService<IPartitionedStorageFactory>();
        var storage = await factory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        var batchResult = await storage.ExecuteBatchAsync([UserRepository.DeleteBatchOperation(subjectId)], [], _ct);
        batchResult.Success.ShouldBeTrue();
        (await _userRepository.TryReadAsync(subjectId, _ct)).ShouldBeNull();

        (await _userAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBeNull();
        var result = await _externalAuthenticator.TryAuthenticateAsync(address, _ct);
        _ = result.ShouldBeOfType<ExternalAuthenticationResult.Failure>();
    }
}
