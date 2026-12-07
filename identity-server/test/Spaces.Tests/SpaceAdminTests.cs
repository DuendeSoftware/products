// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.Spaces.Internal;
using Duende.Spaces.Internal.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.Sorting;
using Duende.Storage.Schema;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using PoolId = Duende.Storage.PoolId;

namespace Duende.Spaces;

public sealed class SpaceAdminTests : IAsyncLifetime
{
    private ServiceProvider _services = null!;
    private ISpaceAdmin _admin = null!;
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    private static readonly AttributeDefinition CompanyIdDef = new()
    {
        Code = AttributeCode.Create("company_id"),
        AttributeType = new ScalarAttributeType(ScalarDataType.String),
        IsUnique = true,
        IsQueryable = true
    };

    private static readonly AttributeDefinition ThemeDef = new()
    {
        Code = AttributeCode.Create("theme"),
        AttributeType = new ScalarAttributeType(ScalarDataType.String),
        IsUnique = false,
        IsQueryable = true
    };

    private static readonly AttributeDefinition PriorityDef = new()
    {
        Code = AttributeCode.Create("priority"),
        AttributeType = new ScalarAttributeType(ScalarDataType.Integer),
        IsUnique = false,
        IsQueryable = true
    };

    private static readonly AttributeDefinition ActiveDef = new()
    {
        Code = AttributeCode.Create("active"),
        AttributeType = new ScalarAttributeType(ScalarDataType.Boolean),
        IsUnique = false,
        IsQueryable = false
    };

    private static readonly AttributeDefinition RateDef = new()
    {
        Code = AttributeCode.Create("rate"),
        AttributeType = new ScalarAttributeType(ScalarDataType.Decimal),
        IsUnique = false,
        IsQueryable = false
    };

    private static readonly AttributeDefinition StartDateDef = new()
    {
        Code = AttributeCode.Create("start_date"),
        AttributeType = new ScalarAttributeType(ScalarDataType.Date),
        IsUnique = false,
        IsQueryable = false
    };

    // Not named "created_at": every AdminQueryModel without a custom builtInResolver (including spaces')
    // reserves that name for the system CreatedAt field, so a schema can't define it as an ordinary
    // attribute (see ReservedBuiltInFieldNames).
    private static readonly AttributeDefinition EnrolledAtDef = new()
    {
        Code = AttributeCode.Create("enrolled_at"),
        AttributeType = new ScalarAttributeType(ScalarDataType.DateTime),
        IsUnique = false,
        IsQueryable = false
    };

    private static readonly AttributeDefinition SecondaryIdDef = new()
    {
        Code = AttributeCode.Create("secondary_id"),
        AttributeType = new ScalarAttributeType(ScalarDataType.String),
        IsUnique = true,
        IsQueryable = true
    };

    private static readonly AttributeDefinition UniqueStampDef = new()
    {
        Code = AttributeCode.Create("unique_stamp"),
        AttributeType = new ScalarAttributeType(ScalarDataType.DateTime),
        IsUnique = true,
        IsQueryable = false
    };

    private static readonly AttributeDefinition TertiaryIdDef = new()
    {
        Code = AttributeCode.Create("tertiary_id"),
        AttributeType = new ScalarAttributeType(ScalarDataType.String),
        IsUnique = true,
        IsQueryable = true
    };

    private static readonly AttributeCode TagsCode = AttributeCode.Create("tags");

