// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.UserManagement.Internal.Services;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Scim.Internal.Endpoints.Users;
using Duende.UserManagement.Scim.Internal.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Duende.UserManagement.Scim.Internal.Endpoints.Metadata;

/// <summary>
/// Handles GET /scim/Schemas and GET /scim/Schemas/{id} (RFC 7644 §4).
/// Returns SCIM schema definitions including dynamic user profile attributes.
/// </summary>
internal sealed class SchemasEndpoint
{
    private readonly ScimCapabilityResolver _capabilities;
    private readonly ScimEndpointOptions _options;
    private readonly IUserProfileAdmin? _profileAdmin;
    private readonly IScimSchemaMapper _schemaMapper;
    private readonly IServerUrls _serverUrls;
    private readonly ILogger<SchemasEndpoint> _logger;

    public SchemasEndpoint(
        ScimCapabilityResolver capabilities,
        IServerUrls serverUrls,
        IScimSchemaMapper schemaMapper,
        IOptions<ScimEndpointOptions> options,
        ILogger<SchemasEndpoint> logger)
        : this(capabilities, serverUrls, schemaMapper, options, logger, profileAdmin: null)
    {
    }

    public SchemasEndpoint(
        ScimCapabilityResolver capabilities,
        IServerUrls serverUrls,
        IScimSchemaMapper schemaMapper,
        IOptions<ScimEndpointOptions> options,
        ILogger<SchemasEndpoint> logger,
        IUserProfileAdmin? profileAdmin)
    {
        _capabilities = capabilities;
        _serverUrls = serverUrls;
        _schemaMapper = schemaMapper;
        _options = options.Value;
        _logger = logger;
        _profileAdmin = profileAdmin;
    }

    /// <summary>GET /scim/Schemas — list all schemas.</summary>
    public async Task<IResult> HandleListAsync(HttpContext ctx, Ct ct)
    {
        _logger.ScimSchemasAccessed(LogLevel.Debug);

        var schemas = await BuildSchemasAsync(ctx, ct);
        var response = new ScimMetadataListResponse<ScimSchemaDefinition>
        {
            TotalResults = schemas.Count,
            Resources = schemas
        };
        return ScimResults.Ok(response);
    }

    /// <summary>GET /scim/Schemas/{id} — get a single schema by URN.</summary>
    public async Task<IResult> HandleGetAsync(string id, HttpContext ctx, Ct ct)
    {
        _logger.ScimSchemasAccessed(LogLevel.Debug);

        var schemas = await BuildSchemasAsync(ctx, ct);
        var match = schemas.Find(s =>
            string.Equals(s.Id, id, StringComparison.Ordinal));

        if (match is null)
        {
            return ScimResults.Error(404, "Schema not found.");
        }

        return ScimResults.Ok(match);
    }

    private async Task<List<ScimSchemaDefinition>> BuildSchemasAsync(HttpContext ctx, Ct ct)
    {
        var baseUrl = _serverUrls.Origin + (ctx.Request.PathBase.Value ?? string.Empty);
        var metadataRoute = _options.MetadataRoute.TrimStart('/');
        return
        [
            await BuildUserSchemaAsync(baseUrl, metadataRoute, ct),
            BuildGroupSchema(baseUrl, metadataRoute)
        ];
    }

