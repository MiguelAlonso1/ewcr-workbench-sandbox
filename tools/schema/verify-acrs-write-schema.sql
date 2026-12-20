/*
  verify-acrs-write-schema.sql  -  STRICTLY READ-ONLY schema check for decision W3.

  Prints the real definition of every ACRS table and column that Core/SqlRequestWriter.cs touches, so the owner can
  compare it with tools/schema/writer-assumptions.json (the writer's guesses).

  Contains only SELECT statements (section 7 runs its SELECTs through EXEC of a literal string, so each runs only if its columns exist; against sys.* catalog views, INFORMATION_SCHEMA-equivalent data and, in section 7, row
  counts / MAX of the two id columns). No DDL, no INSERT/UPDATE/DELETE, no temp tables, no table variables, nothing is
  created or changed. Safe to run against live ACRS with an ordinary read login.
  Section 7 reads data (counts and MAX only, WITH (NOLOCK)); delete section 7 if even that is not wanted.

  Run (see tools/schema/README.md):   sqlcmd -S <server> -d <acrs database> -E -C -i verify-acrs-write-schema.sql -o acrs-schema-output.txt
  Each section is its own batch (GO) so one failure does not hide the others.
*/
SET NOCOUNT ON;
SET LOCK_TIMEOUT 10000;
GO

-- ============================================================================================================
-- 0. Where am I (confirm this is the intended server and database before trusting anything below)
-- ============================================================================================================
SELECT N'0 context' AS section, @@SERVERNAME AS server_name, DB_NAME() AS database_name, SUSER_SNAME() AS login_name,
       CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50)) AS sql_version,
       (SELECT collation_name FROM sys.databases WHERE database_id = DB_ID()) AS database_collation,
       (SELECT compatibility_level FROM sys.databases WHERE database_id = DB_ID()) AS compatibility_level;
GO

-- ============================================================================================================
-- 1. Do the tables exist, and may this login write to them? (HAS_PERMS_BY_NAME only reports; it grants nothing)
-- ============================================================================================================
SELECT N'1 tables' AS section, w.tbl AS table_name,
       CASE WHEN o.object_id IS NULL THEN N'MISSING' ELSE N'exists' END AS present,
       o.type_desc, o.create_date, o.modify_date,
       HAS_PERMS_BY_NAME(N'dbo.' + w.tbl, N'OBJECT', N'SELECT') AS can_select,
       HAS_PERMS_BY_NAME(N'dbo.' + w.tbl, N'OBJECT', N'INSERT') AS can_insert,
       HAS_PERMS_BY_NAME(N'dbo.' + w.tbl, N'OBJECT', N'UPDATE') AS can_update,
       HAS_PERMS_BY_NAME(N'dbo.' + w.tbl, N'OBJECT', N'DELETE') AS can_delete
FROM (VALUES (N'tblRequests'), (N'tblRequestDateTime'), (N'tblRequestAssignments'), (N'tblRequestMilestones'),
             (N'tblHistory'), (N'tblObstacles'), (N'tblUserMRV'), (N'tblStatus'), (N'tblUsers')) AS w(tbl)
LEFT JOIN sys.objects o ON o.name = w.tbl AND o.schema_id = SCHEMA_ID(N'dbo') AND o.type IN (N'U', N'V')
ORDER BY w.tbl;
GO

