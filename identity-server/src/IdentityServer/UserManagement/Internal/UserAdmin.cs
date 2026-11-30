// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.UserManagement.Authentication;
using Duende.UserManagement.Authentication.Internal.Storage;
using Duende.UserManagement.Internal.Licensing;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Membership;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Profiles.Internal.Storage;
using Microsoft.Extensions.Logging;

namespace Duende.UserManagement.Internal;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class UserAdmin(
    IPartitionedStorageFactory partitionedStorageFactory,
    UserRepository userRepository,
    ILogger<UserAdmin> logger,
    IUserProfileAdmin profileAdmin,
    IMembershipAdmin membershipAdmin,
    IUserAuthenticatorsAdmin authenticatorsAdmin,
    UserManagementLicenseValidator licenseValidator,
    UserAuthenticatorsRepository? authenticatorsRepo = null,
    UserProfileRepository? profileRepo = null) : IUserAdmin
{
    public async Task<bool> TryRemoveAsync(UserSubjectId subjectId, Ct ct)
    {
        if (!licenseValidator.ValidateAdministration())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Administration feature.");
        }
        using var scope = logger.BeginSubjectScope(subjectId);
        logger.UserDeleteStarting(LogLevel.Debug, subjectId);
        List<IStorageOperation> operations = [UserRepository.DeleteBatchOperation(subjectId)];

        if (authenticatorsRepo is not null)
        {
            operations.Add(UserAuthenticatorsRepository.DeleteBatchOperation(subjectId));
        }

        if (profileRepo is not null)
        {
            operations.Add(UserProfileRepository.DeleteBatchOperation(subjectId));
        }

        var result = await ExecuteBatchAsync(operations, ct);
        if (result)
        {
            licenseValidator.ValidateUserCount();
            logger.UserDeleteSucceeded(LogLevel.Information, subjectId);
        }
        else
        {
            logger.UserDeleteFailed(LogLevel.Warning, subjectId);
        }

        return result;
    }

    public async Task<bool?> TryGetIsActiveAsync(UserSubjectId subjectId, Ct ct)
    {
        var record = await userRepository.TryReadAsync(subjectId, ct);
        return record?.User.IsActive;
    }

    public async Task<bool> TrySetIsActiveAsync(UserSubjectId subjectId, bool isActive, Ct ct)
    {
        if (!licenseValidator.ValidateAdministration())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Administration feature.");
        }

        using var scope = logger.BeginSubjectScope(subjectId);

        var userRecord = await userRepository.TryReadAsync(subjectId, ct);
        if (userRecord is not { } existing)
        {
            return false;
        }

        var (user, userVersion) = existing;
        if (user.IsActive == isActive)
        {
            return true;
        }

        List<IStorageOperation> operations;

        if (profileRepo is not null && await profileRepo.TryReadAsync(subjectId, ct) is { } profileRecord)
        {
            var (profile, profileVersion, _) = profileRecord;
            profile.IsActive = isActive;
            var aspectRef = UserProfileRepository.GetAspectRef(profile, profileVersion + 1);
            var updatedUser = UserRepository.AddOrUpdateAspectRef(user with { IsActive = isActive }, aspectRef);
            operations =
            [
                UserRepository.UpdateBatchOperation(updatedUser, userVersion),
                UserProfileRepository.UpdateAspectOnlyBatchOperation(profile, profileVersion)
            ];
        }
        else
        {
            operations = [UserRepository.UpdateBatchOperation(user with { IsActive = isActive }, userVersion)];
        }

        var result = await ExecuteBatchAsync(operations, ct);
        if (result)
        {
            logger.UserActiveStateChanged(LogLevel.Information, subjectId, isActive);
        }

        return result;
    }

    public IMembershipAdmin Membership => membershipAdmin;

    public IUserProfileAdmin Profiles => profileAdmin;

    public IUserAuthenticatorsAdmin Authenticators => authenticatorsAdmin;

    private async Task<bool> ExecuteBatchAsync(List<IStorageOperation> operations, Ct ct)
    {
        if (operations.Count == 0)
        {
            return false;
        }

        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var result = await partitionedStorage.ExecuteBatchAsync(operations, [], ct);
        return result.Success;
    }
}
