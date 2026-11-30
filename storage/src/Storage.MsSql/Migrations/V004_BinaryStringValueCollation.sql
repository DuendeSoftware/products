-- Copyright (c) Duende Software. All rights reserved.
-- See LICENSE in the project root for license information.

-- V004: binary (ordinal) collation on search_values.string_value, so a single
-- plain LIKE path (no [[schemaname]].[ILIKE]/NLS session state) is correct for
-- both case-sensitive and case-insensitive fields (insensitive fields are
-- stored upper-cased by the caller).
--
-- ALTER TABLE ... ALTER COLUMN rewrites the table and drops/recreates every
-- filtered index that references the column, since SQL Server does not
-- recreate those automatically: on a large search_values table this script
-- rewrites the whole table and both filtered indexes, which can be costly.
--
-- [[schemaname]] is replaced at runtime with the schema name. Running this
-- script twice is safe: every step below is guarded, so a rerun is a no-op.

DECLARE @current_version INT = ISNULL((
    SELECT CAST(JSON_VALUE(CAST(value AS NVARCHAR(MAX)), '$.Version') AS INT)
    FROM sys.extended_properties ep
    WHERE ep.class = 3
      AND ep.name = N'SchemaVersion'
      AND ep.major_id = SCHEMA_ID('[[schemaname]]')
), 0);

IF @current_version < 4
BEGIN
    -- Drop the two indexes that cover string_value; CREATE below recreates them.
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_[[schemaname]]_search_values_string_value'
               AND object_id = OBJECT_ID('[[schemaname]].search_values'))
    BEGIN
        DROP INDEX IX_[[schemaname]]_search_values_string_value ON [[[schemaname]]].[search_values];
    END

    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_[[schemaname]]_search_values_array_string_value'
               AND object_id = OBJECT_ID('[[schemaname]].search_values'))
    BEGIN
        DROP INDEX IX_[[schemaname]]_search_values_array_string_value ON [[[schemaname]]].[search_values];
    END

    -- Collation is a column attribute: ALTER COLUMN is a no-op the 2nd time it
    -- runs, but guard anyway so the surrounding block stays idempotent.
    IF EXISTS (SELECT 1 FROM sys.columns c
               JOIN sys.types t ON c.system_type_id = t.system_type_id AND t.name = 'nvarchar'
               WHERE c.object_id = OBJECT_ID('[[schemaname]].search_values')
                 AND c.name = 'string_value'
                 AND c.collation_name <> 'Latin1_General_100_BIN2')
    BEGIN
        ALTER TABLE [[[schemaname]]].[search_values]
            ALTER COLUMN string_value NVARCHAR(500) COLLATE Latin1_General_100_BIN2 NULL;
    END

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_[[schemaname]]_search_values_string_value'
                   AND object_id = OBJECT_ID('[[schemaname]].search_values'))
    BEGIN
        CREATE INDEX IX_[[schemaname]]_search_values_string_value
            ON [[[schemaname]]].[search_values] (pool_id, entity_type_id, field_path, string_value)
            WHERE string_value IS NOT NULL AND item_index = -1;
    END

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_[[schemaname]]_search_values_array_string_value'
                   AND object_id = OBJECT_ID('[[schemaname]].search_values'))
    BEGIN
        CREATE INDEX IX_[[schemaname]]_search_values_array_string_value
            ON [[[schemaname]]].[search_values] (pool_id, entity_type_id, entity_id, field_path, item_index, string_value)
            WHERE string_value IS NOT NULL AND item_index >= 0;
    END

    -- SearchValueTableType (TVP) column stays plain NVARCHAR(500) (default
    -- database collation). Rows copied INSERT ... SELECT * FROM @tvp convert
    -- collation on assignment into the table's column collation implicitly;
    -- no comparison/join is ever done between the TVP column and the table
    -- column (the TVP is only ever an INSERT source), so there is no
    -- "Cannot resolve collation conflict" risk and the TVP type does not need
    -- to be recreated for V004.

    EXEC sys.sp_updateextendedproperty
        @name = N'SchemaVersion',
        @value = N'{"Version":4}',
        @level0type = N'SCHEMA',
        @level0name = N'[[schemaname]]';
END