-- ============================================================================================================
-- 2. Assumed vs actual, column by column (the answer to "are the guesses right?")
--    status: ok | MISSING COLUMN | TYPE DIFFERS | TOO SHORT | LENGTH DIFFERS | IDENTITY (explicit insert fails) |
--            COMPUTED/ROWVERSION (insert fails) | NOT SUPPLIED BUT REQUIRED (the writer does not name the column, it is
--            NOT NULL, has no default and is not an identity: the INSERT would fail)
--    The VALUES list below is the same data as tools/schema/writer-assumptions.json (a test keeps them equal).
--    length: characters for nvarchar, -1 = max, NULL = not asserted.
-- ============================================================================================================
WITH w (tbl, col, use_, dtype, maxlen) AS (
    SELECT tbl, col, use_, dtype, maxlen FROM (VALUES
        (N'tblRequests', N'intSysId', N'insert', N'int', NULL),
        (N'tblRequests', N'system', N'insert', N'nvarchar', 25),
        (N'tblRequests', N'reqId', N'insert', N'int', NULL),
        (N'tblRequests', N'version', N'insert', N'int', NULL),
        (N'tblRequests', N'simpleDesc', N'insert', N'nvarchar', 175),
        (N'tblRequests', N'status', N'insert', N'nvarchar', 50),
        (N'tblRequests', N'environment', N'insert', N'nvarchar', 15),
        (N'tblRequests', N'reqState', N'insert', N'nvarchar', 25),
        (N'tblRequests', N'targetDate', N'insert', N'datetime2', NULL),
        (N'tblRequests', N'programmer', N'insert', N'nvarchar', 50),
        (N'tblRequests', N'pgmrPeerReviewer', N'insert', N'nvarchar', 50),
        (N'tblRequests', N'lead', N'insert', N'nvarchar', 50),
        (N'tblRequests', N'assignedTo', N'insert', N'nvarchar', 150),
        (N'tblRequests', N'enteredDateGMT', N'insert', N'datetime2', NULL),
        (N'tblRequests', N'enteredBy', N'insert', N'nvarchar', 50),
        (N'tblRequests', N'lastUpdGMT', N'insert', N'datetime2', NULL),
        (N'tblRequests', N'lastUpdBy', N'insert', N'nvarchar', 50),
        (N'tblRequestDateTime', N'intSysId', N'insert', N'int', NULL),
        (N'tblRequestAssignments', N'intSysId', N'insert', N'int', NULL),
        (N'tblRequestAssignments', N'usrName', N'insert', N'nvarchar', 50),
        (N'tblRequestAssignments', N'role', N'insert', N'nvarchar', 50),
        (N'tblRequestAssignments', N'dueDate', N'insert', N'datetime2', NULL),
        (N'tblRequestAssignments', N'currentRole', N'insert', N'bit', NULL),
        (N'tblRequestMilestones', N'intSysId', N'insert', N'int', NULL),
        (N'tblRequestMilestones', N'seq', N'insert', N'int', NULL),
        (N'tblRequestMilestones', N'status', N'insert', N'nvarchar', 50),
        (N'tblRequestMilestones', N'environment', N'insert', N'nvarchar', 15),
        (N'tblRequestMilestones', N'enteredDateGMT', N'insert', N'datetime2', NULL),
        (N'tblRequestMilestones', N'enteredBy', N'insert', N'nvarchar', 50),
        (N'tblHistory', N'intSysId', N'insert', N'int', NULL),
        (N'tblHistory', N'histId', N'insert', N'int', NULL),
        (N'tblHistory', N'noteType', N'insert', N'nvarchar', NULL),
        (N'tblHistory', N'dateEnteredGMT', N'insert', N'datetime2', NULL),
        (N'tblHistory', N'enteredBy', N'insert', N'nvarchar', 50),
        (N'tblHistory', N'role', N'insert', N'nvarchar', NULL),
        (N'tblHistory', N'note', N'insert', N'nvarchar', NULL),
        (N'tblObstacles', N'intSysId', N'delete-key', N'int', NULL),
        (N'tblUserMRV', N'intSysId', N'delete-key', N'int', NULL),
        (N'tblStatus', N'system', N'read', N'nvarchar', 25),
        (N'tblStatus', N'status', N'read', N'nvarchar', 50),
        (N'tblStatus', N'orderBy', N'read', N'int', NULL),
        (N'tblUsers', N'usrName', N'read', N'nvarchar', 50),
        (N'tblUsers', N'active', N'read', N'bit', NULL)
    ) AS v (tbl, col, use_, dtype, maxlen)
),
actual AS (
    SELECT o.name AS tbl, c.name AS col, ty.name AS dtype,
           CASE WHEN c.max_length = -1 THEN -1 WHEN ty.name IN (N'nchar', N'nvarchar') THEN c.max_length / 2 ELSE c.max_length END AS maxlen,
           c.is_nullable, c.is_identity, c.is_computed, dc.definition AS default_definition
    FROM sys.objects o
    JOIN sys.columns c ON c.object_id = o.object_id
    JOIN sys.types ty ON ty.user_type_id = c.user_type_id
    LEFT JOIN sys.default_constraints dc ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id
    WHERE o.type = N'U' AND o.schema_id = SCHEMA_ID(N'dbo')
)
SELECT N'2 assumed vs actual' AS section, w.tbl AS table_name, w.col AS column_name, w.use_ AS writer_use,
       w.dtype AS assumed_type, w.maxlen AS assumed_length,
       a.dtype AS actual_type, a.maxlen AS actual_length,
       CASE a.is_nullable WHEN 1 THEN N'NULL' WHEN 0 THEN N'NOT NULL' END AS actual_nullability,
       a.default_definition AS actual_default, a.is_identity, a.is_computed,
       CASE WHEN a.col IS NULL THEN N'MISSING COLUMN'
            WHEN a.is_identity = 1 AND w.use_ = N'insert' THEN N'IDENTITY (explicit insert fails)'
            WHEN (a.is_computed = 1 OR a.dtype IN (N'timestamp', N'rowversion')) AND w.use_ = N'insert' THEN N'COMPUTED/ROWVERSION (insert fails)'
            WHEN w.dtype <> a.dtype THEN N'TYPE DIFFERS'
            WHEN w.maxlen IS NOT NULL AND a.maxlen <> -1 AND a.maxlen < w.maxlen THEN N'TOO SHORT'
            WHEN w.maxlen IS NOT NULL AND a.maxlen <> w.maxlen THEN N'LENGTH DIFFERS'
            ELSE N'ok' END AS status
