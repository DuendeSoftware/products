-- Copyright (c) Duende Software. All rights reserved.
-- See LICENSE in the project root for license information.

-- V004: version bump only, no DDL. search_values.string_value already uses
-- SQLite's default BINARY collation (the only collation ever applied to it),
-- so there is no column to alter here.

-- Version bump: only update if not already at version 4
INSERT OR IGNORE INTO __schema_info (key, value) VALUES ('SchemaVersion', '{"Version":4}');
UPDATE __schema_info SET value = '{"Version":4}' WHERE key = 'SchemaVersion' AND json_extract(value, '$.Version') < 4;
