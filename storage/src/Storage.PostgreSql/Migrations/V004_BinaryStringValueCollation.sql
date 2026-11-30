-- Copyright (c) Duende Software. All rights reserved.
-- See LICENSE in the project root for license information.

-- V004: binary (collation "C") collation on search_values.string_value, so a
-- single plain LIKE path (no ILIKE) is correct for both case-sensitive and
-- case-insensitive fields (insensitive fields are stored upper-cased by the
-- caller).
--
-- ALTER TABLE ... ALTER COLUMN ... TYPE rewrites the table and automatically
-- rebuilds every index that references the column (both
-- search_values_string_value_index and search_values_array_string_value_index
-- survive the ALTER with no DROP/CREATE needed), so no index maintenance is
-- required here, unlike MsSql's filtered indexes. On a large search_values
-- table the table rewrite itself is still costly.
--
-- [[schemaname]] is replaced at runtime with the schema name. Running this
-- script twice is safe: the ALTER COLUMN is a no-op when the collation
-- already matches, and the version bump only applies once.

DO $$
BEGIN
    IF COALESCE(
        (SELECT (obj_description('[[schemaname]]'::regnamespace)::jsonb->>'Version')::int
         WHERE obj_description('[[schemaname]]'::regnamespace) IS NOT NULL
           AND obj_description('[[schemaname]]'::regnamespace) NOT IN ('standard public schema', '')),
        0) < 4 THEN

        IF NOT EXISTS (
            SELECT 1 FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_collation col ON col.oid = a.attcollation
            WHERE n.nspname = '[[schemaname]]'
              AND c.relname = 'search_values'
              AND a.attname = 'string_value'
              AND col.collname = 'C'
        ) THEN
            ALTER TABLE [[schemaname]].search_values
                ALTER COLUMN string_value TYPE TEXT COLLATE "C";
        END IF;

        COMMENT ON SCHEMA [[schemaname]] IS '{"Version":4}';
    END IF;
END
$$;