FROM w
LEFT JOIN actual a ON a.tbl = w.tbl AND a.col = w.col
UNION ALL
SELECT N'2 assumed vs actual', a.tbl, a.col, N'(not named by writer)', NULL, NULL, a.dtype, a.maxlen,
       N'NOT NULL', a.default_definition, a.is_identity, a.is_computed, N'NOT SUPPLIED BUT REQUIRED'
FROM actual a
WHERE a.tbl IN (SELECT DISTINCT tbl FROM w WHERE use_ = N'insert')
  AND a.is_nullable = 0 AND a.is_identity = 0 AND a.is_computed = 0 AND a.dtype NOT IN (N'timestamp', N'rowversion')
  AND a.default_definition IS NULL
  AND NOT EXISTS (SELECT 1 FROM w WHERE w.tbl = a.tbl AND w.col = a.col AND w.use_ = N'insert')
ORDER BY 2, 13, 3;
GO

-- ============================================================================================================
-- 3. Full column definitions of every touched table (all columns, in table order): types, lengths, nullability,
--    identity (seed/increment/last value), computed, default constraint text, collation
-- ============================================================================================================
SELECT N'3 columns' AS section, o.name AS table_name, c.column_id AS ordinal, c.name AS column_name, ty.name AS data_type,
       CASE WHEN c.max_length = -1 THEN -1 WHEN ty.name IN (N'nchar', N'nvarchar') THEN c.max_length / 2 ELSE c.max_length END AS max_length_chars,
       c.precision, c.scale, CASE c.is_nullable WHEN 1 THEN N'NULL' ELSE N'NOT NULL' END AS nullability,
       c.is_identity, CAST(ic.seed_value AS bigint) AS identity_seed, CAST(ic.increment_value AS bigint) AS identity_increment,
       CAST(ic.last_value AS bigint) AS identity_last_value,
       c.is_computed, cc.definition AS computed_definition, dc.name AS default_name, dc.definition AS default_definition, c.collation_name
FROM sys.objects o
JOIN sys.columns c ON c.object_id = o.object_id
JOIN sys.types ty ON ty.user_type_id = c.user_type_id
LEFT JOIN sys.identity_columns ic ON ic.object_id = c.object_id AND ic.column_id = c.column_id
LEFT JOIN sys.computed_columns cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id
LEFT JOIN sys.default_constraints dc ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id
WHERE o.type = N'U' AND o.schema_id = SCHEMA_ID(N'dbo')
  AND o.name IN (N'tblRequests', N'tblRequestDateTime', N'tblRequestAssignments', N'tblRequestMilestones', N'tblHistory',
                 N'tblObstacles', N'tblUserMRV', N'tblStatus', N'tblUsers')
ORDER BY o.name, c.column_id;
GO

