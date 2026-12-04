ALTER TABLE {{QualifiedTableName}} ADD COLUMN status INTEGER NOT NULL DEFAULT 0;
ALTER TABLE {{QualifiedTableName}} ADD COLUMN status_reason TEXT NULL;
-- Backfill the lifecycle state from the version 1 completion flag (3 is SagaStatus.Completed),
-- so completion survives as status before the old column is dropped.
UPDATE {{QualifiedTableName}} SET status = 3 WHERE is_completed <> 0;
DROP INDEX IF EXISTS {{CompletedIndexName}};
ALTER TABLE {{QualifiedTableName}} DROP COLUMN is_completed;
