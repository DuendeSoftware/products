// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Internal;
using Duende.IdentityServer.Models;
using Duende.Storage.Internal.Operations;
using Duende.UserManagement.Internal.Licensing;
using Duende.UserManagement.Membership.Internal.Storage;
using Microsoft.Extensions.Logging;

namespace Duende.UserManagement.Membership.Internal;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class GroupAdmin(GroupRepository groupRepository, ILogger<GroupAdmin> logger, UserManagementLicenseValidator licenseValidator) : IGroupAdmin
{
    public async Task<SaveResult<GroupId>> CreateAsync(CreateGroup dto, Ct ct)
    {
        if (!licenseValidator.ValidateRolesAndGroups())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Roles and Groups feature.");
        }

        if (!TryValidate(dto.Name, dto.Description, dto.ExternalId, out var name, out var description, out var externalId, out var validationError))
        {
            return SaveResult.Failure<GroupId>(validationError);
        }

        // Check if a group with this name already exists
        var existing = await groupRepository.TryReadAsync(name, ct);
        if (existing.HasValue)
        {
            logger.GroupCreateDuplicateName(LogLevel.Warning, name.Value);
            return SaveResult.Failure<GroupId>(StorageError.AlreadyExists("Group", name.Value, nameof(dto.Name)));
        }

        // Create the domain entity
        var group = Group.Create(name);

        // Apply optional fields
        if (description is not null)
        {
            group.SetDescription(description);
        }

        group.SetExternalId(externalId);

        // Persist
        var result = await groupRepository.CreateAsync(group, ct);

        if (result == CreateResult.Success)
        {
            logger.GroupCreateSucceeded(LogLevel.Information, group.Id);
            return SaveResult.Success(group.Id, (DataVersion)(1));
        }