-- ============================================================================================================
-- 4a. Keys and indexes: primary key, unique constraints/indexes, others (key columns in order; included columns separately)
-- ============================================================================================================
SELECT N'4a keys and indexes' AS section, OBJECT_NAME(i.object_id) AS table_name, i.name AS index_name, i.type_desc,
       i.is_primary_key, i.is_unique_constraint, i.is_unique, i.is_disabled, i.filter_definition,
       STUFF((SELECT N', ' + c.name + CASE WHEN ic.is_descending_key = 1 THEN N' DESC' ELSE N'' END
              FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
              WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0
              ORDER BY ic.key_ordinal FOR XML PATH(N'')), 1, 2, N'') AS key_columns,
       STUFF((SELECT N', ' + c.name
              FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
              WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 1
              ORDER BY c.column_id FOR XML PATH(N'')), 1, 2, N'') AS included_columns
FROM sys.indexes i
JOIN sys.objects o ON o.object_id = i.object_id AND o.type = N'U' AND o.schema_id = SCHEMA_ID(N'dbo')
WHERE i.index_id > 0
  AND o.name IN (N'tblRequests', N'tblRequestDateTime', N'tblRequestAssignments', N'tblRequestMilestones', N'tblHistory',
                 N'tblObstacles', N'tblUserMRV', N'tblStatus', N'tblUsers')
ORDER BY o.name, i.is_primary_key DESC, i.is_unique DESC, i.name;
GO

-- ============================================================================================================
-- 4b. Check constraints
-- ============================================================================================================
SELECT N'4b check constraints' AS section, OBJECT_NAME(cc.parent_object_id) AS table_name, cc.name AS constraint_name,
       cc.is_disabled, cc.is_not_trusted, cc.definition
FROM sys.check_constraints cc
WHERE cc.parent_object_id IN (SELECT object_id FROM sys.objects WHERE type = N'U' AND schema_id = SCHEMA_ID(N'dbo')
      AND name IN (N'tblRequests', N'tblRequestDateTime', N'tblRequestAssignments', N'tblRequestMilestones', N'tblHistory',
                   N'tblObstacles', N'tblUserMRV', N'tblStatus', N'tblUsers'))
ORDER BY 2, 3;
GO

-- ============================================================================================================
-- 4c. Foreign keys in either direction (a FK to tblRequests decides the delete order and what insert needs first)
-- ============================================================================================================
SELECT N'4c foreign keys' AS section, fk.name AS fk_name, OBJECT_NAME(fk.parent_object_id) AS child_table,
       STUFF((SELECT N', ' + pc.name FROM sys.foreign_key_columns f
              JOIN sys.columns pc ON pc.object_id = f.parent_object_id AND pc.column_id = f.parent_column_id
              WHERE f.constraint_object_id = fk.object_id ORDER BY f.constraint_column_id FOR XML PATH(N'')), 1, 2, N'') AS child_columns,
       OBJECT_NAME(fk.referenced_object_id) AS parent_table,
       STUFF((SELECT N', ' + rc.name FROM sys.foreign_key_columns f
              JOIN sys.columns rc ON rc.object_id = f.referenced_object_id AND rc.column_id = f.referenced_column_id
              WHERE f.constraint_object_id = fk.object_id ORDER BY f.constraint_column_id FOR XML PATH(N'')), 1, 2, N'') AS parent_columns,
       fk.delete_referential_action_desc AS on_delete, fk.update_referential_action_desc AS on_update, fk.is_disabled, fk.is_not_trusted
FROM sys.foreign_keys fk
WHERE OBJECT_NAME(fk.parent_object_id) IN (N'tblRequests', N'tblRequestDateTime', N'tblRequestAssignments', N'tblRequestMilestones', N'tblHistory',
                                           N'tblObstacles', N'tblUserMRV', N'tblStatus', N'tblUsers')
   OR OBJECT_NAME(fk.referenced_object_id) IN (N'tblRequests', N'tblRequestDateTime', N'tblRequestAssignments', N'tblRequestMilestones', N'tblHistory',
                                               N'tblObstacles', N'tblUserMRV', N'tblStatus', N'tblUsers')
ORDER BY 3, 2;
GO

-- ============================================================================================================
-- 5. Triggers on the touched tables (a trigger can add rows, reject writes, or maintain seq/histId itself).
--    definition_first_4000 is the start of the trigger text; read it for any enabled trigger.
-- ============================================================================================================
SELECT N'5 triggers' AS section, OBJECT_NAME(t.parent_id) AS table_name, t.name AS trigger_name, t.is_disabled, t.is_instead_of_trigger,
       STUFF((SELECT N', ' + te.type_desc FROM sys.trigger_events te WHERE te.object_id = t.object_id ORDER BY te.type FOR XML PATH(N'')), 1, 2, N'') AS fires_on,
       t.create_date, t.modify_date, LEN(OBJECT_DEFINITION(t.object_id)) AS definition_length,
       LEFT(OBJECT_DEFINITION(t.object_id), 4000) AS definition_first_4000
