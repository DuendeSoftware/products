// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Models;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Filtering;
using Duende.Storage.Internal.Filtering.Expressions;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.Sorting;
using SearchExpression = Duende.IdentityServer.Models.SearchExpression;

namespace Duende.IdentityServer.Internal;

/// <summary>
/// The query model of one admin entity: its built-in fields by public name (case-insensitive), the
/// storage field of each typed sort field, and, through the entity's schema, its queryable extended
/// attributes. Turns the <see cref="SearchExpression"/> and <see cref="SortBy{TField}"/> of a
/// <see cref="QueryRequest{TFilter, TSort}"/> into a storage filter and sort, and reports every filter or
/// sort it can't apply as an <see cref="InvalidQueryException"/>.
/// </summary>
/// <remarks>
/// A name in an expression or attribute sort is looked up as a built-in field first; only if no built-in
/// field has that name is it looked up in the schema. Extended attributes are indexed under their bare
/// attribute code, exactly like built-in fields, so a schema attribute whose name collides with a
/// built-in field is shadowed by the built-in field.
/// </remarks>
/// <remarks>
/// When no <c>builtInResolver</c> is supplied, every entity's built-in fields automatically include
/// <see cref="SystemFields.CreatedAttributeName"/> and <see cref="SystemFields.LastUpdatedAttributeName"/>,
/// mapped to <see cref="SystemFields.CreatedAtField"/> and <see cref="SystemFields.LastUpdatedAtField"/>.
/// An entity that supplies its own <c>builtInResolver</c> (groups and user profiles) is left alone: both
/// resolvers already map these names to the same system fields.
/// </remarks>
/// <typeparam name="TSort">The typed sort field enum of the entity.</typeparam>
internal sealed class AdminQueryModel<TSort> where TSort : struct, Enum
{
    private readonly string _entityNoun;
    private readonly Dictionary<string, Field> _builtInFields;
    private readonly Func<TSort, Field> _sortField;
    private readonly IQueryAttributeTypeResolver? _builtInResolver;

    /// <param name="entityNoun">The entity name used in error messages, e.g. <c>client</c>.</param>
    /// <param name="builtInFields">The built-in fields an expression can name, by public name.</param>
    /// <param name="sortField">The storage field of each typed sort field.</param>
    /// <param name="builtInResolver">
    /// Resolves built-in names instead of <paramref name="builtInFields"/>, for an entity whose own resolver
    /// already maps names (including system fields) to <see cref="Field"/>s and raises an
    /// <see cref="InvalidQueryException"/> directly, with the right <see cref="InvalidQueryReason"/> and
    /// <see cref="InvalidQueryException.Field"/> already set, so it needs no further classification here.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="builtInFields"/> already defines <see cref="SystemFields.CreatedAttributeName"/> or
    /// <see cref="SystemFields.LastUpdatedAttributeName"/>, and <paramref name="builtInResolver"/> is
    /// <see langword="null"/>. Those names are reserved for the system fields and can't be overridden.
    /// </exception>
    public AdminQueryModel(
        string entityNoun,
        IReadOnlyDictionary<string, Field> builtInFields,
        Func<TSort, Field> sortField,
        IQueryAttributeTypeResolver? builtInResolver = null)
    {
        _entityNoun = entityNoun;
        _builtInFields = new Dictionary<string, Field>(builtInFields, StringComparer.OrdinalIgnoreCase);
        _sortField = sortField;
        _builtInResolver = builtInResolver;

        if (builtInResolver is null)
        {
            AddSystemField(SystemFields.CreatedAttributeName, SystemFields.CreatedAtField);
            AddSystemField(SystemFields.LastUpdatedAttributeName, SystemFields.LastUpdatedAtField);
        }
    }

    private void AddSystemField(string name, Field field)
    {
        if (_builtInFields.ContainsKey(name))
        {
            throw new ArgumentException(
                $"'{name}' is a reserved system field name and can't be supplied as a built-in {_entityNoun} field.",
                "builtInFields");
        }

        _builtInFields[name] = field;
    }

    /// <summary>
    /// Translates a search expression into a storage filter.
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <param name="schema">
    /// The schema whose queryable attributes the expression may name, or <see langword="null"/> when it may
    /// only name built-in fields.
    /// </param>
    /// <param name="noSchemaReason">Why attributes can't be used when <paramref name="schema"/> is null.</param>
    /// <param name="parse">Parses the expression text; defaults to the generic filter parser.</param>
    /// <param name="noSchemaInvalidReason">
    /// The <see cref="InvalidQueryReason"/> reported for an unknown name when <paramref name="schema"/> is
    /// null, e.g. <see cref="InvalidQueryReason.SchemaTypeRequired"/> for identity providers.
    /// </param>
    /// <exception cref="InvalidQueryException">The expression can't be applied.</exception>
    public IQueryFilterExpression TranslateExpression(
        SearchExpression expression,
        IReadOnlyAttributeSchema? schema,
        string? noSchemaReason = null,
        Func<string, FilterExpression>? parse = null,
        InvalidQueryReason noSchemaInvalidReason = InvalidQueryReason.NotSupported)
    {
        var resolver = new Resolver(this, schema, noSchemaReason, noSchemaInvalidReason);
        try
        {
            var parsed = (parse ?? FilterExpressionParser.Parse)(expression.Value);
            return new FilterTranslator(resolver).Translate(parsed);
        }
        catch (FilterParseException ex)
        {
            throw new InvalidQueryException(InvalidQueryReason.InvalidExpression, resolver.LastName, resolver.ToPublicMessage(ex.Message), ex);
        }
        catch (NotSupportedException ex)
        {
            throw new InvalidQueryException(InvalidQueryReason.InvalidExpression, resolver.LastName, resolver.ToPublicMessage(ex.Message), ex);
        }
    }

