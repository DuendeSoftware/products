-- Copyright (c) Duende Software. All rights reserved.
-- See LICENSE in the project root for license information.

-- V004: version bump only, no DDL. Oracle's VARCHAR2 columns compare and sort
-- using the session's NLS_COMP/NLS_SORT settings rather than a per-column
-- collation, so there is no column-level collation to change here: the
-- engine controls comparison behaviour by its own NLS session settings, which
-- is handled elsewhere (not by a schema migration).

MERGE INTO [[schema]]"__SCHEMA_INFO" d
USING (SELECT 4 AS version FROM dual) s
ON (d.version = s.version)
WHEN NOT MATCHED THEN INSERT (version) VALUES (4)
/
