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
internal sealed class RoleAdmin(RoleRepository roleRepository, ILogger<RoleAdmin> logger, UserManagementLicenseValidator licenseValidator) : IRoleAdmin
{
    public async Task<SaveResult<RoleId>> CreateAsync(CreateRole dto, Ct ct)
    {
        if (!licenseValidator.ValidateRolesAndGroups())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Roles and Groups feature.");
        }

        if (!TryValidate(dto.Name, dto.Description, out var name, out var description, out var validationError))
        {
            return SaveResult.Failure<RoleId>(validationError);
        }

        // Check if a role with this name already exists
        var existing = await roleRepository.TryReadAsync(name, ct);
        if (existing.HasValue)
        {
            logger.RoleCreateDuplicateName(LogLevel.Warning, name.Value);
            return SaveResult.Failure<RoleId>(StorageError.AlreadyExists("Role", name.Value, nameof(dto.Name)));
        }

        // Create the domain entity
        var role = Role.Create(name);

        // Apply optional fields
        if (description is not null)
        {
            role.SetDescription(description);
        }

        // Persist
        var result = await roleRepository.CreateAsync(role, ct);

        if (result == CreateResult.Success)
        {
            logger.RoleCreateSucceeded(LogLevel.Information, role.Id);
            return SaveResult.Success(role.Id, (DataVersion)(1));
        }

        return result switch
        {
            CreateResult.AlreadyExists => SaveResult.Failure<RoleId>(StorageError.AlreadyExists("Role", name.Value, nameof(dto.Name))),
            CreateResult.KeyConflict => SaveResult.Failure<RoleId>(StorageError.DuplicateValue(nameof(dto.Name), name.Value)),
            _ => throw new InvalidOperationException($"Unknown value {result}")
        };
    }

    public async Task<GetResult<RoleConfiguration>> GetAsync(RoleId id, Ct ct)
    {
        var result = await roleRepository.TryReadAsync(id, ct);

        if (!result.HasValue)
        {
            logger.RoleNotFound(LogLevel.Warning, id);
            return GetResult.NotFound<RoleConfiguration>();
        }

        return GetResult.Found(ToDto(result.Value.Role, result.Value.Timestamps), (DataVersion)(result.Value.Version));
    }

    public async Task<SaveResult<RoleId>> UpdateAsync(RoleId id, UpdateRole dto, DataVersion expectedVersion, Ct ct)
    {
        if (!licenseValidator.ValidateRolesAndGroups())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Roles and Groups feature.");
        }

        if (!TryValidate(dto.Name, dto.Description, out var name, out var description, out var validationError))
        {
            return SaveResult.Failure<RoleId>(validationError);
        }

        // Load existing role
        var existing = await roleRepository.TryReadAsync(id, ct);
        if (!existing.HasValue)
        {
            logger.RoleNotFound(LogLevel.Warning, id);
            return SaveResult.Failure<RoleId>(StorageError.NotFound("Role", id.ToString()));
        }

        var (role, currentVersion, _) = existing.Value;

        // Apply DTO to entity (full replacement: null clears the value)
        role.SetName(name);
        role.SetDescription(description);

        // Persist
        var result = await roleRepository.UpdateAsync(role, expectedVersion.Value, ct);

        if (result == UpdateResult.Success)
        {
            logger.RoleUpdateSucceeded(LogLevel.Information, id);
            return SaveResult.Success(role.Id, (DataVersion)(currentVersion + 1));
        }

        if (result == UpdateResult.UnexpectedVersion)
        {
            logger.RoleUpdateVersionConflict(LogLevel.Warning, id);
            return SaveResult.Failure<RoleId>(StorageError.VersionConflict());
        }

        return result switch
        {
            UpdateResult.DoesNotExist => SaveResult.Failure<RoleId>(StorageError.NotFound("Role", id.ToString())),
            UpdateResult.KeyConflict => SaveResult.Failure<RoleId>(StorageError.DuplicateValue(nameof(dto.Name), name.Value)),
            _ => throw new InvalidOperationException($"Unknown value {result}")
        };
    }

    public async Task<SaveResult<RoleId>> DeleteAsync(RoleId id, Ct ct)
    {
        if (!licenseValidator.ValidateRolesAndGroups())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Roles and Groups feature.");
        }
        // Check existence
        var existing = await roleRepository.TryReadAsync(id, ct);
        if (!existing.HasValue)
        {
            logger.RoleDeleteNotFound(LogLevel.Warning, id);
            return SaveResult.Failure<RoleId>(StorageError.NotFound("Role", id.ToString()));
        }

        // Delete via repository
        var result = await roleRepository.DeleteAsync(id, ct);

        if (result == DeleteResult.Success)
        {
            logger.RoleDeleteSucceeded(LogLevel.Information, id);
            return SaveResult.Success(id, (DataVersion)(0));
        }

        throw new InvalidOperationException("Unexpected DeleteResult " + result);
    }

    public async Task<QueryResult<RoleListItem>> QueryAsync(QueryRequest<RoleFilter, RoleSortField> request, Ct ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var result = await StorageMapping.ExecuteQueryAsync(() => roleRepository.QueryAsync(request.Filter, request.Sort, request.Range.ToStorage(), ct));

        logger.RoleQueryExecuted(LogLevel.Debug);
        return result.ConvertTo(item => ToListDto(item.Role, item.Timestamps)).ToModel(request.Range);
    }

    private static bool TryValidate(
        string name,
        string? description,
        out RoleName validName,
        out RoleDescription? validDescription,
        out StorageError error)
    {
        validName = default!;
        validDescription = null;
        error = default!;

        if (!RoleName.TryCreate(name, out var parsedName, out var nameErrors))
        {
            error = StorageError.ValidationFailed(string.Join("; ", nameErrors), nameof(CreateRole.Name));
            return false;
        }

        if (description is not null)
        {
            if (!RoleDescription.TryCreate(description, out var parsedDescription, out var descriptionErrors))
            {
                error = StorageError.ValidationFailed(string.Join("; ", descriptionErrors), nameof(CreateRole.Description));
                return false;
            }

            validDescription = parsedDescription;
        }

        validName = parsedName;
        return true;
    }

    private static RoleConfiguration ToDto(Role role, EntityTimestamps timestamps) =>
        new()
        {
            Name = role.Name.Value,
            Description = role.Description?.Value,
            Created = timestamps.Created,
            LastUpdated = timestamps.LastUpdated
        };

    private static RoleListItem ToListDto(Role role, EntityTimestamps timestamps) =>
        new()
        {
            Id = role.Id,
            Name = role.Name,
            Description = role.Description,
            Created = timestamps.Created,
            LastUpdated = timestamps.LastUpdated
        };
}