        return result switch
        {
            CreateResult.AlreadyExists => SaveResult.Failure<GroupId>(StorageError.AlreadyExists("Group", name.Value, nameof(dto.Name))),
            CreateResult.KeyConflict => SaveResult.Failure<GroupId>(StorageError.DuplicateValue(nameof(dto.Name), name.Value)),
            _ => throw new InvalidOperationException($"Unknown value {result}")
        };
    }

    public async Task<GetResult<GroupConfiguration>> GetAsync(GroupId id, Ct ct)
    {
        var result = await groupRepository.TryReadAsync(id, ct);

        if (!result.HasValue)
        {
            logger.GroupNotFound(LogLevel.Warning, id);
            return GetResult.NotFound<GroupConfiguration>();
        }

        return GetResult.Found(ToDto(result.Value.Group, result.Value.Timestamps), (DataVersion)(result.Value.Version));
    }

    public async Task<SaveResult<GroupId>> UpdateAsync(GroupId id, UpdateGroup dto, DataVersion expectedVersion, Ct ct)
    {
        if (!licenseValidator.ValidateRolesAndGroups())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Roles and Groups feature.");
        }

        if (!TryValidate(dto.Name, dto.Description, dto.ExternalId, out var name, out var description, out var externalId, out var validationError))
        {
            return SaveResult.Failure<GroupId>(validationError);
        }

        // Load existing group
        var existing = await groupRepository.TryReadAsync(id, ct);
        if (!existing.HasValue)
        {
            logger.GroupNotFound(LogLevel.Warning, id);
            return SaveResult.Failure<GroupId>(StorageError.NotFound("Group", id.ToString()));
        }

        var (group, currentVersion, _) = existing.Value;

        // Apply DTO to entity (full replacement: null clears the value)
        group.SetName(name);
        group.SetDescription(description);
        group.SetExternalId(externalId);

        // Persist
        var result = await groupRepository.UpdateAsync(group, expectedVersion.Value, ct);

        if (result == UpdateResult.Success)
        {
            logger.GroupUpdateSucceeded(LogLevel.Information, id);
            return SaveResult.Success(group.Id, (DataVersion)(currentVersion + 1));
        }

        if (result == UpdateResult.UnexpectedVersion)
        {
            logger.GroupUpdateVersionConflict(LogLevel.Warning, id);
            return SaveResult.Failure<GroupId>(StorageError.VersionConflict());
        }

        return result switch
        {
            UpdateResult.DoesNotExist => SaveResult.Failure<GroupId>(StorageError.NotFound("Group", id.ToString())),
            UpdateResult.KeyConflict => SaveResult.Failure<GroupId>(StorageError.DuplicateValue(nameof(dto.Name), name.Value)),
            _ => throw new InvalidOperationException($"Unknown value {result}")
        };
    }

    public async Task<SaveResult<GroupId>> DeleteAsync(GroupId id, Ct ct)
    {
        if (!licenseValidator.ValidateRolesAndGroups())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Roles and Groups feature.");
        }
        // Check existence
        var existing = await groupRepository.TryReadAsync(id, ct);
        if (!existing.HasValue)
        {
            logger.GroupDeleteNotFound(LogLevel.Warning, id);
            return SaveResult.Failure<GroupId>(StorageError.NotFound("Group", id.ToString()));
        }

        // Delete via repository
        var result = await groupRepository.DeleteAsync(id, ct);

        if (result == DeleteResult.Success)
        {
            logger.GroupDeleteSucceeded(LogLevel.Information, id);
            return SaveResult.Success(id, (DataVersion)(0));
        }

        throw new InvalidOperationException("Unexpected DeleteResult " + result);
    }

    public async Task<QueryResult<GroupListItem>> QueryAsync(QueryRequest<GroupFilter, GroupSortField> request, Ct ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var result = await StorageMapping.ExecuteQueryAsync(() => groupRepository.QueryAsync(request.Filter, request.Sort, request.Range.ToStorage(), ct));

        logger.GroupQueryExecuted(LogLevel.Debug);
        return result.ConvertTo(item => ToListDto(item.Group, item.Timestamps)).ToModel(request.Range);
    }

    private static bool TryValidate(
        string name,
        string? description,
        string? externalId,
        out GroupName validName,
        out GroupDescription? validDescription,
        out GroupExternalId? validExternalId,
        out StorageError error)
    {
        validName = default!;
        validDescription = null;
        validExternalId = null;
        error = default!;

        if (!GroupName.TryCreate(name, out var parsedName, out var nameErrors))
        {
            error = StorageError.ValidationFailed(string.Join("; ", nameErrors), nameof(CreateGroup.Name));
            return false;
        }

        if (description is not null)
        {
            if (!GroupDescription.TryCreate(description, out var parsedDescription, out var descriptionErrors))
            {
                error = StorageError.ValidationFailed(string.Join("; ", descriptionErrors), nameof(CreateGroup.Description));
                return false;
            }

            validDescription = parsedDescription;
        }

        if (externalId is not null)
        {
            if (!GroupExternalId.TryCreate(externalId, out var parsedExternalId, out var externalIdErrors))
            {
                error = StorageError.ValidationFailed(string.Join("; ", externalIdErrors), nameof(CreateGroup.ExternalId));
                return false;
            }

            validExternalId = parsedExternalId;
        }

        validName = parsedName;
        return true;
    }

    private static GroupConfiguration ToDto(Group group, EntityTimestamps timestamps) =>
        new()
        {
            Name = group.Name.Value,
            Description = group.Description?.Value,
            ExternalId = group.ExternalId?.Value,
            Created = timestamps.Created,
            LastUpdated = timestamps.LastUpdated
        };

    private static GroupListItem ToListDto(Group group, EntityTimestamps timestamps) =>
        new()
        {
            Id = group.Id,
            Name = group.Name,
            Description = group.Description,
            ExternalId = group.ExternalId,
            Created = timestamps.Created,
            LastUpdated = timestamps.LastUpdated
        };
}