    /// <summary>
    /// Resolves the sort of a request to a storage sort, or <paramref name="defaultSort"/> when the request
    /// has none.
    /// </summary>
    /// <exception cref="InvalidQueryException">The sort names an attribute that can't be sorted on.</exception>
    public SortParameter ResolveSort(
        SortBy<TSort>? sort,
        IReadOnlyAttributeSchema? schema,
        SortParameter defaultSort,
        string? noSchemaReason = null,
        InvalidQueryReason noSchemaInvalidReason = InvalidQueryReason.NotSupported)
    {
        if (sort is null)
        {
            return defaultSort;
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
                throw new InvalidQueryException(InvalidQueryReason.NotSupported, typedField.ToString(), $"'{typedField}' is not a {_entityNoun} sort field.");
            }

            return new SortParameter(_sortField(typedField), direction);
        }

        var name = sort.Attribute!.Value;
        var resolver = new Resolver(this, schema, noSchemaReason, noSchemaInvalidReason);
        var field = resolver.ResolveOrThrow(name);
        if (!resolver.LastWasSchemaAttribute
            && !Enum.GetValues<TSort>().Any(f => _sortField(f).Path == field.Path))
        {
            // The name resolved to a built-in field (not a schema attribute, since schema attributes can't
            // collide with a built-in field name), but only the typed sort fields can be sorted on.
            throw new InvalidQueryException(InvalidQueryReason.AttributeNotSortable, name, $"'{name}' is a built-in {_entityNoun} field that can't be sorted on. Sortable fields: {string.Join(", ", Enum.GetNames<TSort>())}.");
        }

        if (field.IsMultiValued)
        {
            throw new InvalidQueryException(InvalidQueryReason.AttributeNotSortable, name, $"'{name}' can't be used to sort {_entityNoun} queries: it can hold more than one value.");
        }

        return new SortParameter(field, direction);
    }

    private sealed class Resolver(AdminQueryModel<TSort> model, IReadOnlyAttributeSchema? schema, string? noSchemaReason, InvalidQueryReason noSchemaInvalidReason = InvalidQueryReason.NotSupported)
        : IQueryAttributeTypeResolver
    {
        private readonly Dictionary<string, string> _publicNameByPath = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The last name resolved, i.e. the field an error raised while translating is about.</summary>
        public string? LastName { get; private set; }

        /// <summary>
        /// Whether the field <see cref="ResolveOrThrow"/> last returned came from the entity's schema
        /// (an extended attribute) rather than a built-in field. Extended attributes are indexed under
        /// their bare attribute code, so this can't be told apart from a built-in field by path alone.
        /// </summary>
        public bool LastWasSchemaAttribute { get; private set; }

        public Field ResolveField(string attributePath) => ResolveOrThrow(attributePath);

        public Field ResolveOrThrow(string name)
        {
            LastName = name;
            LastWasSchemaAttribute = false;

            if (model._builtInResolver is { } builtInResolver)
            {
                var resolved = builtInResolver.ResolveField(name.Trim());
                _publicNameByPath[resolved.Path] = name;
                return resolved;
            }

            if (model._builtInFields.TryGetValue(name.Trim(), out var builtIn))
            {
                _publicNameByPath[builtIn.Path] = name;
                return builtIn;
            }

            if (schema is null)
            {
                throw new InvalidQueryException(noSchemaInvalidReason, name,
                    $"'{name}' is not a {model._entityNoun} field. {noSchemaReason ?? SupportedFields()}".TrimEnd());
            }

            var field = AttributeTypeResolver.ResolveSchemaAttribute(
                schema.AttributeDefinitions, name, name.Trim(), model._entityNoun);
            _publicNameByPath[field.Path] = name;
            LastWasSchemaAttribute = true;
            return field;
        }

        /// <summary>
        /// Replaces storage field paths in a Storage error message with the names the caller wrote.
        /// </summary>
        public string ToPublicMessage(string message)
        {
            foreach (var (path, publicName) in _publicNameByPath)
            {
                message = message.Replace($"'{path}'", $"'{publicName}'", StringComparison.OrdinalIgnoreCase);
            }

            return message;
        }

        private string SupportedFields() =>
            $"Built-in {model._entityNoun} fields: {string.Join(", ", model._builtInFields.Keys)}.";
    }
}
