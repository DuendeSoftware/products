// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Platform.UserManagement.Fixtures;
using Duende.IdentityServer.DataExtensions;
using Duende.UserManagement;
using Duende.UserManagement.Authentication;
using Duende.UserManagement.Membership;
using Duende.UserManagement.Profiles;
using Microsoft.Extensions.DependencyInjection;

using Duende.IdentityServer.Models;

namespace Duende.Platform.UserManagement;

public sealed class UserAdministration : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private IUserAuthenticatorsAdmin _authenticatorsAdmin = null!;
    private IGroupAdmin _groupAdmin = null!;
    private IMembershipAdmin _membershipAdmin = null!;
    private IUserAdmin _userAdmin = null!;
    private IUserProfileAdmin _profileAdmin = null!;
    private ServiceProvider _serviceProvider = null!;

    public async ValueTask InitializeAsync()
    {
        _serviceProvider = await UsersServiceProviderFactory.CreateAsync();
        _authenticatorsAdmin = _serviceProvider.GetRequiredService<IUserAuthenticatorsAdmin>();
        _groupAdmin = _serviceProvider.GetRequiredService<IGroupAdmin>();
        _membershipAdmin = _serviceProvider.GetRequiredService<IMembershipAdmin>();
        _profileAdmin = _serviceProvider.GetRequiredService<IUserProfileAdmin>();
        _userAdmin = _serviceProvider.GetRequiredService<IUserAdmin>();
    }

    public ValueTask DisposeAsync() => _serviceProvider.DisposeAsync();

    [Fact]
    public async Task Can_remove_user()
    {
        var user = (await _authenticatorsAdmin.TryAddAsync(UserSubjectId.New(), [TestData.CreateOtpAddress()], [], _ct)).ShouldNotBeNull();
        var groupId = (await _groupAdmin.CreateAsync(new CreateGroup { Name = "group1" }, _ct)).ShouldNotBeNull().Id.ShouldNotBeNull();
        (await _membershipAdmin.AssignGroupAsync(user.SubjectId, groupId, _ct)).IsSuccess.ShouldBeTrue();
        (await _profileAdmin.CreateAsync(user.SubjectId, new AttributeValueCollection(), _ct)).IsSuccess.ShouldBeTrue();

        var removed = await _userAdmin.TryRemoveAsync(user.SubjectId, _ct);

        removed.ShouldBeTrue();
        (await _authenticatorsAdmin.TryGetAsync(user.SubjectId, _ct)).ShouldBeNull();
        (await _membershipAdmin.GetMembersInGroupAsync(groupId, DataRange.FromPage(1), _ct)).Results.ShouldNotContain(item => item.SubjectId == user.SubjectId);
        (await _profileAdmin.GetAsync(user.SubjectId, _ct)).Found.ShouldBeFalse();
    }

    [Fact]
    public async Task Can_remove_user_idempotently()
    {
        var subjectId = (await _authenticatorsAdmin.TryAddAsync(UserSubjectId.New(), [TestData.CreateOtpAddress()], [], _ct)).ShouldNotBeNull().SubjectId;
        (await _profileAdmin.CreateAsync(subjectId, new AttributeValueCollection(), _ct)).IsSuccess.ShouldBeTrue();
        (await _userAdmin.TryRemoveAsync(subjectId, _ct)).ShouldBeTrue();

        var removed = await _userAdmin.TryRemoveAsync(subjectId, _ct);

        removed.ShouldBeTrue();
    }

    [Fact]
    public async Task New_user_is_active_by_default_and_can_be_deactivated_and_reactivated()
    {
        var subjectId = (await _authenticatorsAdmin.TryAddAsync(UserSubjectId.New(), [TestData.CreateOtpAddress()], [], _ct)).ShouldNotBeNull().SubjectId;

        (await _userAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(true);

        (await _userAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeTrue();
        (await _userAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(false);

        (await _userAdmin.TrySetIsActiveAsync(subjectId, true, _ct)).ShouldBeTrue();
        (await _userAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(true);
    }

    [Fact]
    public async Task Get_and_set_active_state_of_a_missing_user_report_not_found()
    {
        var subjectId = UserSubjectId.New();

        (await _userAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBeNull();
        (await _userAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Setting_the_active_state_returns_false_without_retrying_when_the_user_changes_concurrently()
    {
        var subjectId = (await _authenticatorsAdmin.TryAddAsync(UserSubjectId.New(), [TestData.CreateOtpAddress()], [], _ct)).ShouldNotBeNull().SubjectId;
        var selfService = _serviceProvider.GetRequiredService<IUserAuthenticatorsSelfService>();

        // A concurrent write to the same user lands between TrySetIsActiveAsync's read and its
        // write, so the write's optimistic-concurrency check fails and it returns false
        // immediately, without retrying the read-then-write.
        using var hook = new Scim.StorageBatchHook(async batch =>
        {
            if (batch == 1)
            {
                _ = (await selfService.TryCreateRecoveryCodesAsync(subjectId, _ct)).ShouldNotBeNull();
            }
        });

        (await _userAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeFalse();

        (await _userAdmin.TryGetIsActiveAsync(subjectId, _ct)).ShouldBe(true);
    }
}