    private static readonly AttributeDefinition TagsDef = new()
    {
        Code = TagsCode,
        AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)),
        IsUnique = false,
        IsQueryable = true
    };

    private static readonly AttributeCode AddressCode = AttributeCode.Create("address");
    private static readonly AttributeCode AddressCityCode = AttributeCode.Create("city");
    private static readonly AttributeCode AddressZipCode = AttributeCode.Create("zip");

    private static readonly ComplexAttributeType AddressSchema = new(new Dictionary<AttributeCode, ComplexAttributeProperty>
    {
        [AddressCityCode] = ComplexAttributeProperty.Of(ScalarDataType.String),
        [AddressZipCode] = ComplexAttributeProperty.Of(ScalarDataType.String),
    });

    private static readonly AttributeDefinition AddressDef = new()
    {
        Code = AddressCode,
        AttributeType = AddressSchema,
        IsUnique = false,
        IsQueryable = true
    };

    private static readonly AttributeCode ContactsCode = AttributeCode.Create("contacts");
    private static readonly AttributeCode ContactTypeCode = AttributeCode.Create("type");
    private static readonly AttributeCode ContactValueCode = AttributeCode.Create("value");

    private static readonly ComplexAttributeType ContactSchema = new(new Dictionary<AttributeCode, ComplexAttributeProperty>
    {
        [ContactTypeCode] = ComplexAttributeProperty.Of(ScalarDataType.String),
        [ContactValueCode] = ComplexAttributeProperty.Of(ScalarDataType.String),
    });

    private static readonly AttributeDefinition ContactsDef = new()
    {
        Code = ContactsCode,
        AttributeType = new ListAttributeType(ContactSchema),
        IsUnique = false,
        IsQueryable = true
    };

    private static readonly AttributeCode DetailCode = AttributeCode.Create("detail");
    private static readonly AttributeCode DetailsCode = AttributeCode.Create("details");

    private static readonly ComplexAttributeType DetailSchema = new(new Dictionary<AttributeCode, ComplexAttributeProperty>
    {
        [AttributeCode.Create("age")] = ComplexAttributeProperty.Of(ScalarDataType.Integer),
    });

    private static readonly AttributeDefinition DetailDef = new()
    {
        Code = DetailCode,
        AttributeType = DetailSchema,
        IsUnique = false,
        IsQueryable = false
    };

    private static readonly AttributeDefinition DetailsDef = new()
    {
        Code = DetailsCode,
        AttributeType = new ListAttributeType(DetailSchema),
        IsUnique = false,
        IsQueryable = false
    };

    private static readonly SchemaConfiguration SpaceSchema = new()
    {
        SchemaId = SchemaId.Space,
        DisplayName = "Space",
        Description = "Extended attributes for spaces.",
        AttributeDefinitions =
        [
            CompanyIdDef, ThemeDef, PriorityDef, ActiveDef, RateDef, StartDateDef, EnrolledAtDef, SecondaryIdDef, TertiaryIdDef,
            UniqueStampDef, TagsDef, AddressDef, ContactsDef, DetailDef, DetailsDef
        ]
    };

    public async ValueTask InitializeAsync()
    {
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddIdentityServerBuilder().AddSpaces(_ => { });
        TestSpacesLicense.RegisterEntitled(sc);
        sc.AddStorageInternal(b => b.AddSqliteInMemory());
        sc.AddSingleton<ISchemaStore>(new InMemorySchemaStore([SpaceSchema]));
        _services = sc.BuildServiceProvider();

        var storageInstanceSchema = _services.GetRequiredService<IStorageInstanceSchema>();
        await storageInstanceSchema.MigrateAsync(_ct);

        _admin = _services.GetRequiredService<ISpaceAdmin>();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Reading_a_space_whose_stored_values_no_longer_match_the_schema_skips_them_and_logs_one_warning()
    {
        var sharedDatabase = $"space-read-drift-{Guid.NewGuid():N}";
        var noteCode = AttributeCode.Create("note");
        var detailCode = AttributeCode.Create("detail");
        var detailsCode = AttributeCode.Create("details");
        var legacyCode = AttributeCode.Create("legacy");

        ServiceProvider BuildServices(SchemaConfiguration schema, FakeLogCollector? logs = null)
        {
            var services = new ServiceCollection().AddLogging(logging =>
            {
                if (logs is not null)
                {
                    logging.AddProvider(new FakeLoggerProvider(logs));
                }
            });
            services.AddIdentityServerBuilder().AddSpaces(_ => { });
            services
                .AddStorageInternal(builder => builder.AddSqliteInMemory(dataSourceName: sharedDatabase))
                .AddSingleton<ISchemaStore>(new InMemorySchemaStore([schema]));
            TestSpacesLicense.RegisterEntitled(services);
            return services.BuildServiceProvider();
        }

        var originalSchema = new SchemaConfiguration
        {
            SchemaId = SchemaId.Space,
            AttributeDefinitions =
            [
                new AttributeDefinition
                {
                    Code = detailCode,
                    AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                    {
                        [noteCode] = ComplexAttributeProperty.Of(ScalarDataType.String)
                    })
                },
                new AttributeDefinition { Code = detailsCode, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)) },
                new AttributeDefinition { Code = legacyCode, AttributeType = new ScalarAttributeType(ScalarDataType.String) }
            ]
        };

        await using var originalServices = BuildServices(originalSchema);
        await originalServices.GetRequiredService<IStorageInstanceSchema>().MigrateAsync(_ct);
        var originalAdmin = originalServices.GetRequiredService<ISpaceAdmin>();

        var properties = new AttributeValueCollection();
        properties.Set(detailCode, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["note"] = "ok" });
        properties.Set(detailsCode, (IReadOnlyList<object>)new List<object> { "5", "not-a-number" });
        properties.Set(legacyCode, "value");
        var createResult = await originalAdmin.CreateAsync(
            new CreateSpace
            {
                Name = "Space Read Drift",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://space-read-drift.example.com" }],
                ExtendedProperties = properties
            },
            _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");
        var spaceId = createResult.Id!;

        var driftedSchema = new SchemaConfiguration
        {
            SchemaId = SchemaId.Space,
            AttributeDefinitions =
            [
                new AttributeDefinition
                {
                    Code = detailCode,
                    AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                    {
                        [noteCode] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
                    })
                },
                new AttributeDefinition { Code = detailsCode, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.Integer)) }
            ]
        };

        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        await using var driftedServices = BuildServices(driftedSchema, logs);
        var driftedAdmin = driftedServices.GetRequiredService<ISpaceAdmin>();

        var getResult = await driftedAdmin.GetAsync(spaceId, _ct);
        getResult.Found.ShouldBeTrue();
        var detailAfterRead = getResult.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailCode);
        detailAfterRead.ShouldBeOfType<AttributeValue<IReadOnlyDictionary<string, object>>>().TypedValue.ShouldNotContainKey("note");
        getResult.Item!.ExtendedProperties.TryGet(legacyCode, out _).ShouldBeFalse();
        var detailsAfterRead = getResult.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailsCode);
        detailsAfterRead.ShouldBeOfType<AttributeValue<IReadOnlyList<object>>>().TypedValue.ShouldBe([5]);

        var warnings = logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warnings.Count.ShouldBe(1);
        var message = warnings[0].Message;
        message.ShouldContain("space");
        message.ShouldContain(spaceId.Value.ToString());
        message.ShouldContain(SchemaId.Space.Value);
        message.ShouldContain("detail.note");
        message.ShouldContain("details[1]");
        message.ShouldContain("legacy");
        foreach (var record in logs.GetSnapshot())
        {
            record.Message.ShouldNotContain("ok");
            record.Message.ShouldNotContain("not-a-number");
        }

        var toUpdate = new UpdateSpace
        {
            Name = getResult.Item!.Name,
            MatchPatterns = getResult.Item.MatchPatterns.ToList(),
            ExtendedProperties = getResult.Item.ExtendedProperties
        };
        var updateResult = await driftedAdmin.UpdateAsync(spaceId, toUpdate, getResult.Version!.Value, _ct);
        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");

        var warningsAfterUpdate = logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").Count();

        var secondGet = await driftedAdmin.GetAsync(spaceId, _ct);
        var detailAfterUpdate = secondGet.Item!.ExtendedProperties.FirstOrDefault(x => x.Code == detailCode);
        detailAfterUpdate.ShouldBeOfType<AttributeValue<IReadOnlyDictionary<string, object>>>().TypedValue.ShouldNotContainKey("note");
        secondGet.Item!.ExtendedProperties.TryGet(legacyCode, out _).ShouldBeFalse();

        var warningsAfterUnchangedRead = logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warningsAfterUnchangedRead.Count.ShouldBe(warningsAfterUpdate, "a read of the saved (now compliant) space must not log again");
    }

    private static readonly AttributeDefinition RequiredCompanyName = new()
    {
        Code = AttributeCode.Create("required_company_name"),
        AttributeType = new ScalarAttributeType(ScalarDataType.String),
        IsRequired = true
    };

    private async Task<(ServiceProvider Services, ISpaceAdmin Admin)> BuildProviderWithSchemaAsync(SchemaConfiguration schemaConfig)
    {
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddIdentityServerBuilder().AddSpaces(_ => { });
        TestSpacesLicense.RegisterEntitled(sc);
        sc.AddStorageInternal(b => b.AddSqliteInMemory());
        sc.AddSingleton<ISchemaStore>(new InMemorySchemaStore([schemaConfig]));
        var services = sc.BuildServiceProvider();

        var storageInstanceSchema = services.GetRequiredService<IStorageInstanceSchema>();
        await storageInstanceSchema.MigrateAsync(_ct);

        return (services, services.GetRequiredService<ISpaceAdmin>());
    }

    [Fact]
    public async Task create_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.Space, AttributeDefinitions = [RequiredCompanyName] };
        var (services, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = services;

        var result = await admin.CreateAsync(
            new CreateSpace
            {
                Name = "Required Attribute Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://required-attr.example.com" }]
            },
            _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Message.Contains("Required attribute"));
    }

    [Fact]
    public async Task update_with_no_extended_properties_fails_when_the_schema_has_a_required_attribute()
    {
        var schemaConfig = new SchemaConfiguration { SchemaId = SchemaId.Space, AttributeDefinitions = [RequiredCompanyName] };
        var (services, admin) = await BuildProviderWithSchemaAsync(schemaConfig);
        await using var _ = services;

        var properties = new AttributeValueCollection();
        properties.Set(RequiredCompanyName.Code, "Acme");
        var createResult = await admin.CreateAsync(
            new CreateSpace
            {
                Name = "Required Attribute Update Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://required-attr-update.example.com" }],
                ExtendedProperties = properties
            },
            _ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var getResult = await admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = new UpdateSpace
        {
            Name = getResult.Item!.Name,
            MatchPatterns = getResult.Item.MatchPatterns.ToList(),
            ExtendedProperties = new AttributeValueCollection()
        };

        var updateResult = await admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!.Value, _ct);

        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors.ShouldNotBeNull();
        updateResult.Errors.ShouldContain(e => e.Message.Contains("Required attribute"));
    }

    [Fact]
    public async Task create_with_no_extended_properties_succeeds_when_the_schema_has_no_required_attribute()
    {
        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "No Required Attribute Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://no-required-attr.example.com" }]
            },
            _ct);

        result.IsSuccess.ShouldBeTrue($"Create failed: {result}");
    }

    [Fact]
    public async Task update_with_no_extended_properties_succeeds_when_the_schema_has_no_required_attribute()
    {
        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "No Required Attribute Update Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://no-required-attr-update.example.com" }]
            },
            _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = new UpdateSpace
        {
            Name = getResult.Item!.Name,
            MatchPatterns = getResult.Item.MatchPatterns.ToList(),
            ExtendedProperties = getResult.Item.ExtendedProperties
        };

        var updateResult = await _admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!.Value, _ct);

        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");
    }

    [Fact]
    public async Task can_create_space()
    {
        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Test Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://example.com" }]
            },
            _ct);

        result.IsSuccess.ShouldBeTrue();
        result.Id.ShouldNotBeNull();

        var getResult = await _admin.GetAsync(result.Id, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.Name.ShouldBe("Test Space");
        getResult.Item.PoolId.Value.ShouldBeGreaterThan(0);
        getResult.Item.Enabled.ShouldBeTrue();
    }

    [Fact]
    public async Task can_get_space_by_id()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Space A",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://space-a.example.com" }]
            },
            _ct);

        var retrieved = await _admin.GetAsync(created.Id!, _ct);

        retrieved.Found.ShouldBeTrue();
        retrieved.Item.ShouldNotBeNull();
        retrieved.Item.Name.ShouldBe("Space A");
    }

    [Fact]
    public async Task can_query_all_spaces()
    {
        await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Space 1",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://space1.example.com" }]
            },
            _ct);

        await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Space 2",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://space2.example.com" }]
            },
            _ct);

        var all = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(),
            _ct);

        all.Results.Count.ShouldBe(2);
        all.Results.ShouldContain(s => s.Name == "Space 1");
        all.Results.ShouldContain(s => s.Name == "Space 2");
    }

    [Fact]
    public async Task can_query_spaces_across_continuation_pages()
    {
        for (var i = 1; i <= 27; i++)
        {
            await _admin.CreateAsync(
                new CreateSpace
                {
                    Name = $"Space {i:D2}",
                    MatchPatterns = [new SpaceMatchPattern { Origin = $"https://space{i}.example.com" }]
                },
                _ct);
        }

        var spaces = new List<SpaceListItem>();
        DataRange? range = null;
        var pageCount = 0;

        do
        {
            var request = new QueryRequest<SpaceFilter, SpaceSortField> { Range = range };
            var page = await _admin.QueryAsync(request, _ct);

            spaces.AddRange(page.Results);
            pageCount++;
            page.HasPreviousResults.ShouldBe(pageCount > 1);

            range = page.HasNextResults && page.ResultsToken is { } nextToken
                ? DataRange.FromContinuationToken(nextToken)
                : null;
        }
        while (range is not null);

        spaces.Count.ShouldBe(27);
        spaces.Select(space => space.Id).Distinct().Count().ShouldBe(27);
        pageCount.ShouldBe(2);
    }

    [Fact]
    public async Task can_navigate_back_with_previous_token_without_an_explicit_sort()
    {
        for (var i = 1; i <= 27; i++)
        {
            await _admin.CreateAsync(
                new CreateSpace
                {
                    Name = $"Space {i:D2}",
                    MatchPatterns = [new SpaceMatchPattern { Origin = $"https://space{i}.example.com" }]
                },
                _ct);
        }

        var firstPage = await _admin.QueryAsync(
            new QueryRequest<SpaceFilter, SpaceSortField> { Range = DataRange.FromContinuationToken(null, 20) },
            _ct);

        var secondPage = await _admin.QueryAsync(
            new QueryRequest<SpaceFilter, SpaceSortField>
            {
                Range = DataRange.FromContinuationToken(firstPage.ResultsToken, 20)
            },
            _ct);

        secondPage.HasPreviousResults.ShouldBeTrue();
        secondPage.PreviousToken.ShouldNotBeNull();

        var previousPage = await _admin.QueryAsync(
            new QueryRequest<SpaceFilter, SpaceSortField>
            {
                Range = DataRange.FromContinuationToken(secondPage.PreviousToken, 20)
            },
            _ct);

        previousPage.Results.Select(space => space.Id).ShouldBe(firstPage.Results.Select(space => space.Id));
    }

    [Fact]
    public async Task tampered_continuation_token_surfaces_as_model_invalid_continuation_token_exception()
    {
        await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Tampered Token Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://tampered-token.example.com" }]
            },
            _ct);

        var firstPage = await _admin.QueryAsync(
            new QueryRequest<SpaceFilter, SpaceSortField> { Range = DataRange.FromContinuationToken(null, 1) },
            _ct);
        firstPage.ResultsToken.ShouldNotBeNullOrEmpty();

        // An arbitrary string is not valid Base64Url-encoded token content: Storage rejects it as malformed.
        const string tamperedToken = "not-a-real-continuation-token!!";

        var ex = await Should.ThrowAsync<Duende.IdentityServer.Models.InvalidContinuationTokenException>(() =>
            _admin.QueryAsync(
                new QueryRequest<SpaceFilter, SpaceSortField> { Range = DataRange.FromContinuationToken(tamperedToken, 1) },
                _ct));

        ex.ParamName.ShouldBe("dataRange");
    }

    [Fact]
    public async Task can_sort_spaces_and_navigate_back_with_previous_token()
    {
        foreach (var name in new[] { "Space C", "Space A", "Space B" })
        {
            await _admin.CreateAsync(
                new CreateSpace
                {
                    Name = name,
                    MatchPatterns = [new SpaceMatchPattern { Origin = $"https://{name.Replace(" ", "-").ToLowerInvariant()}.example.com" }]
                },
                _ct);
        }

        var ascendingSort = SortBy.Field(SpaceSortField.Name);
        var firstPage = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(
                (SpaceFilter?)null,
                ascendingSort,
                DataRange.FromContinuationToken(null, 2)),
            _ct);

        firstPage.Results.Select(space => space.Name).ShouldBe(["Space A", "Space B"]);
        firstPage.HasNextResults.ShouldBeTrue();

        var secondPage = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(
                (SpaceFilter?)null,
                ascendingSort,
                DataRange.FromContinuationToken(firstPage.ResultsToken, 2)),
            _ct);

        secondPage.Results.Select(space => space.Name).ShouldBe(["Space C"]);
        secondPage.PreviousToken.ShouldNotBeNull();

        var previousPage = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(
                (SpaceFilter?)null,
                ascendingSort,
                DataRange.FromContinuationToken(secondPage.PreviousToken, 2)),
            _ct);

        previousPage.Results.Select(space => space.Name).ShouldBe(["Space A", "Space B"]);
    }

    [Fact]
    public async Task can_sort_spaces_by_enabled_status()
    {
        var names = new[] { "Enabled A", "Disabled B", "Enabled C" };
        foreach (var name in names)
        {
            var created = await _admin.CreateAsync(
                new CreateSpace
                {
                    Name = name,
                    MatchPatterns = [new SpaceMatchPattern { Origin = $"https://{name.Replace(" ", "-").ToLowerInvariant()}.example.com" }]
                },
                _ct);

            var retrieved = await _admin.GetAsync(created.Id!, _ct);
            if (name == "Disabled B")
            {
                var update = retrieved.Item!.ToUpdate();
                update.Enabled = false;
                var updated = await _admin.UpdateAsync(created.Id!, update, retrieved.Version!, _ct);
                updated.IsSuccess.ShouldBeTrue();
            }
        }

        var result = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(
                (SpaceFilter?)null,
                SortBy.Field(SpaceSortField.Enabled)),
            _ct);

        result.Results.Select(space => space.Enabled).ShouldBe([false, true, true]);
    }

    [Fact]
    public async Task space_admin_rejects_empty_and_whitespace_names()
    {
        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://empty-space-name.example.com" }]
            },
            _ct);

        createResult.IsSuccess.ShouldBeFalse();
        createResult.Errors!.ShouldContain(error => error.Code == "validation_failed");

        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Valid Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://valid-space-name.example.com" }]
            },
            _ct);
        var retrieved = await _admin.GetAsync(created.Id!, _ct);
        var update = retrieved.Item!.ToUpdate();
        update.Name = "   ";

        var updateResult = await _admin.UpdateAsync(created.Id!, update, retrieved.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors!.ShouldContain(error => error.Code == "validation_failed");
        (await _admin.GetAsync(created.Id!, _ct)).Item!.Name.ShouldBe("Valid Space");
    }

    [Theory]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public async Task space_name_length_limit_is_enforced_on_create_and_update(int length, bool expectedSuccess)
    {
        // Arrange
        var name = new string('a', length);
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Original Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://name-length-update.example.com" }]
            },
            _ct);

        var retrieved = await _admin.GetAsync(created.Id!, _ct);
        var update = retrieved.Item!.ToUpdate();
        update.Name = name;

        // Act
        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = name,
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://name-length-create.example.com" }]
            },
            _ct);

        var updateResult = await _admin.UpdateAsync(created.Id!, update, retrieved.Version!, _ct);
        var afterUpdate = await _admin.GetAsync(created.Id!, _ct);

        // Assert
        createResult.IsSuccess.ShouldBe(expectedSuccess);
        updateResult.IsSuccess.ShouldBe(expectedSuccess);
        afterUpdate.Item!.Name.ShouldBe(expectedSuccess ? name : "Original Space");
        if (!expectedSuccess)
        {
            createResult.Errors.ShouldNotBeNull().ShouldContain(error => error.Code == "validation_failed");
            updateResult.Errors.ShouldNotBeNull().ShouldContain(error => error.Code == "validation_failed");
        }
    }

    [Fact]
    public async Task filtered_space_query_filters_before_pagination()
    {
        for (var i = 1; i <= 6; i++)
        {
            var isMatch = i % 2 != 0;
            await _admin.CreateAsync(
                new CreateSpace
                {
                    Name = isMatch ? $"Target Space {i}" : $"Other Space {i}",
                    MatchPatterns = [new SpaceMatchPattern { Origin = $"https://filtered-space{i}.example.com" }]
                },
                _ct);
        }

        var result = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(
                new SpaceFilter { Name = "tArGeT" },
                DataRange.FromOffset(0, 2)),
            _ct);

        result.Results.Count.ShouldBe(2);
        result.Results.ShouldAllBe(space => space.Name.StartsWith("Target", StringComparison.Ordinal));
        result.HasNextResults.ShouldBeTrue();
        result.TotalCount.ShouldBe(3);
        result.TotalPages.ShouldBe(2);

        var secondPage = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(
                new SpaceFilter { Name = "tArGeT" },
                DataRange.FromOffset(2, 2)),
            _ct);

        secondPage.Results.Count.ShouldBe(1);
        secondPage.Results.ElementAt(0).Name.ShouldBe("Target Space 5");
        secondPage.HasNextResults.ShouldBeFalse();
        secondPage.TotalCount.ShouldBe(3);
        secondPage.TotalPages.ShouldBe(2);
    }

    [Fact]
    public async Task space_name_and_enabled_search_fields_follow_lifecycle_updates()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Original Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://space-search-update.example.com" }]
            },
            _ct);
        var getResult = await _admin.GetAsync(created.Id!, _ct);
        var configuration = getResult.Item!.ToUpdate();
        configuration.Name = "Renamed Space";
        configuration.Enabled = false;
        await _admin.UpdateAsync(created.Id!, configuration, getResult.Version!, _ct);

        var afterUpdate = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(
                new SpaceFilter { Name = "renamed", Enabled = false }),
            _ct);
        afterUpdate.Results.Count.ShouldBe(1);
        afterUpdate.Results.ElementAt(0).Name.ShouldBe("Renamed Space");

        var oldName = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(new SpaceFilter { Name = "Original" }),
            _ct);
        oldName.Results.ShouldBeEmpty();

        await _admin.DeleteAsync(created.Id!, _ct);
        var afterDelete = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(
                new SpaceFilter { Name = "renamed", Enabled = false, IsDeleted = true }),
            _ct);
        afterDelete.Results.Count.ShouldBe(1);
        afterDelete.Results.ElementAt(0).IsDeleted.ShouldBeTrue();

        await _admin.UndeleteAsync(created.Id!, _ct);
        var afterUndelete = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(
                new SpaceFilter { Name = "renamed", Enabled = false, IsDeleted = false }),
            _ct);
        afterUndelete.Results.Count.ShouldBe(1);
        afterUndelete.Results.ElementAt(0).IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task query_includes_deleted_spaces()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Will Be Deleted",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://query-exclude.example.com" }]
            },
            _ct);

        await _admin.DeleteAsync(created.Id!, _ct);

        var all = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(),
            _ct);

        all.Results.ShouldContain(s => s.Name == "Will Be Deleted" && s.IsDeleted);

        var excludingDeleted = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(new SpaceFilter { IsDeleted = false }),
            _ct);

        excludingDeleted.Results.ShouldNotContain(s => s.Name == "Will Be Deleted");

        var onlyDeleted = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(new SpaceFilter { IsDeleted = true }),
            _ct);

        onlyDeleted.Results.ShouldContain(s => s.Name == "Will Be Deleted");
        onlyDeleted.Results.ShouldAllBe(s => s.IsDeleted);
    }

    // Regression test for issue #4887: SpaceAdmin.UpdateAsync used to validate against the `id`
    // parameter (not-found, PoolId-immutable, pattern-uniqueness checks), while
    // SpaceRepository.UpdateAsync read/wrote using a caller-forgeable `Id` embedded in the mutable
    // write-model payload. Those two could disagree, causing checks evaluated against one space to
    // guard a write that actually targeted another. The fix removes `Id` from the write model
    // (UpdateSpace) entirely and threads `id` through to the repository explicitly, so a caller can
    // only ever update the space named by `id`. This test proves `UpdateAsync` targets exactly the
    // `id` parameter: updating one of two spaces leaves the other untouched.
    [Fact]
    public async Task update_targets_the_id_parameter_leaving_the_other_space_unchanged()
    {
        var spaceA = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Space A",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://update-targets-id-a.example.com" }]
            },
            _ct);
        var spaceB = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Space B",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://update-targets-id-b.example.com" }]
            },
            _ct);

        var getA = await _admin.GetAsync(spaceA.Id!, _ct);
        var update = getA.Item!.ToUpdate();
        update.Name = "Space A Renamed";

        var result = await _admin.UpdateAsync(spaceA.Id!, update, getA.Version!, _ct);
        result.IsSuccess.ShouldBeTrue();

        var afterA = await _admin.GetAsync(spaceA.Id!, _ct);
        var afterB = await _admin.GetAsync(spaceB.Id!, _ct);

        afterA.Item!.Name.ShouldBe("Space A Renamed");
        afterB.Item!.Name.ShouldBe("Space B", "updating space A must never affect space B");
    }

    [Fact]
    public async Task can_update_space()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Original Name",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://update.example.com" }]
            },
            _ct);

        var getResult = await _admin.GetAsync(created.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var config = getResult.Item!.ToUpdate();
        config.Name = "Updated Name";
        await _admin.UpdateAsync(created.Id!, config, getResult.Version!, _ct);

        var retrieved = await _admin.GetAsync(created.Id!, _ct);

        retrieved.Found.ShouldBeTrue();
        retrieved.Item!.Name.ShouldBe("Updated Name");
    }

    [Fact]
    public async Task can_delete_space()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "To Delete",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://delete.example.com" }]
            },
            _ct);

        await _admin.DeleteAsync(created.Id!, _ct);

        var retrieved = await _admin.GetAsync(created.Id!, _ct);
        retrieved.Found.ShouldBeTrue();
        retrieved.Item!.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task delete_is_idempotent_on_already_deleted_space()
    {
        const string origin = "https://delete-twice.example.com";
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "To Delete Twice",
                MatchPatterns = [new SpaceMatchPattern { Origin = origin }]
            },
            _ct);

        await _admin.DeleteAsync(created.Id!, _ct);

        var afterFirstDelete = await _admin.GetAsync(created.Id!, _ct);
        afterFirstDelete.Found.ShouldBeTrue();
        afterFirstDelete.Item!.IsDeleted.ShouldBeTrue();
        var versionAfterFirstDelete = afterFirstDelete.Version;

        var cache = _services.GetRequiredKeyedService<HybridCache>(SpacesServiceProviderKeys.SpacesCache);
        await cache.SetAsync(SpaceCacheKeys.ForSpaceId(created.Id!), afterFirstDelete.Item, cancellationToken: _ct);
        await cache.SetAsync(SpaceCacheKeys.ForPattern(origin, null), afterFirstDelete.Item, cancellationToken: _ct);
        await cache.SetAsync(SpaceCacheKeys.ForOriginClaim(origin), true, cancellationToken: _ct);

        var secondDelete = await _admin.DeleteAsync(created.Id!, _ct);
        secondDelete.IsSuccess.ShouldBeTrue();

        var afterSecondDelete = await _admin.GetAsync(created.Id!, _ct);
        afterSecondDelete.Found.ShouldBeTrue();
        afterSecondDelete.Item!.IsDeleted.ShouldBeTrue();
        afterSecondDelete.Version.ShouldBe(versionAfterFirstDelete);

        var spaceStore = _services.GetRequiredService<ISpaceStore>();
        (await spaceStore.TryGetSpace(created.Id!, _ct)).ShouldBeNull();
        (await spaceStore.TryResolveSpace(new SpaceMatchPattern { Origin = origin }, _ct)).ShouldBeNull();
        (await spaceStore.IsOriginClaimed(origin, _ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task can_update_deleted_space_metadata()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Deleted Space Original",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://update-deleted.example.com" }]
            },
            _ct);

        await _admin.DeleteAsync(created.Id!, _ct);

        var getResult = await _admin.GetAsync(created.Id!, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.IsDeleted.ShouldBeTrue();

        var newProps = new AttributeValueCollection();
        newProps.Set(ThemeDef.Code, "dark");

        var config = getResult.Item!.ToUpdate();
        config.Name = "Deleted Space Renamed";
        config.Enabled = false;
        config.ExtendedProperties = newProps;

        var updateResult = await _admin.UpdateAsync(created.Id!, config, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var afterUpdate = await _admin.GetAsync(created.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue();
        afterUpdate.Item!.Name.ShouldBe("Deleted Space Renamed");
        afterUpdate.Item.Enabled.ShouldBeFalse();
        afterUpdate.Item.ExtendedProperties.OfType<AttributeValue<string>>()
            .First(a => a.Code == ThemeDef.Code).TypedValue.ShouldBe("dark");
        afterUpdate.Item.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task update_cannot_resurrect_deleted_space()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Resurrection Attempt",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://resurrect.example.com" }]
            },
            _ct);

        await _admin.DeleteAsync(created.Id!, _ct);

        var getResult = await _admin.GetAsync(created.Id!, _ct);
        getResult.Item!.IsDeleted.ShouldBeTrue();

        var config = getResult.Item!.ToUpdate();
        config.Name = "Renamed While Deleted";

        var updateResult = await _admin.UpdateAsync(created.Id!, config, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var afterUpdate = await _admin.GetAsync(created.Id!, _ct);
        afterUpdate.Item!.Name.ShouldBe("Renamed While Deleted");
        afterUpdate.Item.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task create_with_duplicate_pattern_returns_error()
    {
        var pattern = new SpaceMatchPattern { Origin = "https://duplicate.example.com" };

        await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "First",
                MatchPatterns = [pattern]
            },
            _ct);

        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Second",
                MatchPatterns = [pattern]
            },
            _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors!.ShouldContain(e => e.Code == "already_exists");
    }

    [Fact]
    public async Task create_rejects_origin_without_path_when_another_space_already_uses_the_origin_with_a_path()
    {
        const string origin = "https://shared-origin.example.com";

        var withPath = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "With Path",
                MatchPatterns = [new SpaceMatchPattern { Origin = origin, Path = "/with-path" }]
            },
            _ct);
        withPath.IsSuccess.ShouldBeTrue();

        var withoutPath = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Without Path",
                MatchPatterns = [new SpaceMatchPattern { Origin = origin }]
            },
            _ct);

        withoutPath.IsSuccess.ShouldBeFalse();
        withoutPath.Errors.ShouldNotBeNull();
        withoutPath.Errors!.ShouldContain(e => e.Code == "validation_failed" &&
            e.PropertyNames != null && e.PropertyNames.Contains("MatchPatterns"));

        // The error must not name the other space.
        withoutPath.Errors!.ShouldAllBe(e => !e.Message.Contains("With Path", StringComparison.Ordinal) &&
            !e.Message.Contains(withPath.Id!.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task create_rejects_origin_with_path_when_another_space_already_uses_the_origin_without_a_path()
    {
        const string origin = "https://shared-origin-2.example.com";

        var withoutPath = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Without Path",
                MatchPatterns = [new SpaceMatchPattern { Origin = origin }]
            },
            _ct);
        withoutPath.IsSuccess.ShouldBeTrue();

        var withPath = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "With Path",
                MatchPatterns = [new SpaceMatchPattern { Origin = origin, Path = "/with-path" }]
            },
            _ct);

        withPath.IsSuccess.ShouldBeFalse();
        withPath.Errors.ShouldNotBeNull();
        withPath.Errors!.ShouldContain(e => e.Code == "validation_failed" &&
            e.PropertyNames != null && e.PropertyNames.Contains("MatchPatterns"));

        withPath.Errors!.ShouldAllBe(e => !e.Message.Contains("Without Path", StringComparison.Ordinal) &&
            !e.Message.Contains(withoutPath.Id!.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task create_rejects_origin_without_path_when_a_soft_deleted_space_already_uses_the_origin_with_a_path()
    {
        const string origin = "https://shared-origin-deleted.example.com";

        var withPath = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "With Path, Later Deleted",
                MatchPatterns = [new SpaceMatchPattern { Origin = origin, Path = "/with-path" }]
            },
            _ct);
        withPath.IsSuccess.ShouldBeTrue();

        (await _admin.DeleteAsync(withPath.Id!, _ct)).IsSuccess.ShouldBeTrue();

        var withoutPath = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Without Path",
                MatchPatterns = [new SpaceMatchPattern { Origin = origin }]
            },
            _ct);

        withoutPath.IsSuccess.ShouldBeFalse();
        withoutPath.Errors.ShouldNotBeNull();
        withoutPath.Errors!.ShouldContain(e => e.Code == "validation_failed" &&
            e.PropertyNames != null && e.PropertyNames.Contains("MatchPatterns"));
    }

    [Fact]
    public async Task create_requires_at_least_one_pattern()
    {
        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "No Patterns",
                MatchPatterns = []
            },
            _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task can_create_space_with_explicit_pool_id()
    {
        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Manual Pool Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://manual-pool.example.com" }],
                PoolId = (PoolId)42
            },
            _ct);

        result.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(result.Id!, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.PoolId.Value.ShouldBe(42);
    }

    [Fact]
    public async Task create_with_explicit_pool_id_rejects_zero()
    {
        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Zero Pool",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://zero-pool.example.com" }],
                PoolId = (PoolId)0
            },
            _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task create_with_duplicate_pool_id_returns_error()
    {
        var first = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "First Pool 99",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://pool99-first.example.com" }],
                PoolId = (PoolId)99
            },
            _ct);

        first.IsSuccess.ShouldBeTrue();

        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Second Pool 99",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://pool99-second.example.com" }],
                PoolId = (PoolId)99
            },
            _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e =>
            e.Code == "validation_failed" &&
            e.PropertyNames != null &&
            e.Message.Contains("already in use", StringComparison.Ordinal) &&
            e.PropertyNames.Contains("PoolId"));
    }

    [Fact]
    public async Task can_purge_deleted_space()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "To Purge",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://purge.example.com" }]
            },
            _ct);

        await _admin.DeleteAsync(created.Id!, _ct);
        var purgeResult = await _admin.PurgeAsync(created.Id!, _ct);

        purgeResult.IsSuccess.ShouldBeTrue();

        // Space should not be retrievable after purge
        var retrieved = await _admin.GetAsync(created.Id!, _ct);
        retrieved.Found.ShouldBeFalse();
    }

    [Fact]
    public async Task purge_rejects_non_deleted_space()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Not Deleted",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://not-deleted.example.com" }]
            },
            _ct);

        var result = await _admin.PurgeAsync(created.Id!, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task purge_is_idempotent_returns_not_found_on_second_call()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Double Purge",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://double-purge.example.com" }]
            },
            _ct);

        await _admin.DeleteAsync(created.Id!, _ct);
        await _admin.PurgeAsync(created.Id!, _ct);

        var secondPurge = await _admin.PurgeAsync(created.Id!, _ct);

        secondPurge.IsSuccess.ShouldBeFalse();
        secondPurge.Errors!.ShouldContain(e => e.Code == "not_found");
    }

    [Fact]
    public async Task purge_rejects_not_found()
    {
        var bogusId = (SpaceId)Guid.CreateVersion7();
        var result = await _admin.PurgeAsync(bogusId, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "not_found");
    }

    [Fact]
    public async Task purge_releases_match_patterns_for_reuse()
    {
        var pattern = new SpaceMatchPattern { Origin = "https://reuse-pattern.example.com" };

        var first = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "First Owner",
                MatchPatterns = [pattern]
            },
            _ct);

        await _admin.DeleteAsync(first.Id!, _ct);
        await _admin.PurgeAsync(first.Id!, _ct);

        // Pattern should now be available for a new space
        var second = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Second Owner",
                MatchPatterns = [pattern]
            },
            _ct);

        second.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task deleted_origin_only_space_blocks_the_origin_with_a_path_until_purged()
    {
        const string origin = "https://reserved-until-purge.example.com";

        var originOnly = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Origin Only",
                MatchPatterns = [new SpaceMatchPattern { Origin = origin }]
            },
            _ct);
        originOnly.IsSuccess.ShouldBeTrue();
        (await _admin.DeleteAsync(originOnly.Id!, _ct)).IsSuccess.ShouldBeTrue();

        var withPath = new CreateSpace
        {
            Name = "With Path",
            MatchPatterns = [new SpaceMatchPattern { Origin = origin, Path = "/some-path" }]
        };

        var whileDeleted = await _admin.CreateAsync(withPath, _ct);
        whileDeleted.IsSuccess.ShouldBeFalse();
        whileDeleted.Errors!.ShouldContain(e => e.Code == "validation_failed" &&
            e.PropertyNames != null && e.PropertyNames.Contains("MatchPatterns"));

        (await _admin.PurgeAsync(originOnly.Id!, _ct)).IsSuccess.ShouldBeTrue();

        var afterPurge = await _admin.CreateAsync(withPath, _ct);
        afterPurge.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task purge_releases_pool_id_for_reuse()
    {
        var first = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Pool 50 Original",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://pool50-original.example.com" }],
                PoolId = (PoolId)50
            },
            _ct);

        await _admin.DeleteAsync(first.Id!, _ct);
        await _admin.PurgeAsync(first.Id!, _ct);

        // Pool ID 50 should now be available for a new space
        var second = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Pool 50 Reused",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://pool50-reused.example.com" }],
                PoolId = (PoolId)50
            },
            _ct);

        second.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task deleted_space_patterns_remain_reserved()
    {
        var pattern = new SpaceMatchPattern { Origin = "https://soft-delete-reuse.example.com" };

        var first = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Original",
                MatchPatterns = [pattern]
            },
            _ct);

        await _admin.DeleteAsync(first.Id!, _ct);

        // Pattern should remain reserved after soft delete (only released on purge)
        var second = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Replacement",
                MatchPatterns = [pattern]
            },
            _ct);

        second.IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task deleted_space_pool_id_remains_reserved()
    {
        var first = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Pool 60 Original",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://pool60-original.example.com" }],
                PoolId = (PoolId)60
            },
            _ct);

        await _admin.DeleteAsync(first.Id!, _ct);

        // Pool ID should remain reserved after soft delete (only released on purge)
        var second = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Pool 60 Reused",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://pool60-reused.example.com" }],
                PoolId = (PoolId)60
            },
            _ct);

        second.IsSuccess.ShouldBeFalse();
    }

    // PoolId is immutable after creation. Previously this was enforced by a runtime check in
    // SpaceAdmin.UpdateAsync; now it is enforced structurally, because UpdateSpace has no PoolId
    // property at all, so there is nothing to tamper with.

    [Fact]
    public async Task create_with_no_extended_properties_succeeds()
    {
        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "No EAV Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://no-eav.example.com" }]
            },
            _ct);

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Create_with_enabled_false_creates_a_disabled_space()
    {
        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Disabled At Creation",
                Enabled = false,
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://disabled-at-creation.example.com" }]
            },
            _ct);

        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.Enabled.ShouldBeFalse();

        var queryResult = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(new SpaceFilter { Enabled = false }),
            _ct);
        queryResult.Results.ShouldContain(s => s.Id == createResult.Id!.Value);

        var enabledQueryResult = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(new SpaceFilter { Enabled = true }),
            _ct);
        enabledQueryResult.Results.ShouldNotContain(s => s.Id == createResult.Id!.Value);
    }

    [Fact]
    public async Task create_with_extended_properties_but_no_schema_store_returns_error()
    {
        // Use an isolated service provider with no ISchemaStore registered
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddIdentityServerBuilder().AddSpaces(_ => { });
        TestSpacesLicense.RegisterEntitled(sc);
        sc.AddStorageInternal(b => b.AddSqliteInMemory());
        await using var services = sc.BuildServiceProvider();
        var storageInstanceSchema = services.GetRequiredService<IStorageInstanceSchema>();
        await storageInstanceSchema.MigrateAsync(_ct);
        var admin = services.GetRequiredService<ISpaceAdmin>();

        var props = new AttributeValueCollection();
        props.Set(AttributeCode.Create("company_id"), "acme");

        var result = await admin.CreateAsync(
            new CreateSpace
            {
                Name = "EAV No Schema",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://eav-no-schema.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task create_with_unknown_attribute_returns_validation_error()
    {
        var props = new AttributeValueCollection();
        props.Set(AttributeCode.Create("unknown_attr"), "value");

        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Bad Attr Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://bad-attr.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed");
    }

    [Fact]
    public async Task create_with_valid_extended_properties_round_trips_correctly()
    {
        var props = new AttributeValueCollection();
        props.Set(CompanyIdDef.Code, "acme-corp");

        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Acme Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://acme.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var loaded = getResult.Item!;
        loaded.ExtendedProperties.Count.ShouldBe(1);
        var attr = loaded.ExtendedProperties.OfType<AttributeValue<string>>()
            .FirstOrDefault(a => a.Code == CompanyIdDef.Code);
        attr.ShouldNotBeNull();
        attr.TypedValue.ShouldBe("acme-corp");
    }

    [Fact]
    public async Task create_with_all_scalar_types_round_trips_correctly()
    {
        var props = new AttributeValueCollection();
        props.Set(CompanyIdDef.Code, "typed-co");
        props.Set(PriorityDef.Code, 42);
        props.Set(ActiveDef.Code, true);
        props.Set(RateDef.Code, 3.14m);
        props.Set(StartDateDef.Code, new DateOnly(2026, 1, 15));
        props.Set(EnrolledAtDef.Code, new DateTimeOffset(2026, 8, 7, 12, 0, 0, TimeSpan.Zero));

        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "All Types Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://all-types.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);
        var loaded = getResult.Item!;
        loaded.ExtendedProperties.Count.ShouldBe(6);

        loaded.ExtendedProperties.OfType<AttributeValue<string>>()
            .First(a => a.Code == CompanyIdDef.Code).TypedValue.ShouldBe("typed-co");
        loaded.ExtendedProperties.OfType<AttributeValue<int>>()
            .First(a => a.Code == PriorityDef.Code).TypedValue.ShouldBe(42);
        loaded.ExtendedProperties.OfType<AttributeValue<bool>>()
            .First(a => a.Code == ActiveDef.Code).TypedValue.ShouldBeTrue();
        loaded.ExtendedProperties.OfType<AttributeValue<decimal>>()
            .First(a => a.Code == RateDef.Code).TypedValue.ShouldBe(3.14m);
        loaded.ExtendedProperties.OfType<AttributeValue<DateOnly>>()
            .First(a => a.Code == StartDateDef.Code).TypedValue.ShouldBe(new DateOnly(2026, 1, 15));
        loaded.ExtendedProperties.OfType<AttributeValue<DateTimeOffset>>()
            .First(a => a.Code == EnrolledAtDef.Code).TypedValue.ShouldBe(new DateTimeOffset(2026, 8, 7, 12, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task unique_attribute_enforces_uniqueness_on_create()
    {
        var props = new AttributeValueCollection();
        props.Set(CompanyIdDef.Code, "unique-company");

        var first = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "First Unique",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://unique-first.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        first.IsSuccess.ShouldBeTrue();

        var duplicate = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Second Unique",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://unique-second.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        duplicate.IsSuccess.ShouldBeFalse();
        duplicate.Errors.ShouldNotBeNull();
        var error = duplicate.Errors.ShouldHaveSingleItem();
        error.Code.ShouldBe("duplicate_value");
        error.PropertyNames.ShouldNotBeNull().ShouldContain($"ExtendedProperties.{CompanyIdDef.Code.Value}");
    }

    [Fact]
    public async Task unique_attribute_enforces_uniqueness_on_update()
    {
        var propsA = new AttributeValueCollection();
        propsA.Set(CompanyIdDef.Code, "company-a");

        var propsB = new AttributeValueCollection();
        propsB.Set(CompanyIdDef.Code, "company-b");

        var spaceA = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Space A",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://unique-update-a.example.com" }],
                ExtendedProperties = propsA
            },
            _ct);

        var spaceB = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Space B",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://unique-update-b.example.com" }],
                ExtendedProperties = propsB
            },
            _ct);

        spaceA.IsSuccess.ShouldBeTrue();
        spaceB.IsSuccess.ShouldBeTrue();

        // Try to update space B to claim space A's unique company_id
        var getB = await _admin.GetAsync(spaceB.Id!, _ct);
        var updatedProps = new AttributeValueCollection();
        updatedProps.Set(CompanyIdDef.Code, "company-a");

        var updated = getB.Item!.ToUpdate();
        updated.ExtendedProperties = updatedProps;

        var result = await _admin.UpdateAsync(spaceB.Id!, updated, getB.Version!, _ct);
        result.IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task update_preserves_and_modifies_extended_properties()
    {
        var props = new AttributeValueCollection();
        props.Set(CompanyIdDef.Code, "original-company");

        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Update EAV Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://update-eav.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);

        var updatedProps = new AttributeValueCollection();
        updatedProps.Set(CompanyIdDef.Code, "updated-company");

        var updated = getResult.Item!.ToUpdate();
        updated.ExtendedProperties = updatedProps;

        var updateResult = await _admin.UpdateAsync(createResult.Id!, updated, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var afterUpdate = await _admin.GetAsync(createResult.Id!, _ct);
        var attr = afterUpdate.Item!.ExtendedProperties.OfType<AttributeValue<string>>()
            .FirstOrDefault(a => a.Code == CompanyIdDef.Code);
        attr.ShouldNotBeNull();
        attr.TypedValue.ShouldBe("updated-company");
    }

    [Fact]
    public async Task update_can_add_properties_to_space_that_had_none()
    {
        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "No Props Initially",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://add-props.example.com" }]
            },
            _ct);

        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);
        getResult.Item!.ExtendedProperties.Count.ShouldBe(0);

        var newProps = new AttributeValueCollection();
        newProps.Set(ThemeDef.Code, "dark");

        var updated = getResult.Item.ToUpdate();
        updated.ExtendedProperties = newProps;

        var updateResult = await _admin.UpdateAsync(createResult.Id!, updated, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var afterUpdate = await _admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Item!.ExtendedProperties.Count.ShouldBe(1);
        afterUpdate.Item.ExtendedProperties.OfType<AttributeValue<string>>()
            .First(a => a.Code == ThemeDef.Code).TypedValue.ShouldBe("dark");
    }

    [Fact]
    public async Task update_can_remove_all_properties_from_space()
    {
        var props = new AttributeValueCollection();
        props.Set(ThemeDef.Code, "light");

        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Remove Props Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://remove-props.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);
        getResult.Item!.ExtendedProperties.Count.ShouldBe(1);

        // Update with no extended properties
        var updated = getResult.Item.ToUpdate();
        updated.ExtendedProperties = new AttributeValueCollection();

        var updateResult = await _admin.UpdateAsync(createResult.Id!, updated, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var afterUpdate = await _admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Item!.ExtendedProperties.Count.ShouldBe(0);
    }

    [Fact]
    public async Task update_with_unknown_attribute_returns_validation_error()
    {
        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Update Bad Attr Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://update-bad-attr.example.com" }]
            },
            _ct);

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);

        var badProps = new AttributeValueCollection();
        badProps.Set(AttributeCode.Create("nonexistent"), "value");

        var updated = getResult.Item!.ToUpdate();
        updated.ExtendedProperties = badProps;

        var result = await _admin.UpdateAsync(createResult.Id!, updated, getResult.Version!, _ct);
        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed");
    }

    public static IEnumerable<object[]> Rejection_cases() =>
        BuildRejectionCases(ThemeDef.Code, DetailCode, DetailsCode)
            .Select(c => new object[] { c.Name, c.Value });

    /// <summary>
    /// The shared set of non-compliant extended-property values every write path must reject
    /// (plan Task 3, step 7), built with <see cref="AttributeValue.Load{T}"/> the same way a caller
    /// bypassing the mutable collection's own checks would build them. <paramref name="detailCode"/>
    /// is a complex attribute with a single Integer property named "age", and
    /// <paramref name="detailsCode"/> a list of that same complex shape.
    /// </summary>
    private static IReadOnlyList<(string Name, AttributeValue Value)> BuildRejectionCases(
        AttributeCode stringCode, AttributeCode detailCode, AttributeCode detailsCode) =>
    [
        ("unknown nested property", AttributeValue.Load(detailCode,
            (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["bogus"] = "x" })),

        ("wrongly typed nested value", AttributeValue.Load(detailCode,
            (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["age"] = "abc" })),

        ("wrongly typed list element", AttributeValue.Load(detailsCode,
            (IReadOnlyList<object>)new List<object> { new Dictionary<string, object> { ["age"] = "abc" } })),

        ("nested null", AttributeValue.Load(detailCode,
            (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["age"] = null! })),

        ("list-element null", AttributeValue.Load(detailsCode,
            (IReadOnlyList<object>)new List<object> { null! })),

        ("null inside a list element's dictionary", AttributeValue.Load(detailsCode,
            (IReadOnlyList<object>)new List<object> { new Dictionary<string, object> { ["age"] = null! } })),

        ("top-level string holding null", AttributeValue.Load<string>(stringCode, null!)),
    ];

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task create_with_a_non_compliant_value_built_through_load_is_rejected_and_stores_nothing(string name, AttributeValue value)
    {
        var origin = $"https://rejected-create-{Guid.NewGuid():N}.example.com";
        var space = new CreateSpace { Name = $"Rejected {name}", MatchPatterns = [new SpaceMatchPattern { Origin = origin }] };
        space.ExtendedProperties.Set(value);

        var result = await _admin.CreateAsync(space, _ct);

        result.IsSuccess.ShouldBeFalse(name);
        result.Errors!.ShouldContain(e => e.Code == "validation_failed", name);

        var afterCreate = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(),
            _ct);
        afterCreate.Results.ShouldNotContain(s => s.Name == $"Rejected {name}", name);
    }

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task update_with_a_non_compliant_value_built_through_load_is_rejected_and_leaves_the_space_unchanged(string name, AttributeValue value)
    {
        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = $"Unchanged {name}",
                MatchPatterns = [new SpaceMatchPattern { Origin = $"https://rejected-update-{Guid.NewGuid():N}.example.com" }]
            },
            _ct);
        createResult.IsSuccess.ShouldBeTrue(name);

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);
        var toUpdate = getResult.Item!.ToUpdate();
        toUpdate.ExtendedProperties.Set(value);

        var updateResult = await _admin.UpdateAsync(createResult.Id!, toUpdate, getResult.Version!, _ct);

        updateResult.IsSuccess.ShouldBeFalse(name);
        updateResult.Errors!.ShouldContain(e => e.Code == "validation_failed", name);

        var afterUpdate = await _admin.GetAsync(createResult.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue(name);
        afterUpdate.Item!.ExtendedProperties.Count.ShouldBe(0, name);
    }

    [Fact]
    public async Task delete_drops_eav_unique_keys_so_value_can_be_reused()
    {
        var props = new AttributeValueCollection();
        props.Set(CompanyIdDef.Code, "reusable-company");

        var first = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Delete EAV Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://delete-eav.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        first.IsSuccess.ShouldBeTrue();
        await _admin.DeleteAsync(first.Id!, _ct);

        // After deletion, the same unique attribute value should be usable again
        var second = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Reuse EAV Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://reuse-eav.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        second.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task update_on_deleted_space_does_not_reclaim_eav_unique_key_reused_by_another_space()
    {
        var props = new AttributeValueCollection();
        props.Set(CompanyIdDef.Code, "reusable-after-update");

        var first = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Deleted With Unique Value",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://update-after-delete-a.example.com" }],
                ExtendedProperties = props
            },
            _ct);
        first.IsSuccess.ShouldBeTrue();

        await _admin.DeleteAsync(first.Id!, _ct);

        // Another space claims the value that A's deletion released.
        var second = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Reused Unique Value Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://update-after-delete-b.example.com" }],
                ExtendedProperties = props
            },
            _ct);
        second.IsSuccess.ShouldBeTrue();

        // Updating allowed (non-pattern) metadata on the deleted space A must succeed, and must not
        // re-register A's EAV unique key, which would otherwise conflict with B's claim.
        var getA = await _admin.GetAsync(first.Id!, _ct);
        getA.Found.ShouldBeTrue();
        var configA = getA.Item!.ToUpdate();
        configA.Name = "Deleted A Renamed";

        var updateA = await _admin.UpdateAsync(first.Id!, configA, getA.Version!, _ct);
        updateA.IsSuccess.ShouldBeTrue();

        var afterUpdateA = await _admin.GetAsync(first.Id!, _ct);
        afterUpdateA.Item!.Name.ShouldBe("Deleted A Renamed");
        afterUpdateA.Item.IsDeleted.ShouldBeTrue();

        // B must still hold the unique value; a third space claiming the same value must be rejected.
        var third = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Should Conflict With B",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://update-after-delete-c.example.com" }],
                ExtendedProperties = props
            },
            _ct);
        third.IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task update_cannot_change_match_pattern_of_deleted_space()
    {
        const string originalOrigin = "https://frozen-pattern.example.com";
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Frozen Pattern Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = originalOrigin }]
            },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        await _admin.DeleteAsync(created.Id!, _ct);

        var getResult = await _admin.GetAsync(created.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var config = getResult.Item!.ToUpdate();
        config.MatchPatterns = [new SpaceMatchPattern { Origin = "https://new-pattern-attempt.example.com" }];

        var updateResult = await _admin.UpdateAsync(created.Id!, config, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors!.ShouldContain(e => e.Code == "validation_failed");

        // The original pattern must remain reserved (unchanged) after the rejected update.
        var afterFailedUpdate = await _admin.GetAsync(created.Id!, _ct);
        afterFailedUpdate.Item!.MatchPatterns.ShouldContain(p => p.Origin == originalOrigin);
        afterFailedUpdate.Item.IsDeleted.ShouldBeTrue();

        // No other space may claim the frozen pattern while it is still reserved by the deleted space.
        var claimAttempt = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Attempt To Claim Frozen Pattern",
                MatchPatterns = [new SpaceMatchPattern { Origin = originalOrigin }]
            },
            _ct);
        claimAttempt.IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task update_on_deleted_space_allows_metadata_changes_visible_via_admin_read_and_stays_deleted()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Deleted Admin Read Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://deleted-admin-read.example.com" }]
            },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        await _admin.DeleteAsync(created.Id!, _ct);

        var getResult = await _admin.GetAsync(created.Id!, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.IsDeleted.ShouldBeTrue();

        var newProps = new AttributeValueCollection();
        newProps.Set(ThemeDef.Code, "midnight");

        var config = getResult.Item!.ToUpdate();
        config.Name = "Deleted Admin Read Space Updated";
        config.Enabled = true;
        config.ExtendedProperties = newProps;

        var updateResult = await _admin.UpdateAsync(created.Id!, config, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var afterUpdate = await _admin.GetAsync(created.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue();
        afterUpdate.Item!.Name.ShouldBe("Deleted Admin Read Space Updated");
        afterUpdate.Item.ExtendedProperties.OfType<AttributeValue<string>>()
            .First(a => a.Code == ThemeDef.Code).TypedValue.ShouldBe("midnight");
        afterUpdate.Item.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task update_on_deleted_space_rejects_duplicate_pattern_substitution_that_would_release_reservation()
    {
        const string originA = "https://frozen-a.example.com";
        const string originB = "https://frozen-b.example.com";

        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Two Pattern Space",
                MatchPatterns =
                [
                    new SpaceMatchPattern { Origin = originA },
                    new SpaceMatchPattern { Origin = originB }
                ]
            },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        await _admin.DeleteAsync(created.Id!, _ct);

        var getResult = await _admin.GetAsync(created.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        // Attempt to substitute [A, B] with [A, A]. A naive order-independent "left values are all
        // present in right" comparison would incorrectly treat this as unchanged (both A's are in
        // {A, B}), which would let B's reservation lapse before the space is purged.
        var config = getResult.Item!.ToUpdate();
        config.MatchPatterns =
        [
            new SpaceMatchPattern { Origin = originA },
            new SpaceMatchPattern { Origin = originA }
        ];

        var updateResult = await _admin.UpdateAsync(created.Id!, config, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeFalse();

        // B must remain reserved by the deleted space: another space may not claim it.
        var claimB = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Attempt To Claim B",
                MatchPatterns = [new SpaceMatchPattern { Origin = originB }]
            },
            _ct);
        claimB.IsSuccess.ShouldBeFalse();

        // The deleted space's patterns must remain unchanged.
        var afterFailedUpdate = await _admin.GetAsync(created.Id!, _ct);
        afterFailedUpdate.Item!.MatchPatterns.Count.ShouldBe(2);
        afterFailedUpdate.Item.MatchPatterns.ShouldContain(p => p.Origin == originA);
        afterFailedUpdate.Item.MatchPatterns.ShouldContain(p => p.Origin == originB);
    }

    [Fact]
    public async Task create_rejects_duplicate_match_patterns()
    {
        const string origin = "https://duplicate-pattern.example.com";

        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Duplicate Pattern Space",
                MatchPatterns =
                [
                    new SpaceMatchPattern { Origin = origin },
                    new SpaceMatchPattern { Origin = origin }
                ]
            },
            _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed");
    }

    [Theory]
    [InlineData("/Contoso")]
    [InlineData("/CONTOSO")]
    [InlineData("/conto\u017Fo")] // long s: lowercase, but upper-cases to 'S'
    [InlineData("/\u0131nfo")] // dotless i: not ASCII (invariant casing leaves it alone, unlike the Turkish culture)
    [InlineData("/contos\u212A")] // Kelvin sign: lower-cases to 'k'
    [InlineData("/caf\u00E9")]
    [InlineData("/contoso/sub")]
    [InlineData("/contoso/")]
    [InlineData("/conto_so")]
    [InlineData("/conto.so")]
    [InlineData("/conto%73o")]
    [InlineData("/conto so")]
    [InlineData("/contoso\n")]
    [InlineData("/")]
    [InlineData("contoso")]
    [InlineData("")]
    public async Task create_rejects_path_that_is_not_a_single_lowercase_ascii_segment(string path)
    {
        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Invalid Path",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://invalid-path.example.com", Path = path }]
            },
            _ct);

        ShouldBeMatchPatternFormatError(result, "Path");
    }

    [Theory]
    [InlineData("https://Contoso.example.com")]
    [InlineData("HTTPS://contoso.example.com")]
    [InlineData("https://conto\u017Fo.example.com")] // long s
    [InlineData("https://\u0131nfo.example.com")] // dotless i: not ASCII
    [InlineData("https://caf\u00E9.example.com")] // IDN must be given as punycode
    [InlineData("https://contoso.example.com/")]
    [InlineData("https://contoso.example.com/path")]
    [InlineData("https://contoso.example.com?x=1")]
    [InlineData("https://user@contoso.example.com")]
    [InlineData("https://contoso..example.com")]
    [InlineData("https://.contoso.example.com")]
    [InlineData("https://contoso.example.com.")]
    [InlineData("https://contoso.example.com:")]
    [InlineData("https://contoso.example.com:0")]
    [InlineData("https://contoso.example.com:05001")]
    [InlineData("https://contoso.example.com:65536")]
    [InlineData("https://contoso.example.com:50x1")]
    [InlineData("https://")]
    [InlineData("ftp://contoso.example.com")]
    [InlineData("contoso.example.com")]
    [InlineData("https://contoso.example.com:443")] // default port: second spelling of https://contoso.example.com
    [InlineData("http://contoso.example.com:80")]
    [InlineData("https://-contoso.example.com")]
    [InlineData("https://contoso-.example.com")]
    [InlineData("https://[::1]:5001")]
    [InlineData("https://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.example.com")] // 64-character label
    public async Task create_rejects_origin_that_is_not_lowercase_ascii(string origin)
    {
        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Invalid Origin",
                MatchPatterns = [new SpaceMatchPattern { Origin = origin }]
            },
            _ct);

        ShouldBeMatchPatternFormatError(result, "Origin");
    }

    [Fact]
    public async Task create_rejects_origin_host_longer_than_253_characters()
    {
        var label = new string('a', 63);
        var host = $"{label}.{label}.{label}.{label}"; // 255 characters

        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Long Host",
                MatchPatterns = [new SpaceMatchPattern { Origin = $"https://{host}" }]
            },
            _ct);

        ShouldBeMatchPatternFormatError(result, "Origin");
    }

    [Theory]
    [InlineData("https://format-ok.example.com", null)]
    [InlineData("http://format-ok-port.example.com:5001", null)]
    [InlineData("http://format-ok-http-on-443.example.com:443", null)]
    [InlineData("https://format-ok-https-on-80.example.com:80", null)]
    [InlineData("https://xn--caf-dma.format-ok.example.com", null)]
    [InlineData("https://127.0.0.1:65535", null)]
    [InlineData("https://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.example.com", null)] // 63-character label
    [InlineData(null, "/format-ok-1")]
    [InlineData("https://format-ok-combo.example.com", "/tenant-a")]
    public async Task create_accepts_lowercase_ascii_patterns(string? origin, string? path)
    {
        var result = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Valid Pattern",
                MatchPatterns = [new SpaceMatchPattern { Origin = origin, Path = path }]
            },
            _ct);

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task update_rejects_pattern_that_is_not_lowercase_ascii()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Update Format",
                MatchPatterns = [new SpaceMatchPattern { Path = "/update-format" }]
            },
            _ct);
        var existing = await _admin.GetAsync(created.Id!, _ct);
        var config = existing.Item!.ToUpdate();
        config.MatchPatterns = [new SpaceMatchPattern { Path = "/update-forma\u017F" }];

        var result = await _admin.UpdateAsync(created.Id!, config, existing.Version!, _ct);

        ShouldBeMatchPatternFormatError(result, "Path");
    }

    private static void ShouldBeMatchPatternFormatError(Duende.IdentityServer.Models.SaveResult<SpaceId> result, string patternPart)
    {
        result.IsSuccess.ShouldBeFalse();
        var error = result.Errors.ShouldHaveSingleItem();
        error.Code.ShouldBe("validation_failed");
        error.PropertyNames.ShouldBe(["MatchPatterns"]);
        error.Message.ShouldStartWith($"Match pattern {patternPart} ");
    }

    [Fact]
    public async Task update_on_deleted_space_accepts_reordered_but_otherwise_identical_patterns()
    {
        const string originA = "https://reorder-a.example.com";
        const string originB = "https://reorder-b.example.com";

        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Reorder Pattern Space",
                MatchPatterns =
                [
                    new SpaceMatchPattern { Origin = originA },
                    new SpaceMatchPattern { Origin = originB }
                ]
            },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        await _admin.DeleteAsync(created.Id!, _ct);

        var getResult = await _admin.GetAsync(created.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var config = getResult.Item!.ToUpdate();
        config.MatchPatterns =
        [
            new SpaceMatchPattern { Origin = originB },
            new SpaceMatchPattern { Origin = originA }
        ];
        config.Name = "Reorder Pattern Space Renamed";

        var updateResult = await _admin.UpdateAsync(created.Id!, config, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var afterUpdate = await _admin.GetAsync(created.Id!, _ct);
        afterUpdate.Item!.Name.ShouldBe("Reorder Pattern Space Renamed");
        afterUpdate.Item.MatchPatterns.Count.ShouldBe(2);
        afterUpdate.Item.MatchPatterns.ShouldContain(p => p.Origin == originA);
        afterUpdate.Item.MatchPatterns.ShouldContain(p => p.Origin == originB);
    }

    // These tests exercise the TOCTOU gap directly at the repository layer, which is the sole
    // authority that closes it: SpaceAdmin.UpdateAsync reads the space once (an early, best-effort
    // check) and separately receives an expectedVersion from its caller; SpaceRepository.UpdateAsync
    // re-reads the row immediately before persisting. Reproducing the exact interleaving through the
    // public ISpaceAdmin API would require non-deterministic timing (or invasive hooks) to land a
    // concurrent DeleteAsync between SpaceAdmin's read and SpaceRepository's read while still
    // supplying an expectedVersion that matches the post-delete row. Calling SpaceRepository directly
    // reproduces the same interleaving deterministically: it presents a "stale" SpaceConfiguration
    // captured before a concurrent delete, together with the expectedVersion that is only valid
    // *after* that delete - exactly the shape of the race, without any timing dependency.
    [Fact]
    public async Task repository_update_rejects_pattern_change_when_expected_version_reflects_concurrent_delete()
    {
        const string originalOrigin = "https://race-frozen-pattern.example.com";
        const string attemptedOrigin = "https://race-new-pattern-attempt.example.com";

        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Race Frozen Pattern Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = originalOrigin }]
            },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        var repository = _services.GetRequiredService<SpaceRepository>();

        // Simulates a caller that read the space (via GetByIdRawAsync, as SpaceAdmin.UpdateAsync
        // does) before the space was deleted. At this point IsDeleted is (correctly, at the time)
        // false.
        var staleRead = await repository.GetByIdRawAsync(created.Id!, _ct);
        staleRead.Found.ShouldBeTrue();
        var staleConfig = staleRead.Item!;
        staleConfig.IsDeleted.ShouldBeFalse();

        // A concurrent delete races in between the stale read above and the update below.
        await _admin.DeleteAsync(created.Id!, _ct);

        // The caller's expectedVersion reflects state observed *after* the concurrent delete
        // (e.g. from a separate version probe), while the UpdateSpace payload being applied
        // is still the stale, pre-delete snapshot that attempts to change the match pattern.
        var postDeleteRead = await repository.GetByIdRawAsync(created.Id!, _ct);
        postDeleteRead.Item!.IsDeleted.ShouldBeTrue();

        var staleUpdate = staleConfig.ToUpdate();
        staleUpdate.MatchPatterns = [new SpaceMatchPattern { Origin = attemptedOrigin }];

        var schemaStore = _services.GetRequiredService<ISchemaStore>();
        var schema = await schemaStore.GetAsync(SchemaId.Space, _ct);

        var result = await repository.UpdateAsync(
            created.Id!,
            staleUpdate,
            new AttributeValueCollection(schema, staleUpdate.ExtendedProperties),
            postDeleteRead.Version!.Value,
            _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors!.ShouldContain(e => e.Code == "validation_failed" &&
            e.PropertyNames != null && e.PropertyNames.Contains("MatchPatterns"));

        // The original pattern must remain reserved, and the attempted new pattern must remain free
        // to prove that the rejected update did not partially apply.
        var claimOriginal = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Attempt To Claim Original",
                MatchPatterns = [new SpaceMatchPattern { Origin = originalOrigin }]
            },
            _ct);
        claimOriginal.IsSuccess.ShouldBeFalse();

        var claimAttempted = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Attempt To Claim Attempted",
                MatchPatterns = [new SpaceMatchPattern { Origin = attemptedOrigin }]
            },
            _ct);
        claimAttempted.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task repository_update_does_not_reclaim_eav_unique_key_when_expected_version_reflects_concurrent_delete()
    {
        var props = new AttributeValueCollection();
        props.Set(CompanyIdDef.Code, "race-reusable-company");

        var first = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Race Deleted With Unique Value",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://race-update-after-delete-a.example.com" }],
                ExtendedProperties = props
            },
            _ct);
        first.IsSuccess.ShouldBeTrue();

        var repository = _services.GetRequiredService<SpaceRepository>();

        // Stale read captured before the concurrent delete: still holds the unique attribute value
        // and IsDeleted = false.
        var staleRead = await repository.GetByIdRawAsync(first.Id!, _ct);
        staleRead.Found.ShouldBeTrue();
        var staleConfig = staleRead.Item!;
        staleConfig.IsDeleted.ShouldBeFalse();

        // Concurrent delete releases the unique key.
        await _admin.DeleteAsync(first.Id!, _ct);

        // Another space claims the value that A's deletion released.
        var second = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Race Reused Unique Value Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://race-update-after-delete-b.example.com" }],
                ExtendedProperties = props
            },
            _ct);
        second.IsSuccess.ShouldBeTrue();

        var postDeleteRead = await repository.GetByIdRawAsync(first.Id!, _ct);
        postDeleteRead.Item!.IsDeleted.ShouldBeTrue();

        // Apply a non-pattern metadata edit using the stale (pre-delete) payload, whose
        // ExtendedProperties still carry the now-reclaimed-by-B unique value, but with the
        // expectedVersion that only matches the row *after* the concurrent delete. If EAV
        // suppression were derived from a stale caller-supplied IsDeleted flag rather than the
        // freshly re-read row, this would attempt to rebuild A's unique key and collide with B.
        var staleUpdate = staleConfig.ToUpdate();
        staleUpdate.Name = "Race Deleted A Renamed";

        var schemaStore = _services.GetRequiredService<ISchemaStore>();
        var schema = await schemaStore.GetAsync(SchemaId.Space, _ct);

        var updateResult = await repository.UpdateAsync(
            first.Id!,
            staleUpdate,
            new AttributeValueCollection(schema, staleUpdate.ExtendedProperties),
            postDeleteRead.Version!.Value,
            _ct);

        updateResult.IsSuccess.ShouldBeTrue();

        var afterUpdate = await _admin.GetAsync(first.Id!, _ct);
        afterUpdate.Item!.Name.ShouldBe("Race Deleted A Renamed");
        afterUpdate.Item.IsDeleted.ShouldBeTrue();

        // B must still hold the unique value; a third space claiming the same value must be rejected.
        var third = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Race Should Conflict With B",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://race-update-after-delete-c.example.com" }],
                ExtendedProperties = props
            },
            _ct);
        third.IsSuccess.ShouldBeFalse();
    }

    // Exercises SpaceRepository.UpdateAsync directly (not via ISpaceAdmin) so the assertion is
    // about the repository's own authoritative check, independent of SpaceAdmin's best-effort
    // pre-check (which would otherwise reject the same request first and hide whether the
    // repository's own guard is correct). Persists [A, B] on a deleted space, then attempts to
    // substitute [A, A] with a correct (non-stale) expectedVersion: the repository must reject
    // the substitution on its own, and B must remain reserved.
    [Fact]
    public async Task repository_update_rejects_duplicate_pattern_substitution_on_persisted_deleted_space()
    {
        const string originA = "https://repo-frozen-a.example.com";
        const string originB = "https://repo-frozen-b.example.com";

        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Repo Two Pattern Space",
                MatchPatterns =
                [
                    new SpaceMatchPattern { Origin = originA },
                    new SpaceMatchPattern { Origin = originB }
                ]
            },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        await _admin.DeleteAsync(created.Id!, _ct);

        var repository = _services.GetRequiredService<SpaceRepository>();
        var current = await repository.GetByIdRawAsync(created.Id!, _ct);
        current.Found.ShouldBeTrue();
        current.Item!.IsDeleted.ShouldBeTrue();
        current.Item.MatchPatterns.Count.ShouldBe(2);

        // Substitute [A, B] with [A, A] using the correct, up-to-date expectedVersion. A naive
        // "left values are all present in right" comparison would treat this as unchanged (both
        // A's are present in {A, B}), silently releasing B's reservation.
        var config = current.Item.ToUpdate();
        config.MatchPatterns =
        [
            new SpaceMatchPattern { Origin = originA },
            new SpaceMatchPattern { Origin = originA }
        ];

        var schemaStore = _services.GetRequiredService<ISchemaStore>();
        var schema = await schemaStore.GetAsync(SchemaId.Space, _ct);

        var updateResult = await repository.UpdateAsync(
            created.Id!,
            config,
            new AttributeValueCollection(schema, config.ExtendedProperties),
            current.Version!.Value,
            _ct);

        updateResult.IsSuccess.ShouldBeFalse();
        updateResult.Errors!.ShouldContain(e => e.Code == "validation_failed" &&
            e.PropertyNames != null && e.PropertyNames.Contains("MatchPatterns"));

        // B must remain reserved by the deleted space: no other space may claim it.
        var claimB = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Repo Attempt To Claim B",
                MatchPatterns = [new SpaceMatchPattern { Origin = originB }]
            },
            _ct);
        claimB.IsSuccess.ShouldBeFalse();

        // The persisted patterns must remain unchanged.
        var afterFailedUpdate = await repository.GetByIdRawAsync(created.Id!, _ct);
        afterFailedUpdate.Item!.MatchPatterns.Count.ShouldBe(2);
        afterFailedUpdate.Item.MatchPatterns.ShouldContain(p => p.Origin == originA);
        afterFailedUpdate.Item.MatchPatterns.ShouldContain(p => p.Origin == originB);
    }

    // Queries the underlying storage's search fields directly (bypassing ISpaceAdmin.QueryAsync,
    // which currently filters client-side on the DSO and does not exercise search fields at all)
    // to make the EAV search-field lifecycle deterministic and behavior-focused: proves the
    // queryable "theme" search field is present while the space is live, removed once the space is
    // deleted, and stays removed after a normal deleted-space metadata update (via ISpaceAdmin).
    [Fact]
    public async Task deleted_space_eav_search_field_is_removed_and_stays_removed_after_normal_update()
    {
        const string themeValue = "search-field-lifecycle-theme";
        var themeField = new StringField("theme").Equals(themeValue);

        var storageAccessor = _services.GetRequiredService<ManagementStorageAccessor>();
        var partitionedStorage = storageAccessor.GetManagementStorage();

        async Task<bool> ThemeSearchFieldMatchesAsync()
        {
            var result = await partitionedStorage.QueryAsync(
                SpaceDso.EntityType,
                themeField,
                SortParameter.Empty,
                Duende.Storage.Internal.Pagination.DataRange.FromOffset(0, null),
                _ct);
            return result.Items.Count > 0;
        }

        var props = new AttributeValueCollection();
        props.Set(ThemeDef.Code, themeValue);

        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Search Field Lifecycle Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://search-field-lifecycle.example.com" }],
                ExtendedProperties = props
            },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        // Search field is present while the space is live.
        (await ThemeSearchFieldMatchesAsync()).ShouldBeTrue();

        await _admin.DeleteAsync(created.Id!, _ct);

        // Deletion removes the search field.
        (await ThemeSearchFieldMatchesAsync()).ShouldBeFalse();

        // A normal deleted-space metadata update (via ISpaceAdmin) must not resurrect the search field.
        var getResult = await _admin.GetAsync(created.Id!, _ct);
        getResult.Found.ShouldBeTrue();
        var config = getResult.Item!.ToUpdate();
        config.Name = "Search Field Lifecycle Space Renamed";

        var updateResult = await _admin.UpdateAsync(created.Id!, config, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        (await ThemeSearchFieldMatchesAsync()).ShouldBeFalse();

        var afterUpdate = await _admin.GetAsync(created.Id!, _ct);
        afterUpdate.Found.ShouldBeTrue();
        afterUpdate.Item!.Name.ShouldBe("Search Field Lifecycle Space Renamed");
        afterUpdate.Item.IsDeleted.ShouldBeTrue();
    }

    // Reproduces the same deterministic race as the "repository_update_*" tests above (see the
    // comment preceding repository_update_rejects_pattern_change_when_expected_version_reflects_concurrent_delete):
    // the stale SpaceConfiguration must be captured *before* the concurrent delete, while the space
    // is still live, so its IsDeleted flag genuinely reflects the pre-delete state. The subsequent
    // repository-level update is then applied using that pre-delete payload together with the
    // expectedVersion observed *after* the delete - the exact shape of the race. This proves that
    // EAV search-field suppression is derived from the freshly re-read row's deletion state, not
    // from a stale caller-supplied IsDeleted flag, even though the stale payload's
    // ExtendedProperties still carry the theme value.
    [Fact]
    public async Task deleted_space_eav_search_field_stays_removed_after_stale_concurrent_delete_update()
    {
        const string themeValue = "search-field-lifecycle-theme-raced";
        var themeField = new StringField("theme").Equals(themeValue);

        var storageAccessor = _services.GetRequiredService<ManagementStorageAccessor>();
        var partitionedStorage = storageAccessor.GetManagementStorage();

        async Task<bool> ThemeSearchFieldMatchesAsync()
        {
            var result = await partitionedStorage.QueryAsync(
                SpaceDso.EntityType,
                themeField,
                SortParameter.Empty,
                Duende.Storage.Internal.Pagination.DataRange.FromOffset(0, null),
                _ct);
            return result.Items.Count > 0;
        }

        var props = new AttributeValueCollection();
        props.Set(ThemeDef.Code, themeValue);

        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Search Field Lifecycle Space Raced Source",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://search-field-lifecycle-raced.example.com" }],
                ExtendedProperties = props
            },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        // Search field is present while the space is live.
        (await ThemeSearchFieldMatchesAsync()).ShouldBeTrue();

        var repository = _services.GetRequiredService<SpaceRepository>();

        // Simulates a caller that read the space (via GetByIdRawAsync, as SpaceAdmin.UpdateAsync
        // does) before the space was deleted. At this point IsDeleted is (correctly, at the time)
        // false, and the payload's ExtendedProperties still carry the theme value.
        var staleRead = await repository.GetByIdRawAsync(created.Id!, _ct);
        staleRead.Found.ShouldBeTrue();
        var staleConfig = staleRead.Item!;
        staleConfig.IsDeleted.ShouldBeFalse();

        // A concurrent delete races in between the stale read above and the update below.
        await _admin.DeleteAsync(created.Id!, _ct);

        // Deletion removes the search field.
        (await ThemeSearchFieldMatchesAsync()).ShouldBeFalse();

        // The caller's expectedVersion reflects state observed *after* the concurrent delete, while
        // the SpaceConfiguration payload being applied is still the stale, pre-delete snapshot.
        var postDeleteRead = await repository.GetByIdRawAsync(created.Id!, _ct);
        postDeleteRead.Item!.IsDeleted.ShouldBeTrue();

        var staleUpdate = staleConfig.ToUpdate();
        staleUpdate.Name = "Search Field Lifecycle Space Raced";

        var schemaStore = _services.GetRequiredService<ISchemaStore>();
        var schema = await schemaStore.GetAsync(SchemaId.Space, _ct);

        var repoUpdateResult = await repository.UpdateAsync(
            created.Id!,
            staleUpdate,
            new AttributeValueCollection(schema, staleUpdate.ExtendedProperties),
            postDeleteRead.Version!.Value,
            _ct);

        repoUpdateResult.IsSuccess.ShouldBeTrue();

        // Even though staleConfig's ExtendedProperties still carry the theme value, the search
        // field must not be resurrected because the row is deleted at the time of the update.
        (await ThemeSearchFieldMatchesAsync()).ShouldBeFalse();

        var afterRepoUpdate = await _admin.GetAsync(created.Id!, _ct);
        afterRepoUpdate.Found.ShouldBeTrue();
        afterRepoUpdate.Item!.Name.ShouldBe("Search Field Lifecycle Space Raced");
        afterRepoUpdate.Item.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task undelete_restores_soft_deleted_space()
    {
        const string spaceOrigin = "https://undelete.example.com";
        const string spaceName = "Undelete Space";
        var spacePattern = new SpaceMatchPattern { Origin = spaceOrigin };

        var createSpaceResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = spaceName,
                MatchPatterns = [spacePattern]
            },
            _ct);
        createSpaceResult.IsSuccess.ShouldBeTrue();

        var spaceId = createSpaceResult.Id!;
        var spaceBeforeDelete = await _admin.GetAsync(spaceId, _ct);
        var autoAssignedPoolId = spaceBeforeDelete.Item!.PoolId;

        await _admin.DeleteAsync(spaceId, _ct);

        var undeleteResult = await _admin.UndeleteAsync(spaceId, _ct);
        undeleteResult.IsSuccess.ShouldBeTrue();

        var restoredSpace = await _admin.GetAsync(spaceId, _ct);
        restoredSpace.Found.ShouldBeTrue("restored space must be findable by id");
        restoredSpace.Item!.Name.ShouldBe(spaceName, "name must survive the round trip");
        restoredSpace.Item.PoolId.ShouldBe(autoAssignedPoolId, "auto-assigned pool id must survive the round trip");
        restoredSpace.Item.MatchPatterns.ShouldContain(
            pattern => pattern.Origin == spaceOrigin,
            "match patterns must survive the round trip");

        var allSpaces = await _admin.QueryAsync(
            QueryRequest.Create<SpaceFilter, SpaceSortField>(),
            _ct);
        allSpaces.Results.ShouldContain(
            space => space.Id == spaceId.Value,
            "restored space must reappear in QueryAsync results");

        var store = _services.GetRequiredService<ISpaceStore>();

        var resolvedSpace = await store.TryResolveSpace(spacePattern, _ct);
        resolvedSpace.ShouldNotBeNull("restored space must resolve for live traffic");
        resolvedSpace.SpaceId.ShouldBe(
            spaceId.Value,
            "resolution must return the restored space id, not some other space");

        var isOriginClaimed = await store.IsOriginClaimed(spaceOrigin, _ct);
        isOriginClaimed.ShouldBeTrue("origin must be reported as claimed once the space is restored");
    }

    [Fact]
    public async Task restored_space_serves_traffic_that_was_rejected_while_deleted()
    {
        const string spaceOrigin = "https://cache-bust.example.com";
        var spacePattern = new SpaceMatchPattern { Origin = spaceOrigin };

        var createSpaceResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Cache Bust Space",
                MatchPatterns = [spacePattern]
            },
            _ct);
        createSpaceResult.IsSuccess.ShouldBeTrue();

        var spaceId = createSpaceResult.Id!;
        var store = _services.GetRequiredService<ISpaceStore>();

        var resolvedBeforeDelete = await store.TryResolveSpace(spacePattern, _ct);
        resolvedBeforeDelete.ShouldNotBeNull("baseline: created space must resolve, and this warms the positive cache entries");
        (await store.IsOriginClaimed(spaceOrigin, _ct)).ShouldBeTrue("baseline: origin must be claimed, and this warms the origin-claim cache");

        await _admin.DeleteAsync(spaceId, _ct);

        var resolvedAfterDelete = await store.TryResolveSpace(spacePattern, _ct);
        resolvedAfterDelete.ShouldBeNull("delete must bust the pattern cache: a stale positive would keep routing traffic to the deleted space");
        (await store.IsOriginClaimed(spaceOrigin, _ct)).ShouldBeFalse("delete must bust the origin-claim cache: this call also populates a poisoned negative entry");

        await _admin.UndeleteAsync(spaceId, _ct);

        var resolvedAfterUndelete = await store.TryResolveSpace(spacePattern, _ct);
        resolvedAfterUndelete.ShouldNotBeNull("undelete must evict the poisoned negative pattern-cache entry");
        resolvedAfterUndelete.SpaceId.ShouldBe(spaceId.Value, "resolution must return the restored space, not a stale null");

        (await store.IsOriginClaimed(spaceOrigin, _ct)).ShouldBeTrue("undelete must evict the poisoned negative origin-claim cache entry");
    }

    [Fact]
    public async Task undelete_never_existed_returns_not_found()
    {
        var neverExistedSpaceId = (SpaceId)Guid.CreateVersion7();

        var undeleteResult = await _admin.UndeleteAsync(neverExistedSpaceId, _ct);

        undeleteResult.IsSuccess.ShouldBeFalse();
        undeleteResult.Errors!.ShouldContain(
            error => error.Code == "not_found",
            "failure must be reported as not_found so callers can distinguish it from other errors");
    }

    [Fact]
    public async Task undelete_after_purge_returns_not_found()
    {
        var createSpaceResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Purge Then Undelete",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://purge-undelete.example.com" }]
            },
            _ct);
        createSpaceResult.IsSuccess.ShouldBeTrue();

        var purgedSpaceId = createSpaceResult.Id!;
        await _admin.DeleteAsync(purgedSpaceId, _ct);
        await _admin.PurgeAsync(purgedSpaceId, _ct);

        var undeleteResult = await _admin.UndeleteAsync(purgedSpaceId, _ct);

        undeleteResult.IsSuccess.ShouldBeFalse();
        undeleteResult.Errors!.ShouldContain(
            error => error.Code == "not_found",
            "purged space must be indistinguishable from a never-existed space");
    }

    [Fact]
    public async Task undelete_fails_when_a_unique_value_is_taken_by_another_space()
    {
        const string contestedCompanyId = "claimed-value";

        var spaceProperties = new AttributeValueCollection();
        spaceProperties.Set(CompanyIdDef.Code, contestedCompanyId);

        var createDeletedSpaceResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Deleted Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://a.example.com" }],
                ExtendedProperties = spaceProperties
            },
            _ct);
        createDeletedSpaceResult.IsSuccess.ShouldBeTrue();

        var deletedSpaceId = createDeletedSpaceResult.Id!;
        await _admin.DeleteAsync(deletedSpaceId, _ct);

        var createClaimantSpaceResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Claimant Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://b.example.com" }],
                ExtendedProperties = spaceProperties
            },
            _ct);
        createClaimantSpaceResult.IsSuccess.ShouldBeTrue(
            "claimant space must be creatable while the original is soft-deleted (delete drops unique keys)");

        var claimantSpaceId = createClaimantSpaceResult.Id!;

        var undeleteResult = await _admin.UndeleteAsync(deletedSpaceId, _ct);

        undeleteResult.IsSuccess.ShouldBeFalse(
            "undelete must fail when a remembered unique EAV value has been claimed by another space");
        undeleteResult.Errors!.ShouldContain(
            error =>
                error.Code == "eav_conflict" &&
                error.Message.Contains(CompanyIdDef.Code.Value, StringComparison.Ordinal) &&
                error.Message.Contains(contestedCompanyId, StringComparison.Ordinal) &&
                error.Message.Contains(claimantSpaceId.Value.ToString(), StringComparison.Ordinal),
            "conflict error must name the attribute, the contested value, and the current holder so operators can resolve it");

        var deletedSpaceAfterFailedUndelete = await _admin.GetAsync(deletedSpaceId, _ct);
        deletedSpaceAfterFailedUndelete.Found.ShouldBeTrue();
        deletedSpaceAfterFailedUndelete.Item!.IsDeleted.ShouldBeTrue(
            "failed undelete must be atomic: the space remains soft-deleted");
    }

    [Fact]
    public async Task undelete_fails_and_reports_every_conflicting_attribute()
    {
        const string contestedCompanyId = "conflict-x";
        const string contestedSecondaryId = "conflict-y";
        const string uncontestedTertiaryId = "conflict-z";

        var deletedSpaceProperties = new AttributeValueCollection();
        deletedSpaceProperties.Set(CompanyIdDef.Code, contestedCompanyId);
        deletedSpaceProperties.Set(SecondaryIdDef.Code, contestedSecondaryId);
        deletedSpaceProperties.Set(TertiaryIdDef.Code, uncontestedTertiaryId);

        var createDeletedSpaceResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Deleted Space With Three Unique Values",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://multi-a.example.com" }],
                ExtendedProperties = deletedSpaceProperties
            },
            _ct);
        createDeletedSpaceResult.IsSuccess.ShouldBeTrue();

        var deletedSpaceId = createDeletedSpaceResult.Id!;
        await _admin.DeleteAsync(deletedSpaceId, _ct);

        var companyIdClaimantProperties = new AttributeValueCollection();
        companyIdClaimantProperties.Set(CompanyIdDef.Code, contestedCompanyId);

        var createCompanyIdClaimantResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Company Id Claimant",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://multi-b.example.com" }],
                ExtendedProperties = companyIdClaimantProperties
            },
            _ct);
        createCompanyIdClaimantResult.IsSuccess.ShouldBeTrue("company-id claimant creation is a precondition for this test");
        var companyIdClaimantSpaceId = createCompanyIdClaimantResult.Id!;

        var secondaryIdClaimantProperties = new AttributeValueCollection();
        secondaryIdClaimantProperties.Set(SecondaryIdDef.Code, contestedSecondaryId);

        var createSecondaryIdClaimantResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Secondary Id Claimant",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://multi-c.example.com" }],
                ExtendedProperties = secondaryIdClaimantProperties
            },
            _ct);
        createSecondaryIdClaimantResult.IsSuccess.ShouldBeTrue("secondary-id claimant creation is a precondition for this test");
        var secondaryIdClaimantSpaceId = createSecondaryIdClaimantResult.Id!;

        var undeleteResult = await _admin.UndeleteAsync(deletedSpaceId, _ct);

        undeleteResult.IsSuccess.ShouldBeFalse("undelete must fail when any remembered unique EAV value is claimed");
        undeleteResult.Errors!.ShouldContain(
            error =>
                error.Code == "eav_conflict" &&
                error.Message.Contains(CompanyIdDef.Code.Value, StringComparison.Ordinal) &&
                error.Message.Contains(contestedCompanyId, StringComparison.Ordinal) &&
                error.Message.Contains(companyIdClaimantSpaceId.Value.ToString(), StringComparison.Ordinal),
            "first conflict (company-id) must be enumerated with attribute, value, and holder");
        undeleteResult.Errors!.ShouldContain(
            error =>
                error.Code == "eav_conflict" &&
                error.Message.Contains(SecondaryIdDef.Code.Value, StringComparison.Ordinal) &&
                error.Message.Contains(contestedSecondaryId, StringComparison.Ordinal) &&
                error.Message.Contains(secondaryIdClaimantSpaceId.Value.ToString(), StringComparison.Ordinal),
            "second conflict (secondary-id) must also be enumerated: enumeration is exhaustive, not fail-fast");
        undeleteResult.Errors!.ShouldNotContain(
            error => error.Message.Contains(uncontestedTertiaryId, StringComparison.Ordinal),
            "uncontested attribute must not appear in the conflict list");

        var deletedSpaceAfterFailedUndelete = await _admin.GetAsync(deletedSpaceId, _ct);
        deletedSpaceAfterFailedUndelete.Found.ShouldBeTrue();
        deletedSpaceAfterFailedUndelete.Item!.IsDeleted.ShouldBeTrue(
            "failed undelete must be atomic: the space remains soft-deleted");
    }

    [Fact]
    public async Task undelete_prevents_another_space_from_claiming_the_restored_values()
    {
        const string reclaimedCompanyId = "reclaimed-value";

        var deletedSpaceProperties = new AttributeValueCollection();
        deletedSpaceProperties.Set(CompanyIdDef.Code, reclaimedCompanyId);

        var createDeletedSpaceResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Reclaim Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://reclaim.example.com" }],
                ExtendedProperties = deletedSpaceProperties
            },
            _ct);
        createDeletedSpaceResult.IsSuccess.ShouldBeTrue();

        var reclaimedSpaceId = createDeletedSpaceResult.Id!;
        await _admin.DeleteAsync(reclaimedSpaceId, _ct);

        var undeleteResult = await _admin.UndeleteAsync(reclaimedSpaceId, _ct);
        undeleteResult.IsSuccess.ShouldBeTrue();

        var wouldCollideProperties = new AttributeValueCollection();
        wouldCollideProperties.Set(CompanyIdDef.Code, reclaimedCompanyId);

        var createWouldCollideResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Would Collide Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://collide.example.com" }],
                ExtendedProperties = wouldCollideProperties
            },
            _ct);

        createWouldCollideResult.IsSuccess.ShouldBeFalse(
            "the unique EAV key must be re-registered on undelete, so a second space cannot claim the same value");
    }

    [Fact]
    public async Task undelete_round_trip_bumps_version_only_on_real_state_change()
    {
        var createSpaceResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Round Trip Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://round-trip.example.com" }]
            },
            _ct);
        createSpaceResult.IsSuccess.ShouldBeTrue();

        var spaceId = createSpaceResult.Id!;
        var versionAfterCreate = createSpaceResult.Version!.Value;

        var firstDeleteResult = await _admin.DeleteAsync(spaceId, _ct);
        var versionAfterFirstDelete = firstDeleteResult.Version!.Value;
        versionAfterFirstDelete.ShouldBeGreaterThan(
            versionAfterCreate,
            "delete is a state change and must bump the version");

        var firstUndeleteResult = await _admin.UndeleteAsync(spaceId, _ct);
        var versionAfterFirstUndelete = firstUndeleteResult.Version!.Value;
        versionAfterFirstUndelete.ShouldBeGreaterThan(
            versionAfterFirstDelete,
            "undelete of a soft-deleted space is a state change and must bump the version");

        var noopUndeleteResult = await _admin.UndeleteAsync(spaceId, _ct);
        var versionAfterNoopUndelete = noopUndeleteResult.Version!.Value;
        versionAfterNoopUndelete.ShouldBe(
            versionAfterFirstUndelete,
            "undelete of an already-active space is a no-op and must not bump the version");

        var secondDeleteResult = await _admin.DeleteAsync(spaceId, _ct);
        var versionAfterSecondDelete = secondDeleteResult.Version!.Value;
        versionAfterSecondDelete.ShouldBeGreaterThan(
            versionAfterFirstUndelete,
            "a second delete after restore must bump the version again");

        var secondUndeleteResult = await _admin.UndeleteAsync(spaceId, _ct);
        var versionAfterSecondUndelete = secondUndeleteResult.Version!.Value;
        versionAfterSecondUndelete.ShouldBeGreaterThan(
            versionAfterSecondDelete,
            "a second undelete after re-delete must bump the version again");
    }

    [Fact]
    public async Task undelete_succeeds_and_drops_stored_attribute_no_longer_represented_by_schema()
    {
        // Two service providers share the same in-memory SQLite database so that
        // the same physical space record can be seen under two different schemas.
        var sharedDatabase = $"schema-drift-{Guid.NewGuid():N}";

        var schemaWithBothAttributes = new SchemaConfiguration
        {
            SchemaId = SchemaId.Space,
            DisplayName = "Space",
            Description = "Extended attributes for spaces.",
            AttributeDefinitions = [CompanyIdDef, SecondaryIdDef]
        };

        var originalSchemaCollection = new ServiceCollection()
            .AddLogging();
        originalSchemaCollection.AddIdentityServerBuilder().AddSpaces(_ => { });
        originalSchemaCollection
            .AddStorageInternal(builder => builder.AddSqliteInMemory(dataSourceName: sharedDatabase))
            .AddSingleton<ISchemaStore>(new InMemorySchemaStore([schemaWithBothAttributes]));
        TestSpacesLicense.RegisterEntitled(originalSchemaCollection);
        await using var originalSchemaServices = originalSchemaCollection.BuildServiceProvider();

        await originalSchemaServices.GetRequiredService<IStorageInstanceSchema>().MigrateAsync(_ct);
        var adminUnderOriginalSchema = originalSchemaServices.GetRequiredService<ISpaceAdmin>();

        var driftedSpaceProperties = new AttributeValueCollection();
        driftedSpaceProperties.Set(CompanyIdDef.Code, "drift-corp");
        driftedSpaceProperties.Set(SecondaryIdDef.Code, "drift-secondary");

        var createDriftedSpaceResult = await adminUnderOriginalSchema.CreateAsync(
            new CreateSpace
            {
                Name = "Schema Drift Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://schema-drift.example.com" }],
                ExtendedProperties = driftedSpaceProperties
            },
            _ct);
        createDriftedSpaceResult.IsSuccess.ShouldBeTrue("space creation is a precondition for this test");

        var driftedSpaceId = createDriftedSpaceResult.Id!;
        await adminUnderOriginalSchema.DeleteAsync(driftedSpaceId, _ct);

        var schemaMissingCompanyId = new SchemaConfiguration
        {
            SchemaId = SchemaId.Space,
            DisplayName = "Space",
            Description = "Extended attributes for spaces.",
            AttributeDefinitions = [SecondaryIdDef with { Code = AttributeCode.Create("SECONDARY_ID") }]
        };

        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        var reducedSchemaCollection = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs)));
        reducedSchemaCollection.AddIdentityServerBuilder().AddSpaces(_ => { });
        reducedSchemaCollection
            .AddStorageInternal(builder => builder.AddSqliteInMemory(dataSourceName: sharedDatabase))
            .AddSingleton<ISchemaStore>(new InMemorySchemaStore([schemaMissingCompanyId]));
        TestSpacesLicense.RegisterEntitled(reducedSchemaCollection);
        await using var reducedSchemaServices = reducedSchemaCollection.BuildServiceProvider();

        var adminUnderReducedSchema = reducedSchemaServices.GetRequiredService<ISpaceAdmin>();

        var undeleteResult = await adminUnderReducedSchema.UndeleteAsync(driftedSpaceId, _ct);

        undeleteResult.IsSuccess.ShouldBeTrue(
            "undelete must always succeed: a stored value that no longer fits the schema is left out, not fatal");

        var warnings = logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warnings.Count.ShouldBe(1, "the undelete pre-check reads silently, so only the repository's undelete read logs");
        warnings.ShouldAllBe(r => r.Message.Contains(CompanyIdDef.Code.Value, StringComparison.Ordinal));
        warnings.ShouldAllBe(r => !r.Message.Contains("drift-corp", StringComparison.Ordinal));

        var restored = await adminUnderReducedSchema.GetAsync(driftedSpaceId, _ct);
        restored.Found.ShouldBeTrue();
        restored.Item!.IsDeleted.ShouldBeFalse();
        restored.Item.ExtendedProperties.Count.ShouldBe(1, "the attribute the current schema cannot represent is left out");
        restored.Item.ExtendedProperties.TryGet(CompanyIdDef.Code, out _).ShouldBeFalse();
        restored.Item.ExtendedProperties.TryGet(SecondaryIdDef.Code, out var secondary).ShouldBeTrue();
        secondary!.TryGetValue<string>(out var secondaryValue).ShouldBeTrue();
        secondaryValue.ShouldBe("drift-secondary");
    }

    [Fact]
    public async Task undelete_succeeds_and_drops_stored_nested_property_no_longer_represented_by_schema()
    {
        var sharedDatabase = $"nested-drift-{Guid.NewGuid():N}";
        var contactCode = AttributeCode.Create("contact_info");
        AttributeDefinition ContactDefinition(params string[] properties) => new()
        {
            Code = contactCode,
            AttributeType = new ComplexAttributeType(properties.ToDictionary(
                p => AttributeCode.Create(p), _ => ComplexAttributeProperty.Of(ScalarDataType.String)))
        };

        ServiceProvider BuildServices(AttributeDefinition definition, FakeLogCollector? logs = null)
        {
            var services = new ServiceCollection().AddLogging(logging =>
            {
                if (logs is not null)
                {
                    logging.AddProvider(new FakeLoggerProvider(logs));
                }
            });
            services.AddIdentityServerBuilder().AddSpaces(_ => { });
            services
                .AddStorageInternal(builder => builder.AddSqliteInMemory(dataSourceName: sharedDatabase))
                .AddSingleton<ISchemaStore>(new InMemorySchemaStore([new SchemaConfiguration
                {
                    SchemaId = SchemaId.Space,
                    DisplayName = "Space",
                    Description = "Extended attributes for spaces.",
                    AttributeDefinitions = [definition]
                }]));
            TestSpacesLicense.RegisterEntitled(services);
            return services.BuildServiceProvider();
        }

        await using var originalServices = BuildServices(ContactDefinition("note", "removed_property"));
        await originalServices.GetRequiredService<IStorageInstanceSchema>().MigrateAsync(_ct);
        var originalAdmin = originalServices.GetRequiredService<ISpaceAdmin>();
        var properties = new AttributeValueCollection();
        properties.Set(contactCode, (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["note"] = "kept",
            ["removed_property"] = "stored-nested-text"
        });
        var created = await originalAdmin.CreateAsync(
            new CreateSpace
            {
                Name = "Nested Drift Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://nested-drift.example.com" }],
                ExtendedProperties = properties
            },
            _ct);
        created.IsSuccess.ShouldBeTrue("space creation is a precondition for this test");
        await originalAdmin.DeleteAsync(created.Id!, _ct);

        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        await using var reducedServices = BuildServices(ContactDefinition("note"), logs);
        var reducedAdmin = reducedServices.GetRequiredService<ISpaceAdmin>();

        var undeleteResult = await reducedAdmin.UndeleteAsync(created.Id!, _ct);

        undeleteResult.IsSuccess.ShouldBeTrue(
            "undelete must always succeed: a nested property the schema no longer defines makes the whole attribute non-compliant, and it is left out, not fatal");

        var nestedWarnings = logs.GetSnapshot()
            .Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped")
            .ToList();
        nestedWarnings.Count.ShouldBe(1, "the undelete pre-check reads silently, so only the repository's undelete read logs");
        nestedWarnings.ShouldAllBe(r => r.Message.Contains(contactCode.Value, StringComparison.Ordinal));
        nestedWarnings.ShouldAllBe(r => r.Message.Contains("removed_property", StringComparison.Ordinal), "the path of the dropped nested property is listed");
        nestedWarnings.ShouldAllBe(r => !r.Message.Contains("stored-nested-text", StringComparison.Ordinal), "the warning lists paths, never values");

        var restored = await reducedAdmin.GetAsync(created.Id!, _ct);
        restored.Found.ShouldBeTrue();
        restored.Item!.IsDeleted.ShouldBeFalse();
        restored.Item.ExtendedProperties.TryGet(contactCode, out var contact).ShouldBeTrue(
            "the attribute is still represented: only the nested property that no longer fits the schema is left out");
        contact!.TryGetValue<IReadOnlyDictionary<string, object>>(out var contactValue).ShouldBeTrue();
        contactValue!.ShouldContainKey("note");
        contactValue.ShouldNotContainKey("removed_property");
    }

    [Fact]
    public async Task undelete_succeeds_without_a_required_attribute_whose_stored_value_no_longer_fits_schema()
    {
        var sharedDatabase = $"required-skip-{Guid.NewGuid():N}";
        var companyIdCode = AttributeCode.Create("company_id");
        var themeCode = AttributeCode.Create("theme");

        ServiceProvider BuildServices(ScalarDataType companyIdType, FakeLogCollector? logs = null)
        {
            var services = new ServiceCollection().AddLogging(logging =>
            {
                if (logs is not null)
                {
                    logging.AddProvider(new FakeLoggerProvider(logs));
                }
            });
            services.AddIdentityServerBuilder().AddSpaces(_ => { });
            services
                .AddStorageInternal(builder => builder.AddSqliteInMemory(dataSourceName: sharedDatabase))
                .AddSingleton<ISchemaStore>(new InMemorySchemaStore([new SchemaConfiguration
                {
                    SchemaId = SchemaId.Space,
                    DisplayName = "Space",
                    Description = "Extended attributes for spaces.",
                    AttributeDefinitions =
                    [
                        new AttributeDefinition
                        {
                            Code = companyIdCode,
                            AttributeType = new ScalarAttributeType(companyIdType),
                            IsRequired = true
                        },
                        new AttributeDefinition
                        {
                            Code = themeCode,
                            AttributeType = new ScalarAttributeType(ScalarDataType.String)
                        }
                    ]
                }]));
            TestSpacesLicense.RegisterEntitled(services);
            return services.BuildServiceProvider();
        }

        await using var originalServices = BuildServices(ScalarDataType.String);
        await originalServices.GetRequiredService<IStorageInstanceSchema>().MigrateAsync(_ct);
        var originalAdmin = originalServices.GetRequiredService<ISpaceAdmin>();
        var properties = new AttributeValueCollection();
        properties.Set(companyIdCode, "acme-corp");
        properties.Set(themeCode, "dark");
        var created = await originalAdmin.CreateAsync(
            new CreateSpace
            {
                Name = "Required Attribute Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://required-skip.example.com" }],
                ExtendedProperties = properties
            },
            _ct);
        created.IsSuccess.ShouldBeTrue("space creation is a precondition for this test");
        await originalAdmin.DeleteAsync(created.Id!, _ct);

        // The schema narrows company_id to Integer: the stored string "acme-corp" no longer fits.
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        await using var narrowedServices = BuildServices(ScalarDataType.Integer, logs);
        var narrowedAdmin = narrowedServices.GetRequiredService<ISpaceAdmin>();

        var undeleteResult = await narrowedAdmin.UndeleteAsync(created.Id!, _ct);

        undeleteResult.IsSuccess.ShouldBeTrue(
            "undelete must succeed even though it leaves out the only value for a required attribute");

        logs.GetSnapshot().Count(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ShouldBe(1, "the undelete pre-check reads silently, so only the repository's undelete read logs");

        var restored = await narrowedAdmin.GetAsync(created.Id!, _ct);
        restored.Item!.IsDeleted.ShouldBeFalse();
        restored.Item.ExtendedProperties.TryGet(companyIdCode, out _).ShouldBeFalse();

        // A later update that does not supply the missing required value fails, until one is given.
        var unchangedUpdateResult = await narrowedAdmin.UpdateAsync(
            created.Id!,
            new UpdateSpace
            {
                Name = restored.Item.Name,
                MatchPatterns = restored.Item.MatchPatterns.ToList(),
                ExtendedProperties = restored.Item.ExtendedProperties
            },
            expectedVersion: restored.Version!.Value,
            _ct);

        unchangedUpdateResult.IsSuccess.ShouldBeFalse();
        unchangedUpdateResult.Errors!.ShouldContain(
            error => error.Message.Contains("Required attribute", StringComparison.Ordinal) &&
                     error.Message.Contains(companyIdCode.Value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task undelete_succeeds_without_a_required_attribute_that_was_never_stored()
    {
        var sharedDatabase = $"required-added-{Guid.NewGuid():N}";
        var themeCode = AttributeCode.Create("theme");
        var mandatoryCode = AttributeCode.Create("mandatory_field");

        ServiceProvider BuildServices(bool mandatoryFieldExists, FakeLogCollector? logs = null)
        {
            var definitions = new List<AttributeDefinition>
            {
                new() { Code = themeCode, AttributeType = new ScalarAttributeType(ScalarDataType.String) }
            };
            if (mandatoryFieldExists)
            {
                definitions.Add(new AttributeDefinition
                {
                    Code = mandatoryCode,
                    AttributeType = new ScalarAttributeType(ScalarDataType.String),
                    IsRequired = true
                });
            }

            var services = new ServiceCollection().AddLogging(logging =>
            {
                if (logs is not null)
                {
                    logging.AddProvider(new FakeLoggerProvider(logs));
                }
            });
            services.AddIdentityServerBuilder().AddSpaces(_ => { });
            services
                .AddStorageInternal(builder => builder.AddSqliteInMemory(dataSourceName: sharedDatabase))
                .AddSingleton<ISchemaStore>(new InMemorySchemaStore([new SchemaConfiguration
                {
                    SchemaId = SchemaId.Space,
                    DisplayName = "Space",
                    Description = "Extended attributes for spaces.",
                    AttributeDefinitions = definitions
                }]));
            TestSpacesLicense.RegisterEntitled(services);
            return services.BuildServiceProvider();
        }

        await using var originalServices = BuildServices(mandatoryFieldExists: false);
        await originalServices.GetRequiredService<IStorageInstanceSchema>().MigrateAsync(_ct);
        var originalAdmin = originalServices.GetRequiredService<ISpaceAdmin>();
        var properties = new AttributeValueCollection();
        properties.Set(themeCode, "dark");
        var created = await originalAdmin.CreateAsync(
            new CreateSpace
            {
                Name = "Required Added Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://required-added.example.com" }],
                ExtendedProperties = properties
            },
            _ct);
        created.IsSuccess.ShouldBeTrue("space creation is a precondition for this test");
        await originalAdmin.DeleteAsync(created.Id!, _ct);

        // mandatory_field became required after the deletion; it was never stored, so nothing is skipped.
        var logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
        await using var laterServices = BuildServices(mandatoryFieldExists: true, logs);
        var laterAdmin = laterServices.GetRequiredService<ISpaceAdmin>();

        var undeleteResult = await laterAdmin.UndeleteAsync(created.Id!, _ct);

        undeleteResult.IsSuccess.ShouldBeTrue(
            "undelete must succeed even though it cannot supply a value for an attribute that became required after the deletion");
        logs.GetSnapshot().ShouldNotContain(
            r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped",
            "nothing was skipped: the attribute was never stored");

        var restored = await laterAdmin.GetAsync(created.Id!, _ct);
        restored.Item!.IsDeleted.ShouldBeFalse();

        var unchangedUpdateResult = await laterAdmin.UpdateAsync(
            created.Id!,
            new UpdateSpace
            {
                Name = restored.Item.Name,
                MatchPatterns = restored.Item.MatchPatterns.ToList(),
                ExtendedProperties = restored.Item.ExtendedProperties
            },
            expectedVersion: restored.Version!.Value,
            _ct);

        unchangedUpdateResult.IsSuccess.ShouldBeFalse();
        unchangedUpdateResult.Errors!.ShouldContain(
            error => error.Message.Contains("Required attribute", StringComparison.Ordinal) &&
                     error.Message.Contains(mandatoryCode.Value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task undelete_skips_a_unique_value_that_no_longer_fits_schema_and_releases_it_for_other_spaces()
    {
        var sharedDatabase = $"unique-skip-{Guid.NewGuid():N}";
        var companyIdCode = AttributeCode.Create("company_id");

        ServiceProvider BuildServices(ScalarDataType companyIdType)
        {
            var services = new ServiceCollection().AddLogging();
            services.AddIdentityServerBuilder().AddSpaces(_ => { });
            services
                .AddStorageInternal(builder => builder.AddSqliteInMemory(dataSourceName: sharedDatabase))
                .AddSingleton<ISchemaStore>(new InMemorySchemaStore([new SchemaConfiguration
                {
                    SchemaId = SchemaId.Space,
                    DisplayName = "Space",
                    Description = "Extended attributes for spaces.",
                    AttributeDefinitions =
                    [
                        new AttributeDefinition
                        {
                            Code = companyIdCode,
                            AttributeType = new ScalarAttributeType(companyIdType),
                            IsUnique = true
                        }
                    ]
                }]));
            TestSpacesLicense.RegisterEntitled(services);
            return services.BuildServiceProvider();
        }

        await using var originalServices = BuildServices(ScalarDataType.String);
        await originalServices.GetRequiredService<IStorageInstanceSchema>().MigrateAsync(_ct);
        var originalAdmin = originalServices.GetRequiredService<ISpaceAdmin>();
        var properties = new AttributeValueCollection();
        properties.Set(companyIdCode, "acme-corp");
        var created = await originalAdmin.CreateAsync(
            new CreateSpace
            {
                Name = "Unique Skip Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://unique-skip.example.com" }],
                ExtendedProperties = properties
            },
            _ct);
        created.IsSuccess.ShouldBeTrue("space creation is a precondition for this test");
        await originalAdmin.DeleteAsync(created.Id!, _ct);

        // The schema narrows company_id to Integer: the stored string "acme-corp" no longer fits and is
        // skipped. Its unique key, already dropped by DeleteAsync, is not reclaimed on undelete.
        await using var narrowedServices = BuildServices(ScalarDataType.Integer);
        var narrowedAdmin = narrowedServices.GetRequiredService<ISpaceAdmin>();

        var undeleteResult = await narrowedAdmin.UndeleteAsync(created.Id!, _ct);
        undeleteResult.IsSuccess.ShouldBeTrue();

        var claimantProperties = new AttributeValueCollection();
        claimantProperties.Set(companyIdCode, 42);
        var claimantResult = await narrowedAdmin.CreateAsync(
            new CreateSpace
            {
                Name = "Claimant Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://unique-skip-claimant.example.com" }],
                ExtendedProperties = claimantProperties
            },
            _ct);

        claimantResult.IsSuccess.ShouldBeTrue(
            "the unique slot must be free: undelete did not re-claim a key for the value it had to skip");
    }



    [Fact]
    public async Task expression_filters_by_name_starts_with()
    {
        await _admin.CreateAsync(
            new CreateSpace { Name = "Alpha Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://alpha.example.com" }] },
            _ct);
        await _admin.CreateAsync(
            new CreateSpace { Name = "Beta Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://beta.example.com" }] },
            _ct);

        var result = await _admin.QueryAsync(
            new QueryRequest<SpaceFilter, SpaceSortField> { Filter = SearchExpression.Create("name sw \"Alpha\"") },
            _ct);

        result.Results.Select(s => s.Name).ShouldBe(["Alpha Space"]);
    }

    [Fact]
    public async Task expression_filters_by_queryable_attribute()
    {
        var darkProps = new AttributeValueCollection();
        darkProps.Set(ThemeDef.Code, "dark");
        await _admin.CreateAsync(
            new CreateSpace { Name = "Dark Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://dark.example.com" }], ExtendedProperties = darkProps },
            _ct);

        var lightProps = new AttributeValueCollection();
        lightProps.Set(ThemeDef.Code, "light");
        await _admin.CreateAsync(
            new CreateSpace { Name = "Light Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://light.example.com" }], ExtendedProperties = lightProps },
            _ct);

        var result = await _admin.QueryAsync(
            new QueryRequest<SpaceFilter, SpaceSortField> { Filter = SearchExpression.Create("theme eq \"dark\"") },
            _ct);

        result.Results.Select(s => s.Name).ShouldBe(["Dark Space"]);
    }

    [Fact]
    public async Task attribute_sort_descending_orders_by_queryable_attribute()
    {
        var propsA = new AttributeValueCollection();
        propsA.Set(PriorityDef.Code, 1);
        await _admin.CreateAsync(
            new CreateSpace { Name = "Space A", MatchPatterns = [new SpaceMatchPattern { Origin = "https://a.example.com" }], ExtendedProperties = propsA },
            _ct);

        var propsB = new AttributeValueCollection();
        propsB.Set(PriorityDef.Code, 3);
        await _admin.CreateAsync(
            new CreateSpace { Name = "Space B", MatchPatterns = [new SpaceMatchPattern { Origin = "https://b.example.com" }], ExtendedProperties = propsB },
            _ct);

        var propsC = new AttributeValueCollection();
        propsC.Set(PriorityDef.Code, 2);
        await _admin.CreateAsync(
            new CreateSpace { Name = "Space C", MatchPatterns = [new SpaceMatchPattern { Origin = "https://c.example.com" }], ExtendedProperties = propsC },
            _ct);

        var result = await _admin.QueryAsync(
            new QueryRequest<SpaceFilter, SpaceSortField>
            {
                Sort = SortBy.Attribute(PriorityDef.Code, Duende.IdentityServer.Models.SortDirection.Descending)
            },
            _ct);

        result.Results.Select(s => s.Name).ShouldBe(["Space B", "Space C", "Space A"]);
    }

    [Fact]
    public async Task unknown_field_in_expression_fails_with_invalid_query_exception()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            _admin.QueryAsync(
                new QueryRequest<SpaceFilter, SpaceSortField> { Filter = SearchExpression.Create("colour eq \"red\"") },
                _ct));

        ex.Field.ShouldBe("colour");
    }

    [Fact]
    public async Task typed_filter_still_works_alongside_expressions()
    {
        await _admin.CreateAsync(
            new CreateSpace { Name = "Alpha Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://alpha2.example.com" }] },
            _ct);
        await _admin.CreateAsync(
            new CreateSpace { Name = "Beta Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://beta2.example.com" }] },
            _ct);

        var result = await _admin.QueryAsync(
            new QueryRequest<SpaceFilter, SpaceSortField> { Filter = new SpaceFilter { Name = "lph" } },
            _ct);

        result.Results.Select(s => s.Name).ShouldBe(["Alpha Space"]);
    }

    [Fact]
    public async Task can_get_space_by_unique_attribute()
    {
        var props = new AttributeValueCollection();
        props.Set(CompanyIdDef.Code, "unique-lookup-co");
        var created = await _admin.CreateAsync(
            new CreateSpace { Name = "Lookup Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://lookup.example.com" }], ExtendedProperties = props },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        var found = await _admin.GetByAttributeAsync(CompanyIdDef.Code, "unique-lookup-co", _ct);

        found.Found.ShouldBeTrue();
        found.Item!.Name.ShouldBe("Lookup Space");
    }

    [Fact]
    public async Task get_by_attribute_returns_not_found_for_unknown_value()
    {
        var found = await _admin.GetByAttributeAsync(CompanyIdDef.Code, "no-such-value", _ct);

        found.Found.ShouldBeFalse();
    }

    [Fact]
    public async Task get_by_attribute_lookup_result_carries_the_stored_version()
    {
        var props = new AttributeValueCollection();
        props.Set(CompanyIdDef.Code, "versioned-lookup-co");
        var created = await _admin.CreateAsync(
            new CreateSpace { Name = "Versioned Lookup Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://versioned-lookup.example.com" }], ExtendedProperties = props },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        var getById = await _admin.GetAsync(created.Id!, _ct);
        getById.Found.ShouldBeTrue();

        var found = await _admin.GetByAttributeAsync(CompanyIdDef.Code, "versioned-lookup-co", _ct);

        found.Found.ShouldBeTrue();
        found.Version.ShouldBe(getById.Version);
    }

    [Fact]
    public async Task get_by_attribute_parses_a_string_datetime_lookup_value_as_input()
    {
        var stamp = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        var props = new AttributeValueCollection();
        props.Set(UniqueStampDef.Code, stamp);
        var created = await _admin.CreateAsync(
            new CreateSpace { Name = "Stamp Lookup Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://stamp-lookup.example.com" }], ExtendedProperties = props },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        (await _admin.GetByAttributeAsync(UniqueStampDef.Code, "2026-01-01T10:00:00", _ct)).Item!.Name.ShouldBe("Stamp Lookup Space", "no offset is read as UTC");
        (await _admin.GetByAttributeAsync(UniqueStampDef.Code, "2026-01-01T10:00:00Z", _ct)).Item!.Name.ShouldBe("Stamp Lookup Space");
        (await _admin.GetByAttributeAsync(UniqueStampDef.Code, "2026-01-01T12:00:00+02:00", _ct)).Item!.Name.ShouldBe("Stamp Lookup Space");
        (await _admin.GetByAttributeAsync(UniqueStampDef.Code, stamp, _ct)).Item!.Name.ShouldBe("Stamp Lookup Space");
        (await _admin.GetByAttributeAsync(UniqueStampDef.Code, "01/01/2026 10:00:00", _ct)).Found.ShouldBeFalse("a non-ISO string does not parse");
    }

    [Fact]
    public async Task get_by_attribute_skips_a_logically_deleted_space()
    {
        var props = new AttributeValueCollection();
        props.Set(CompanyIdDef.Code, "deleted-lookup-co");
        var created = await _admin.CreateAsync(
            new CreateSpace { Name = "Deleted Lookup Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://deleted-lookup.example.com" }], ExtendedProperties = props },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        var deleteResult = await _admin.DeleteAsync(created.Id!, _ct);
        deleteResult.IsSuccess.ShouldBeTrue();

        var found = await _admin.GetByAttributeAsync(CompanyIdDef.Code, "deleted-lookup-co", _ct);

        found.Found.ShouldBeFalse();
    }

    [Fact]
    public async Task create_with_a_list_attribute_round_trips_correctly()
    {
        var props = new AttributeValueCollection();
        props.Set(TagsCode, new List<object> { "internal", "legacy" });

        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Tagged Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://tagged.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var tags = getResult.Item!.ExtendedProperties.OfType<AttributeValue<IReadOnlyList<object>>>()
            .First(a => a.Code == TagsCode).TypedValue;
        tags.ShouldBe(["internal", "legacy"]);
    }

    [Fact]
    public async Task create_with_a_complex_attribute_round_trips_correctly()
    {
        var props = new AttributeValueCollection();
        props.Set(AddressCode, new Dictionary<string, object> { ["city"] = "Amsterdam", ["zip"] = "1011" });

        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Addressed Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://addressed.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var address = getResult.Item!.ExtendedProperties.OfType<AttributeValue<IReadOnlyDictionary<string, object>>>()
            .First(a => a.Code == AddressCode).TypedValue;
        address["city"].ShouldBe("Amsterdam");
        address["zip"].ShouldBe("1011");
    }

    [Fact]
    public async Task create_with_a_list_of_complex_attribute_round_trips_correctly()
    {
        var props = new AttributeValueCollection();
        props.Set(ContactsCode, new List<object>
        {
            new Dictionary<string, object> { ["type"] = "work", ["value"] = "alpha-work" },
            new Dictionary<string, object> { ["type"] = "home", ["value"] = "alpha-home" },
        });

        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Contacts Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://contacts.example.com" }],
                ExtendedProperties = props
            },
            _ct);

        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);
        getResult.Found.ShouldBeTrue();

        var contacts = getResult.Item!.ExtendedProperties.OfType<AttributeValue<IReadOnlyList<object>>>()
            .First(a => a.Code == ContactsCode).TypedValue;
        contacts.Count.ShouldBe(2);
        var first = (IReadOnlyDictionary<string, object>)contacts[0];
        first["type"].ShouldBe("work");
        first["value"].ShouldBe("alpha-work");
    }

    [Fact]
    public async Task update_with_a_complex_attribute_round_trips_correctly()
    {
        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Update Address Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://update-address.example.com" }]
            },
            _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!, _ct);
        var updateModel = getResult.Item!.ToUpdate();
        updateModel.ExtendedProperties.Set(AddressCode, new Dictionary<string, object> { ["city"] = "Utrecht", ["zip"] = "3511" });

        var updateResult = await _admin.UpdateAsync(createResult.Id!, updateModel, getResult.Version!, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var reloaded = await _admin.GetAsync(createResult.Id!, _ct);
        var address = reloaded.Item!.ExtendedProperties.OfType<AttributeValue<IReadOnlyDictionary<string, object>>>()
            .First(a => a.Code == AddressCode).TypedValue;
        address["city"].ShouldBe("Utrecht");
    }

    [Fact]
    public async Task filter_spaces_by_dotted_path_on_a_complex_attribute()
    {
        var propsA = new AttributeValueCollection();
        propsA.Set(AddressCode, new Dictionary<string, object> { ["city"] = "Amsterdam", ["zip"] = "1011" });
        await _admin.CreateAsync(
            new CreateSpace { Name = "Amsterdam Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://amsterdam.example.com" }], ExtendedProperties = propsA },
            _ct);

        var propsB = new AttributeValueCollection();
        propsB.Set(AddressCode, new Dictionary<string, object> { ["city"] = "Utrecht", ["zip"] = "3511" });
        await _admin.CreateAsync(
            new CreateSpace { Name = "Utrecht Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://utrecht.example.com" }], ExtendedProperties = propsB },
            _ct);

        var result = await _admin.QueryAsync(
            new QueryRequest<SpaceFilter, SpaceSortField> { Filter = SearchExpression.Create("address.city eq \"Amsterdam\"") },
            _ct);

        result.Results.Select(s => s.Name).ShouldBe(["Amsterdam Space"]);
    }

    [Fact]
    public async Task bracket_filter_matches_space_where_one_item_satisfies_all_conditions()
    {
        var propsA = new AttributeValueCollection();
        propsA.Set(ContactsCode, new List<object>
        {
            new Dictionary<string, object> { ["type"] = "work", ["value"] = "alpha-work" },
            new Dictionary<string, object> { ["type"] = "home", ["value"] = "alpha-home" },
        });
        await _admin.CreateAsync(
            new CreateSpace { Name = "Alpha Contacts Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://alpha-contacts.example.com" }], ExtendedProperties = propsA },
            _ct);

        var propsB = new AttributeValueCollection();
        propsB.Set(ContactsCode, new List<object>
        {
            new Dictionary<string, object> { ["type"] = "home", ["value"] = "beta-home" },
        });
        await _admin.CreateAsync(
            new CreateSpace { Name = "Beta Contacts Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://beta-contacts.example.com" }], ExtendedProperties = propsB },
            _ct);

        var result = await _admin.QueryAsync(
            new QueryRequest<SpaceFilter, SpaceSortField> { Filter = SearchExpression.Create("contacts[type eq \"work\" and value eq \"alpha-work\"]") },
            _ct);

        result.Results.Select(s => s.Name).ShouldBe(["Alpha Contacts Space"]);
    }

    [Fact]
    public async Task bracket_filter_does_not_match_when_different_items_satisfy_each_condition()
    {
        var props = new AttributeValueCollection();
        props.Set(ContactsCode, new List<object>
        {
            new Dictionary<string, object> { ["type"] = "work", ["value"] = "alpha-work" },
            new Dictionary<string, object> { ["type"] = "home", ["value"] = "alpha-home" },
        });
        await _admin.CreateAsync(
            new CreateSpace { Name = "Mixed Contacts Space", MatchPatterns = [new SpaceMatchPattern { Origin = "https://mixed-contacts.example.com" }], ExtendedProperties = props },
            _ct);

        // "work" and "alpha-home" each appear, but on different items: the bracket filter requires
        // both conditions to hold for the same item, unlike the dotted path.
        var result = await _admin.QueryAsync(
            new QueryRequest<SpaceFilter, SpaceSortField> { Filter = SearchExpression.Create("contacts[type eq \"work\" and value eq \"alpha-home\"]") },
            _ct);

        result.Results.ShouldBeEmpty();
    }

    [Fact]
    public async Task sort_on_a_list_attribute_fails_with_invalid_query_attribute_not_sortable()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            _admin.QueryAsync(
                new QueryRequest<SpaceFilter, SpaceSortField> { Sort = SortBy.Attribute(TagsCode) },
                _ct));

        ex.Field.ShouldBe("tags");
        ex.Reason.ShouldBe(InvalidQueryReason.AttributeNotSortable);
    }

    [Fact]
    public async Task cached_runtime_read_of_a_space_returns_complex_values_correctly()
    {
        var props = new AttributeValueCollection();
        props.Set(AddressCode, new Dictionary<string, object> { ["city"] = "Amsterdam", ["zip"] = "1011" });

        var createResult = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Runtime Address Space",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://runtime-address.example.com" }],
                ExtendedProperties = props
            },
            _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var store = _services.GetRequiredService<ISpaceStore>();

        // First read populates the cache; second read exercises the cached path.
        var first = await store.TryGetSpace(createResult.Id!, _ct);
        var second = await store.TryGetSpace(createResult.Id!, _ct);

        first.ShouldNotBeNull();
        second.ShouldNotBeNull();

        var address = second.ExtendedProperties.OfType<AttributeValue<IReadOnlyDictionary<string, object>>>()
            .First(a => a.Code == AddressCode).TypedValue;
        address["city"].ShouldBe("Amsterdam");
        address["zip"].ShouldBe("1011");
    }
}
