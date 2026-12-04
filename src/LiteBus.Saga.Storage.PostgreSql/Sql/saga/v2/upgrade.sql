ALTER TABLE {{QualifiedTableName}} ADD COLUMN IF NOT EXISTS status integer NOT NULL DEFAULT 0;
ALTER TABLE {{QualifiedTableName}} ADD COLUMN IF NOT EXISTS status_reason text NULL;
-- Backfill the lifecycle state from the version 1 completion flag (3 is SagaStatus.Completed),
-- so completion survives as status before the old column is dropped.
UPDATE {{QualifiedTableName}} SET status = 3 WHERE is_completed = true;
DROP INDEX IF EXISTS {{CompletedIndexName}};
ALTER TABLE {{QualifiedTableName}} DROP COLUMN IF EXISTS is_completed;
