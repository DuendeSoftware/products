// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Internal;
using Duende.IdentityServer.Models;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Querying.Sorting;
using Duende.UserManagement.Internal.Storage;

namespace Duende.UserManagement.Profiles.Internal.Storage;
#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class UserProfileRepository(
    IPartitionedStorageFactory partitionedStorageFactory,
    ISchemaStore schemaStore,
    UserRepository userRepository,
    AttributeValueReader attributeValueReader)
{
    internal enum Keys
    {
        SubjectId = 1,
    }

    private const string NoSchemaReason =
        "User profiles always have a schema (possibly empty), so this is never reported.";

    private Task<IReadOnlyAttributeSchema> GetSchemaAsync(Ct ct) => schemaStore.GetAsync(SchemaId.UserProfile, ct);

    internal async Task<CreateResult> CreateAsync(UserProfile profile, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var operations = await BuildCreateOperationsAsync(profile, ct);
        var result = await partitionedStorage.ExecuteBatchAsync(operations, [], ct);
        if (result.Success)
        {
            return CreateResult.Success;
        }

        var firstFailure = result.Results.First(r => r.Outcome is not OperationOutcome.Success).Outcome;
        return firstFailure switch
        {
            OperationOutcome.KeyConflict => CreateResult.KeyConflict,
            OperationOutcome.AlreadyExists => CreateResult.AlreadyExists,
            _ => CreateResult.ConcurrencyConflict
        };
    }

    internal async Task<(UserProfile UserProfile, int Version, EntityTimestamps Timestamps)?> TryReadAsync(UserSubjectId subjectId, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var result = await partitionedStorage.TryReadAsync(UserProfileDso.EntityType, DataStorageKey.Create(UserSubjectIdDskV1.Create(subjectId)), ct);
        return result.Found
            ? (ToEntity(result.Dso, await GetSchemaAsync(ct), EntityTimestamps.From(result)), result.Version.Value, EntityTimestamps.From(result))
            : null;
    }

    internal async Task<(UserProfile UserProfile, int Version, EntityTimestamps Timestamps)?> TryReadAsync(AttributeCode code, object value, Ct ct)
    {
        var schema = await GetSchemaAsync(ct);
        if (AttributeSearchFields.UniqueKey(schema, code, value) is not { } key)
        {
            return null;
        }

        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var result = await partitionedStorage.TryReadAsync(UserProfileDso.EntityType, key, ct);
        return result.Found
            ? (ToEntity(result.Dso, schema, EntityTimestamps.From(result)), result.Version.Value, EntityTimestamps.From(result))
            : null;
    }

    private UserProfile ToEntity(IDataStorageObject value, IReadOnlyAttributeSchema schema, EntityTimestamps timestamps) =>
        ToEntity(UserProfileDso.ToCurrent(value), schema, timestamps);

    internal async Task<UpdateResult> UpdateAsync(UserProfile profile, int expectedVersion, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var operations = await BuildUpdateOperationsAsync(profile, expectedVersion, ct);
        var result = await partitionedStorage.ExecuteBatchAsync(operations, [], ct);
        if (result.Success)
        {
            return UpdateResult.Success;
        }

        // Find the first failed operation across the batch
        var firstFailure = result.Results.First(r => r.Outcome is not OperationOutcome.Success).Outcome;
        return firstFailure switch
        {
            OperationOutcome.KeyConflict => UpdateResult.KeyConflict,
            OperationOutcome.DoesNotExist => UpdateResult.DoesNotExist,
            _ => UpdateResult.UnexpectedVersion
        };
    }

    internal async Task<IReadOnlyList<IStorageOperation>> CreateBatchOperationAsync(UserProfile profile, Ct ct) =>
        await BuildCreateOperationsAsync(profile, ct);

    internal static (CreateOperation AspectOp, UserDso.AspectRef AspectRef) CreateAspectBatchOperation(UserProfile profile)
    {
        var aspectOp = CreateOperation.For(
            profile.Id.Uuid,
            ToDso(profile),
            [
                DataStorageKey.Create(UserSubjectIdDskV1.Create(profile.SubjectId)),
                .. GetJsonKeys(profile)
            ],
            GetSearchFields(profile),
            Expiration.NoExpiration);
        var aspectRef = new UserDso.AspectRef(profile.Id.Uuid.Value, 1, UserProfileDso.EntityType.Id);
        return (aspectOp, aspectRef);
    }

    internal static UserDso.AspectRef GetAspectRef(UserProfile profile, int version) =>
        new(profile.Id.Uuid.Value, version, UserProfileDso.EntityType.Id);

    internal async Task<IReadOnlyList<IStorageOperation>> UpdateBatchOperationAsync(UserProfile profile, int expectedVersion, Ct ct) =>
        await BuildUpdateOperationsAsync(profile, expectedVersion, ct);

    internal static UpdateOperation UpdateAspectOnlyBatchOperation(UserProfile profile, int expectedVersion) =>
        UpdateOperation.For(
            profile.Id.Uuid,
            ToDso(profile),
            expectedVersion,
            [
                DataStorageKey.Create(UserSubjectIdDskV1.Create(profile.SubjectId)),
                .. GetJsonKeys(profile)
            ],
            GetSearchFields(profile),
            Expiration.NoExpiration);

    internal static DeleteOperation DeleteBatchOperation(UserSubjectId subjectId) =>
        DeleteOperation.ByKey(UserProfileDso.EntityType, DataStorageKey.Create(UserSubjectIdDskV1.Create(subjectId)));

    internal async Task<Duende.Storage.Internal.Querying.QueryResult<(UserProfile UserProfile, EntityTimestamps Timestamps)>> QueryAsync(
        Duende.IdentityServer.Models.FilterBy<UserProfileFilter>? filter, Duende.IdentityServer.Models.SortBy<UserProfileSortField>? sort, Duende.Storage.Internal.Pagination.DataRange? range, Ct ct)
    {
        var queryPartitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var schema = await GetSchemaAsync(ct);

        var queryFilter = BuildFilter(filter, schema);
        var sortParam = ResolveSort(sort, schema);
        var dataRange = range ?? Duende.Storage.Internal.Pagination.DataRange.FromPage(1, Duende.Storage.Internal.Pagination.DataRangeSize.Default);
        if (dataRange.TokenValue is not null && sortParam.IsEmpty)
        {
            throw new NotSupportedException("User profile continuation-token pagination requires a valid sort.");
        }

        var result = await queryPartitionedStorage.QueryAsync(
            UserProfileDso.EntityType,
            queryFilter,
            sortParam,
            dataRange,
            ct);

        return result.ConvertTo(envelope => (ToEntity(envelope.Value, schema, EntityTimestamps.From(envelope)), EntityTimestamps.From(envelope)));
    }

    /// <summary>
    /// The query model for one request: user profiles have no fixed built-in fields of their own, so every
    /// name (including the system fields <c>created_at</c> / <c>last_updated_at</c>) resolves through
    /// <see cref="AttributeTypeResolver"/>, which indexes extended attributes under their bare attribute
    /// code, exactly like every other admin entity.
    /// </summary>
    private static AdminQueryModel<UserProfileSortField> BuildQueryModel(IReadOnlyAttributeSchema schema) =>
        new(
            "user profile",
            new Dictionary<string, Field>(),
            field => field switch
            {
                UserProfileSortField.Active => new BooleanField(IsActiveFieldPath),
                UserProfileSortField.Created => SystemFields.CreatedAtField,
                UserProfileSortField.LastUpdated => SystemFields.LastUpdatedAtField,
                _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown sort field")
            },
            builtInResolver: new AttributeTypeResolver(schema.AttributeDefinitions));

    private static IQueryExpression BuildFilter(Duende.IdentityServer.Models.FilterBy<UserProfileFilter>? filter, IReadOnlyAttributeSchema schema)
    {
        if (filter?.SearchExpressionValue is { } expression)
        {
            var translated = BuildQueryModel(schema).TranslateExpression(expression, schema: null, NoSchemaReason);
            return Query.Where(AttributeTypeResolver.RewriteActiveComparisons(translated));
        }

        if (filter?.FilterValue?.Active is { } active)
        {
            return Query.Where(AttributeTypeResolver.RewriteActiveComparisons(
                new BooleanField(IsActiveFieldPath).Equals(active)));
        }

        return AllExpression.Instance;
    }

    /// <summary>
    /// Resolves a user profile sort. Doesn't reuse <see cref="AdminQueryModel{TSort}.ResolveSort"/>: that
    /// method only lets through the typed sort fields its <c>TSort</c> enum defines and whatever the schema
    /// resolves as an extended attribute, but user profiles must also allow sorting on
    /// <c>created_at</c>/<c>last_updated_at</c> by name even though <see cref="UserProfileSortField"/> has no
    /// member for them, so a schema attribute is instead recognized by actually being one, and the system
    /// fields are allowed explicitly.
    /// </summary>
    private static SortParameter ResolveSort(Duende.IdentityServer.Models.SortBy<UserProfileSortField>? sort, IReadOnlyAttributeSchema schema)
    {
        if (sort is null)
        {
            return SortParameter.Empty;
        }

        if (!Enum.IsDefined(sort.Direction))
        {
            var invalidDirectionField = sort.Field is { } sortField ? sortField.ToString() : sort.Attribute?.Value;
            throw new InvalidQueryException(InvalidQueryReason.NotSupported, invalidDirectionField, $"'{sort.Direction}' is not a supported sort direction.");
        }

        var direction = sort.Direction.ToStorageDirection();

        if (sort.Field is { } typedField)
        {
            if (!Enum.IsDefined(typedField))
            {
                throw new InvalidQueryException(InvalidQueryReason.NotSupported, typedField.ToString(), $"'{typedField}' is not a user profile sort field.");
            }

            return new SortParameter(typedField switch
            {
                UserProfileSortField.Active => new BooleanField(IsActiveFieldPath),
                UserProfileSortField.Created => SystemFields.CreatedAtField,
                UserProfileSortField.LastUpdated => SystemFields.LastUpdatedAtField,
                _ => throw new ArgumentOutOfRangeException(nameof(sort), typedField, "Unknown sort field")
            }, direction);
        }

        var name = sort.Attribute!.Value;
        var resolver = new AttributeTypeResolver(schema.AttributeDefinitions);
        var field = resolver.ResolveField(name.Trim());

        var isSchemaAttribute =
            AttributeCode.TryCreate(name.Trim().Split('.')[0], out var rootCode) &&
            schema.AttributeDefinitions.ContainsKey(rootCode);

        var isSortableSystemField =
            field.Path == new BooleanField(IsActiveFieldPath).Path ||
            field.Path == SystemFields.CreatedAtField.Path ||
            field.Path == SystemFields.LastUpdatedAtField.Path;

        if (!isSchemaAttribute && !isSortableSystemField)
        {
            throw new InvalidQueryException(InvalidQueryReason.AttributeNotSortable, name,
                $"'{name}' is a built-in user profile field that can't be sorted on. Sortable fields: {string.Join(", ", Enum.GetNames<UserProfileSortField>())}.");
        }

        if (field.IsMultiValued)
        {
            throw new InvalidQueryException(InvalidQueryReason.AttributeNotSortable, name,
                $"'{name}' can't be used to sort user profile queries: it can hold more than one value.");
        }

        return new SortParameter(field, direction);
    }

    private async Task<List<IStorageOperation>> BuildCreateOperationsAsync(UserProfile profile, Ct ct)
    {
        var existingUser = await userRepository.TryReadAsync(profile.SubjectId, ct);

        // The profile's active copy always follows the user record, not whatever the in-memory
        // UserProfile happened to default to. A brand-new user is active.
        profile.IsActive = existingUser?.User.IsActive ?? true;

        var (aspectOp, aspectRef) = CreateAspectBatchOperation(profile);

        IStorageOperation userOp = existingUser is var (user, userVersion)
            ? UserRepository.UpdateBatchOperation(UserRepository.AddOrUpdateAspectRef(user, aspectRef), userVersion)
            : UserRepository.CreateBatchOperation(profile.SubjectId, [aspectRef]);

        return [userOp, aspectOp];
    }

    private async Task<List<IStorageOperation>> BuildUpdateOperationsAsync(UserProfile profile, int expectedVersion, Ct ct)
    {
        var existingUser = await userRepository.TryReadAsync(profile.SubjectId, ct);

        // Keep the profile's active copy in step with the user record on every write.
        profile.IsActive = existingUser?.User.IsActive ?? true;

        var aspectOp = UpdateAspectOnlyBatchOperation(profile, expectedVersion);

        var aspectRef = GetAspectRef(profile, expectedVersion + 1);

        IStorageOperation userOp = existingUser is var (user, userVersion)
            ? UserRepository.UpdateBatchOperation(UserRepository.AddOrUpdateAspectRef(user, aspectRef), userVersion)
            : UserRepository.CreateBatchOperation(profile.SubjectId, [aspectRef]);

        return [userOp, aspectOp];
    }

    /// <summary>
    /// The reserved search field path that carries a copy of the user's active state on the
    /// profile record, so SCIM can filter and sort by it alongside profile attributes.
    /// A missing value means active (the profile was written before this field existed).
    /// </summary>
    internal const string IsActiveFieldPath = AttributeTypeResolver.ActiveFieldPath;

    private static UserProfileDso.V2 ToDso(UserProfile entity) => new(
        entity.Id.Uuid.Value,
        entity.SubjectId.Value,
        EavMapper.ToDsoList(entity.Schema, entity.Attributes.Values),
        entity.IsActive);

    private UserProfile ToEntity(UserProfileDso.V2 dso, IReadOnlyAttributeSchema schema, EntityTimestamps timestamps)
    {
        var subjectId = UserSubjectId.Load(dso.SubjectId);
        return UserProfile.Load(
            UserProfileId.Load(dso.Id),
            subjectId,
            schema,
            attributeValueReader.Read(dso.Attributes, schema, StoredAttributeOwner.ForUserProfile(subjectId)).Values,
            dso.IsActive,
            timestamps);
    }

    private static List<DataStorageKey> GetJsonKeys(UserProfile profile)
    {
        List<DataStorageKey> keys = [];

        foreach (var attribute in profile.Attributes.Values)
        {
            if (!profile.Schema.AttributeDefinitions.TryGetValue(attribute.Code, out var definition))
            {
                continue;
            }

            if (!definition.IsUnique)
            {
                continue;
            }

            var caseExact = definition.AttributeType is ScalarAttributeType { Casing: AttributeCasing.Sensitive };
            keys.Add(DataStorageKey.Create(AttributeValueDskV2.Create(definition.Code, attribute.UntypedValue, caseExact)));
        }

        return keys;
    }

    /// <summary>
    /// Returns the first error that prevents storing <paramref name="attributes"/> in a profile:
    /// a name not spelled exactly as in the schema, or a queryable value the search index can't hold.
    /// </summary>
    internal static string? ValidateAttributes(IReadOnlyAttributeSchema schema, IEnumerable<AttributeValue> attributes)
    {
        var attributeList = attributes as IReadOnlyCollection<AttributeValue> ?? [.. attributes];
        if (ValidateNames(schema, attributeList) is { } nameError)
        {
            return nameError;
        }

        if (AttributeValueCompliance.GetErrors(schema, attributeList) is { Count: > 0 } errors)
        {
            return string.Join("; ", errors);
        }

        _ = TryBuildSearchFields(schema, attributeList, isActive: true, out _, out var error);
        return error;
    }

    private static string? ValidateNames(IReadOnlyAttributeSchema schema, IEnumerable<AttributeValue> attributes)
    {
        foreach (var attribute in attributes)
        {
            if (!schema.AttributeDefinitions.TryGetValue(attribute.Code, out var definition))
            {
                continue;
            }

            if (!string.Equals(attribute.Code.Value, definition.Code.Value, StringComparison.Ordinal))
            {
                return $"Attribute '{attribute.Code.Value}' must be named '{definition.Code.Value}', as in the schema.";
            }

            if (ValidatePropertyNames(definition.AttributeType, attribute.UntypedValue, $"Attribute '{definition.Code.Value}'") is { } error)
            {
                return error;
            }
        }

        return null;
    }

    private static string? ValidatePropertyNames(AttributeType type, object? value, string location)
    {
        switch (type)
        {
            case ComplexAttributeType complex when value is IReadOnlyDictionary<string, object> dict:
                foreach (var (name, propertyValue) in dict)
                {
                    if (!complex.TryGetProperty(name, out var canonicalKey, out var property))
                    {
                        continue;
                    }

                    if (!string.Equals(name, canonicalKey.Value, StringComparison.Ordinal))
                    {
                        return $"{location}: property '{name}' must be named '{canonicalKey.Value}', as in the schema.";
                    }

                    if (ValidatePropertyNames(property.Type, propertyValue, $"{location}, property '{name}'") is { } error)
                    {
                        return error;
                    }
                }
                break;
            case ListAttributeType list when value is IReadOnlyList<object> items:
                for (var i = 0; i < items.Count; i++)
                {
                    if (ValidatePropertyNames(list.ElementType, items[i], $"{location}, entry {i}") is { } error)
                    {
                        return error;
                    }
                }
                break;
        }

        return null;
    }

    private static SearchFieldCollection GetSearchFields(UserProfile profile)
    {
        var error = ValidateNames(profile.Schema, profile.Attributes.Values);
        if (error is not null || !TryBuildSearchFields(profile.Schema, profile.Attributes.Values, profile.IsActive, out var fields, out error))
        {
            throw new ArgumentException(error, nameof(profile));
        }

        return fields!;
    }

    private static bool TryBuildSearchFields(
        IReadOnlyAttributeSchema schema, IEnumerable<AttributeValue> attributes, bool isActive,
        out SearchFieldCollection? fields, out string? error)
    {
        var materialized = attributes as IReadOnlyCollection<AttributeValue> ?? attributes.ToList();

        var builder = new SearchFieldsBuilder();
        builder.Add(new BooleanField(IsActiveFieldPath), isActive);

        if (!AttributeSearchFields.TryAdd(builder, pathPrefix: "", SchemaId.UserProfile, schema, materialized, out error))
        {
            fields = null;
            return false;
        }

        fields = builder.Build();
        return true;
    }
}
