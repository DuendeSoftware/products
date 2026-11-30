// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Internal;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Filtering;
using Duende.Storage.Internal.Filtering.Expressions;
using Duende.Storage.Internal.Operations;
using Duende.UserManagement.Authentication;
using Duende.UserManagement.Authentication.Internal;
using Duende.UserManagement.Authentication.Internal.Storage;
using Duende.UserManagement.Authentication.Passwords;
using Duende.UserManagement.Authentication.Passwords.Internal;
using Duende.UserManagement.Internal;
using Duende.UserManagement.Internal.Licensing;
using Duende.UserManagement.Internal.Modules;
using Duende.UserManagement.Internal.Services;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Profiles.Internal.Storage;
using Duende.UserManagement.Scim.Internal.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UserAuthenticators = Duende.UserManagement.Authentication.Internal.UserAuthenticators;
using UserProfile = Duende.UserManagement.Profiles.Internal.UserProfile;

namespace Duende.UserManagement.Scim.Internal.Endpoints.Users;

internal sealed class ScimUserCommandProcessor(
    UserProfileRepository profileRepo,
    ISchemaStore schemaStore,
    IServerUrls serverUrls,
    IOptions<ScimEndpointOptions> scimOptions,
    IEnumerable<IDuendePlatformFeature> features,
    IServiceProvider serviceProvider,
    IUserAdmin userAdmin,
    ILogger<ScimUserCommandProcessor> logger,
    TimeProvider timeProvider,
    UserManagementLicenseValidator licenseValidator,
    IPartitionedStorageFactory partitionedStorageFactory,
    UserRepository userRepository,
    UserAuthenticatorsRepository? authenticatorsRepo = null,
    ValidatedPlainTextPasswordFactory? passwordFactory = null,
    PasswordHashAlgorithms? passwordHashAlgorithms = null)
{
    private readonly IPartitionedStorageFactory _partitionedStorageFactory = partitionedStorageFactory;
    private readonly UserRepository _userRepository = userRepository;

    private bool IsAuthenticationEnabled => features.OfType<UserAuthenticationFeature>().Any();

    internal async Task<ScimOperationResult> CreateAsync(ScimUserRequest? body, Ct ct)
    {
        if (body is null)
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidSyntax, "Request body is required.");
        }

        if (body.Schemas is not null &&
            !body.Schemas.Contains(ScimConstants.UserSchemaUrn, StringComparer.OrdinalIgnoreCase))
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidSyntax,
                $"Schemas must include '{ScimConstants.UserSchemaUrn}'.");
        }

        if (string.IsNullOrWhiteSpace(body.UserName))
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, "userName is required.");
        }

        if (body.Password is not null && !IsAuthenticationEnabled)
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                "password is not supported when user authentication is not enabled.");
        }

        var createResult = await TryCreateUserAsync(body, ct);
        if (!createResult.Success)
        {
            return createResult.Error;
        }

        var version = 1;
        var resource = ScimUserMapper.MapToResource(createResult.Value, version, serverUrls.BaseUrl, scimOptions.Value.Route);
        var newUserId = createResult.Value.SubjectId.ToString();
        logger.ScimCreateUserSucceeded(LogLevel.Information, newUserId);
        return ScimOperationResult.Created(
            resource,
            resource.Meta.Location,
            ((ScimETag)version).ToHeaderValue(),
            newUserId);
    }

    /// <summary>
    /// SCIM PUT — full replacement of a user resource. Orchestrates three phases:
    /// validate the request, build the batch of store operations, and execute them atomically.
    /// </summary>
    internal async Task<ScimOperationResult> ReplaceAsync(string id, ScimUserRequest? body, string? ifMatch, Ct ct)
    {
        // 1. Validate: parse id, check body, verify user exists, check ETag, map SCIM → attributes
        var validated = await ValidateReplaceAsync(id, body, ifMatch, ct);
        if (validated.Error is not null)
        {
            return validated.Error;
        }

        // 2. Build: create store operations for profile, password (if provided), and UserDso
        var built = await BuildReplaceOperationsAsync(validated, ct);
        if (built.Error is not null)
        {
            return built.Error;
        }

        // 3. Execute: run all operations as a single atomic batch
        return await ExecuteReplaceBatchAsync(id, built.Operations, built.UpdatedProfile, built.NewUserDsoVersion, body!.UserName, body.ExternalId, ct);
    }

    /// <summary>
    /// Phase 1: Validates all preconditions for a SCIM PUT request.
    /// <list type="bullet">
    ///   <item>Parses the user id (must be a valid GUID)</item>
    ///   <item>Checks the request body is present and has a userName</item>
    ///   <item>Loads existing profile and UserDso to confirm the user exists</item>
    ///   <item>Enforces the If-Match ETag precondition</item>
    ///   <item>Maps the SCIM request body to internal attribute values</item>
    /// </list>
    /// </summary>
    private async Task<ReplaceValidationResult> ValidateReplaceAsync(
        string id, ScimUserRequest? body, string? ifMatch, Ct ct)
    {
        if (!Guid.TryParse(id, out var guid))
        {
            return ReplaceValidationResult.Fail(ScimOperationResult.Error(404, "User not found."));
        }

        if (body is null)
        {
            return ReplaceValidationResult.Fail(
                ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidSyntax, "Request body is required."));
        }

        var subjectId = UserSubjectId.Create(guid.ToString());
        var profileExistingResult = await profileRepo.TryReadAsync(subjectId, ct);
        var userExistingResult = await _userRepository.TryReadAsync(subjectId, ct);

        if (profileExistingResult is null && userExistingResult is null)
        {
            logger.ScimReplaceUserNotFound(LogLevel.Information, id);
            return ReplaceValidationResult.Fail(ScimOperationResult.Error(404, "User not found."));
        }

        var userDsoVersion = userExistingResult?.Version;
        var preconditionError = ScimEndpointHelpers.CheckIfMatchResult(ifMatch, userDsoVersion);
        if (preconditionError is not null)
        {
            logger.ScimReplaceUserPreconditionFailed(LogLevel.Information, id);
            return ReplaceValidationResult.Fail(preconditionError);
        }

        var schema = profileExistingResult?.UserProfile.Schema ?? await schemaStore.GetAsync(SchemaId.UserProfile, ct);

        if (string.IsNullOrWhiteSpace(body.UserName))
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.ScimReplaceUserValidationFailed(LogLevel.Information, id, FormatUserIdentifier(body.UserName, body.ExternalId), "userName is required.");
            }

            return ReplaceValidationResult.Fail(
                ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, "userName is required."));
        }

        var mapping = ScimRequestMapper.Map(body, schema, logger);
        if (!mapping.IsSuccess)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.ScimReplaceUserValidationFailed(LogLevel.Information, id, FormatUserIdentifier(body.UserName, body.ExternalId), mapping.ErrorDetail ?? string.Empty);
            }

            return ReplaceValidationResult.Fail(
                ScimOperationResult.Error(400, mapping.ErrorScimType, mapping.ErrorDetail));
        }

        if (mapping.Password is not null && !IsAuthenticationEnabled)
        {
            return ReplaceValidationResult.Fail(
                ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                    "password is not supported when user authentication is not enabled."));
        }

        if (UserProfileRepository.ValidateAttributes(schema, mapping.Attributes!) is { } attributeError)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.ScimReplaceUserValidationFailed(LogLevel.Information, id, FormatUserIdentifier(body.UserName, body.ExternalId), attributeError);
            }

            return ReplaceValidationResult.Fail(
                ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, attributeError));
        }

        return new ReplaceValidationResult(subjectId, schema, mapping, profileExistingResult, userExistingResult);
    }

    /// <summary>
    /// Phase 2: Builds the ordered list of store operations needed to persist the replacement.
    /// <list type="bullet">
    ///   <item>Creates or updates the profile aspect with the new attribute values</item>
    ///   <item>If a password was provided, creates or updates the authenticators aspect</item>
    ///   <item>Creates or updates the root UserDso with references to all modified aspects</item>
    /// </list>
    /// Operations are ordered: UserDso first, then authenticators, then profile aspect last.
    /// </summary>
    private async Task<ReplaceBuildResult> BuildReplaceOperationsAsync(
        ReplaceValidationResult validated, Ct ct)
    {
        // Resolve profile aspect: update existing or create new
        IStorageOperation profileAspectOp;
        int newProfileVersion;
        UserProfile updatedProfile;

        // PUT replaces the whole user, so an omitted "active" falls back to active-by-default,
        // same as create.
        var isActive = validated.Mapping!.IsActive ?? true;

        if (validated.ProfileExistingResult is not null)
        {
            var (existingProfile, existingVersion, _) = validated.ProfileExistingResult.Value;
            existingProfile.ReplaceAttributes(validated.Mapping!.Attributes!);
            existingProfile.IsActive = isActive;
            profileAspectOp = UserProfileRepository.UpdateAspectOnlyBatchOperation(existingProfile, existingVersion);
            newProfileVersion = existingVersion + 1;
            updatedProfile = existingProfile;
        }
        else
        {
            var newProfile = new UserProfile(validated.SubjectId!, validated.Schema!, validated.Mapping!.Attributes!) { IsActive = isActive };
            var (createOp, _) = UserProfileRepository.CreateAspectBatchOperation(newProfile);
            profileAspectOp = createOp;
            newProfileVersion = 1;
            updatedProfile = newProfile;
        }

        // Collect aspect references that will be written into the root UserDso.
        // Each aspect (profile, authenticators) tracks its own version independently.
        var profileAspectRef = UserProfileRepository.GetAspectRef(updatedProfile, newProfileVersion);
        List<UserDso.AspectRef> aspectReferences = [profileAspectRef];
        List<IStorageOperation> operations = [];

        // Optionally handle password: validate, hash, and create/update the authenticators aspect
        if (IsAuthenticationEnabled && validated.Mapping!.Password != null)
        {
            if (authenticatorsRepo is null)
            {
                throw new InvalidOperationException("Authenticators repo is not available but authentication is enabled.");
            }

            var authExistingResult = await authenticatorsRepo.TryReadAsync(validated.SubjectId!, ct);
            if (authExistingResult is not null)
            {
                var (existingAuth, authVersion) = authExistingResult.Value;
                var (pwError, updatedAuth) = await TryApplyPasswordAsync(validated.SubjectId!, validated.Mapping!.Password, existingAuth, ct);
                if (pwError is not null)
                {
                    return ReplaceBuildResult.Fail(pwError);
                }

                operations.Add(authenticatorsRepo.UpdateAspectOnlyBatchOperation(updatedAuth, authVersion));
                aspectReferences.Add(UserAuthenticatorsRepository.GetAspectRef(updatedAuth, authVersion + 1));
            }
            else
            {
                var newAuth = new UserAuthenticators(validated.SubjectId!, [], []);
                var (pwError, updatedAuth) = await TryApplyPasswordAsync(validated.SubjectId!, validated.Mapping!.Password, newAuth, ct);
                if (pwError is not null)
                {
                    return ReplaceBuildResult.Fail(pwError);
                }

                operations.Add(authenticatorsRepo.CreateAspectBatchOperation(updatedAuth));
                aspectReferences.Add(UserAuthenticatorsRepository.GetAspectRef(updatedAuth));
            }
        }

        // Build the root UserDso operation — it holds references to all aspect versions.
        // This ensures the UserDso always points to the correct version of each aspect.
        IStorageOperation userOp;
        int newUserDsoVersion;
        if (validated.UserExistingResult is not null)
        {
            var (existingUserDso, userVersion) = validated.UserExistingResult.Value;
            var updatedUserDso = existingUserDso with { IsActive = isActive };
            foreach (var aspectRef in aspectReferences)
            {
                updatedUserDso = UserRepository.AddOrUpdateAspectRef(updatedUserDso, aspectRef);
            }

            userOp = UserRepository.UpdateBatchOperation(updatedUserDso, userVersion);
            newUserDsoVersion = userVersion + 1;
        }
        else
        {
            userOp = UserRepository.CreateBatchOperation(validated.SubjectId!, aspectReferences, isActive);
            newUserDsoVersion = 1;
        }

        var orderedOperations = new List<IStorageOperation> { userOp };
        orderedOperations.AddRange(operations);
        orderedOperations.Add(profileAspectOp);

        return new ReplaceBuildResult(orderedOperations, updatedProfile, newUserDsoVersion);
    }

    /// <summary>
    /// Phase 3: Executes all store operations as a single atomic batch and returns
    /// the SCIM response. The UserDso version is deterministic (previous + 1), so no
    /// re-read is needed after the batch succeeds.
    /// </summary>
    private async Task<ScimOperationResult> ExecuteReplaceBatchAsync(
        string id,
        List<IStorageOperation> operations,
        UserProfile updatedProfile,
        int newUserDsoVersion,
        string? userName,
        string? externalId,
        Ct ct)
    {
        var batchResult = await (await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct)).ExecuteBatchAsync(operations, [], ct);
        if (!batchResult.Success)
        {
            var mapError = MapBatchError(batchResult);
            if (mapError.StatusCode == 409)
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.ScimReplaceUserConflict(LogLevel.Information, id, FormatUserIdentifier(userName, externalId), mapError.Detail ?? string.Empty);
                }

                return mapError;
            }

            logger.ScimUpdateUserRepositoryFailed(LogLevel.Warning, id);
            return mapError;
        }

        var resource = ScimUserMapper.MapToResource(updatedProfile, newUserDsoVersion, serverUrls.BaseUrl, scimOptions.Value.Route);
        logger.ScimReplaceUserSucceeded(LogLevel.Information, id);
        return ScimOperationResult.Ok(resource, ((ScimETag)newUserDsoVersion).ToHeaderValue(), id);
    }

    private sealed record ReplaceValidationResult(
        UserSubjectId? SubjectId = default,
        IReadOnlyAttributeSchema? Schema = null,
        ScimRequestMapper.MappingResult? Mapping = null,
        (UserProfile UserProfile, int Version, EntityTimestamps Timestamps)? ProfileExistingResult = null,
        (UserDso.V2 User, int Version)? UserExistingResult = null)
    {
        internal ScimOperationResult? Error { get; private init; }

        internal static ReplaceValidationResult Fail(ScimOperationResult error) =>
            new() { Error = error };
    }

    private sealed record ReplaceBuildResult(
        List<IStorageOperation> Operations,
        UserProfile UpdatedProfile,
        int NewUserDsoVersion)
    {
        internal ScimOperationResult? Error { get; private init; }

        internal static ReplaceBuildResult Fail(ScimOperationResult error) =>
            new([], null!, 0) { Error = error };
    }

    internal async Task<ScimOperationResult> DeleteAsync(string id, string? ifMatch, Ct ct)
    {
        if (!Guid.TryParse(id, out var guid))
        {
            return ScimOperationResult.Error(404, "User not found.");
        }

        var subjectId = UserSubjectId.Create(guid.ToString());
        var profileResult = await profileRepo.TryReadAsync(subjectId, ct);
        var userResult = await _userRepository.TryReadAsync(subjectId, ct);

        if (profileResult is null && userResult is null)
        {
            logger.ScimDeleteUserNotFound(LogLevel.Information, id);
            return ScimOperationResult.Error(404, "User not found.");
        }

        var userDsoVersion = userResult?.Version;
        var preconditionError = ScimEndpointHelpers.CheckIfMatchResult(ifMatch, userDsoVersion);
        if (preconditionError is not null)
        {
            logger.ScimDeleteUserPreconditionFailed(LogLevel.Information, id);
            return preconditionError;
        }

        _ = await userAdmin.TryRemoveAsync(subjectId, ct);

        logger.ScimDeleteUserSucceeded(LogLevel.Information, id);
        return ScimOperationResult.NoContent();
    }

    internal async Task<ScimOperationResult> PatchAsync(string id, ScimPatchRequest? body, string? ifMatch, Ct ct)
    {
        var result = await PatchCoreAsync(id, body, ifMatch, ct);
        if (result.StatusCode == 400)
        {
            logger.ScimPatchUserValidationFailed(LogLevel.Information, id, result.Detail ?? string.Empty);
        }

        return result;
    }

    private async Task<ScimOperationResult> PatchCoreAsync(string id, ScimPatchRequest? body, string? ifMatch, Ct ct)
    {
        if (!Guid.TryParse(id, out var guid))
        {
            return ScimOperationResult.Error(404, "User not found.");
        }

        if (body is null)
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidSyntax, "Request body is required.");
        }

        if (body.Operations is not { Count: > 0 })
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, "At least one operation is required.");
        }

        if (body.Schemas is not null &&
            !body.Schemas.Contains(ScimConstants.PatchOpSchemaUrn, StringComparer.OrdinalIgnoreCase))
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidSyntax,
                $"Schemas must include '{ScimConstants.PatchOpSchemaUrn}'.");
        }

        var subjectId = UserSubjectId.Create(guid.ToString());
        var profileExistingResult = await profileRepo.TryReadAsync(subjectId, ct);
        if (profileExistingResult is null)
        {
            logger.ScimPatchUserNotFound(LogLevel.Information, id);
            return ScimOperationResult.Error(404, "User not found.");
        }

        // Read UserDso once for the batch and for the If-Match precondition check
        var userExistingResult = await _userRepository.TryReadAsync(subjectId, ct);

        var userDsoCurrentVersion = userExistingResult?.Version;
        var preconditionError = ScimEndpointHelpers.CheckIfMatchResult(ifMatch, userDsoCurrentVersion);
        if (preconditionError is not null)
        {
            logger.ScimPatchUserPreconditionFailed(LogLevel.Information, id);
            return preconditionError;
        }

        var profile = profileExistingResult.Value.UserProfile;
        var schema = profile.Schema;

        // Read authenticators if authentication is enabled
        UserAuthenticators? authenticators = null;
        var authCurrentVersion = -1;
        var authExists = false;
        if (IsAuthenticationEnabled)
        {
            var authRepo = serviceProvider.GetRequiredService<UserAuthenticatorsRepository>();
            var authExistingResult = await authRepo.TryReadAsync(subjectId, ct);
            if (authExistingResult is not null)
            {
                (authenticators, authCurrentVersion) = authExistingResult.Value;
                authExists = true;
            }
        }

        // Dispatch patch operations — intercept password-targeted ops
        var attributes = new AttributeValueCollection(schema);
        foreach (var attr in profile.Attributes.Values)
        {
            if (schema.AttributeDefinitions.ContainsKey(attr.Code))
            {
                attributes.Set(attr);
            }
        }

        string? passwordToSet = null;
        var removePassword = false;
        // The starting active state must come from the user record (UserDso), not from the
        // profile's copy of it: the profile copy can lag behind a concurrent active-state change.
        // No user record is an inactive state, consistent with "no user record = inactive"
        // elsewhere, so a patch never accidentally activates a user that doesn't exist as a
        // user record yet.
        var activeToSet = userExistingResult?.User.IsActive ?? false;

        foreach (var rawOp in body.Operations)
        {
            if (ScimAttributePath.NameWithWhitespaceError(rawOp) is { } nameError)
            {
                return nameError;
            }

            // Accept RFC 7644 §3.10 full-schema-URN paths (e.g. "urn:ietf:params:scim:schemas:core:2.0:User:userName")
            // by normalizing to the short attribute name once, up front, so every check below (active, password,
            // read-only, mutability, valuePath, logging) only ever sees the short form. A path with another
            // schema's URN, such as the Group schema, is left unchanged and falls through to the usual
            // "unknown attribute" handling.
            var op = rawOp.Path is null
                ? rawOp
                : rawOp with { Path = ScimAttributeName.RemoveSchemaUrn(rawOp.Path, ScimConstants.UserSchemaUrn) };

            // Intercept active-targeted ops: not a profile attribute, it lives on the user record.
            if (op.Path is not null &&
                op.Path.Equals("active", StringComparison.OrdinalIgnoreCase))
            {
#pragma warning disable CA1308
                var activeOpLower = op.Op?.ToLowerInvariant();
#pragma warning restore CA1308
                if (activeOpLower is ScimConstants.PatchOps.Add or ScimConstants.PatchOps.Replace)
                {
                    var valueError = RequireValue(op);
                    if (!valueError.Success)
                    {
                        return valueError.Error!;
                    }

                    if (op.Value.ValueKind is JsonValueKind.Null)
                    {
                        // Deviation from RFC 7643 §2.5 / RFC 7644 §3.5.2.2: those RFCs say "null"
                        // makes a single-valued attribute unassigned, but User Management's "active"
                        // is a native, always-present property (a user is active unless marked
                        // inactive), so it has no unassigned state. See the "active" section in
                        // docs/technical/user-management.md for the full rationale.
                        activeToSet = true;
                    }
                    else if (op.Value is { } activeElem && ScimRequestMapper.TryParseLenientBoolean(activeElem, out var activeValue))
                    {
                        activeToSet = activeValue;
                    }
                    else
                    {
                        return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, "active must be a boolean value");
                    }
                }
                else if (activeOpLower == ScimConstants.PatchOps.Remove)
                {
                    // Deviation from RFC 7644 §3.5.2.2 (remove makes the attribute unassigned):
                    // a remove instead makes the user active, since User Management has no
                    // unassigned state for "active" — see docs/technical/user-management.md.
                    activeToSet = true;
                }
                else
                {
                    return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                        $"Unsupported operation '{op.Op}' for active attribute.");
                }

                logger.ScimPatchUserOperationProcessed(LogLevel.Trace, id, op.Op, op.Path);
                continue;
            }

            // Intercept password-targeted ops
            if (op.Path is not null &&
                op.Path.Equals(ScimConstants.Attributes.Password, StringComparison.OrdinalIgnoreCase))
            {
#pragma warning disable CA1308
                var opLower = op.Op?.ToLowerInvariant();
#pragma warning restore CA1308
                if (opLower is ScimConstants.PatchOps.Add or ScimConstants.PatchOps.Replace)
                {
                    if (op.Value is { ValueKind: JsonValueKind.String } valElem)
                    {
                        passwordToSet = valElem.GetString();
                        removePassword = false;
                    }
                    else if (op.Value.ValueKind == JsonValueKind.Null)
                    {
                        removePassword = true;
                        passwordToSet = null;
                    }
                    else
                    {
                        return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, "password must be a string value");
                    }
                }
                else if (opLower == ScimConstants.PatchOps.Remove)
                {
                    removePassword = true;
                    passwordToSet = null;
                }
                else
                {
                    return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                        $"Unsupported operation '{op.Op}' for password attribute.");
                }

                // Skip profile attribute processing for password ops
                logger.ScimPatchUserOperationProcessed(LogLevel.Trace, id, op.Op, op.Path);
                continue;
            }

            // Intercept no-path ops whose value object contains "active" and/or "password"
            if (op.Path is null && op.Value is { ValueKind: JsonValueKind.Object } valueObj)
            {
#pragma warning disable CA1308
                var noPathOpLower = op.Op?.ToLowerInvariant();
#pragma warning restore CA1308
                var hasActive = false;
                var hasPassword = false;
                bool? extractedActive = null;
                string? extractedPassword = null;
                var clearPassword = false;

                foreach (var prop in valueObj.EnumerateObject())
                {
                    // The short and full schema names are the same attribute, so the later key wins,
                    // as it does for every other attribute in the value object.
                    var propName = ScimAttributeName.RemoveSchemaUrn(prop.Name, ScimConstants.UserSchemaUrn);
                    if (propName.Equals("active", StringComparison.OrdinalIgnoreCase))
                    {
                        hasActive = true;
                        if (prop.Value.ValueKind == JsonValueKind.Null)
                        {
                            // Deviation from RFC 7643 §2.5: see the null-handling comment above
                            // and docs/technical/user-management.md for the rationale.
                            extractedActive = true;
                        }
                        else if (ScimRequestMapper.TryParseLenientBoolean(prop.Value, out var parsedActive))
                        {
                            extractedActive = parsedActive;
                        }
                        else
                        {
                            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, "active must be a boolean value");
                        }
                    }
                    else if (propName.Equals(ScimConstants.Attributes.Password, StringComparison.OrdinalIgnoreCase))
                    {
                        // The short and full schema names are the same attribute, so the later key wins,
                        // as it does for every other attribute in the value object.
                        hasPassword = true;
                        if (prop.Value.ValueKind == JsonValueKind.String)
                        {
                            extractedPassword = prop.Value.GetString();
                            clearPassword = false;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.Null)
                        {
                            extractedPassword = null;
                            clearPassword = true;
                        }
                        else
                        {
                            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, "password must be a string value");
                        }
                    }
                }

                if (hasActive || hasPassword)
                {
                    if (noPathOpLower is not (ScimConstants.PatchOps.Add or ScimConstants.PatchOps.Replace))
                    {
                        return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                            $"Unsupported operation '{op.Op}' for {(hasActive ? "active" : "password")} attribute without a path.");
                    }

                    if (hasActive)
                    {
                        activeToSet = extractedActive!.Value;
                    }

                    if (hasPassword)
                    {
                        passwordToSet = extractedPassword;
                        removePassword = clearPassword;
                    }

                    // Apply any remaining properties (neither "active" nor "password") with the same
                    // semantics as a path-less operation that doesn't target "active"/"password":
                    // build a synthetic operation carrying only those properties and send it through
                    // the normal add/replace code path, so e.g. "add" still merges an existing
                    // complex multi-valued attribute instead of replacing it.
                    var filteredProps = valueObj.EnumerateObject()
                        .Where(p =>
                        {
                            var name = ScimAttributeName.RemoveSchemaUrn(p.Name, ScimConstants.UserSchemaUrn);
                            return !name.Equals("active", StringComparison.OrdinalIgnoreCase) &&
                                   !name.Equals(ScimConstants.Attributes.Password, StringComparison.OrdinalIgnoreCase);
                        })
                        .ToList();

                    if (filteredProps.Count > 0)
                    {
                        // "add" merges an existing complex (including multi-valued) attribute instead of
                        // replacing it, matching the single-path "add" semantics in ApplyAdd.
                        var isAdd = noPathOpLower == ScimConstants.PatchOps.Add;
                        foreach (var prop in filteredProps)
                        {
                            var propAttrName = ScimAttributeName.RemoveSchemaUrn(prop.Name, ScimConstants.UserSchemaUrn);
                            var attrResult = isAdd
                                ? ApplyAddAttributeValueOrClear(propAttrName, prop.Value, attributes, schema)
                                : ApplyAttributeValueOrClear(propAttrName, prop.Value, attributes, schema);
                            if (!attrResult.Success)
                            {
                                return attrResult.Error!;
                            }
                        }
                    }

                    if (logger.IsEnabled(LogLevel.Trace))
                    {
                        logger.ScimPatchUserOperationProcessed(LogLevel.Trace, id, op.Op, DescribePatchTarget(op));
                    }

                    continue;
                }
            }

            var applyResult = ApplyOperation(op, attributes, schema);
            if (!applyResult.Success)
            {
                return applyResult.Error!;
            }

            if (logger.IsEnabled(LogLevel.Trace))
            {
                logger.ScimPatchUserOperationProcessed(LogLevel.Trace, id, op.Op, DescribePatchTarget(op));
            }
        }

        // Validate password change requires authentication enabled
        if ((passwordToSet is not null || removePassword) && !IsAuthenticationEnabled)
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                "password is not supported when user authentication is not enabled.");
        }

        var validatedAttributes = attributes.Validate();

        if (UserProfileRepository.ValidateAttributes(schema, validatedAttributes) is { } attributeError)
        {
            logger.ScimPatchUserValidationFailed(LogLevel.Information, id, attributeError);
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, attributeError);
        }

        profile.ReplaceAttributes(validatedAttributes);
        profile.IsActive = activeToSet;

        // Build profile aspect operation
        var profileCurrentVersion = profileExistingResult.Value.Version;
        var profileAspectOp = UserProfileRepository.UpdateAspectOnlyBatchOperation(profile, profileCurrentVersion);
        var newProfileVersion = profileCurrentVersion + 1;
        var profileAspectRef = UserProfileRepository.GetAspectRef(profile, newProfileVersion);

        // Collect aspect refs starting with profile
        List<UserDso.AspectRef> aspectReferences = [profileAspectRef];
        List<IStorageOperation> operations = [];

        // Handle password changes in the same batch
        if (IsAuthenticationEnabled && (passwordToSet is not null || removePassword))
        {
            if (authenticatorsRepo is null)
            {
                throw new InvalidOperationException("Authenticators repo is not available but authentication is enabled.");
            }

            if (removePassword)
            {
                if (authExists && authenticators is not null && authenticators.RemovePassword())
                {
                    operations.Add(authenticatorsRepo.UpdateAspectOnlyBatchOperation(authenticators, authCurrentVersion));
                    aspectReferences.Add(UserAuthenticatorsRepository.GetAspectRef(authenticators, authCurrentVersion + 1));
                }
                // If no authenticators exist or no password was set, nothing to remove — silently succeed
            }
            else if (passwordToSet is not null)
            {
                if (authExists && authenticators is not null)
                {
                    var (pwError, updatedAuth) = await TryApplyPasswordAsync(subjectId, passwordToSet, authenticators, ct);
                    if (pwError is not null)
                    {
                        return pwError;
                    }

                    operations.Add(authenticatorsRepo.UpdateAspectOnlyBatchOperation(updatedAuth, authCurrentVersion));
                    aspectReferences.Add(UserAuthenticatorsRepository.GetAspectRef(updatedAuth, authCurrentVersion + 1));
                }
                else
                {
                    // Create new authenticators with the password in the same batch
                    var newAuth = new UserAuthenticators(subjectId, [], []);
                    var (pwError, updatedAuth) = await TryApplyPasswordAsync(subjectId, passwordToSet, newAuth, ct);
                    if (pwError is not null)
                    {
                        return pwError;
                    }

                    operations.Add(authenticatorsRepo.CreateAspectBatchOperation(updatedAuth));
                    aspectReferences.Add(UserAuthenticatorsRepository.GetAspectRef(updatedAuth));
                }
            }
        }

        // Build UserDso update operation incorporating all aspect refs
        IStorageOperation userOp;
        int newUserDsoVersion;
        if (userExistingResult is not null)
        {
            var (existingUserDso, userVersion) = userExistingResult.Value;
            var updatedUserDso = existingUserDso with { IsActive = activeToSet };
            foreach (var aspectRef in aspectReferences)
            {
                updatedUserDso = UserRepository.AddOrUpdateAspectRef(updatedUserDso, aspectRef);
            }

            userOp = UserRepository.UpdateBatchOperation(updatedUserDso, userVersion);
            newUserDsoVersion = userVersion + 1;
        }
        else
        {
            userOp = UserRepository.CreateBatchOperation(subjectId, aspectReferences, activeToSet);
            newUserDsoVersion = 1;
        }

        // Final ordered list: userOp first, then auth ops (already in operations), then profile aspect last
        var orderedOperations = new List<IStorageOperation> { userOp };
        orderedOperations.AddRange(operations);
        orderedOperations.Add(profileAspectOp);

        var batchResult = await (await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct)).ExecuteBatchAsync(orderedOperations, [], ct);
        if (!batchResult.Success)
        {
            var mapError = MapBatchError(batchResult);
            if (mapError.StatusCode == 409)
            {
                return mapError;
            }

            logger.ScimUpdateUserRepositoryFailed(LogLevel.Warning, id);
            return mapError;
        }

        // Version is deterministic — no re-read needed
        var resource = ScimUserMapper.MapToResource(profile, newUserDsoVersion, serverUrls.BaseUrl, scimOptions.Value.Route);
        logger.ScimPatchUserSucceeded(LogLevel.Information, id);
        return ScimOperationResult.Ok(resource, ((ScimETag)newUserDsoVersion).ToHeaderValue(), id);
    }

    /// <summary>
    /// Validates and applies a raw password string to the given authenticators,
    /// using set vs. reset semantics depending on whether a password already exists.
    /// </summary>
    private async Task<(ScimOperationResult? error, UserAuthenticators updated)> TryApplyPasswordAsync(
        UserSubjectId subjectId,
        string rawPassword,
        UserAuthenticators authenticators,
        Ct ct)
    {
        if (passwordFactory is null)
        {
            throw new InvalidOperationException("PasswordFactory is not available but authentication is enabled.");
        }

        var passwordResult = await passwordFactory.CreateAsync(subjectId, rawPassword, ct);
        if (passwordResult is not PasswordCreationResult.Success { Password: var plainTextPassword })
        {
            var detail = passwordResult is PasswordCreationResult.Failed { Errors: var errors }
                ? string.Join(" ", errors)
                : "The provided password does not meet requirements.";
            return (ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, detail), authenticators);
        }

        if (authenticators.HashedPassword is null)
        {
            var setSucceeded = authenticators.TrySetPassword(
                plainTextPassword,
                passwordHashAlgorithms?.Preferred
                    ?? throw new InvalidOperationException("PasswordHashAlgorithms is not registered."),
                timeProvider);
            if (!setSucceeded)
            {
                throw new InvalidOperationException($"TrySetPassword failed unexpectedly for user '{subjectId}'.");
            }
        }
        else
        {
            // SCIM acts as an external admin — password history policy does not apply.
            // Pass historyCount: 0 so the reset always succeeds regardless of policy.
            var resetSucceeded = authenticators.TryResetPassword(
                plainTextPassword,
                passwordHashAlgorithms?.Preferred
                    ?? throw new InvalidOperationException("PasswordHashAlgorithms is not registered."),
                passwordHashAlgorithms.All,
                historyCount: 0,
                timeProvider);
            if (!resetSucceeded)
            {
                throw new InvalidOperationException("TryResetPassword returned false with historyCount: 0 — this should never happen.");
            }
        }

        return (null, authenticators);
    }

    /// <summary>
    /// Maps the first failed operation in a <see cref="BatchResult"/> to a <see cref="ScimOperationResult"/>.
    /// </summary>
    private static ScimOperationResult MapBatchError(BatchResult result)
    {
        var firstFailure = result.Results.FirstOrDefault(r => r.Outcome is not OperationOutcome.Success)?.Outcome;
        return firstFailure switch
        {
            OperationOutcome.KeyConflict or OperationOutcome.AlreadyExists =>
                ScimOperationResult.Error(409, ScimConstants.ErrorTypes.Uniqueness,
                    "A user with the same unique attribute value already exists."),
            OperationOutcome.DoesNotExist =>
                ScimOperationResult.Error(404, "User not found."),
            OperationOutcome.UnexpectedVersion =>
                ScimOperationResult.Error(412, "Precondition failed: ETag mismatch."),
            _ =>
                ScimOperationResult.Error(500, "An unexpected error occurred while updating the user.")
        };
    }

    private async Task<Result<UserProfile, ScimOperationResult>> TryCreateUserAsync(ScimUserRequest body, Ct ct)
    {
        var schema = await schemaStore.GetAsync(SchemaId.UserProfile, ct);

        var mapping = ScimRequestMapper.Map(body, schema, logger);
        if (!mapping.IsSuccess)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.ScimCreateUserValidationFailed(LogLevel.Information, FormatUserIdentifier(body.UserName, body.ExternalId), mapping.ErrorDetail ?? string.Empty);
            }
            return Result.Create(ScimOperationResult.Error(400, mapping.ErrorScimType, mapping.ErrorDetail));
        }

        if (UserProfileRepository.ValidateAttributes(schema, mapping.Attributes!) is { } attributeError)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.ScimCreateUserValidationFailed(LogLevel.Information, FormatUserIdentifier(body.UserName, body.ExternalId), attributeError);
            }

            return Result.Create(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue, attributeError));
        }

        var subjectId = UserSubjectId.New();
        var profile = new UserProfile(subjectId, schema, mapping.Attributes!) { IsActive = mapping.IsActive ?? true };

        List<IStorageOperation> operations = [];
        List<UserDso.AspectRef> aspectReferences = [];

        var (profileAspectOp, profileAspectRef) = UserProfileRepository.CreateAspectBatchOperation(profile);
        aspectReferences.Add(profileAspectRef);

        if (IsAuthenticationEnabled && mapping.Password != null)
        {
            if (authenticatorsRepo is null)
            {
                throw new InvalidOperationException("Authenticators repo is not available but authentication is enabled.");
            }

            var authenticators = new UserAuthenticators(subjectId, [], []);
            var (pwError, updatedAuth) = await TryApplyPasswordAsync(subjectId, mapping.Password, authenticators, ct);
            if (pwError is not null)
            {
                return Result.Create(pwError);
            }

            var authAspectOp = authenticatorsRepo.CreateAspectBatchOperation(updatedAuth);
            aspectReferences.Add(UserAuthenticatorsRepository.GetAspectRef(updatedAuth));
            operations.Add(authAspectOp);
        }

        // Final ordered list: userOp first, then auth ops (already in operations), then profile aspect last
        var orderedOps = new List<IStorageOperation> { UserRepository.CreateBatchOperation(subjectId, aspectReferences, profile.IsActive) };
        orderedOps.AddRange(operations);
        orderedOps.Add(profileAspectOp);

        var batchResult = await (await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct)).ExecuteBatchAsync(orderedOps, [], ct);
        if (batchResult.Success)
        {
            licenseValidator.ValidateUserCount();
            return profile;
        }

        var createMapError = MapBatchError(batchResult);
        if (createMapError.StatusCode == 409)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.ScimCreateUserConflict(LogLevel.Information, FormatUserIdentifier(body.UserName, body.ExternalId), createMapError.Detail ?? string.Empty);
            }
        }
        else
        {
            logger.ScimCreateUserRepositoryFailed(LogLevel.Warning);
        }

        return Result.Create(createMapError);
    }

    private static string FormatUserIdentifier(string? userName, string? externalId) =>
        string.IsNullOrEmpty(externalId)
            ? userName ?? string.Empty
            : $"{userName} (externalId '{externalId}')";

    private sealed class ApplyResult
    {
        internal static readonly ApplyResult Ok = new() { Success = true };
        internal bool Success { get; private init; }
        internal ScimOperationResult? Error { get; private init; }
        internal static ApplyResult FromError(ScimOperationResult error) => new() { Success = false, Error = error };
    }

    private static string DescribePatchTarget(ScimPatchOperation op) =>
        op.Path ?? (op.Value is { ValueKind: JsonValueKind.Object } valueObj
            ? string.Join(", ", valueObj.EnumerateObject().Select(p => p.Name))
            : string.Empty);

    private static ApplyResult ApplyOperation(
        ScimPatchOperation op,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema? schema)
    {
#pragma warning disable CA1308
        var opLower = op.Op?.ToLowerInvariant();
#pragma warning restore CA1308
        return opLower switch
        {
            ScimConstants.PatchOps.Add => ApplyAdd(op, attributes, schema),
            ScimConstants.PatchOps.Replace => ApplyReplace(op, attributes, schema),
            ScimConstants.PatchOps.Remove => ApplyRemove(op, attributes, schema),
            _ => ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"Unsupported operation '{op.Op}'. Supported: {ScimConstants.PatchOps.Add}, {ScimConstants.PatchOps.Replace}, {ScimConstants.PatchOps.Remove}."))
        };
    }

    private static ApplyResult ApplyAdd(
        ScimPatchOperation op,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema? schema)
    {
        if (op.Path is null)
        {
            return ApplyValueObjectKeys(op, attributes, schema, isAdd: true);
        }

        if (IsReadOnlyPath(op.Path))
        {
            return ReadOnlyAttributeError(op.Path);
        }

        // RFC 7644 section 3.5.2.1: adding to a multi-valued attribute adds the new values to the
        // existing ones rather than replacing them, and a value already present SHOULD NOT be
        // duplicated. RFC 7643 section 2.5 treats null and an empty array as the same "no values"
        // state, so adding either is a no-op rather than clearing the attribute.
        if (!IsValuePath(op.Path) && TryGetListAttributeDefinition(op.Path, schema, out var listAttrName, out var listType))
        {
            return ApplyAddListAttribute(op.Path, op.Value, listAttrName, listType!, attributes);
        }

        if (op.Value.ValueKind == JsonValueKind.Null)
        {
            return ApplyNullValue(op.Path, attributes, schema);
        }

        var valueError = RequireValue(op);
        if (!valueError.Success)
        {
            return valueError;
        }

        if (IsValuePath(op.Path))
        {
            return ApplyValuePath(op, attributes, schema);
        }

        return ApplyAddAttributeValueOrClear(op.Path, op.Value, attributes, schema);
    }

    private static bool TryGetListAttributeDefinition(
        string path,
        IReadOnlyAttributeSchema? schema,
        [NotNullWhen(true)] out AttributeCode? attrName,
        [NotNullWhen(true)] out ListAttributeType? listType)
    {
        attrName = null;
        listType = null;

        if (schema is null || path.Contains('.', StringComparison.Ordinal) ||
            !AttributeCode.TryCreate(path, out var code) ||
            !schema.AttributeDefinitions.TryGetValue(code, out var definition) ||
            definition.AttributeType is not ListAttributeType list)
        {
            return false;
        }

        // Return the schema's own canonical code, not the (possibly differently cased) code built
        // from the request path, so a stored/returned attribute name is always canonical — matching
        // the value-path behaviour, which already looks up and uses the schema's definition.
        attrName = definition.Code;
        listType = list;
        return true;
    }

    // Adds entries to a multi-valued attribute by path ("add" semantics): existing entries are kept,
    // new entries that are not already present (by deep value equality) are appended, and a null or
    // empty-array value leaves the attribute unchanged.
    private static ApplyResult ApplyAddListAttribute(
        string path,
        JsonElement value,
        AttributeCode attrName,
        ListAttributeType listType,
        AttributeValueCollection attributes)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return ApplyResult.Ok;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"The value for attribute '{path}' must be an array."));
        }

        if (value.GetArrayLength() == 0)
        {
            return ApplyResult.Ok;
        }

        // Collect existing + incoming entries first.
        var merged = new List<object>();
        if (attributes.TryGet(attrName, out var existingAttr) && existingAttr.UntypedValue is IReadOnlyList<object> existingList)
        {
            merged.AddRange(existingList);
        }

        foreach (var item in value.EnumerateArray())
        {
            var converted = ConvertJsonValueForSubType(item, listType.ElementType, path);
            if (!converted.Success)
            {
                return ApplyResult.FromError(converted.Error);
            }

            merged.Add(converted.Value);
        }

        // "add" never updates an existing entry, it only adds new ones: entries are compared for
        // duplicates ignoring the "primary" sub-attribute (AttributeValueComparer), stored entries
        // first, so an added entry that matches a stored entry except for "primary" is dropped,
        // keeping the stored one. Within the incoming array, a duplicate also collapses to its first
        // occurrence. ClearExtraPrimaries then applies the "last primary wins" rule below.
        var comparer = new AttributeValueComparer(listType.ElementType);
        var seen = new HashSet<object>(comparer);
        merged = merged.Where(item => seen.Add(item)).ToList();

        merged = ClearExtraPrimaries(merged);

        try
        {
            attributes.Set(attrName, (IReadOnlyList<object>)merged);
        }
        catch (ArgumentException)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"Invalid value for attribute '{path}'."));
        }

        return ApplyResult.Ok;
    }

    // RFC 7643 section 2.4: at most one entry in a multi-valued attribute can be "primary": true.
    // Mirrors ApplyValuePath/ClearOtherPrimaries' approach for a value-path add (clear the other
    // primaries rather than reject) so a whole-list add behaves the same way. The last entry marked
    // primary wins, whether it came from the existing list or from the incoming array — including two
    // entries inside the incoming array itself.
    private static List<object> ClearExtraPrimaries(List<object> merged)
    {
        var primaryIndexes = new List<int>();
        for (var i = 0; i < merged.Count; i++)
        {
            if (merged[i] is IReadOnlyDictionary<string, object> dict && GetPrimaryFlag(dict) == true)
            {
                primaryIndexes.Add(i);
            }
        }

        if (primaryIndexes.Count <= 1)
        {
            return merged;
        }

        foreach (var i in primaryIndexes.Take(primaryIndexes.Count - 1))
        {
            var dict = (IReadOnlyDictionary<string, object>)merged[i];
            var updated = new Dictionary<string, object>(dict, StringComparer.OrdinalIgnoreCase);
            updated[PrimaryKey] = false;
            merged[i] = updated;
        }

        return merged;
    }

    private static bool? GetPrimaryFlag(IReadOnlyDictionary<string, object> dict)
    {
        foreach (var (key, value) in dict)
        {
            if (string.Equals(key, PrimaryKey, StringComparison.OrdinalIgnoreCase))
            {
                return value as bool?;
            }
        }

        return null;
    }

    // Deep value equality used to decide whether "add" already holds a value (RFC 7644 section 3.5.2.1:
    // "If the target value already exists, no change SHOULD be made"). SCIM string sub-attributes are
    // case-insensitive unless the schema marks them caseExact (ScalarAttributeType.Casing), so comparison
    // follows the schema type passed in rather than always using ordinal Equals. Dictionaries (complex
    // entries, e.g. an email's "value" and "type") compare case-insensitively by key; when no schema type
    // is available (for example a sub-attribute the schema doesn't define), this falls back to the
    // previous generic behavior.
    private static bool AttributeValuesEqual(object existing, object candidate, AttributeType? type = null, bool ignorePrimary = false)
    {
        if (type is ComplexAttributeType complex &&
            existing is IReadOnlyDictionary<string, object> typedExistingDict &&
            candidate is IReadOnlyDictionary<string, object> typedCandidateDict)
        {
            // The "primary" sub-attribute is ignored here, but only for the top-level complex element of a
            // multi-valued list (ignorePrimary is true only for that one call, from the list's own equality
            // check below and from AttributeValueComparer): the duplicate rule treats two list entries as
            // the same if they differ only in the entry's own "primary" (see ApplyAddListAttribute). A
            // "primary" sub-attribute nested inside another complex sub-attribute (e.g. a schema-defined
            // "details.primary" string) is an ordinary value and must still participate in equality.
            var existingCount = ignorePrimary ? typedExistingDict.Count(kv => !IsPrimaryKey(kv.Key)) : typedExistingDict.Count;
            var candidateCount = ignorePrimary ? typedCandidateDict.Count(kv => !IsPrimaryKey(kv.Key)) : typedCandidateDict.Count;
            if (existingCount != candidateCount)
            {
                return false;
            }

            foreach (var (key, value) in typedExistingDict)
            {
                if (ignorePrimary && IsPrimaryKey(key))
                {
                    continue;
                }

                var matchingKey = typedCandidateDict.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
                if (matchingKey is null)
                {
                    return false;
                }

                var subType = complex.TryGetProperty(key, out _, out var property) ? property.Type : null;
                if (!AttributeValuesEqual(value, typedCandidateDict[matchingKey], subType))
                {
                    return false;
                }
            }

            return true;
        }

        if (type is ListAttributeType list &&
            existing is IReadOnlyList<object> typedExistingItems &&
            candidate is IReadOnlyList<object> typedCandidateItems)
        {
            return typedExistingItems.Count == typedCandidateItems.Count &&
                   typedExistingItems.Zip(typedCandidateItems, (e, c) => AttributeValuesEqual(e, c, list.ElementType, ignorePrimary: true)).All(equal => equal);
        }

        if (type is ScalarAttributeType { DataType: ScalarDataType.String, Casing: AttributeCasing.Insensitive } &&
            existing is string existingString && candidate is string candidateString)
        {
            return string.Equals(existingString, candidateString, StringComparison.OrdinalIgnoreCase);
        }

        if (type is null)
        {
            if (existing is IReadOnlyDictionary<string, object> existingDict &&
                candidate is IReadOnlyDictionary<string, object> candidateDict)
            {
                if (existingDict.Count != candidateDict.Count)
                {
                    return false;
                }

                foreach (var (key, value) in existingDict)
                {
                    var matchingKey = candidateDict.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
                    if (matchingKey is null || !AttributeValuesEqual(value, candidateDict[matchingKey]))
                    {
                        return false;
                    }
                }

                return true;
            }

            if (existing is IReadOnlyList<object> existingItems && candidate is IReadOnlyList<object> candidateItems)
            {
                return existingItems.Count == candidateItems.Count &&
                       existingItems.Zip(candidateItems, (e, c) => AttributeValuesEqual(e, c)).All(equal => equal);
            }
        }

        return Equals(existing, candidate);
    }

    private static bool IsPrimaryKey(string key) => string.Equals(key, PrimaryKey, StringComparison.OrdinalIgnoreCase);

    // Hash-based equality for the "add" dedup set, replacing an O(n*m) linear scan with O(n+m) lookups.
    // GetHashCode must agree with AttributeValuesEqual's notion of equality (in particular, the same
    // case-folding for a case-insensitive string sub-attribute), or the set would miss duplicates.
    private sealed class AttributeValueComparer(AttributeType? type) : IEqualityComparer<object>
    {
        public new bool Equals(object? x, object? y) => x is not null && y is not null && AttributeValuesEqual(x, y, type, ignorePrimary: true);

        public int GetHashCode(object obj) => ComputeHashCode(obj, type, ignorePrimary: true);

        private static int ComputeHashCode(object? value, AttributeType? valueType, bool ignorePrimary = false)
        {
            if (value is null)
            {
                return 0;
            }

            if (valueType is ComplexAttributeType complex && value is IReadOnlyDictionary<string, object> dict)
            {
                // Ignore "primary" only for the top-level complex element of a multi-valued list
                // (ignorePrimary is true only for that one call, matching AttributeValuesEqual's
                // ComplexAttributeType branch), so a list entry's hash doesn't depend on its own "primary"
                // sub-attribute, while a "primary" nested inside another complex sub-attribute (e.g. a
                // schema-defined "details.primary" string) still participates in the hash.
                return ComputeDictionaryHashCode(
                    ignorePrimary ? dict.Where(kv => !IsPrimaryKey(kv.Key)) : dict,
                    key => complex.TryGetProperty(key, out _, out var property) ? property.Type : null);
            }

            if (valueType is ListAttributeType list && value is IReadOnlyList<object> items)
            {
                return ComputeListHashCode(items, list.ElementType);
            }

            if (valueType is ScalarAttributeType { DataType: ScalarDataType.String, Casing: AttributeCasing.Insensitive } &&
                value is string stringValue)
            {
                return StringComparer.OrdinalIgnoreCase.GetHashCode(stringValue);
            }

            // No schema type is known for this value (e.g. a sub-attribute the schema doesn't define). Hash it
            // structurally, the same way AttributeValuesEqual's "type is null" branches compare it, instead of
            // falling back to object identity, which would make equal-but-distinct-instance values hash
            // differently and defeat the dedup set.
            if (valueType is null)
            {
                if (value is IReadOnlyDictionary<string, object> untypedDict)
                {
                    return ComputeDictionaryHashCode(untypedDict, _ => null);
                }

                if (value is IReadOnlyList<object> untypedItems)
                {
                    return ComputeListHashCode(untypedItems, null);
                }
            }

            return value.GetHashCode();
        }

        // Combines each key/value pair's hash with XOR rather than folding them into the HashCode builder in
        // enumeration order: dictionary order isn't part of AttributeValuesEqual's notion of equality (it
        // matches sub-attributes by case-insensitive key), so the hash must not depend on it either, including
        // when two differently-cased spellings of one key are tied by the case-insensitive key hash.
        private static int ComputeDictionaryHashCode(
            IEnumerable<KeyValuePair<string, object>> dict,
            Func<string, AttributeType?> subTypeLookup)
        {
            var combined = 0;
            foreach (var (key, value) in dict)
            {
                var pairHash = HashCode.Combine(
                    StringComparer.OrdinalIgnoreCase.GetHashCode(key),
                    ComputeHashCode(value, subTypeLookup(key)));
                combined ^= pairHash;
            }

            return combined;
        }

        // Lists compare by position (AttributeValuesEqual zips them in order), so their hash stays order-dependent.
        private static int ComputeListHashCode(IReadOnlyList<object> items, AttributeType? elementType)
        {
            var hash = new HashCode();
            foreach (var item in items)
            {
                hash.Add(ComputeHashCode(item, elementType));
            }

            return hash.ToHashCode();
        }
    }

    private static ApplyResult ApplyReplace(
        ScimPatchOperation op,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema? schema)
    {
        if (op.Path is null)
        {
            return ApplyValueObjectKeys(op, attributes, schema, isAdd: false);
        }

        if (IsReadOnlyPath(op.Path))
        {
            return ReadOnlyAttributeError(op.Path);
        }

        if (op.Value.ValueKind == JsonValueKind.Null)
        {
            return ApplyNullValue(op.Path, attributes, schema);
        }

        var valueError = RequireValue(op);
        if (!valueError.Success)
        {
            return valueError;
        }

        return IsValuePath(op.Path)
            ? ApplyValuePath(op, attributes, schema)
            : ApplyAttributeValue(op.Path, op.Value, attributes, schema);
    }

    private static ApplyResult ApplyValueObjectKeys(
        ScimPatchOperation op,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema? schema,
        bool isAdd)
    {
        if (op.Value is not { ValueKind: JsonValueKind.Object } valueObj)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                "When 'path' is omitted, 'value' must be a JSON object."));
        }

        foreach (var prop in valueObj.EnumerateObject())
        {
            // "add" appends to an existing multi-valued attribute instead of replacing it, matching the
            // single-path "add" semantics in ApplyAdd. Complex attributes merge for both "add" and "replace".
            var propName = ScimAttributeName.RemoveSchemaUrn(prop.Name, ScimConstants.UserSchemaUrn);
            var attrResult = isAdd
                ? ApplyAddAttributeValueOrClear(propName, prop.Value, attributes, schema)
                : ApplyAttributeValueOrClear(propName, prop.Value, attributes, schema);
            if (!attrResult.Success)
            {
                return attrResult;
            }
        }

        return ApplyResult.Ok;
    }

    // Shared by the single-path "add" handling in ApplyAdd and by ApplyValueObjectKeys: applies a
    // value to an attribute. A multi-valued (list) attribute is merged via ApplyAddListAttribute
    // (dedup, normalization, primary handling, null/[] as a no-op), per RFC 7644 §3.5.2.1's "add"
    // semantics. An existing complex attribute is merged rather than replaced by ApplyAttributeValue.
    private static ApplyResult ApplyAddAttributeValueOrClear(
        string path,
        JsonElement value,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema? schema)
    {
        if (IsReadOnlyPath(path))
        {
            return ReadOnlyAttributeError(path);
        }

        if (!path.Contains('.', StringComparison.Ordinal) &&
            TryGetListAttributeDefinition(path, schema, out var listAttrName, out var listType))
        {
            return ApplyAddListAttribute(path, value, listAttrName, listType!, attributes);
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return ApplyNullValue(path, attributes, schema);
        }

        return ApplyAttributeValue(path, value, attributes, schema);
    }

    private static ApplyResult RequireValue(ScimPatchOperation op) =>
        op.Value.ValueKind != JsonValueKind.Undefined
            ? ApplyResult.Ok
            : ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"Operation '{op.Op}' on path '{op.Path}' requires a value."));

    // RFC 7644 sections 3.5.2.1 and 3.5.2.3: an add or replace on a single-valued complex attribute changes only the
    // sub-attributes named in the value and leaves the others unchanged. A null sub-attribute is unassigned
    // (RFC 7643 section 2.5). When no sub-attribute is left, the attribute itself is removed.
    private static ApplyResult MergeComplexValue(
        string path,
        JsonElement value,
        AttributeDefinition definition,
        ComplexAttributeType complexType,
        AttributeValueCollection attributes)
    {
        var merged = ReadExistingComplexDict(definition.Code, attributes);
        foreach (var prop in value.EnumerateObject())
        {
            if (!complexType.TryGetProperty(prop.Name, out var canonicalKey, out var subAttribute))
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                    $"Sub-attribute '{prop.Name}' is not defined on '{path}'."));
            }

            var name = canonicalKey.Value;
            if (prop.Value.ValueKind == JsonValueKind.Null)
            {
                _ = merged.Remove(name);
                continue;
            }

            // The same conversion as for a whole attribute value, so nested complex and list sub-attributes work too.
            if (ScimRequestMapper.ConvertJsonValueByType(prop.Value, subAttribute.Type) is not { } converted)
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                    $"Invalid value type for sub-attribute '{path}.{prop.Name}'."));
            }

            merged[name] = converted;
        }

        if (merged.Count == 0)
        {
            return RemoveAttribute(definition.Code, attributes);
        }

        try
        {
            attributes.Set(definition.Code, (IReadOnlyDictionary<string, object>)merged);
        }
        catch (ArgumentException)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"Invalid value for attribute '{path}'."));
        }

        return ApplyResult.Ok;
    }

    private static bool IsReadOnlyPath(string path) =>
        ScimAttributePath.RootAttributeName(path).Equals("groups", StringComparison.OrdinalIgnoreCase)
        || ScimAttributePath.IsReadOnlyCommonAttribute(path);

    private static ApplyResult ReadOnlyAttributeError(string path) =>
        ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.Mutability,
            $"Attribute '{path}' is read-only and cannot be modified."));

    private static ApplyResult ApplyRemove(
        ScimPatchOperation op,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema? schema)
    {
        if (op.Path is null)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.NoTarget,
                "Operation 'remove' requires a 'path'."));
        }

        if (IsReadOnlyPath(op.Path))
        {
            return ReadOnlyAttributeError(op.Path);
        }

        if (IsValuePath(op.Path))
        {
            return ApplyValuePath(op, attributes, schema);
        }

        if (op.Path.Equals(ScimConstants.Attributes.ExternalId, StringComparison.OrdinalIgnoreCase))
        {
            if (schema is null
                || !AttributeCode.TryCreate(ScimConstants.ExternalIdAttributeName, out var extIdName)
                || !schema.AttributeDefinitions.TryGetValue(extIdName, out var extIdDefinition))
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                    "externalId is not defined in the schema."));
            }

            return RemoveExternalId(extIdDefinition, attributes);
        }

        if (op.Path.Contains('.', StringComparison.Ordinal))
        {
            if (schema is null)
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                    $"Attribute '{op.Path}' is not available without a registered schema."));
            }

            return ApplyDotNotationRemove(op.Path, attributes, schema);
        }

        if (!AttributeCode.TryCreate(op.Path, out var attrName))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Invalid attribute path: '{op.Path}'."));
        }

        if (attrName.Value.Equals(ScimConstants.UserNameAttributeName, StringComparison.OrdinalIgnoreCase))
        {
            return RequiredAttributeError(ScimConstants.Attributes.UserName);
        }

        return RemoveAttribute(attrName, attributes);
    }

    private static ApplyResult RemoveAttribute(AttributeCode attribute, AttributeValueCollection attributes)
    {
        try
        {
            _ = attributes.Remove(attribute);
        }
        catch (InvalidOperationException)
        {
            return RequiredAttributeError(attribute.Value);
        }

        return ApplyResult.Ok;
    }

    private static ApplyResult RequiredAttributeError(string attribute) =>
        ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.Mutability,
            $"Attribute '{attribute}' is required and cannot be removed."));

    private const string PrimaryKey = "primary";
    private const int MaxValueFilterLength = 16_384;

    private sealed record ValuePath(
        AttributeCode Attribute,
        ComplexAttributeType ElementType,
        FilterExpression Filter,
        string? SubAttributeKey,
        AttributeType? SubAttributeType);

    private static bool IsValuePath(string path) =>
        path.Contains('[', StringComparison.Ordinal) || path.Contains(']', StringComparison.Ordinal);

    private static ScimOperationResult InvalidPath(string detail) =>
        ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath, detail);

    private static Result<ValuePath, ScimOperationResult> ParseValuePath(string path, IReadOnlyAttributeSchema? schema)
    {
        var (head, subAttributeName) = SplitSubAttribute(path);
        var open = head.IndexOf('[', StringComparison.Ordinal);
        if (schema is null || open <= 0 || !head.EndsWith(']'))
        {
            return InvalidPath($"Invalid value path: '{path}'.");
        }

        var filterText = head[(open + 1)..^1];
        if (string.IsNullOrWhiteSpace(filterText) || filterText.All(char.IsAsciiDigit))
        {
            return InvalidPath($"Invalid value path: '{path}'.");
        }

        if (!AttributeCode.TryCreate(head[..open], out _))
        {
            return InvalidPath($"Attribute '{head[..open]}' is not a multi-valued complex attribute in the schema.");
        }

        if (filterText.Length > MaxValueFilterLength)
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidFilter,
                $"The filter is longer than {MaxValueFilterLength} characters.");
        }

        if (!FilterExpressionParser.TryParse(head, out var parsed) ||
            parsed is not ComplexAttributeExpression { AttributePath.Path: var attributeName, Filter: var filter })
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidFilter, $"Invalid filter '{filterText}'.");
        }

        if (!AttributeCode.TryCreate(attributeName, out var pathAttribute) ||
            !schema.AttributeDefinitions.TryGetValue(pathAttribute, out var definition) ||
            definition.AttributeType is not ListAttributeType { ElementType: ComplexAttributeType elementType })
        {
            return InvalidPath($"Attribute '{attributeName}' is not a multi-valued complex attribute in the schema.");
        }

        var attribute = definition.Code;

        if (FindFilterProblem(filter, elementType) is { } filterProblem)
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidFilter, filterProblem);
        }

        if (subAttributeName is null)
        {
            return new ValuePath(attribute, elementType, filter, null, null);
        }

        if (!elementType.TryGetProperty(subAttributeName, out var subAttributeKey, out var subAttribute))
        {
            return InvalidPath($"Sub-attribute '{subAttributeName}' is not defined on '{attributeName}'.");
        }

        return new ValuePath(attribute, elementType, filter, subAttributeKey.Value, subAttribute.Type);
    }

    // A sub-attribute name can't contain '.', ']' or '"', so the text after the last '.' is a suffix
    // only when that '.' directly follows the closing ']'. Otherwise the dot is inside the filter.
    private static (string Head, string? SubAttribute) SplitSubAttribute(string path)
    {
        var dot = path.LastIndexOf('.');
        if (dot <= 0 || path[dot - 1] != ']')
        {
            return (path, null);
        }

        var name = path[(dot + 1)..];
        return name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '$')
            ? (path[..dot], name)
            : (path, null);
    }

    private static string? FindFilterProblem(FilterExpression filter, ComplexAttributeType elementType) =>
        filter switch
        {
            LogicalExpression logical => FindFilterProblem(logical.Left, elementType) ??
                                         (logical.Right is null ? null : FindFilterProblem(logical.Right, elementType)),
            ComparisonExpression comparison when !HasScalarProperty(elementType, comparison.AttributePath.Path) =>
                $"Attribute '{comparison.AttributePath.Path}' in the filter is not a value of the entries.",
            ComparisonExpression { Value: double number } comparison when Math.Abs(number) >= (double)decimal.MaxValue =>
                $"The number in the filter for '{comparison.AttributePath.Path}' is out of range.",
            ComparisonExpression { Operator: ComparisonOperator.GreaterThan or ComparisonOperator.GreaterThanOrEqual or ComparisonOperator.LessThan or ComparisonOperator.LessThanOrEqual } comparison when IsBooleanProperty(elementType, comparison.AttributePath.Path) =>
                $"The operator in the filter for '{comparison.AttributePath.Path}' does not apply to a Boolean.",
            ComparisonExpression => null,
            _ => "The filter must only compare values of the entries."
        };

    private static bool IsBooleanProperty(ComplexAttributeType elementType, string name) =>
        elementType.TryGetProperty(name, out _, out var property) && property.Type is ScalarAttributeType { DataType: ScalarDataType.Boolean };

    private static bool HasScalarProperty(ComplexAttributeType elementType, string name) =>
        elementType.TryGetProperty(name, out _, out var property) && property.Type is ScalarAttributeType;


    private static ApplyResult ApplyValuePath(
        ScimPatchOperation op,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema? schema)
    {
        var parsed = ParseValuePath(op.Path!, schema);
        if (!parsed.Success)
        {
            return ApplyResult.FromError(parsed.Error);
        }

        var valuePath = parsed.Value;
        var read = ReadListEntries(valuePath.Attribute, attributes);
        if (!read.Success)
        {
            return ApplyResult.FromError(read.Error);
        }

        var entries = read.Value;
        var matchedIndexes = Enumerable.Range(0, entries.Count)
            .Where(index => ScimValueFilterEvaluator.Matches(valuePath.Filter, entries[index]))
            .ToList();
        if (string.Equals(op.Op, ScimConstants.PatchOps.Remove, StringComparison.OrdinalIgnoreCase))
        {
            return RemoveFromValuePath(valuePath, entries, matchedIndexes, attributes);
        }

        var newValue = ConvertValuePathValue(op.Value, valuePath, op.Path!);
        if (!newValue.Success)
        {
            return ApplyResult.FromError(newValue.Error);
        }

        var isReplace = string.Equals(op.Op, ScimConstants.PatchOps.Replace, StringComparison.OrdinalIgnoreCase);
        if (matchedIndexes.Count == 0)
        {
            var createdEntry = isReplace && entries.Count > 0 ? null : TryCreateEntry(valuePath, newValue.Value);
            if (createdEntry is null)
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.NoTarget,
                    $"No entry of the path '{op.Path}' can be changed."));
            }

            entries.Add(createdEntry);
            matchedIndexes.Add(entries.Count - 1);
        }

        if (matchedIndexes.Count > 1 && SetsPrimary(valuePath, newValue.Value))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"The path '{op.Path}' selects {matchedIndexes.Count} entries, and only one entry can be primary."));
        }

        foreach (var index in matchedIndexes)
        {
            if (valuePath.SubAttributeKey is not null)
            {
                entries[index][valuePath.SubAttributeKey] = newValue.Value;
            }
            else if (isReplace)
            {
                entries[index] = new Dictionary<string, object>((Dictionary<string, object>)newValue.Value, StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                foreach (var (key, value) in (Dictionary<string, object>)newValue.Value)
                {
                    entries[index][key] = value;
                }
            }
        }

        if (SetsPrimary(valuePath, newValue.Value))
        {
            ClearOtherPrimaries(entries, matchedIndexes);
        }

        return SetListEntries(valuePath.Attribute, entries, op.Path!, attributes);
    }

    private static void ClearOtherPrimaries(List<Dictionary<string, object>> entries, List<int> changedIndexes)
    {
        if (!changedIndexes.Any(index => IsPrimary(entries[index])))
        {
            return;
        }

        foreach (var index in Enumerable.Range(0, entries.Count).Except(changedIndexes).Where(index => IsPrimary(entries[index])))
        {
            entries[index][PrimaryKey] = false;
        }
    }

    private static bool SetsPrimary(ValuePath valuePath, object newValue) =>
        valuePath.SubAttributeKey is null
            ? newValue is Dictionary<string, object> entry &&
              entry.Any(property => string.Equals(property.Key, PrimaryKey, StringComparison.OrdinalIgnoreCase) && property.Value is true)
            : string.Equals(valuePath.SubAttributeKey, PrimaryKey, StringComparison.OrdinalIgnoreCase) && newValue is true;

    private static bool IsPrimary(Dictionary<string, object> entry) =>
        entry.TryGetValue(PrimaryKey, out var primary) && primary is true;

    private static ApplyResult RemoveFromValuePath(
        ValuePath valuePath,
        List<Dictionary<string, object>> entries,
        List<int> matchedIndexes,
        AttributeValueCollection attributes)
    {
        if (matchedIndexes.Count == 0)
        {
            return ApplyResult.Ok;
        }

        if (valuePath.SubAttributeKey is null)
        {
            foreach (var index in matchedIndexes.AsEnumerable().Reverse())
            {
                entries.RemoveAt(index);
            }
        }
        else
        {
            foreach (var index in matchedIndexes.AsEnumerable().Reverse())
            {
                _ = entries[index].Remove(valuePath.SubAttributeKey);
                if (entries[index].Count == 0)
                {
                    entries.RemoveAt(index);
                }
            }
        }

        return SetListEntries(valuePath.Attribute, entries, valuePath.Attribute.Value, attributes);
    }

    private static ApplyResult SetListEntries(
        AttributeCode attribute,
        List<Dictionary<string, object>> entries,
        string path,
        AttributeValueCollection attributes)
    {
        if (entries.Count == 0)
        {
            return RemoveAttribute(attribute, attributes);
        }

        try
        {
            attributes.Set(attribute, (IReadOnlyList<object>)entries.Cast<object>().ToList());
        }
        catch (ArgumentException)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"Invalid value for attribute '{path}'."));
        }

        return ApplyResult.Ok;
    }

    private static Result<object, ScimOperationResult> ConvertValuePathValue(JsonElement value, ValuePath valuePath, string path)
    {
        if (valuePath.SubAttributeType is not null)
        {
            return ConvertJsonValueForSubType(value, valuePath.SubAttributeType, path);
        }

        return value.ValueKind == JsonValueKind.Object && ConvertComplexSubDict(value, valuePath.ElementType) is { } entry
            ? entry
            : ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"The value for path '{path}' must be an object matching the attribute schema.");
    }

    private static Dictionary<string, object>? TryCreateEntry(ValuePath valuePath, object newValue)
    {
        if (valuePath.SubAttributeKey is null ||
            valuePath.Filter is not ComparisonExpression { Operator: ComparisonOperator.Equal } equality ||
            !valuePath.ElementType.TryGetProperty(equality.AttributePath.Path, out var filterKey, out var filterProperty) ||
            filterProperty.Type is not ScalarAttributeType filterType ||
            ConvertScalarSubValue(JsonSerializer.SerializeToElement(equality.Value), filterType.DataType) is not { } filterValue)
        {
            return null;
        }

        return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            [filterKey.Value] = filterValue,
            [valuePath.SubAttributeKey] = newValue
        };
    }
    private static Result<List<Dictionary<string, object>>, ScimOperationResult> ReadListEntries(
        AttributeCode attribute,
        AttributeValueCollection attributes)
    {
        var entries = new List<Dictionary<string, object>>();
        if (!attributes.TryGet(attribute, out var existing) || existing.UntypedValue is not IReadOnlyList<object> list)
        {
            return entries;
        }

        foreach (var stored in list.OfType<IReadOnlyDictionary<string, object>>())
        {
            var entry = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in stored)
            {
                if (!entry.TryAdd(name, value))
                {
                    return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                        $"An entry of '{attribute}' has properties '{entry.Keys.First(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase))}' and '{name}' that refer to the same property.");
                }
            }

            entries.Add(entry);
        }

        return entries;
    }

    private static ApplyResult RemoveExternalId(AttributeDefinition definition, AttributeValueCollection attributes)
    {
        if (definition.IsRequired)
        {
            return RequiredAttributeError(ScimConstants.Attributes.ExternalId);
        }

        _ = attributes.Remove(definition.Code);
        return ApplyResult.Ok;
    }

    private static ApplyResult ApplyAttributeValueOrClear(
        string path,
        JsonElement value,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema? schema) =>
        value.ValueKind == JsonValueKind.Null
            ? ApplyNullValue(path, attributes, schema)
            : ApplyAttributeValue(path, value, attributes, schema);

    // A null value unsets the attribute (RFC 7643 section 2.5), like a remove. Unlike a remove, a plain attribute
    // must exist in the schema, as it must for a non-null value.
    private static ApplyResult ApplyNullValue(
        string path,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema? schema)
    {
        if (IsReadOnlyPath(path))
        {
            return ReadOnlyAttributeError(path);
        }

        if (!IsValuePath(path)
            && !path.Contains('.', StringComparison.Ordinal)
            && AttributeCode.TryCreate(path, out var attrName)
            && !attrName.Value.Equals(ScimConstants.UserNameAttributeName, StringComparison.OrdinalIgnoreCase)
            && !attrName.Value.Equals(ScimConstants.ExternalIdAttributeName, StringComparison.OrdinalIgnoreCase)
            && (schema is null || !schema.AttributeDefinitions.ContainsKey(attrName)))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Attribute '{path}' is not defined in the schema."));
        }

        return ApplyRemove(new ScimPatchOperation { Op = ScimConstants.PatchOps.Remove, Path = path }, attributes, schema);
    }

    private static ApplyResult ApplyAttributeValue(
        string path,
        JsonElement value,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema? schema)
    {
        if (IsReadOnlyPath(path))
        {
            return ReadOnlyAttributeError(path);
        }

        if (path.Contains('[', StringComparison.Ordinal) || path.Contains(']', StringComparison.Ordinal))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                "Complex filter path expressions are not supported."));
        }

        if (path.Equals(ScimConstants.Attributes.UserName, StringComparison.OrdinalIgnoreCase))
        {
            if (schema is null)
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                    "userName attribute is not available without a registered schema."));
            }

            if (!AttributeCode.TryCreate(ScimConstants.UserNameAttributeName, out var userName))
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                    "userName attribute name is invalid."));
            }

            if (!schema.AttributeDefinitions.TryGetValue(userName, out var userNameDef))
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                    "userName is not defined in the schema."));
            }

            if (!userNameDef.IsUnique)
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                    "userName attribute must be configured as unique."));
            }

            if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                    "userName must be a non-empty string."));
            }

            attributes.Set(userNameDef.Code, value.GetString()!);
            return ApplyResult.Ok;
        }

        if (path.Equals(ScimConstants.Attributes.ExternalId, StringComparison.OrdinalIgnoreCase))
        {
            if (schema is null)
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                    "externalId attribute is not available without a registered schema."));
            }

            if (!AttributeCode.TryCreate(ScimConstants.ExternalIdAttributeName, out var extIdName))
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                    "externalId attribute name is invalid."));
            }

            if (!schema.AttributeDefinitions.TryGetValue(extIdName, out var extIdDefinition))
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                    "externalId is not defined in the schema."));
            }

            if (value.ValueKind != JsonValueKind.String)
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                    "externalId must be a string."));
            }

            attributes.Set(extIdDefinition.Code, value.GetString()!);
            return ApplyResult.Ok;
        }

        if (schema is null)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Attribute '{path}' is not available without a registered schema."));
        }

        if (path.Contains('.', StringComparison.Ordinal))
        {
            return ApplyDotNotationAttributeValue(path, value, attributes, schema);
        }

        if (!AttributeCode.TryCreate(path, out var attrName))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Invalid attribute path: '{path}'."));
        }

        if (!schema.AttributeDefinitions.TryGetValue(attrName, out var definition))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Attribute '{path}' is not defined in the schema."));
        }

        if (definition.AttributeType is ComplexAttributeType complexType && value.ValueKind == JsonValueKind.Object)
        {
            return MergeComplexValue(path, value, definition, complexType, attributes);
        }

        try
        {
            var set = ScimRequestMapper.TrySetJsonElement(value, definition, definition, attributes);
            if (!set)
            {
                return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                    $"Invalid value type for attribute '{path}': expected {definition.AttributeType.GetType().Name}."));
            }
        }
        catch (ArgumentException)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"Invalid value for attribute '{path}'."));
        }
        return ApplyResult.Ok;
    }

    private static ApplyResult ApplyDotNotationAttributeValue(
        string path,
        JsonElement value,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema schema)
    {
        var dotIndex = path.IndexOf('.', StringComparison.Ordinal);
        var parentPathRaw = path[..dotIndex];
        var subPathRaw = path[(dotIndex + 1)..];

        if (!AttributeCode.TryCreate(parentPathRaw, out var parentAttrName))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Invalid attribute path: '{path}'."));
        }

        if (!schema.AttributeDefinitions.TryGetValue(parentAttrName, out var parentDefinition))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Attribute '{parentPathRaw}' is not defined in the schema."));
        }

        if (parentDefinition.AttributeType is not ComplexAttributeType complexType)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Attribute '{parentPathRaw}' is not a complex type and does not support dot-notation paths."));
        }

        if (subPathRaw.Contains('.', StringComparison.Ordinal))
        {
            return ApplyNestedDotNotation(path, parentDefinition.Code, subPathRaw, value, complexType, attributes);
        }

        if (!complexType.TryGetProperty(subPathRaw, out var canonicalSubKey, out var subAttrType))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Sub-attribute '{subPathRaw}' is not defined on '{parentPathRaw}'."));
        }

        var existingDict = ReadExistingComplexDict(parentDefinition.Code, attributes);
        var convertResult = ConvertJsonValueForSubType(value, subAttrType.Type, path);
        if (!convertResult.Success)
        {
            return ApplyResult.FromError(convertResult.Error);
        }

        existingDict[canonicalSubKey.Value] = convertResult.Value;

        try
        {
            attributes.Set(parentDefinition.Code, (IReadOnlyDictionary<string, object>)existingDict);
        }
        catch (ArgumentException)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"Invalid value for attribute '{path}'."));
        }

        return ApplyResult.Ok;
    }

    private static ApplyResult ApplyNestedDotNotation(
        string fullPath,
        AttributeCode parentAttrCode,
        string remainingSubPath,
        JsonElement value,
        ComplexAttributeType complexType,
        AttributeValueCollection attributes)
    {
        var dotIndex = remainingSubPath.IndexOf('.', StringComparison.Ordinal);
        var segmentKey = remainingSubPath[..dotIndex];
        var deeperPath = remainingSubPath[(dotIndex + 1)..];

        if (!complexType.TryGetProperty(segmentKey, out var canonicalSegmentKey, out var segmentProp) ||
            segmentProp.Type is not ComplexAttributeType nestedComplexType)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Sub-attribute '{segmentKey}' on '{parentAttrCode}' is not a complex type."));
        }

        if (!nestedComplexType.TryGetProperty(deeperPath, out var canonicalDeeperKey, out var subAttrProp))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Sub-attribute '{deeperPath}' is not defined on '{segmentKey}'."));
        }

        var outerDict = ReadExistingComplexDict(parentAttrCode, attributes);
        var innerDict = outerDict.TryGetValue(canonicalSegmentKey.Value, out var existingNested) &&
                        existingNested is IReadOnlyDictionary<string, object> existingNestedDict
            ? new Dictionary<string, object>(existingNestedDict, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        var convertResult = ConvertJsonValueForSubType(value, subAttrProp.Type, fullPath);
        if (!convertResult.Success)
        {
            return ApplyResult.FromError(convertResult.Error);
        }

        innerDict[canonicalDeeperKey.Value] = convertResult.Value;
        outerDict[canonicalSegmentKey.Value] = (IReadOnlyDictionary<string, object>)innerDict;

        try
        {
            attributes.Set(parentAttrCode, (IReadOnlyDictionary<string, object>)outerDict);
        }
        catch (ArgumentException)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"Invalid value for attribute '{fullPath}'."));
        }

        return ApplyResult.Ok;
    }

    private static ApplyResult ApplyDotNotationRemove(
        string path,
        AttributeValueCollection attributes,
        IReadOnlyAttributeSchema schema)
    {
        var dotIndex = path.IndexOf('.', StringComparison.Ordinal);
        var parentPathRaw = path[..dotIndex];
        var subPathRaw = path[(dotIndex + 1)..];

        if (!AttributeCode.TryCreate(parentPathRaw, out var parentAttrName))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Invalid attribute path: '{path}'."));
        }

        if (!schema.AttributeDefinitions.TryGetValue(parentAttrName, out var parentDefinition))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Attribute '{parentPathRaw}' is not defined in the schema."));
        }

        if (parentDefinition.AttributeType is not ComplexAttributeType complexType)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Attribute '{parentPathRaw}' is not a complex type and does not support dot-notation paths."));
        }

        if (!complexType.TryGetProperty(subPathRaw, out var canonicalSubKey, out _))
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Sub-attribute '{subPathRaw}' is not defined on '{parentPathRaw}'."));
        }

        if (!attributes.TryGet(parentDefinition.Code, out var existingAttr) ||
            existingAttr.UntypedValue is not IReadOnlyDictionary<string, object> existingDict)
        {
            return ApplyResult.Ok;
        }

        var updatedDict = new Dictionary<string, object>(existingDict, StringComparer.OrdinalIgnoreCase);
        _ = updatedDict.Remove(canonicalSubKey.Value);

        if (updatedDict.Count == 0)
        {
            return RemoveAttribute(parentDefinition.Code, attributes);
        }

        try
        {
            attributes.Set(parentDefinition.Code, (IReadOnlyDictionary<string, object>)updatedDict);
        }
        catch (ArgumentException)
        {
            return ApplyResult.FromError(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                $"Invalid operation removing sub-attribute '{path}'."));
        }

        return ApplyResult.Ok;
    }

    private static Dictionary<string, object> ReadExistingComplexDict(
        AttributeCode parentAttrCode,
        AttributeValueCollection attributes)
    {
        if (attributes.TryGet(parentAttrCode, out var existingAttr) &&
            existingAttr.UntypedValue is IReadOnlyDictionary<string, object> existingDict)
        {
            return new Dictionary<string, object>(existingDict, StringComparer.OrdinalIgnoreCase);
        }

        return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    }

    private static Result<object, ScimOperationResult> ConvertJsonValueForSubType(JsonElement value, AttributeType subAttrType, string path)
    {
        if (subAttrType is ScalarAttributeType scalarType)
        {
            var converted = ConvertScalarSubValue(value, scalarType.DataType);
            if (converted is null)
            {
                return Result.Create(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                    $"Invalid value type for sub-attribute '{path}'."));
            }

            return converted;
        }

        if (subAttrType is ComplexAttributeType subComplex && value.ValueKind == JsonValueKind.Object)
        {
            var dict = ConvertComplexSubDict(value, subComplex);
            if (dict is null)
            {
                return Result.Create(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                    $"Invalid complex value for sub-attribute '{path}'."));
            }

            return dict;
        }

        if (subAttrType is ListAttributeType subList && value.ValueKind == JsonValueKind.Array)
        {
            var list = ConvertListSubList(value, subList);
            if (list is null)
            {
                return Result.Create(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                    $"Invalid list value for sub-attribute '{path}'."));
            }

            return list;
        }

        return Result.Create(ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidValue,
            $"Invalid value type for sub-attribute '{path}'."));
    }

    private static object? ConvertScalarSubValue(JsonElement element, ScalarDataType dataType) =>
        dataType switch
        {
            ScalarDataType.Boolean when ScimRequestMapper.TryParseLenientBoolean(element, out var boolValue) => (object)boolValue,
            ScalarDataType.Integer when element.ValueKind == JsonValueKind.Number => element.TryGetInt32(out var i) ? (object)i : null,
            ScalarDataType.Decimal when element.ValueKind == JsonValueKind.Number => element.TryGetDecimal(out var dec) ? (object)dec : null,
            ScalarDataType.String when element.ValueKind == JsonValueKind.String => element.GetString()!,
            ScalarDataType.Date when element.ValueKind == JsonValueKind.String =>
                DateOnly.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? (object)d : null,
            ScalarDataType.DateTime when element.ValueKind == JsonValueKind.String =>
                DateTimeOffset.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? (object)dt : null,
            _ => null
        };

    private static Dictionary<string, object>? ConvertComplexSubDict(JsonElement element, ComplexAttributeType complexType)
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        foreach (var prop in element.EnumerateObject())
        {
            if (!complexType.TryGetProperty(prop.Name, out var canonicalKey, out var propEntry))
            {
                return null;
            }

            var converted = ConvertComplexSubPropertyValue(prop.Value, propEntry.Type);
            if (converted is null)
            {
                return null;
            }

            result[canonicalKey!.Value] = converted;
        }

        return result;
    }

    // A schema-defined complex sub-attribute can itself hold a nested complex or list value (the request
    // mapper used by POST/PUT already accepts this, via ConvertJsonValueByType); recurse the same way here so
    // PATCH "add" can create the same entries that POST/PUT can.
    private static object? ConvertComplexSubPropertyValue(JsonElement value, AttributeType subAttrType) =>
        subAttrType switch
        {
            ScalarAttributeType scalarPropType => ConvertScalarSubValue(value, scalarPropType.DataType),
            ComplexAttributeType nestedComplex when value.ValueKind == JsonValueKind.Object =>
                ConvertComplexSubDict(value, nestedComplex),
            ListAttributeType nestedList when value.ValueKind == JsonValueKind.Array =>
                ConvertListSubList(value, nestedList),
            _ => null
        };

    private static List<object>? ConvertListSubList(JsonElement element, ListAttributeType listType)
    {
        var result = new List<object>();

        foreach (var item in element.EnumerateArray())
        {
            if (listType.ElementType is ComplexAttributeType elemComplex)
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }

                var dict = ConvertComplexSubDict(item, elemComplex);
                if (dict is null)
                {
                    return null;
                }

                result.Add(dict);
            }
            else if (listType.ElementType is ScalarAttributeType elemScalar)
            {
                var converted = ConvertScalarSubValue(item, elemScalar.DataType);
                if (converted is null)
                {
                    return null;
                }

                result.Add(converted);
            }
            else
            {
                return null;
            }
        }

        return result;
    }
}