FROM sys.triggers t
WHERE t.parent_class = 1
  AND OBJECT_NAME(t.parent_id) IN (N'tblRequests', N'tblRequestDateTime', N'tblRequestAssignments', N'tblRequestMilestones', N'tblHistory',
                                   N'tblObstacles', N'tblUserMRV', N'tblStatus', N'tblUsers')
ORDER BY 2, 3;
GO

-- ============================================================================================================
-- 6. Number allocation objects: sequences in the database, and identity columns on the touched tables
--    (an identity or sequence on seq/histId means the writer's MAX+1 must be replaced)
-- ============================================================================================================
SELECT N'6 sequences' AS section, s.name AS sequence_name, TYPE_NAME(s.system_type_id) AS data_type,
       CAST(s.start_value AS bigint) AS start_value, CAST(s.increment AS bigint) AS increment, CAST(s.current_value AS bigint) AS current_value
FROM sys.sequences s
UNION ALL
SELECT N'6 identity columns', OBJECT_NAME(ic.object_id) + N'.' + ic.name, TYPE_NAME(ic.system_type_id),
       CAST(ic.seed_value AS bigint), CAST(ic.increment_value AS bigint), CAST(ic.last_value AS bigint)
FROM sys.identity_columns ic
WHERE OBJECT_NAME(ic.object_id) IN (N'tblRequests', N'tblRequestDateTime', N'tblRequestAssignments', N'tblRequestMilestones', N'tblHistory',
                                    N'tblObstacles', N'tblUserMRV', N'tblStatus', N'tblUsers');
GO

-- ============================================================================================================
-- 7. Observed numbering (OPTIONAL; reads row counts and MAX only). Shows how seq and histId behave in real data:
--    histId unique across the table (rows = distinct) or restarting per request? seq per request?
--    Each statement runs only if its columns exist.
-- ============================================================================================================
IF COL_LENGTH(N'dbo.tblHistory', N'histId') IS NOT NULL AND COL_LENGTH(N'dbo.tblHistory', N'intSysId') IS NOT NULL
    EXEC (N'SELECT N''7 tblHistory.histId'' AS section, COUNT_BIG(*) AS row_count, MAX(histId) AS max_histId, COUNT_BIG(DISTINCT histId) AS distinct_histId,
                   (SELECT COUNT_BIG(*) FROM (SELECT intSysId, histId FROM dbo.tblHistory WITH (NOLOCK) GROUP BY intSysId, histId HAVING COUNT(*) > 1) d) AS duplicate_pairs
            FROM dbo.tblHistory WITH (NOLOCK)');
ELSE SELECT N'7 tblHistory.histId' AS section, N'histId or intSysId column not found' AS note;
IF COL_LENGTH(N'dbo.tblRequestMilestones', N'seq') IS NOT NULL AND COL_LENGTH(N'dbo.tblRequestMilestones', N'intSysId') IS NOT NULL
    EXEC (N'SELECT N''7 tblRequestMilestones.seq'' AS section, COUNT_BIG(*) AS row_count, MAX(seq) AS max_seq,
                   (SELECT COUNT_BIG(*) FROM (SELECT intSysId, seq FROM dbo.tblRequestMilestones WITH (NOLOCK) GROUP BY intSysId, seq HAVING COUNT(*) > 1) d) AS duplicate_pairs,
                   (SELECT MIN(seq) FROM dbo.tblRequestMilestones WITH (NOLOCK)) AS min_seq
            FROM dbo.tblRequestMilestones WITH (NOLOCK)');
ELSE SELECT N'7 tblRequestMilestones.seq' AS section, N'seq or intSysId column not found' AS note;
IF COL_LENGTH(N'dbo.tblRequests', N'intSysId') IS NOT NULL AND COL_LENGTH(N'dbo.tblRequests', N'reqId') IS NOT NULL
    EXEC (N'SELECT N''7 tblRequests numbering'' AS section, COUNT_BIG(*) AS row_count, MAX(intSysId) AS max_intSysId, MAX(reqId) AS max_reqId
            FROM dbo.tblRequests WITH (NOLOCK)');
GO