    private async Task<ScimSchemaDefinition> BuildUserSchemaAsync(string baseUrl, string metadataRoute, Ct ct)
    {
        var schema = _profileAdmin is not null ? await _profileAdmin.GetSchemaAsync(ct) : null;

        // Fixed SCIM User attributes (RFC 7643 §4.1)
        var attributes = new Dictionary<string, ScimSchemaAttribute>(StringComparer.OrdinalIgnoreCase)
        {
            [ScimConstants.Attributes.UserName] = new()
            {
                Name = ScimConstants.Attributes.UserName,
                Type = ScimConstants.DataTypes.String,
                MultiValued = false,
                Description = "Unique identifier for the User, typically used by the user to directly authenticate.",
                Required = true,
                CaseExact = false,
                Mutability = ScimConstants.MutabilityValues.ReadWrite,
                Returned = ScimConstants.ReturnedValues.Default,
                Uniqueness = ScimConstants.UniquenessValues.Server
            },
            ["active"] = new()
            {
                Name = "active",
                Type = ScimConstants.DataTypes.Boolean,
                MultiValued = false,
                Description = "A Boolean value indicating the User's administrative status.",
                Required = false,
                // No caseExact/uniqueness: RFC 7643 §2.3.2 says a boolean has no case
                // sensitivity or uniqueness, so these keys are omitted for this entry (see
                // ScimSchemaAttribute.CaseExact/Uniqueness, which are nullable for this reason).
                Mutability = ScimConstants.MutabilityValues.ReadWrite,
                Returned = ScimConstants.ReturnedValues.Default
            }
        };

        // Only include the password attribute if changePassword is supported
        if (_capabilities.ChangePasswordSupported)
        {
            attributes[ScimConstants.Attributes.Password] = new ScimSchemaAttribute
            {
                Name = ScimConstants.Attributes.Password,
                Type = ScimConstants.DataTypes.String,
                MultiValued = false,
                Description = "The User's cleartext password. Write-only.",
                Required = false,
                CaseExact = false,
                Mutability = ScimConstants.MutabilityValues.WriteOnly,
                Returned = ScimConstants.ReturnedValues.Never,
                Uniqueness = ScimConstants.UniquenessValues.None
            };
        }

        // Dynamic attributes from the user profile schema
        if (schema is not null)
        {
            foreach (var definition in schema.AttributeDefinitions.Values)
            {
                if (definition.Code.Value.Equals(ScimConstants.Attributes.Password, StringComparison.OrdinalIgnoreCase)
                    && !_capabilities.ChangePasswordSupported)
                {
                    continue;
                }

                // externalId is an RFC 7643 §3.1 common attribute, so it is not listed, like id and meta.
                if (definition.Code.Value.Equals(ScimConstants.ExternalIdAttributeName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // active is a fixed attribute (added above); a host's custom schema defining it
                // too must not produce a duplicate entry.
                if (definition.Code.Value.Equals("active", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var attribute = MapAttribute(_schemaMapper.Map(definition)) with { Name = definition.Code.Value };
                attributes[definition.Code.Value] = ApplyFixedAttributeRequirements(definition, attribute);
            }
        }

        return new ScimSchemaDefinition
        {
            Id = ScimConstants.UserSchemaUrn,
            Name = ScimConstants.ResourceTypes.User,
            Description = "User account.",
            Attributes = attributes.Values.ToArray(),
            Meta = new ScimMeta
            {
                ResourceType = ScimConstants.ResourceTypes.Schema,
                Location = $"{baseUrl}/{metadataRoute}/Schemas/{ScimConstants.UserSchemaUrn}"
            }
        };
    }

    private static ScimSchemaAttribute MapAttribute(ScimSchemaAttributeModel mapped) =>
        new()
        {
            Name = mapped.Name,
            Type = mapped.Type,
            MultiValued = mapped.MultiValued,
            Description = mapped.Description,
            Required = mapped.Required,
            CaseExact = mapped.CaseExact,
            Mutability = mapped.Mutability,
            Returned = mapped.Returned,
            Uniqueness = mapped.Uniqueness,
            SubAttributes = mapped.SubAttributes?.Select(MapAttribute).ToArray()
        };

    private static ScimSchemaAttribute ApplyFixedAttributeRequirements(AttributeDefinition definition, ScimSchemaAttribute attribute) =>
        definition.Code.Value.Equals(ScimConstants.Attributes.UserName, StringComparison.OrdinalIgnoreCase)
            ? attribute with
            {
                Name = ScimConstants.Attributes.UserName,
                Type = ScimConstants.DataTypes.String,
                MultiValued = false,
                SubAttributes = null,
                Required = true,
                Uniqueness = ScimConstants.UniquenessValues.Server,
                Mutability = ScimConstants.MutabilityValues.ReadWrite
            }
            : definition.Code.Value.Equals(ScimConstants.Attributes.Password, StringComparison.OrdinalIgnoreCase)
                ? attribute with
                {
                    Name = ScimConstants.Attributes.Password,
                    Mutability = ScimConstants.MutabilityValues.WriteOnly,
                    Returned = ScimConstants.ReturnedValues.Never
                }
                : attribute;

    private static ScimSchemaDefinition BuildGroupSchema(string baseUrl, string metadataRoute) =>
        new()
        {
            Id = ScimConstants.GroupSchemaUrn,
            Name = ScimConstants.ResourceTypes.Group,
            Description = "Group of users.",
            Attributes =
            [
                new ScimSchemaAttribute
                {
                    Name = "displayName",
                    Type = ScimConstants.DataTypes.String,
                    MultiValued = false,
                    Description = "A human-readable name for the Group.",
                    Required = true,
                    CaseExact = false,
                    Mutability = ScimConstants.MutabilityValues.ReadWrite,
                    Returned = ScimConstants.ReturnedValues.Default,
                    Uniqueness = ScimConstants.UniquenessValues.None
                },
                new ScimSchemaAttribute
                {
                    // externalId is caseExact per RFC 7643 §3.1/§4.2; GroupRepository.SearchFieldDefinitions.ExternalId
                    // stores and compares it case-sensitively to match.
                    Name = ScimConstants.Attributes.ExternalId,
                    Type = ScimConstants.DataTypes.String,
                    MultiValued = false,
                    Description = "A String that is an identifier for the resource as defined by the provisioning client.",
                    Required = false,
                    CaseExact = true,
                    Mutability = ScimConstants.MutabilityValues.ReadWrite,
                    Returned = ScimConstants.ReturnedValues.Default,
                    Uniqueness = ScimConstants.UniquenessValues.None
                },
                new ScimSchemaAttribute
                {
                    Name = "members",
                    Type = ScimConstants.DataTypes.Complex,
                    MultiValued = true,
                    Description = "A list of members of the Group.",
                    Required = false,
                    Mutability = ScimConstants.MutabilityValues.ReadWrite,
                    Returned = ScimConstants.ReturnedValues.Default,
                    Uniqueness = ScimConstants.UniquenessValues.None,
                    SubAttributes =
                    [
                        new ScimSchemaAttribute
                        {
                            Name = ScimConstants.Attributes.Value,
                            Type = ScimConstants.DataTypes.String,
                            Description = "Identifier of the member.",
                            CaseExact = false,
                            Mutability = ScimConstants.MutabilityValues.Immutable,
                            Returned = ScimConstants.ReturnedValues.Default,
                            Uniqueness = ScimConstants.UniquenessValues.None
                        },
                        new ScimSchemaAttribute
                        {
                            Name = "$ref",
                            Type = ScimConstants.DataTypes.Reference,
                            Description = "The URI of the SCIM resource.",
                            CaseExact = false,
                            Mutability = ScimConstants.MutabilityValues.Immutable,
                            Returned = ScimConstants.ReturnedValues.Default,
                            Uniqueness = ScimConstants.UniquenessValues.None
                        },
                        new ScimSchemaAttribute
                        {
                            Name = "display",
                            Type = ScimConstants.DataTypes.String,
                            Description = "A human-readable name for the member.",
                            CaseExact = false,
                            Mutability = ScimConstants.MutabilityValues.ReadOnly,
                            Returned = ScimConstants.ReturnedValues.Default,
                            Uniqueness = ScimConstants.UniquenessValues.None
                        },
                        new ScimSchemaAttribute
                        {
                            Name = ScimConstants.Attributes.Type,
                            Type = ScimConstants.DataTypes.String,
                            Description = "A label indicating the type of resource, e.g., 'User' or 'Group'.",
                            Required = false,
                            CaseExact = false,
                            CanonicalValues = ["User", "Group"],
                            Mutability = ScimConstants.MutabilityValues.Immutable,
                            Returned = ScimConstants.ReturnedValues.Default,
                            Uniqueness = ScimConstants.UniquenessValues.None
                        }
                    ]
                }
            ],
            Meta = new ScimMeta
            {
                ResourceType = ScimConstants.ResourceTypes.Schema,
                Location = $"{baseUrl}/{metadataRoute}/Schemas/{ScimConstants.GroupSchemaUrn}"
            }
        };
}
