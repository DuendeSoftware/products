// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.MsSql;
using Duende.Storage.MsSql.Internal;
using Duende.Storage.Schema;

namespace Duende.Storage.IntegrationTests;

public partial class MigrationTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new MsSqlMigrationFixtureFactory(fixture);

    [Fact]
    public async Task verify_allows_included_index_columns()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(DropCreatedAtIndexSql(migrationFixture), _ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            CREATE INDEX [{CreatedAtIndexName(migrationFixture)}]
                ON [{migrationFixture.SchemaName}].entities (pool_id, entity_type_id, created_at)
                INCLUDE (entity_type_name, value_version)
            """, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task verify_rejects_disabled_required_index()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(
            $"ALTER INDEX [{CreatedAtIndexName(migrationFixture)}] ON [{migrationFixture.SchemaName}].entities DISABLE",
            _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingIndex &&
            error.ErrorMessage.Contains(CreatedAtIndexName(migrationFixture), StringComparison.Ordinal));
    }

    [Fact]
    public async Task verify_rejects_renamed_identifiers_in_a_case_sensitive_database()
    {
        await using var migrationFixture =
            await ((MsSqlMigrationFixtureFactory)MigrationFixtureFactory).CreateAsync(caseSensitiveIdentifiers: true, _ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await RenameIdentifiersAsync(migrationFixture, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingTable && error.Table == "entities");
        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingColumn &&
            error.Table == "entity_links" && error.Column == "right_entity_type_id");
    }

    [Fact]
    public async Task verify_accepts_renamed_identifiers_in_a_case_insensitive_database()
    {
        await using var migrationFixture =
            await ((MsSqlMigrationFixtureFactory)MigrationFixtureFactory).CreateAsync(caseSensitiveIdentifiers: false, _ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await RenameIdentifiersAsync(migrationFixture, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task verify_rejects_case_distinct_index_columns_and_foreign_key_schemas()
    {
        await using var migrationFixture =
            await ((MsSqlMigrationFixtureFactory)MigrationFixtureFactory).CreateAsync(caseSensitiveIdentifiers: true, _ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        var schema = migrationFixture.SchemaName;
        var otherSchema = schema.ToUpperInvariant();
        await migrationFixture.ExecuteSqlAsync(
            $"""
            ALTER TABLE [{schema}].entities ADD [CREATED_AT] DATETIMEOFFSET NULL;
            DROP INDEX [{CreatedAtIndexName(migrationFixture)}] ON [{schema}].entities;
            CREATE INDEX [{CreatedAtIndexName(migrationFixture)}]
                ON [{schema}].entities (pool_id, entity_type_id, [CREATED_AT]);
            EXEC('CREATE SCHEMA [{otherSchema}]');
            CREATE TABLE [{otherSchema}].entities (
                pool_id INT NOT NULL,
                entity_type_id INT NOT NULL,
                entity_id UNIQUEIDENTIFIER NOT NULL,
                PRIMARY KEY (pool_id, entity_type_id, entity_id)
            );
            ALTER TABLE [{schema}].entity_keys DROP CONSTRAINT [FK_{schema}_entity_keys_entities];
            ALTER TABLE [{schema}].entity_keys ADD CONSTRAINT [FK_{schema}_entity_keys_entities]
                FOREIGN KEY (pool_id, entity_type_id, entity_id)
                REFERENCES [{otherSchema}].entities (pool_id, entity_type_id, entity_id) ON DELETE CASCADE;
            """, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.Errors.ShouldContain(error =>
            error.Table == "entities" && error.ErrorMessage.Contains("CREATED_AT", StringComparison.Ordinal));
        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingForeignKey && error.Table == "entity_keys");
    }

    [Fact]
    public async Task verify_rejects_untrusted_link_foreign_key()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(UntrustRightLinkForeignKeySql(migrationFixture), _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingForeignKey &&
            error.Table == "entity_links" &&
            error.ErrorMessage.Contains("right", StringComparison.Ordinal));
    }

    // Drops and recreates the right-side link FK WITH NOCHECK: SQL Server marks a WITH NOCHECK
    // foreign key as not trusted (sys.foreign_keys.is_not_trusted = 1) since it never validated
    // existing rows against it, even though the constraint itself is enabled and otherwise
    // identical. Verification must reject this the same way it rejects a missing FK.
    private static string UntrustRightLinkForeignKeySql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE [{fixture.SchemaName}].entity_links DROP CONSTRAINT [FK_{fixture.SchemaName}_entity_links_right];
        ALTER TABLE [{fixture.SchemaName}].entity_links WITH NOCHECK ADD CONSTRAINT [FK_{fixture.SchemaName}_entity_links_right]
            FOREIGN KEY (pool_id, right_entity_type_id, right_entity_id)
            REFERENCES [{fixture.SchemaName}].entities (pool_id, entity_type_id, entity_id) ON DELETE NO ACTION;
        """;

    private static Task RenameIdentifiersAsync(IMigrationFixture fixture, Ct ct) =>
        fixture.ExecuteSqlAsync(
            $"""
            EXEC sys.sp_rename N'{fixture.SchemaName}.entities', N'ENTITIES';
            EXEC sys.sp_rename N'{fixture.SchemaName}.entity_links.right_entity_type_id', N'RIGHT_ENTITY_TYPE_ID', N'COLUMN';
            """, ct);

    private static Task ApplyVersionOneAsync(IMigrationFixture fixture, Ct ct)
    {
        var script = MigrationScriptLoader.GetScripts(typeof(MsSqlStorageEngine).Assembly, DatabaseSchemaVersion.Zero, fixture.SchemaName)
            .Single(s => s.TargetVersion == 1).Sql;
        return fixture.ExecuteMigrationScriptAsync(script, ct);
    }

    [Fact]
    public async Task migrate_from_v3_preserves_mixed_case_string_values_and_applies_binary_collation()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.MigrateToAsync(3, _ct);
        await migrationFixture.ExecuteSqlAsync(InsertMixedCaseSearchValueRowSql(migrationFixture), _ct);

        var beforeValue = await migrationFixture.ExecuteScalarAsync(
            $"SELECT string_value FROM [{migrationFixture.SchemaName}].search_values WHERE entity_id = '{V004TestEntityId}'", _ct);
        beforeValue.ShouldBe("MixedCase");

        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);

        var afterValue = await migrationFixture.ExecuteScalarAsync(
            $"SELECT string_value FROM [{migrationFixture.SchemaName}].search_values WHERE entity_id = '{V004TestEntityId}'", _ct);
        afterValue.ShouldBe("MixedCase");

        var collation = await migrationFixture.ExecuteScalarAsync(
            $"""
            SELECT c.collation_name FROM sys.columns c
            WHERE c.object_id = OBJECT_ID('{migrationFixture.SchemaName}.search_values') AND c.name = 'string_value'
            """, _ct);
        collation.ShouldBe("Latin1_General_100_BIN2");

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task verify_rejects_non_binary_collation_on_string_value()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(SetNonBinaryCollationSql(migrationFixture), _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error =>
            error.Table == "search_values" && error.Column == "string_value" &&
            error.ErrorMessage.Contains("expected a '_BIN2' collation", StringComparison.Ordinal));
    }

    [Fact]
    public async Task rerunning_v004_on_a_v4_database_is_a_no_op_keeping_collation_indexes_and_data_intact()
    {
        // A version-4 database already has the binary collation and both filtered string_value indexes
        // from V004 (migration_script_is_idempotent exercises the whole script generically; this asserts
        // the V004-specific state explicitly). Rerunning the full migration script must change none of it.
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.MigrateToAsync(3, _ct);
        await migrationFixture.ExecuteSqlAsync(InsertMixedCaseSearchValueRowSql(migrationFixture), _ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);

        var schema = migrationFixture.SchemaName;

        async Task<(object? Collation, long StringValueIndexCount, long ArrayStringValueIndexCount, object? Value)> CaptureStateAsync()
        {
            var collation = await migrationFixture.ExecuteScalarAsync(
                $"""
                SELECT c.collation_name FROM sys.columns c
                WHERE c.object_id = OBJECT_ID('{schema}.search_values') AND c.name = 'string_value'
                """, _ct);
            var stringValueIndexCount = await migrationFixture.ExecuteScalarCountAsync(
                $"""
                SELECT COUNT(*) FROM sys.indexes
                WHERE object_id = OBJECT_ID('{schema}.search_values') AND name = 'IX_{schema}_search_values_string_value'
                """, _ct);
            var arrayStringValueIndexCount = await migrationFixture.ExecuteScalarCountAsync(
                $"""
                SELECT COUNT(*) FROM sys.indexes
                WHERE object_id = OBJECT_ID('{schema}.search_values') AND name = 'IX_{schema}_search_values_array_string_value'
                """, _ct);
            var value = await migrationFixture.ExecuteScalarAsync(
                $"SELECT string_value FROM [{schema}].search_values WHERE entity_id = '{V004TestEntityId}'", _ct);
            return (collation, stringValueIndexCount, arrayStringValueIndexCount, value);
        }

        var before = await CaptureStateAsync();
        before.Collation.ShouldBe("Latin1_General_100_BIN2");
        before.StringValueIndexCount.ShouldBe(1);
        before.ArrayStringValueIndexCount.ShouldBe(1);
        before.Value.ShouldBe("MixedCase");

        // Act: rerun the full migration script (migrate_is_idempotent does the same, generically).
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);

        var after = await CaptureStateAsync();
        after.ShouldBe(before);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
    }

    private const string V004TestEntityId = "018f06d3-5170-7bee-a0e3-9197ab10bce0";

    private static string InsertMixedCaseSearchValueRowSql(IMigrationFixture fixture) =>
        $$"""
        INSERT INTO [{{fixture.SchemaName}}].entities
            (pool_id, entity_type_id, entity_id, original_entity_id, entity_type_name, value, dso_type_schema_version, value_version)
        VALUES (7, 12, '{{V004TestEntityId}}', '{{V004TestEntityId}}', 'LegacyEntity', '{"value":"preserved"}', 1, 1);

        INSERT INTO [{{fixture.SchemaName}}].search_values
            (pool_id, entity_type_id, entity_id, field_path, field_path_text, item_index, string_value)
        VALUES (7, 12, '{{V004TestEntityId}}', '018f06d3-5170-7bee-a0e3-9197ab10bce1', 'Name', -1, 'MixedCase');
        """;

    private static string SetNonBinaryCollationSql(IMigrationFixture fixture) =>
        $"""
        DROP INDEX IX_{fixture.SchemaName}_search_values_string_value ON [{fixture.SchemaName}].search_values;
        DROP INDEX IX_{fixture.SchemaName}_search_values_array_string_value ON [{fixture.SchemaName}].search_values;
        ALTER TABLE [{fixture.SchemaName}].search_values
            ALTER COLUMN string_value NVARCHAR(500) COLLATE Latin1_General_100_CI_AS NULL;
        CREATE INDEX IX_{fixture.SchemaName}_search_values_string_value
            ON [{fixture.SchemaName}].search_values (pool_id, entity_type_id, field_path, string_value)
            WHERE string_value IS NOT NULL AND item_index = -1;
        CREATE INDEX IX_{fixture.SchemaName}_search_values_array_string_value
            ON [{fixture.SchemaName}].search_values (pool_id, entity_type_id, entity_id, field_path, item_index, string_value)
            WHERE string_value IS NOT NULL AND item_index >= 0;
        """;

    private static string InsertLegacyOutboxSql(IMigrationFixture fixture) =>
        $$"""
        INSERT INTO {{fixture.SchemaName}}.outbox_subscriber_queue
            (message_id, event_id, timestamp, event_name, subject_id, entity_type_id, entity_type_name, pool_id, payload, subscriber_name)
        VALUES ('{{LegacyMessageId}}', '{{LegacyEventId}}', '2024-01-02T03:04:05+00:00', 'LegacyEvent',
            '{{SqlServerGuidConverter.ToSqlServer(Guid.Parse(LegacySubjectId))}}', 12, 'LegacyEntity', 7, '{"value":"preserved"}', 'legacy-subscriber')
        """;

    private static string ChangeNullabilitySql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE [{fixture.SchemaName}].outbox_subscriber_queue ALTER COLUMN event_name NVARCHAR(500) NULL;
        ALTER TABLE [{fixture.SchemaName}].outbox_subscriber_queue ALTER COLUMN dso_type_schema_version INT NOT NULL;
        """;

    private static string DropPrimaryKeySql(IMigrationFixture fixture) =>
        $"ALTER TABLE [{fixture.SchemaName}].entity_links DROP CONSTRAINT [PK_{fixture.SchemaName}_entity_links]";

    private static string AddWrongPrimaryKeySql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE [{fixture.SchemaName}].entity_links ADD CONSTRAINT [PK_{fixture.SchemaName}_entity_links]
            PRIMARY KEY (link_type_id, pool_id, left_entity_id, right_entity_id)
        """;

    private static string AddPrimaryKeyWithWrongColumnSql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE [{fixture.SchemaName}].entity_links ADD CONSTRAINT [PK_{fixture.SchemaName}_entity_links]
            PRIMARY KEY (pool_id, link_type_id, left_entity_id, right_entity_type_id)
        """;

    private static string DropUniqueConstraintSql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE [{fixture.SchemaName}].outbox_subscriber_queue
            DROP CONSTRAINT [UQ_{fixture.SchemaName}_outbox_subscriber_queue_message_id]
        """;

    private static string AddWrongUniqueConstraintSql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE [{fixture.SchemaName}].outbox_subscriber_queue
            ADD CONSTRAINT [UQ_{fixture.SchemaName}_outbox_subscriber_queue_message_id] UNIQUE (event_id)
        """;

    private static string ChangeForeignKeyDeleteRuleSql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE [{fixture.SchemaName}].entity_keys DROP CONSTRAINT [FK_{fixture.SchemaName}_entity_keys_entities];
        ALTER TABLE [{fixture.SchemaName}].entity_keys ADD CONSTRAINT [FK_{fixture.SchemaName}_entity_keys_entities]
            FOREIGN KEY (pool_id, entity_type_id, entity_id)
            REFERENCES [{fixture.SchemaName}].entities (pool_id, entity_type_id, entity_id) ON DELETE NO ACTION;
        """;

    private static string CreatedAtIndexName(IMigrationFixture fixture) => $"IX_{fixture.SchemaName}_entities_created_at";

    private static string DropCreatedAtIndexSql(IMigrationFixture fixture) =>
        $"DROP INDEX [{CreatedAtIndexName(fixture)}] ON [{fixture.SchemaName}].entities";

    private static string CreateWrongCreatedAtIndexSql(IMigrationFixture fixture) =>
        $"""
        CREATE INDEX [{CreatedAtIndexName(fixture)}]
            ON [{fixture.SchemaName}].entities (pool_id, created_at, entity_type_id)
        """;

    private static string CreateIndexWithWrongColumnSql(IMigrationFixture fixture) =>
        $"""
        CREATE INDEX [{CreatedAtIndexName(fixture)}]
            ON [{fixture.SchemaName}].entities (pool_id, entity_type_id, expires_at)
        """;

    private static string CreateIndexWithExtraKeySql(IMigrationFixture fixture) =>
        $"""
        CREATE INDEX [{CreatedAtIndexName(fixture)}]
            ON [{fixture.SchemaName}].entities (pool_id, entity_type_id, created_at, value_version)
        """;
}

public partial class StoreLinkConcurrencyTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new MsSqlMigrationFixtureFactory(fixture);
}

public partial class StoreLinkDeadlockStressTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new MsSqlMigrationFixtureFactory(fixture);
}

public partial class LinkMigrationTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new MsSqlMigrationFixtureFactory(fixture);
}

public partial class StoreLinkDeterministicConcurrencyTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new MsSqlMigrationFixtureFactory(fixture);
    private IConcurrencyTestFixture ConcurrencyTestFixture { get; } = new MsSqlConcurrencyTestFixture();
}

public partial class StoreLinkDeadlockStressRestrictTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new MsSqlMigrationFixtureFactory(fixture);
}
