// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal;
using Duende.Storage.PostgreSql;
using Duende.Storage.PostgreSql.Internal;
using Duende.Storage.Schema;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Duende.Storage.IntegrationTests;

public partial class MigrationTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new PostgreSqlMigrationFixtureFactory(fixture);

    [Fact]
    public async Task migrate_with_a_connection_pool_of_one_from_empty_succeeds()
    {
        // Proves MigrateCoreAsync never opens a second connection while still holding the first
        // (the advisory-lock connection): with Maximum Pool Size=1, a second connection attempt
        // would either block forever (no connection ever becomes free while the first is open
        // and holding the lock) or fail once the pool's own timeout elapses. Verification used
        // to run via dataSource.CreateCommand (which, for Npgsql, transparently opens and closes
        // its own pooled connection per command) - this reproduces that regression directly
        // against a database, rather than only asserting call counts or mocks.
        var db = fixture.DatabaseProvisioner.Provision();
        await db.CreateAsync(_ct);
        try
        {
            var schemaName = "s_" + Guid.NewGuid().ToString("N");
            var dataSourceBuilder = new NpgsqlDataSourceBuilder(db.ConnectionString) { ConnectionStringBuilder = { MaxPoolSize = 1 } };
            await using var dataSource = dataSourceBuilder.Build();

            var services = new ServiceCollection();
            _ = services.AddLogging();
            _ = services.AddStorageInternal(storage => storage.AddPostgreSql(_ => dataSource, o => o.SchemaName = schemaName));
            await using var provider = services.BuildServiceProvider();

            var storageInstanceSchema = await provider.GetRequiredService<IStorageInstanceSchemaFactory>().GetStorageInstanceSchema(_ct);

            await storageInstanceSchema.MigrateAsync(_ct).WaitAsync(TimeSpan.FromSeconds(30), _ct);

            var version = await storageInstanceSchema.CheckVersionAsync(_ct);
            version.IsCompatible.ShouldBeTrue();
        }
        finally
        {
            await db.DisposeAsync();
        }
    }

    [Fact]
    public async Task verify_allows_included_index_columns()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(DropCreatedAtIndexSql(migrationFixture), _ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            CREATE INDEX entities_created_at_index
                ON {migrationFixture.SchemaName}.entities (pool_id, entity_type_id, created_at)
                INCLUDE (entity_type_name, value_version)
            """, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task verify_accepts_extra_quoted_case_variant_index_and_unique_constraint()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            CREATE INDEX "ENTITIES_CREATED_AT_INDEX"
                ON {migrationFixture.SchemaName}.entities (pool_id, entity_type_id, created_at);
            ALTER TABLE {migrationFixture.SchemaName}.outbox_subscriber_queue
                ADD CONSTRAINT "OUTBOX_SUBSCRIBER_QUEUE_MESSAGE_ID_KEY" UNIQUE (event_id);
            """, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task verify_rejects_invalid_required_index()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync($"DROP INDEX {migrationFixture.SchemaName}.entities_created_at_index", _ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            INSERT INTO {migrationFixture.SchemaName}.entities
                (pool_id, entity_type_id, entity_id, entity_type_name, value,
                 dso_type_schema_version, value_version, created_at)
            VALUES
                (1, 1, '00000000-0000-0000-0000-000000000001', 'entity', 'null'::jsonb, 1, 1, '2024-01-01T00:00:00Z'),
                (1, 1, '00000000-0000-0000-0000-000000000002', 'entity', 'null'::jsonb, 1, 1, '2024-01-01T00:00:00Z')
            """, _ct);

        _ = await Should.ThrowAsync<PostgresException>(() =>
            migrationFixture.ExecuteSqlAsync(
                $"""
                CREATE UNIQUE INDEX CONCURRENTLY entities_created_at_index
                    ON {migrationFixture.SchemaName}.entities (pool_id, entity_type_id, created_at)
                """, _ct));

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingIndex &&
            error.ErrorMessage.Contains("entities_created_at_index", StringComparison.Ordinal));
    }

    [Fact]
    public async Task verify_distinguishes_case_sensitive_tables()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            CREATE TABLE {migrationFixture.SchemaName}."ENTITIES" (value_version integer NOT NULL);
            CREATE TABLE {migrationFixture.SchemaName}."ENTITY_KEYS" (
                pool_id integer,
                entity_type_id integer,
                entity_id uuid,
                CONSTRAINT entity_keys_pool_id_entity_type_id_entity_id_fkey
                    FOREIGN KEY (pool_id, entity_type_id, entity_id)
                    REFERENCES {migrationFixture.SchemaName}.entities (pool_id, entity_type_id, entity_id) ON DELETE CASCADE
            );
            """, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();

        await migrationFixture.ExecuteSqlAsync(
            $"""
            ALTER TABLE {migrationFixture.SchemaName}.entity_keys
                DROP CONSTRAINT entity_keys_pool_id_entity_type_id_entity_id_fkey;
            ALTER TABLE {migrationFixture.SchemaName}.entities DROP COLUMN value_version;
            """, _ct);
        result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.Errors.Count.ShouldBe(2);
        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingColumn &&
            error.Table == "entities" && error.Column == "value_version");
        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingForeignKey && error.Table == "entity_keys");
    }

    [Fact]
    public async Task verify_rejects_renamed_case_sensitive_tables_and_columns()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            ALTER TABLE {migrationFixture.SchemaName}.entities RENAME TO "ENTITIES";
            ALTER TABLE {migrationFixture.SchemaName}.entity_links
                RENAME COLUMN right_entity_type_id TO "RIGHT_ENTITY_TYPE_ID";
            """, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingTable && error.Table == "entities");
        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingColumn &&
            error.Table == "entity_links" && error.Column == "right_entity_type_id");
    }

    [Fact]
    public async Task verify_rejects_case_distinct_index_and_foreign_key_columns()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            ALTER TABLE {migrationFixture.SchemaName}.entities ADD COLUMN "CREATED_AT" timestamp without time zone;
            DROP INDEX {migrationFixture.SchemaName}.entities_created_at_index;
            CREATE INDEX entities_created_at_index
                ON {migrationFixture.SchemaName}.entities (pool_id, entity_type_id, "CREATED_AT");
            """, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        var error = result.Errors.ShouldHaveSingleItem();
        error.ErrorMessage.ShouldContain("CREATED_AT");

        await migrationFixture.ExecuteSqlAsync(
            $"""
            DROP INDEX {migrationFixture.SchemaName}.entities_created_at_index;
            CREATE INDEX entities_created_at_index
                ON {migrationFixture.SchemaName}.entities (pool_id, entity_type_id, created_at);
            ALTER TABLE {migrationFixture.SchemaName}.entity_keys ADD COLUMN "POOL_ID" integer;
            ALTER TABLE {migrationFixture.SchemaName}.entity_keys
                DROP CONSTRAINT entity_keys_pool_id_entity_type_id_entity_id_fkey;
            ALTER TABLE {migrationFixture.SchemaName}.entity_keys
                ADD CONSTRAINT entity_keys_pool_id_entity_type_id_entity_id_fkey
                FOREIGN KEY ("POOL_ID", entity_type_id, entity_id)
                REFERENCES {migrationFixture.SchemaName}.entities (pool_id, entity_type_id, entity_id) ON DELETE CASCADE;
            """, _ct);

        result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        error = result.Errors.ShouldHaveSingleItem();
        error.Kind.ShouldBe(SchemaVerificationErrorKind.MissingForeignKey);
        error.Table.ShouldBe("entity_keys");
    }

    [Fact]
    public async Task verify_rejects_entity_links_foreign_key_with_wrong_column_mapping()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            ALTER TABLE {migrationFixture.SchemaName}.entity_links DROP CONSTRAINT fk_entity_links_right;
            ALTER TABLE {migrationFixture.SchemaName}.entity_links
                ADD CONSTRAINT fk_entity_links_right
                    FOREIGN KEY (pool_id, left_entity_type_id, right_entity_id)
                    REFERENCES {migrationFixture.SchemaName}.entities (pool_id, entity_type_id, entity_id) ON DELETE NO ACTION;
            """, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.IsValid.ShouldBeFalse();
        var error = result.Errors.ShouldHaveSingleItem();
        error.Kind.ShouldBe(SchemaVerificationErrorKind.MissingForeignKey);
        error.Table.ShouldBe("entity_links");
    }

    [Fact]
    public async Task verify_reads_version_from_schema_with_a_hyphen()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        var originalSchema = migrationFixture.SchemaName;
        var schemaName = $"{originalSchema}-storage";
        var databaseName = (string)(await migrationFixture.ExecuteScalarAsync("SELECT current_database()", _ct))!;
        await migrationFixture.ExecuteSqlAsync($"ALTER SCHEMA \"{originalSchema}\" RENAME TO \"{schemaName}\"", _ct);

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(fixture.ServerConnectionString)
            {
                Database = databaseName,
            }.ConnectionString;
            await using var dataSource = NpgsqlDataSource.Create(connectionString);
            var services = new ServiceCollection();
            _ = services.AddLogging();
            _ = services.AddStorageInternal(storage => storage.AddPostgreSql(
                _ => dataSource,
                options => options.SchemaName = schemaName));
            await using var provider = services.BuildServiceProvider();
            var schema = await provider.GetRequiredService<IStorageInstanceSchemaFactory>().GetStorageInstanceSchema(_ct);

            var version = await schema.CheckVersionAsync(_ct);
            var result = await schema.VerifySchemaAsync(_ct);

            version.IsCompatible.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await migrationFixture.ExecuteSqlAsync($"ALTER SCHEMA \"{schemaName}\" RENAME TO \"{originalSchema}\"", cleanup.Token);
        }
    }

    [Fact]
    public async Task verify_valid_schema_as_select_only_role()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        var roleName = $"migration_readonly_{Guid.NewGuid():N}";
        var password = Guid.NewGuid().ToString("N");
        await migrationFixture.ExecuteSqlAsync($"CREATE ROLE \"{roleName}\" LOGIN PASSWORD '{password}'", _ct);

        try
        {
            await migrationFixture.ExecuteSqlAsync(
                $"""
                GRANT USAGE ON SCHEMA "{migrationFixture.SchemaName}" TO "{roleName}";
                GRANT SELECT ON ALL TABLES IN SCHEMA "{migrationFixture.SchemaName}" TO "{roleName}";
                """, _ct);

            var databaseName = (string)(await migrationFixture.ExecuteScalarAsync("SELECT current_database()", _ct))!;
            var connectionString = new NpgsqlConnectionStringBuilder(fixture.ServerConnectionString)
            {
                Database = databaseName,
                Username = roleName,
                Password = password,
            }.ConnectionString;
            await using var dataSource = NpgsqlDataSource.Create(connectionString);

            await using (var permissions = dataSource.CreateCommand(
                """
                SELECT current_user,
                       has_schema_privilege($1, 'USAGE'),
                       has_schema_privilege($1, 'CREATE'),
                       (SELECT count(*) FROM pg_catalog.pg_class t
                        JOIN pg_catalog.pg_namespace n ON n.oid = t.relnamespace
                        WHERE n.nspname = $1 AND t.relkind = 'r'
                          AND t.relowner <> (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user)
                          AND has_table_privilege(t.oid, 'SELECT')
                          AND NOT has_table_privilege(t.oid, 'INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER')),
                       (SELECT count(*) FROM information_schema.table_constraints
                        WHERE table_schema = $1 AND constraint_type IN ('PRIMARY KEY', 'UNIQUE'))
                """))
            {
                _ = permissions.Parameters.AddWithValue(migrationFixture.SchemaName);
                await using var reader = await permissions.ExecuteReaderAsync(_ct);
                (await reader.ReadAsync(_ct)).ShouldBeTrue();
                reader.GetString(0).ShouldBe(roleName);
                reader.GetBoolean(1).ShouldBeTrue();
                reader.GetBoolean(2).ShouldBeFalse();
                reader.GetInt64(3).ShouldBe(5L);
                reader.GetInt64(4).ShouldBe(0L);
            }

            var services = new ServiceCollection();
            _ = services.AddLogging();
            _ = services.AddStorageInternal(storage => storage.AddPostgreSql(
                _ => dataSource,
                options => options.SchemaName = migrationFixture.SchemaName));
            await using var readOnlyProvider = services.BuildServiceProvider();
            var schema = await readOnlyProvider.GetRequiredService<IStorageInstanceSchemaFactory>().GetStorageInstanceSchema(_ct);

            var version = await schema.CheckVersionAsync(_ct);
            var result = await schema.VerifySchemaAsync(_ct);

            version.IsCompatible.ShouldBeTrue();
            result.IsValid.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await migrationFixture.ExecuteSqlAsync(
                $"""
                REVOKE SELECT ON ALL TABLES IN SCHEMA "{migrationFixture.SchemaName}" FROM "{roleName}";
                REVOKE USAGE ON SCHEMA "{migrationFixture.SchemaName}" FROM "{roleName}";
                DROP ROLE "{roleName}";
                """, cleanup.Token);
        }
    }

    [Fact]
    public async Task verify_rejects_foreign_key_to_case_distinct_table_hidden_from_select_only_role()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            CREATE TABLE "{migrationFixture.SchemaName}"."ENTITIES" (
                pool_id integer NOT NULL,
                entity_type_id integer NOT NULL,
                entity_id uuid NOT NULL,
                PRIMARY KEY (pool_id, entity_type_id, entity_id)
            );
            ALTER TABLE "{migrationFixture.SchemaName}".entity_keys
                DROP CONSTRAINT entity_keys_pool_id_entity_type_id_entity_id_fkey;
            ALTER TABLE "{migrationFixture.SchemaName}".entity_keys
                ADD CONSTRAINT entity_keys_pool_id_entity_type_id_entity_id_fkey
                FOREIGN KEY (pool_id, entity_type_id, entity_id)
                REFERENCES "{migrationFixture.SchemaName}"."ENTITIES"
                    (pool_id, entity_type_id, entity_id) ON DELETE CASCADE;
            """, _ct);

        var roleName = $"migration_readonly_fk_{Guid.NewGuid():N}";
        var password = Guid.NewGuid().ToString("N");
        await migrationFixture.ExecuteSqlAsync(
            $"CREATE ROLE \"{roleName}\" LOGIN PASSWORD '{password}'", _ct);

        try
        {
            await migrationFixture.ExecuteSqlAsync(
                $"""
                GRANT USAGE ON SCHEMA "{migrationFixture.SchemaName}" TO "{roleName}";
                GRANT SELECT ON ALL TABLES IN SCHEMA "{migrationFixture.SchemaName}" TO "{roleName}";
                REVOKE SELECT ON "{migrationFixture.SchemaName}"."ENTITIES" FROM "{roleName}";
                """, _ct);

            var databaseName = (string)(await migrationFixture.ExecuteScalarAsync("SELECT current_database()", _ct))!;
            var connectionString = new NpgsqlConnectionStringBuilder(fixture.ServerConnectionString)
            {
                Database = databaseName,
                Username = roleName,
                Password = password,
                Pooling = false,
            }.ConnectionString;
            await using var dataSource = NpgsqlDataSource.Create(connectionString);
            await using (var hiddenColumns = dataSource.CreateCommand(
                "SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = $1 AND table_name = 'ENTITIES'"))
            {
                _ = hiddenColumns.Parameters.AddWithValue(migrationFixture.SchemaName);
                (await hiddenColumns.ExecuteScalarAsync(_ct)).ShouldBe(0L);
            }

            var services = new ServiceCollection();
            _ = services.AddLogging();
            _ = services.AddStorageInternal(storage => storage.AddPostgreSql(
                _ => dataSource,
                options => options.SchemaName = migrationFixture.SchemaName));
            await using var readOnlyProvider = services.BuildServiceProvider();
            var schema = await readOnlyProvider.GetRequiredService<IStorageInstanceSchemaFactory>()
                .GetStorageInstanceSchema(_ct);

            var result = await schema.VerifySchemaAsync(_ct);

            result.Errors.ShouldContain(error =>
                error.Kind == SchemaVerificationErrorKind.MissingForeignKey && error.Table == "entity_keys");
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await migrationFixture.ExecuteSqlAsync(
                $"""
                REVOKE SELECT ON ALL TABLES IN SCHEMA "{migrationFixture.SchemaName}" FROM "{roleName}";
                REVOKE USAGE ON SCHEMA "{migrationFixture.SchemaName}" FROM "{roleName}";
                DROP ROLE "{roleName}";
                """, cleanup.Token);
        }
    }

    private static Task ApplyVersionOneAsync(IMigrationFixture fixture, Ct ct)
    {
        var script = MigrationScriptLoader.GetScripts(typeof(PostgreSqlStorageEngine).Assembly, DatabaseSchemaVersion.Zero, fixture.SchemaName)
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
            $"SELECT string_value FROM {migrationFixture.SchemaName}.search_values WHERE entity_id = '{V004TestEntityId}'", _ct);
        beforeValue.ShouldBe("MixedCase");

        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);

        var afterValue = await migrationFixture.ExecuteScalarAsync(
            $"SELECT string_value FROM {migrationFixture.SchemaName}.search_values WHERE entity_id = '{V004TestEntityId}'", _ct);
        afterValue.ShouldBe("MixedCase");

        var collation = await migrationFixture.ExecuteScalarAsync(
            $"""
            SELECT col.collname FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_collation col ON col.oid = a.attcollation
            WHERE n.nspname = '{migrationFixture.SchemaName}' AND c.relname = 'search_values' AND a.attname = 'string_value'
            """, _ct);
        collation.ShouldBe("C");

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
            error.ErrorMessage.Contains("expected 'C' or 'POSIX'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task rerunning_v004_on_a_v4_database_is_a_no_op_keeping_collation_indexes_and_data_intact()
    {
        // A version-4 database already has the binary "C" collation and both filtered string_value
        // indexes from V004 (migration_script_is_idempotent exercises the whole script generically;
        // this asserts the V004-specific state explicitly). Rerunning the full migration script must
        // change none of it: V004's own comment says the ALTER COLUMN is a no-op when the collation
        // already matches.
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.MigrateToAsync(3, _ct);
        await migrationFixture.ExecuteSqlAsync(InsertMixedCaseSearchValueRowSql(migrationFixture), _ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);

        var schema = migrationFixture.SchemaName;

        async Task<(object? Collation, long StringValueIndexCount, long ArrayStringValueIndexCount, object? Value)> CaptureStateAsync()
        {
            var collation = await migrationFixture.ExecuteScalarAsync(
                $"""
                SELECT col.collname FROM pg_attribute a
                JOIN pg_class c ON c.oid = a.attrelid
                JOIN pg_namespace n ON n.oid = c.relnamespace
                JOIN pg_collation col ON col.oid = a.attcollation
                WHERE n.nspname = '{schema}' AND c.relname = 'search_values' AND a.attname = 'string_value'
                """, _ct);
            var stringValueIndexCount = await migrationFixture.ExecuteScalarCountAsync(
                $"""
                SELECT COUNT(*) FROM pg_indexes
                WHERE schemaname = '{schema}' AND tablename = 'search_values' AND indexname = 'search_values_string_value_index'
                """, _ct);
            var arrayStringValueIndexCount = await migrationFixture.ExecuteScalarCountAsync(
                $"""
                SELECT COUNT(*) FROM pg_indexes
                WHERE schemaname = '{schema}' AND tablename = 'search_values' AND indexname = 'search_values_array_string_value_index'
                """, _ct);
            var value = await migrationFixture.ExecuteScalarAsync(
                $"SELECT string_value FROM {schema}.search_values WHERE entity_id = '{V004TestEntityId}'", _ct);
            return (collation, stringValueIndexCount, arrayStringValueIndexCount, value);
        }

        var before = await CaptureStateAsync();
        before.Collation.ShouldBe("C");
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
        INSERT INTO {{fixture.SchemaName}}.entities
            (pool_id, entity_type_id, entity_id, entity_type_name, value, dso_type_schema_version, value_version)
        VALUES (7, 12, '{{V004TestEntityId}}', 'LegacyEntity', '{"value":"preserved"}'::jsonb, 1, 1);

        INSERT INTO {{fixture.SchemaName}}.search_values
            (pool_id, entity_type_id, entity_id, field_path, field_path_text, item_index, string_value)
        VALUES (7, 12, '{{V004TestEntityId}}', '018f06d3-5170-7bee-a0e3-9197ab10bce1', 'Name', -1, 'MixedCase');
        """;

    private static string SetNonBinaryCollationSql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE {fixture.SchemaName}.search_values
            ALTER COLUMN string_value TYPE TEXT COLLATE "en_US";
        """;

    private static string InsertLegacyOutboxSql(IMigrationFixture fixture) =>
        $$"""
        INSERT INTO {{fixture.SchemaName}}.outbox_subscriber_queue
            (message_id, event_id, timestamp, event_name, subject_id, entity_type_id, entity_type_name, pool_id, payload, subscriber_name)
        VALUES ('{{LegacyMessageId}}', '{{LegacyEventId}}', '2024-01-02T03:04:05+00:00', 'LegacyEvent',
            '{{LegacySubjectId}}', 12, 'LegacyEntity', 7, '{"value":"preserved"}', 'legacy-subscriber')
        """;

    private static string ChangeNullabilitySql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE {fixture.SchemaName}.outbox_subscriber_queue
            ALTER COLUMN event_name DROP NOT NULL,
            ALTER COLUMN dso_type_schema_version SET NOT NULL;
        """;

    private static string DropPrimaryKeySql(IMigrationFixture fixture) =>
        $"ALTER TABLE {fixture.SchemaName}.entity_links DROP CONSTRAINT entity_links_pkey";

    private static string AddWrongPrimaryKeySql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE {fixture.SchemaName}.entity_links ADD CONSTRAINT entity_links_pkey
            PRIMARY KEY (link_type_id, pool_id, left_entity_id, right_entity_id)
        """;

    private static string AddPrimaryKeyWithWrongColumnSql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE {fixture.SchemaName}.entity_links ADD CONSTRAINT entity_links_pkey
            PRIMARY KEY (pool_id, link_type_id, left_entity_id, right_entity_type_id)
        """;

    private static string DropUniqueConstraintSql(IMigrationFixture fixture) =>
        $"ALTER TABLE {fixture.SchemaName}.outbox_subscriber_queue DROP CONSTRAINT outbox_subscriber_queue_message_id_key";

    private static string AddWrongUniqueConstraintSql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE {fixture.SchemaName}.outbox_subscriber_queue ADD CONSTRAINT outbox_subscriber_queue_message_id_key
            UNIQUE (event_id)
        """;

    private static string ChangeForeignKeyDeleteRuleSql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE {fixture.SchemaName}.entity_keys
            DROP CONSTRAINT entity_keys_pool_id_entity_type_id_entity_id_fkey;
        ALTER TABLE {fixture.SchemaName}.entity_keys ADD CONSTRAINT entity_keys_pool_id_entity_type_id_entity_id_fkey
            FOREIGN KEY (pool_id, entity_type_id, entity_id)
            REFERENCES {fixture.SchemaName}.entities (pool_id, entity_type_id, entity_id) ON DELETE NO ACTION;
        """;

    private static string CreatedAtIndexName(IMigrationFixture _) => "entities_created_at_index";

    private static string DropCreatedAtIndexSql(IMigrationFixture fixture) =>
        $"DROP INDEX {fixture.SchemaName}.entities_created_at_index";

    private static string CreateWrongCreatedAtIndexSql(IMigrationFixture fixture) =>
        $"""
        CREATE INDEX entities_created_at_index
            ON {fixture.SchemaName}.entities (pool_id, created_at, entity_type_id)
        """;

    private static string CreateIndexWithWrongColumnSql(IMigrationFixture fixture) =>
        $"""
        CREATE INDEX entities_created_at_index
            ON {fixture.SchemaName}.entities (pool_id, entity_type_id, expires_at);
        -- The valid uppercase variant must not mask the incorrect exact-name index.
        CREATE INDEX "ENTITIES_CREATED_AT_INDEX"
            ON {fixture.SchemaName}.entities (pool_id, entity_type_id, created_at)
        """;

    private static string CreateIndexWithExtraKeySql(IMigrationFixture fixture) =>
        $"""
        CREATE INDEX entities_created_at_index
            ON {fixture.SchemaName}.entities (pool_id, entity_type_id, created_at, value_version)
        """;
}

public partial class StoreLinkConcurrencyTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new PostgreSqlMigrationFixtureFactory(fixture);
}

public partial class StoreLinkDeadlockStressTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new PostgreSqlMigrationFixtureFactory(fixture);
}

public partial class LinkMigrationTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new PostgreSqlMigrationFixtureFactory(fixture);
}

public partial class StoreLinkDeterministicConcurrencyTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new PostgreSqlMigrationFixtureFactory(fixture);
    private IConcurrencyTestFixture ConcurrencyTestFixture { get; } = new PostgreSqlConcurrencyTestFixture();
}

public partial class StoreLinkDeadlockStressRestrictTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new PostgreSqlMigrationFixtureFactory(fixture);
}
