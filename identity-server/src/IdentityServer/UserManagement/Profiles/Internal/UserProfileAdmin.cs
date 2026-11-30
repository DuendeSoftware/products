// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.IdentityServer.Internal;
using Duende.IdentityServer.Models;
using Duende.Storage.Internal.Operations;
using Duende.UserManagement.Internal;
using Duende.UserManagement.Internal.Licensing;
using Duende.UserManagement.Profiles.Internal.Storage;
using Microsoft.Extensions.Logging;

namespace Duende.UserManagement.Profiles.Internal;

#pragma warning disable CS1573 // Parameter 'parameter' has no matching param tag in the XML comment for 'parameter' (but other parameters do)
#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class UserProfileAdmin(UserProfileRepository repo, ISchemaStore schemaStore, ILogger<UserProfileAdmin> logger, UserManagementLicenseValidator licenseValidator) : IUserProfileAdmin
{
    public Task<IReadOnlyAttributeSchema> GetSchemaAsync(Ct ct) => schemaStore.GetAsync(SchemaId.UserProfile, ct);

    public async Task<SaveResult<UserSubjectId>> CreateAsync(UserSubjectId subjectId, AttributeValueCollection attributes, Ct ct)
    {
        if (!licenseValidator.ValidateProfiles())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Profiles feature.");
        }

        using var scope = logger.BeginSubjectScope(subjectId);

        var schema = await GetSchemaAsync(ct);

        if (!TryValidateAttributes(schema, attributes, out var validatedAttributes, out var validationError))
        {
            logger.UserProfileCreateFailed(LogLevel.Debug, subjectId);
            return SaveResult.Failure<UserSubjectId>(validationError!);
        }

        if (await repo.TryReadAsync(subjectId, ct) is not null)
        {
            logger.UserProfileCreateFailed(LogLevel.Debug, subjectId);
            return SaveResult.Failure<UserSubjectId>(StorageError.AlreadyExists("user profile", subjectId.Value));
        }

        var profile = new UserProfile(subjectId, schema, validatedAttributes!);
        var result = await repo.CreateAsync(profile, ct);

        if (result == CreateResult.Success)
        {
            licenseValidator.ValidateUserCount();
            logger.UserProfileCreated(LogLevel.Debug, subjectId);
            return SaveResult.Success(subjectId, (DataVersion)1);
        }

        logger.UserProfileCreateFailed(LogLevel.Debug, subjectId);

        if (result == CreateResult.KeyConflict)
        {
            // A concurrent create for the same subject can race past the pre-check above; re-read
            // before blaming a unique attribute so the loser reports already_exists, not duplicate_value.
            if (await repo.TryReadAsync(subjectId, ct) is not null)
            {
                return SaveResult.Failure<UserSubjectId>(StorageError.AlreadyExists("user profile", subjectId.Value));
            }

            return SaveResult.Failure<UserSubjectId>(await ResolveDuplicateValueErrorAsync(schema, attributes, subjectId, ct));
        }

        if (result == CreateResult.ConcurrencyConflict)
        {
            // A concurrent create for the same subject can also race on the shared user record
            // (e.g. its authenticator) rather than the profile itself. Re-read to tell apart the
            // loser of a race against another profile create (already_exists) from a genuine
            // concurrency conflict on the shared record (version_conflict).
            if (await repo.TryReadAsync(subjectId, ct) is not null)
            {
                return SaveResult.Failure<UserSubjectId>(StorageError.AlreadyExists("user profile", subjectId.Value));
            }

            return SaveResult.Failure<UserSubjectId>(StorageError.VersionConflict());
        }

        return result switch
        {
            CreateResult.AlreadyExists => SaveResult.Failure<UserSubjectId>(StorageError.AlreadyExists("user profile", subjectId.Value)),
            _ => throw new InvalidOperationException($"Unknown value {result}")
        };
    }

    public async Task<GetResult<Profiles.UserProfile>> GetAsync(UserSubjectId subjectId, Ct ct)
    {
        using var scope = logger.BeginSubjectScope(subjectId);
        if (await repo.TryReadAsync(subjectId, ct) is ({ } profile, var version, _))
        {
            logger.UserProfileFound(LogLevel.Debug, subjectId);
            return GetResult.Found(new Profiles.UserProfile(profile), (DataVersion)version);
        }

        logger.UserProfileNotFound(LogLevel.Debug, subjectId);
        return GetResult.NotFound<Profiles.UserProfile>();
    }

    public async Task<SaveResult<UserSubjectId>> UpdateAsync(UserSubjectId subjectId, AttributeValueCollection attributes, DataVersion expectedVersion, Ct ct)
    {
        if (!licenseValidator.ValidateProfiles())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Profiles feature.");
        }

        using var scope = logger.BeginSubjectScope(subjectId);

        var existing = await repo.TryReadAsync(subjectId, ct);
        if (existing is not ({ } existingProfile, _, _))
        {
            logger.UserProfileUpdateFailed(LogLevel.Debug, subjectId);
            return SaveResult.Failure<UserSubjectId>(StorageError.NotFound("user profile", subjectId.Value));
        }

        // Validate against the schema snapshot loaded alongside the profile being updated, not a
        // separately-fetched one: if an attribute becomes queryable between the two reads, the repo
        // would otherwise persist against the newer schema's key/search-field rules while validation
        // ran against the older one, turning what should be validation_failed into a storage exception.
        var schema = existingProfile.Schema;

        if (!TryValidateAttributes(schema, attributes, out var validatedAttributes, out var validationError))
        {
            logger.UserProfileUpdateFailed(LogLevel.Debug, subjectId);
            return SaveResult.Failure<UserSubjectId>(validationError!);
        }

        existingProfile.ReplaceAttributes(validatedAttributes!);

        var result = await repo.UpdateAsync(existingProfile, expectedVersion.Value, ct);

        if (result == UpdateResult.Success)
        {
            logger.UserProfileUpdated(LogLevel.Debug, subjectId);
            return SaveResult.Success(subjectId, (DataVersion)(expectedVersion.Value + 1));
        }

        logger.UserProfileUpdateFailed(LogLevel.Debug, subjectId);

        if (result == UpdateResult.KeyConflict)
        {
            return SaveResult.Failure<UserSubjectId>(await ResolveDuplicateValueErrorAsync(schema, attributes, subjectId, ct));
        }

        return result switch
        {
            UpdateResult.DoesNotExist => SaveResult.Failure<UserSubjectId>(StorageError.NotFound("user profile", subjectId.Value)),
            UpdateResult.UnexpectedVersion => SaveResult.Failure<UserSubjectId>(StorageError.VersionConflict()),
            _ => throw new InvalidOperationException($"Unknown value {result}")
        };
    }

    public async Task<GetResult<Profiles.UserProfile>> GetByAttributeAsync(AttributeCode code, object value, Ct ct)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(value);

        if (await repo.TryReadAsync(code, value, ct) is ({ } profile, var version, _))
        {
            logger.UserProfileFoundByAttribute(LogLevel.Debug, code.Value);
            return GetResult.Found(new Profiles.UserProfile(profile), (DataVersion)version);
        }

        logger.UserProfileNotFoundByAttribute(LogLevel.Debug, code.Value);
        return GetResult.NotFound<Profiles.UserProfile>();
    }

    public async Task<QueryResult<Profiles.UserProfile>> QueryAsync(QueryRequest<UserProfileFilter, UserProfileSortField> request, Ct ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var result = await StorageMapping.ExecuteQueryAsync(() => repo.QueryAsync(request.Filter, request.Sort, request.Range.ToStorage(), ct));
        return result.ConvertTo(entry => new Profiles.UserProfile(entry.UserProfile)).ToModel(request.Range);
    }

    public async Task<QueryResult<UserProfileAttributeProjection>> QueryAsync(
        QueryRequest<UserProfileFilter, UserProfileSortField> request, HashSet<AttributeCode> attributes, Ct ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(attributes);

        var result = await StorageMapping.ExecuteQueryAsync(() => repo.QueryAsync(request.Filter, request.Sort, request.Range.ToStorage(), ct));
        return result.ConvertTo(entry => ProjectAttributes(entry.UserProfile, entry.Timestamps, attributes)).ToModel(request.Range);
    }

    private static bool TryValidateAttributes(
        IReadOnlyAttributeSchema schema,
        AttributeValueCollection attributes,
        out ValidatedAttributeValueCollection? validated,
        out StorageError? error)
    {
        if (!attributes.TryValidateAgainst(schema, out var schemaErrors))
        {
            validated = null;
            error = StorageError.ValidationFailed(string.Join("; ", schemaErrors), "Attributes");
            return false;
        }

        if (UserProfileRepository.ValidateAttributes(schema, attributes) is { } attributeError)
        {
            validated = null;
            error = StorageError.ValidationFailed(attributeError, "Attributes");
            return false;
        }

        var concreteSchema = (AttributeSchema)schema;
        validated = new ValidatedAttributeValueCollection(attributes, concreteSchema.SchemaId, concreteSchema.Version);
        error = null;
        return true;
    }

    // Storage reports a key conflict without identifying which key collided. Resolve it ourselves
    // by checking each unique attribute present in the new values against the index; the one owned
    // by a different subject is the culprit. Supports profiles with multiple unique attributes.
    private async Task<StorageError> ResolveDuplicateValueErrorAsync(
        IReadOnlyAttributeSchema schema,
        AttributeValueCollection attributes,
        UserSubjectId subjectId,
        Ct ct)
    {
        foreach (var attribute in attributes)
        {
            if (!schema.AttributeDefinitions.TryGetValue(attribute.Code, out var definition) || !definition.IsUnique)
            {
                continue;
            }

            if (await repo.TryReadAsync(attribute.Code, attribute.UntypedValue, ct) is ({ } owner, _, _) &&
                owner.SubjectId != subjectId)
            {
                return StorageError.DuplicateValue(definition.Code.Value, attribute.UntypedValue.ToString() ?? string.Empty);
            }
        }

        // Fall back if we couldn't pin down the exact attribute: the conflict wasn't on a unique
        // attribute value owned by someone else, so it must be a concurrent write (e.g. the batch's
        // user-record write raced another operation before the profile's own version check ran).
        return StorageError.VersionConflict();
    }

    private static UserProfileAttributeProjection ProjectAttributes(UserProfile profile, EntityTimestamps timestamps, HashSet<AttributeCode> attributes)
    {
        var values = profile.Attributes
            .Where(kvp => attributes.Contains(kvp.Key) && profile.Schema.AttributeDefinitions.ContainsKey(kvp.Key))
            .Select(kvp => kvp.Value);
        var collection = new AttributeValueCollection(profile.Schema, values);
        return new UserProfileAttributeProjection(profile.SubjectId, collection, timestamps.Created, timestamps.LastUpdated);
    }
}
