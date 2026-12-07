// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Data;
using System.Globalization;
using Duende.Storage.Internal;
using Duende.Storage.Oracle;
using Duende.Storage.Oracle.Internal;
using Duende.Storage.Schema;
using Microsoft.Extensions.DependencyInjection;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace Duende.Storage.IntegrationTests;

public partial class MigrationTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new OracleMigrationFixtureFactory(fixture);

    [Fact]
    public async Task migrate_with_a_connection_pool_of_one_from_empty_succeeds()
    {
        // Proves MigrateCoreAsync never opens a second connection while still holding the first
        // (the DBMS_LOCK-holding connection): with Max Pool Size=1, a second connection attempt
        // would either block forever (no connection ever becomes free while the first is open
        // and holding the lock) or fail once the pool's own wait timeout elapses. Verification
        // used to open its own, separate connection - this reproduces that regression directly
        // against a database, rather than only asserting call counts or mocks.
        var (connectionString, _) = await OracleTestDatabaseProvisioner.CreateFreshUserAsync(fixture.ServerConnectionString, _ct, grantDbmsLock: true);
        var pooledConnectionString = new OracleConnectionStringBuilder(connectionString) { MaxPoolSize = 1 }.ConnectionString;

        var services = new ServiceCollection();
        _ = services.AddLogging();
        _ = services.AddKeyedSingleton<CreateOracleConnection>("pool-of-one-test", () => new OracleConnection(pooledConnectionString));
        _ = services.AddStorageInternal(storage => storage.AddOracle(sp => sp.GetRequiredKeyedService<CreateOracleConnection>("pool-of-one-test"), _ => { }));
        await using var provider = services.BuildServiceProvider();

        var storageInstanceSchema = await provider.GetRequiredService<IStorageInstanceSchemaFactory>().GetStorageInstanceSchema(_ct);

        await storageInstanceSchema.MigrateAsync(_ct).WaitAsync(TimeSpan.FromSeconds(30), _ct);

        var version = await storageInstanceSchema.CheckVersionAsync(_ct);
        version.IsCompatible.ShouldBeTrue();
    }

    [Fact]
    public async Task clearpool_evicts_a_connection_still_holding_dbms_lock()
    {
        // Proves (or disproves) that OracleConnection.ClearPool reliably stops a DBMS_LOCK session
        // lock from surviving in a pooled connection: take the lock on a pooled connection, call
        // ClearPool on it, dispose it (returning it to - or, if ClearPool worked, being discarded
        // instead of returning to - the pool), then try to acquire the SAME lock from a different
        // connection with a short timeout. If ClearPool reliably evicts, that second REQUEST must
        // succeed (result 0): the pooled session was discarded, not reused, so its lock is gone.
        var (connectionString, _) = await OracleTestDatabaseProvisioner.CreateFreshUserAsync(fixture.ServerConnectionString, _ct, grantDbmsLock: true);
        var lockName = "CLEARPOOL_TEST_" + Guid.NewGuid().ToString("N")[..20].ToUpperInvariant();

        var holder = new OracleConnection(connectionString);
        await holder.OpenAsync(_ct);
        (await RequestLockAsync(holder, lockName, "0", _ct)).ShouldBe(0, "The first request for a fresh lock name must succeed.");

        OracleConnection.ClearPool(holder);
        await holder.DisposeAsync();

        await using var afterClearPool = new OracleConnection(connectionString);
        await afterClearPool.OpenAsync(_ct);
        var resultAfterClearPool = await RequestLockAsync(afterClearPool, lockName, "5", _ct);

        // Reported, not asserted as a hard pass/fail either way: this is exactly what the test is
        // determining. If ClearPool worked as hoped, resultAfterClearPool is 0 (acquired - the
        // prior session, and its lock, are gone). If it did not, it is 1 (still held) and the
        // comment on OracleStorageEngine's release fallback needs to say so plainly instead of
        // claiming eviction works.
        resultAfterClearPool.ShouldBe(0,
            "OracleConnection.ClearPool evicted the connection that held DBMS_LOCK: a second REQUEST for the same lock name succeeded once the first connection was disposed.");
    }

    [Fact]
    public async Task without_clearpool_a_disposed_pooled_connection_still_holds_dbms_lock()
    {
        // The control for the test above: without calling ClearPool, a disposed connection
        // returns to the pool and its DBMS_LOCK session lock is still held, so a second REQUEST
        // for the same lock name from a different connection must time out (result 1), not
        // succeed - proving the lock genuinely survives disposal when the connection is pooled,
        // which is exactly the residual risk OracleStorageEngine's own comment describes.
        var (connectionString, _) = await OracleTestDatabaseProvisioner.CreateFreshUserAsync(fixture.ServerConnectionString, _ct, grantDbmsLock: true);
        var lockName = "NO_CLEARPOOL_TEST_" + Guid.NewGuid().ToString("N")[..16].ToUpperInvariant();

        var holder = new OracleConnection(connectionString);
        await holder.OpenAsync(_ct);
        (await RequestLockAsync(holder, lockName, "0", _ct)).ShouldBe(0, "The first request for a fresh lock name must succeed.");

        await holder.DisposeAsync();

        await using var afterDispose = new OracleConnection(connectionString);
        await afterDispose.OpenAsync(_ct);
        var resultAfterDispose = await RequestLockAsync(afterDispose, lockName, "5", _ct);

        // Without ClearPool, the disposed connection returns to the pool, and the pool can hand
        // that exact physical (and so Oracle session) connection straight back out: in that case
        // REQUEST on "a different connection" is really the same session asking for a lock it
        // already holds, so it returns 4 (already own it), not 1 (another session's lock, timed
        // out) - reproduced here. Either result proves the lock was NOT released by disposal
        // alone (a fresh, unrelated session would have had to wait, i.e. 1); only a result of 0
        // would mean the lock was somehow gone, which must not happen here.
        resultAfterDispose.ShouldBeOneOf([1, 4],
            "Without ClearPool, the disposed connection's lock must still be held: either by a different session (1, timed out) or by this same pooled session being reused (4, already own it).");
    }

    private static async Task<int> RequestLockAsync(OracleConnection connection, string lockName, string timeoutExpression, Ct ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandTimeout = 0;
        cmd.CommandText = $"""
            DECLARE
              v_handle VARCHAR2(128);
              v_result INTEGER;
            BEGIN
              DBMS_LOCK.ALLOCATE_UNIQUE_AUTONOMOUS(:lock_name, v_handle);
              v_result := DBMS_LOCK.REQUEST(
                lockhandle => v_handle,
                lockmode => DBMS_LOCK.X_MODE,
                timeout => {timeoutExpression},
                release_on_commit => FALSE);
              :result := v_result;
            END;
            """;
        _ = cmd.Parameters.Add(new OracleParameter("lock_name", OracleDbType.Varchar2) { Value = lockName });
        var resultParam = new OracleParameter("result", OracleDbType.Int32) { Direction = ParameterDirection.Output };
        _ = cmd.Parameters.Add(resultParam);
        _ = await cmd.ExecuteNonQueryAsync(ct);
        return resultParam.Value is OracleDecimal oracleDecimal
            ? oracleDecimal.ToInt32()
            : Convert.ToInt32(resultParam.Value, CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task verify_accepts_descending_keys_and_rejects_function_based_keys()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            DROP INDEX {migrationFixture.SchemaName}.IX_ENTITIES_CREATED_AT
            /
            CREATE INDEX {migrationFixture.SchemaName}.IX_ENTITIES_CREATED_AT
                ON {migrationFixture.SchemaName}.entities (pool_id DESC, entity_type_id, created_at DESC)
            /
            DROP INDEX {migrationFixture.SchemaName}.IX_ENTITIES_ENTITY_TYPE_NAME
            /
            CREATE INDEX {migrationFixture.SchemaName}.IX_ENTITIES_ENTITY_TYPE_NAME
                ON {migrationFixture.SchemaName}.entities (entity_type_name DESC)
            """, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();

        await migrationFixture.ExecuteSqlAsync(
            $"""
            DROP INDEX {migrationFixture.SchemaName}.IX_ENTITIES_ENTITY_TYPE_NAME
            /
            CREATE INDEX {migrationFixture.SchemaName}.IX_ENTITIES_ENTITY_TYPE_NAME
                ON {migrationFixture.SchemaName}.entities (UPPER(entity_type_name))
            """, _ct);

        result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        var error = result.Errors.ShouldHaveSingleItem();
        error.ErrorMessage.ShouldContain("IX_ENTITIES_ENTITY_TYPE_NAME");
        error.ErrorMessage.ShouldContain("<expression>");
    }

    [Fact]
    public async Task verify_rejects_unusable_required_index()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(
            $"ALTER INDEX {migrationFixture.SchemaName}.IX_ENTITIES_CREATED_AT UNUSABLE", _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingIndex &&
            error.ErrorMessage.Contains("IX_ENTITIES_CREATED_AT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task verify_distinguishes_quoted_case_variant_tables_and_columns()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            CREATE TABLE {migrationFixture.SchemaName}."entities" (
                POOL_ID NUMBER(10) NOT NULL,
                ENTITY_TYPE_ID NUMBER(10) NOT NULL,
                ENTITY_ID RAW(16) NOT NULL,
                PRIMARY KEY (POOL_ID, ENTITY_TYPE_ID, ENTITY_ID)
            )
            /
            ALTER TABLE {migrationFixture.SchemaName}.ENTITIES ADD ("created_at" TIMESTAMP(6) WITH TIME ZONE)
            /
            ALTER TABLE {migrationFixture.SchemaName}.OUTBOX_SUBSCRIBER_QUEUE ADD ("message_id" RAW(16))
            """, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        result.Errors.ShouldBeEmpty();

        await migrationFixture.ExecuteSqlAsync(
            $"""
            DROP INDEX {migrationFixture.SchemaName}.IX_ENTITIES_CREATED_AT
            /
            CREATE INDEX {migrationFixture.SchemaName}.IX_ENTITIES_CREATED_AT
                ON {migrationFixture.SchemaName}.ENTITIES (POOL_ID, ENTITY_TYPE_ID, "created_at")
            """, _ct);

        result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);
        var error = result.Errors.ShouldHaveSingleItem();
        error.ErrorMessage.ShouldContain("IX_ENTITIES_CREATED_AT");
        error.ErrorMessage.ShouldContain("has key columns (POOL_ID, ENTITY_TYPE_ID, created_at)");
        error.ErrorMessage.ShouldContain("expected (POOL_ID, ENTITY_TYPE_ID, CREATED_AT)");
    }

    [Fact]
    public async Task verify_rejects_renamed_case_sensitive_tables_and_columns()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(
            $"""
            ALTER TABLE {migrationFixture.SchemaName}.ENTITIES RENAME TO "entities"
            /
            ALTER TABLE {migrationFixture.SchemaName}.ENTITY_LINKS
                RENAME COLUMN RIGHT_ENTITY_TYPE_ID TO "right_entity_type_id"
            """, _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingTable && error.Table == "ENTITIES");
        result.Errors.ShouldContain(error =>
            error.Kind == SchemaVerificationErrorKind.MissingColumn &&
            error.Table == "ENTITY_LINKS" && error.Column == "RIGHT_ENTITY_TYPE_ID");
    }

    [Fact]
    public async Task verify_rejects_a_foreign_key_to_a_differently_cased_schema()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        var otherSchema = migrationFixture.SchemaName.ToLowerInvariant();
        var password = Guid.NewGuid().ToString("N");

        await using var admin = new OracleConnection(fixture.ServerConnectionString);
        await admin.OpenAsync(_ct);
        await using var command = admin.CreateCommand();
        command.CommandText = $"CREATE USER \"{otherSchema}\" IDENTIFIED BY \"{password}\"";
        _ = await command.ExecuteNonQueryAsync(_ct);

        try
        {
            command.CommandText = $"GRANT UNLIMITED TABLESPACE TO \"{otherSchema}\"";
            _ = await command.ExecuteNonQueryAsync(_ct);
            command.CommandText = $"""
                CREATE TABLE "{otherSchema}".ENTITIES (
                    POOL_ID NUMBER(10) NOT NULL,
                    ENTITY_TYPE_ID NUMBER(10) NOT NULL,
                    ENTITY_ID RAW(16) NOT NULL,
                    PRIMARY KEY (POOL_ID, ENTITY_TYPE_ID, ENTITY_ID)
                )
                """;
            _ = await command.ExecuteNonQueryAsync(_ct);
            command.CommandText = $"GRANT REFERENCES ON \"{otherSchema}\".ENTITIES TO \"{migrationFixture.SchemaName}\"";
            _ = await command.ExecuteNonQueryAsync(_ct);

            await migrationFixture.ExecuteSqlAsync(
                $"""
                ALTER TABLE {migrationFixture.SchemaName}.ENTITY_KEYS DROP CONSTRAINT FK_ENTITY_KEYS_ENTITIES
                /
                ALTER TABLE {migrationFixture.SchemaName}.ENTITY_KEYS ADD CONSTRAINT FK_ENTITY_KEYS_ENTITIES
                    FOREIGN KEY (POOL_ID, ENTITY_TYPE_ID, ENTITY_ID)
                    REFERENCES "{otherSchema}".ENTITIES (POOL_ID, ENTITY_TYPE_ID, ENTITY_ID) ON DELETE CASCADE
                """, _ct);

            var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

            result.Errors.ShouldContain(error =>
                error.Kind == SchemaVerificationErrorKind.MissingForeignKey && error.Table == "entity_keys");
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await OracleTestDatabaseProvisioner.DropUserAsync(fixture.ServerConnectionString, otherSchema, cleanup.Token);
        }
    }

    [Fact]
    public async Task verify_valid_schema_as_select_only_user()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        var user = ("VERIFY_" + Guid.NewGuid().ToString("N")[..22]).ToUpperInvariant();
        var password = Guid.NewGuid().ToString("N");
        var connectionString = new OracleConnectionStringBuilder(fixture.ServerConnectionString)
        {
            UserID = user,
            Password = password,
        }.ConnectionString;

        await using var admin = new OracleConnection(fixture.ServerConnectionString);
        await admin.OpenAsync(_ct);
        await using var command = admin.CreateCommand();
        command.CommandText = $"CREATE USER \"{user}\" IDENTIFIED BY \"{password}\"";
        _ = await command.ExecuteNonQueryAsync(_ct);

        try
        {
            command.CommandText = $"GRANT CREATE SESSION TO \"{user}\"";
            _ = await command.ExecuteNonQueryAsync(_ct);
            foreach (var table in new[] { "ENTITIES", "ENTITY_KEYS", "SEARCH_VALUES", "ENTITY_LINKS", "OUTBOX_SUBSCRIBER_QUEUE", "__SCHEMA_INFO" })
            {
                command.CommandText = $"GRANT SELECT ON \"{migrationFixture.SchemaName}\".\"{table}\" TO \"{user}\"";
                _ = await command.ExecuteNonQueryAsync(_ct);
            }

            await using (var readOnlyConnection = new OracleConnection(connectionString))
            {
                await readOnlyConnection.OpenAsync(_ct);
                await using var privileges = readOnlyConnection.CreateCommand();
                privileges.CommandText = "SELECT COUNT(*) FROM SESSION_PRIVS WHERE PRIVILEGE IN ('ALTER SESSION', 'CREATE TABLE', 'CREATE ANY TABLE')";
                Convert.ToInt32(await privileges.ExecuteScalarAsync(_ct), CultureInfo.InvariantCulture).ShouldBe(0);
            }

            var services = new ServiceCollection();
            _ = services.AddLogging();
            _ = services.AddKeyedSingleton<CreateOracleConnection>("read-only", () => new OracleConnection(connectionString));
            _ = services.AddStorageInternal(storage => storage.AddOracle(
                sp => sp.GetRequiredKeyedService<CreateOracleConnection>("read-only"),
                options => options.SchemaName = migrationFixture.SchemaName));
            await using var provider = services.BuildServiceProvider();
            var schema = await provider.GetRequiredService<IStorageInstanceSchemaFactory>().GetStorageInstanceSchema(_ct);

            var version = await schema.CheckVersionAsync(_ct);
            version.IsCompatible.ShouldBeTrue();
            var result = await schema.VerifySchemaAsync(_ct);
            result.IsValid.ShouldBeTrue();
            result.Errors.ShouldBeEmpty();
        }
        finally
        {
            using var pooledConnection = new OracleConnection(connectionString);
            OracleConnection.ClearPool(pooledConnection);
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await OracleTestDatabaseProvisioner.DropUserAsync(fixture.ServerConnectionString, user, cleanup.Token);
        }
    }

    /// <summary>
    /// Proves the error a user who never got EXECUTE on SYS.DBMS_LOCK sees when MigrateAsync tries
    /// to acquire the migration lock: a clear InvalidOperationException naming the grant needed,
    /// not the raw ORA-06550/PLS-00201 PL/SQL compile error.
    /// </summary>
    [Fact]
    public async Task Migrate_without_the_dbms_lock_grant_fails_with_a_clear_error()
    {
        await using var ungranted = await OracleMigrationFixtureFactory.CreateWithoutDbmsLockGrantAsync(fixture, _ct);

        var exception = await Should.ThrowAsync<InvalidOperationException>(() => ungranted.StorageInstanceSchema.MigrateAsync(_ct));

        exception.Message.ShouldContain("DBMS_LOCK");
        exception.Message.ShouldContain($"GRANT EXECUTE ON SYS.DBMS_LOCK TO \"{ungranted.SchemaName}\";");
        _ = exception.InnerException.ShouldBeOfType<OracleException>();
    }

    [Fact]
    public async Task migrate_against_an_already_current_schema_succeeds_without_the_dbms_lock_grant()
    {
        // Double-checked locking: a MigrateAsync call against a schema already at the required
        // version must verify and return WITHOUT ever taking the migration lock, so it never
        // needs EXECUTE on SYS.DBMS_LOCK. Migrate once (with the grant, since that first call
        // does need it, having something to migrate), revoke the grant (as SYS), then migrate
        // again: it must succeed even though this user can no longer acquire DBMS_LOCK at all.
        var (connectionString, user) = await OracleTestDatabaseProvisioner.CreateFreshUserAsync(fixture.ServerConnectionString, _ct, grantDbmsLock: true);

        var services = new ServiceCollection();
        _ = services.AddLogging();
        _ = services.AddKeyedSingleton<CreateOracleConnection>("already-current-test", () => new OracleConnection(connectionString));
        _ = services.AddStorageInternal(storage => storage.AddOracle(sp => sp.GetRequiredKeyedService<CreateOracleConnection>("already-current-test"), _ => { }));
        await using var provider = services.BuildServiceProvider();
        var storageInstanceSchema = await provider.GetRequiredService<IStorageInstanceSchemaFactory>().GetStorageInstanceSchema(_ct);

        await storageInstanceSchema.MigrateAsync(_ct);

        await OracleTestDatabaseProvisioner.RevokeDbmsLockGrantAsync(fixture.ServerConnectionString, user, _ct);

        var exception = await Record.ExceptionAsync(() => storageInstanceSchema.MigrateAsync(_ct));
        exception.ShouldBeNull($"A MigrateAsync call against an already-current schema must not need the DBMS_LOCK grant: {exception}");

        var version = await storageInstanceSchema.CheckVersionAsync(_ct);
        version.IsCompatible.ShouldBeTrue();
    }

    private static Task ApplyVersionOneAsync(IMigrationFixture fixture, Ct ct)
    {
        var statements = MigrationScriptLoader.GetScripts(typeof(OracleStorageEngine).Assembly, DatabaseSchemaVersion.Zero, "")
            .Single(s => s.TargetVersion == 1).Statements;
        return fixture.ExecuteMigrationScriptAsync(string.Join("\n/\n", statements), ct);
    }

    private static string InsertLegacyOutboxSql(IMigrationFixture fixture) =>
        $$"""
        INSERT INTO {{fixture.SchemaName}}.outbox_subscriber_queue
            (message_id, event_id, timestamp, event_name, subject_id, entity_type_id, entity_type_name, pool_id, payload, subscriber_name)
        VALUES (HEXTORAW('{{LegacyMessageId.Replace("-", "", StringComparison.Ordinal)}}'),
            HEXTORAW('{{LegacyEventId.Replace("-", "", StringComparison.Ordinal)}}'),
            TO_TIMESTAMP_TZ('2024-01-02 03:04:05 +00:00', 'YYYY-MM-DD HH24:MI:SS TZH:TZM'),
            'LegacyEvent', HEXTORAW('{{LegacySubjectId.Replace("-", "", StringComparison.Ordinal)}}'),
            12, 'LegacyEntity', 7, '{"value":"preserved"}', 'legacy-subscriber')
        """;

    private static string ChangeNullabilitySql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE {fixture.SchemaName}.outbox_subscriber_queue MODIFY (event_name NULL)
        /
        ALTER TABLE {fixture.SchemaName}.outbox_subscriber_queue MODIFY (dso_type_schema_version NOT NULL)
        """;

    private static string DropPrimaryKeySql(IMigrationFixture fixture) =>
        $"ALTER TABLE {fixture.SchemaName}.entity_links DROP CONSTRAINT PK_ENTITY_LINKS";

    private static string AddWrongPrimaryKeySql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE {fixture.SchemaName}.entity_links ADD CONSTRAINT PK_ENTITY_LINKS
            PRIMARY KEY (link_type_id, pool_id, left_entity_id, right_entity_id)
        """;

    private static string AddPrimaryKeyWithWrongColumnSql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE {fixture.SchemaName}.entity_links ADD CONSTRAINT PK_ENTITY_LINKS
            PRIMARY KEY (pool_id, link_type_id, left_entity_id, right_entity_type_id)
        """;

    private static string DropUniqueConstraintSql(IMigrationFixture fixture) =>
        $"ALTER TABLE {fixture.SchemaName}.outbox_subscriber_queue DROP CONSTRAINT UQ_OUTBOX_MESSAGE_ID";

    private static string AddWrongUniqueConstraintSql(IMigrationFixture fixture) =>
        $"ALTER TABLE {fixture.SchemaName}.outbox_subscriber_queue ADD CONSTRAINT UQ_OUTBOX_MESSAGE_ID UNIQUE (event_id)";

    [Fact]
    public async Task verify_reports_entity_links_foreign_key_with_wrong_delete_ruleAsync()
    {
        await using var migrationFixture = await MigrationFixtureFactory.CreateAsync(_ct);
        await migrationFixture.StorageInstanceSchema.MigrateAsync(_ct);
        await migrationFixture.ExecuteSqlAsync(ChangeEntityLinksRightForeignKeyDeleteRuleSql(migrationFixture), _ct);

        var result = await migrationFixture.StorageInstanceSchema.VerifySchemaAsync(_ct);

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error =>
            string.Equals(error.Table, "ENTITY_LINKS", StringComparison.OrdinalIgnoreCase) &&
            error.ErrorMessage.Contains("FK_ENTITY_LINKS_RIGHT", StringComparison.Ordinal) &&
            error.ErrorMessage.Replace('_', ' ').Contains("delete rule 'CASCADE', expected 'NO ACTION'", StringComparison.Ordinal));
    }

    private static string ChangeEntityLinksRightForeignKeyDeleteRuleSql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE {fixture.SchemaName}.entity_links DROP CONSTRAINT FK_ENTITY_LINKS_RIGHT
        /
        ALTER TABLE {fixture.SchemaName}.entity_links ADD CONSTRAINT FK_ENTITY_LINKS_RIGHT
            FOREIGN KEY (pool_id, right_entity_type_id, right_entity_id)
            REFERENCES {fixture.SchemaName}.entities (pool_id, entity_type_id, entity_id)
            ON DELETE CASCADE
        """;

    private static string ChangeForeignKeyDeleteRuleSql(IMigrationFixture fixture) =>
        $"""
        ALTER TABLE {fixture.SchemaName}.entity_keys DROP CONSTRAINT FK_ENTITY_KEYS_ENTITIES
        /
        ALTER TABLE {fixture.SchemaName}.entity_keys ADD CONSTRAINT FK_ENTITY_KEYS_ENTITIES
            FOREIGN KEY (pool_id, entity_type_id, entity_id)
            REFERENCES {fixture.SchemaName}.entities (pool_id, entity_type_id, entity_id)
        """;

    private static string CreatedAtIndexName(IMigrationFixture _) => "IX_ENTITIES_CREATED_AT";

    private static string DropCreatedAtIndexSql(IMigrationFixture fixture) =>
        $"DROP INDEX {fixture.SchemaName}.IX_ENTITIES_CREATED_AT";

    private static string CreateWrongCreatedAtIndexSql(IMigrationFixture fixture) =>
        $"""
        CREATE INDEX {fixture.SchemaName}.IX_ENTITIES_CREATED_AT
            ON {fixture.SchemaName}.entities (pool_id, created_at, entity_type_id)
        """;

    private static string CreateIndexWithWrongColumnSql(IMigrationFixture fixture) =>
        $"""
        CREATE INDEX {fixture.SchemaName}.IX_ENTITIES_CREATED_AT
            ON {fixture.SchemaName}.entities (pool_id, entity_type_id, expires_at)
        """;

    private static string CreateIndexWithExtraKeySql(IMigrationFixture fixture) =>
        $"""
        CREATE INDEX {fixture.SchemaName}.IX_ENTITIES_CREATED_AT
            ON {fixture.SchemaName}.entities (pool_id, entity_type_id, created_at, value_version)
        """;
}

public partial class StoreLinkConcurrencyTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new OracleMigrationFixtureFactory(fixture);
}

public partial class StoreLinkDeadlockStressTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new OracleMigrationFixtureFactory(fixture);
}

public partial class LinkMigrationTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new OracleMigrationFixtureFactory(fixture);
}

public partial class StoreLinkDeterministicConcurrencyTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new OracleMigrationFixtureFactory(fixture);
    private IConcurrencyTestFixture ConcurrencyTestFixture { get; } = new OracleConcurrencyTestFixture();
}

public partial class StoreLinkDeadlockStressRestrictTests(AspireFixture fixture)
{
    private IMigrationFixtureFactory MigrationFixtureFactory { get; } = new OracleMigrationFixtureFactory(fixture);
}
