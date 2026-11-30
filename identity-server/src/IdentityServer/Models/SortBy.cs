// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


#nullable enable

namespace Duende.IdentityServer.Models;

/// <summary>
/// Specifies sort criteria for a query.
/// </summary>
public abstract record SortBy
{
    /// <summary>The sort direction.</summary>
    public SortDirection Direction { get; }

    private SortBy(SortDirection direction) => Direction = direction;

    /// <summary>
    /// Converts this sort criteria to its Duende.Storage equivalent. Implemented per subtype so
    /// <see cref="Internal.StorageMapping"/> doesn't need reflection or a type switch over the
    /// closed set of subtypes, which isn't possible for the open-generic <see cref="SortByField{TField}"/>.
    /// </summary>
    internal abstract StorageSortBy ToStorageSortBy();

    private protected static StorageSortDirection ToStorageDirection(SortDirection direction) => direction switch
    {
        SortDirection.Ascending => StorageSortDirection.Ascending,
        SortDirection.Descending => StorageSortDirection.Descending,
        _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, null)
    };

    /// <summary>
    /// Sort by a named attribute (for dynamic/EAV entities).
    /// </summary>
    public static SortByAttributeCode Attribute(Duende.IdentityServer.DataExtensions.AttributeCode code, SortDirection direction = SortDirection.Ascending) => new(code, direction);

    /// <summary>
    /// Sort by a typed sort field enum value (for fixed-schema entities).
    /// </summary>
    public static SortByField<TField> Field<TField>(TField field, SortDirection direction = SortDirection.Ascending)
        where TField : struct, Enum => new(field, direction);

    /// <summary>
    /// Sorts ascending by a typed sort field enum value.
    /// </summary>
    public static SortByField<TField> Ascending<TField>(TField field)
        where TField : struct, Enum => new(field, SortDirection.Ascending);

    /// <summary>
    /// Sorts descending by a typed sort field enum value.
    /// </summary>
    public static SortByField<TField> Descending<TField>(TField field)
        where TField : struct, Enum => new(field, SortDirection.Descending);

    /// <summary>
    /// Sort by a named extended attribute, identified by its schema <see cref="Duende.IdentityServer.DataExtensions.AttributeDefinition"/> (or,
    /// through its implicit conversion, a <see cref="Duende.IdentityServer.DataExtensions.TypedAttributeDefinition{T}"/>).
    /// </summary>
    public static SortByAttributeCode Attribute(Duende.IdentityServer.DataExtensions.AttributeDefinition definition, SortDirection direction = SortDirection.Ascending) =>
        new(definition is null ? throw new ArgumentNullException(nameof(definition)) : definition.Code, direction);

    /// <summary>Sort by a named attribute code.</summary>
    public sealed record SortByAttributeCode : SortBy
    {
        /// <summary>The attribute code to sort by.</summary>
        public Duende.IdentityServer.DataExtensions.AttributeCode Code { get; }

        internal SortByAttributeCode(Duende.IdentityServer.DataExtensions.AttributeCode code, SortDirection direction) : base(direction) => Code = code;

        internal override StorageSortBy ToStorageSortBy() =>
            StorageSortBy.Attribute(Code.Value, ToStorageDirection(Direction));
    }

    /// <summary>Sort by a typed enum field.</summary>
    public sealed record SortByField<TField> : SortBy where TField : struct, Enum
    {
        /// <summary>The sort field.</summary>
        public TField Field { get; }

        internal SortByField(TField field, SortDirection direction) : base(direction) => Field = field;

        internal override StorageSortBy ToStorageSortBy() =>
            StorageSortBy.Field(Field, ToStorageDirection(Direction));
    }
}

/// <summary>
/// Specifies the single sort key of a typed query: either one built-in field from
/// <typeparamref name="TField"/>, or one queryable, single-valued extended attribute.
/// </summary>
/// <remarks>
/// Assign a <typeparamref name="TField"/> value (ascending), <see cref="SortBy.Field{TField}"/>,
/// or <see cref="SortBy.Attribute(Duende.IdentityServer.DataExtensions.AttributeDefinition, SortDirection)"/>; each converts implicitly.
/// </remarks>
/// <typeparam name="TField">The typed sort field enum of the entity.</typeparam>
#pragma warning disable CA1000 // Do not declare static members on generic types: implicit operators require static members
#pragma warning disable CA2225 // Named alternates are SortBy.Field<TField>() and SortBy.Attribute()
public sealed class SortBy<TField> where TField : struct, Enum
{
    private SortBy(TField? field, Duende.IdentityServer.DataExtensions.AttributeCode? attribute, SortDirection direction)
    {
        Field = field;
        Attribute = attribute;
        Direction = direction;
    }

    /// <summary>The built-in sort field, or <see langword="null"/> when sorting by an attribute.</summary>
    public TField? Field { get; }

    /// <summary>The extended attribute to sort by, or <see langword="null"/> when sorting by a built-in field.</summary>
    public Duende.IdentityServer.DataExtensions.AttributeCode? Attribute { get; }

    /// <summary>The sort direction.</summary>
    public SortDirection Direction { get; }

    /// <summary>Sorts ascending by a built-in field.</summary>
    public static implicit operator SortBy<TField>(TField field) => new(field, null, SortDirection.Ascending);

    /// <summary>Sorts by a built-in field in the given direction.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(sort))]
    public static implicit operator SortBy<TField>?(SortBy.SortByField<TField>? sort) =>
        sort is null ? null : new(sort.Field, null, sort.Direction);

    /// <summary>Sorts by an extended attribute in the given direction.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(sort))]
    public static implicit operator SortBy<TField>?(SortBy.SortByAttributeCode? sort) =>
        sort is null ? null : new(null, sort.Code, sort.Direction);
}
#pragma warning restore CA2225
#pragma warning restore CA1000
