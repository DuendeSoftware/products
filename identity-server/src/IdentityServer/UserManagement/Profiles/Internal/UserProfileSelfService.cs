// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.Storage.Internal.Operations;
using Duende.UserManagement.Internal;
using Duende.UserManagement.Internal.Licensing;
using Duende.UserManagement.Profiles.Internal.Storage;
using Microsoft.Extensions.Logging;

namespace Duende.UserManagement.Profiles.Internal;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class UserProfileSelfService(UserProfileRepository repo, ISchemaStore schemaStore, TimeProvider timeProvider, ILogger<UserProfileSelfService> logger, UserManagementLicenseValidator licenseValidator)
    : IUserProfileSelfService
{
    public Task<IReadOnlyAttributeSchema> GetSchemaAsync(Ct ct) => schemaStore.GetAsync(SchemaId.UserProfile, ct);

    public async Task<Profiles.UserProfile?> TryCreateAsync(UserSubjectId subjectId, ValidatedAttributeValueCollection attributes, Ct ct)
    {
        if (!licenseValidator.ValidateProfiles())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Profiles feature.");
        }

        var schema = await GetSchemaAsync(ct);
        if (UserProfileRepository.ValidateAttributes(schema, attributes) is { } validationError)
        {
            throw new ArgumentException(validationError, nameof(attributes));
        }

        var profile = new UserProfile(subjectId, schema, attributes);
        if (await repo.CreateAsync(profile, ct) is CreateResult.Success)
        {
            licenseValidator.ValidateUserCount();
            logger.UserProfileRegistered(LogLevel.Debug, subjectId);

            // Just created: Created and LastUpdated are both "now". Reading the record back just to
            // pick up the exact stored times would cost a second schema read as well as a second
            // storage read, so the write time from TimeProvider is used instead, the same way SCIM
            // group list items are filled in after a write.
            var now = timeProvider.GetUtcNow();
            return new Profiles.UserProfile(profile, now, now);
        }

        logger.UserProfileRegisterFailed(LogLevel.Debug, subjectId);
        return null;
    }

    public async Task<Profiles.UserProfile?> TryGetAsync(UserSubjectId subjectId, Ct ct)
    {
        using var scope = logger.BeginSubjectScope(subjectId);
        if (await repo.TryReadAsync(subjectId, ct) is ({ } profile, _, var timestamps))
        {
            logger.UserProfileFound(LogLevel.Debug, subjectId);
            return new Profiles.UserProfile(profile, timestamps);
        }

        logger.UserProfileNotFound(LogLevel.Debug, subjectId);
        return null;
    }

    public async Task<Profiles.UserProfile?> TryUpdateAsync(UserSubjectId subjectId, ValidatedAttributeValueCollection attributes, Ct ct)
    {
        if (!licenseValidator.ValidateProfiles())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Profiles feature.");
        }

        if (await repo.TryReadAsync(subjectId, ct) is not { } record)
        {
            logger.UserProfileNotFound(LogLevel.Debug, subjectId);
            return null;
        }

        if (UserProfileRepository.ValidateAttributes(record.UserProfile.Schema, attributes) is { } validationError)
        {
            throw new ArgumentException(validationError, nameof(attributes));
        }

        record.UserProfile.ReplaceAttributes(attributes);

        if (await repo.UpdateAsync(record.UserProfile, record.Version, ct) is UpdateResult.Success)
        {
            logger.UserProfileUpdated(LogLevel.Debug, subjectId);

            // Just saved: Created stays what it was, LastUpdated is "now". Avoids a second schema
            // read just to pick up the exact persisted time (see TryCreateAsync).
            return new Profiles.UserProfile(record.UserProfile, record.Timestamps.Created, timeProvider.GetUtcNow());
        }

        logger.UserProfileUpdateFailed(LogLevel.Debug, subjectId);
        return null;
    }
}
