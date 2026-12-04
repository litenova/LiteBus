CREATE TABLE IF NOT EXISTS {{QualifiedRecordsTableName}}
(
    staged_order INTEGER PRIMARY KEY AUTOINCREMENT,
    document_key TEXT NOT NULL UNIQUE,
    segment TEXT NOT NULL,
    sequence INTEGER NOT NULL DEFAULT 0,
    previous_hash TEXT NULL,
    hash TEXT NULL,
    hash_scheme TEXT NULL,
    tenant_id TEXT NULL,
    document TEXT NOT NULL,
    staged_at INTEGER NOT NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS {{RecordsSequenceIndexName}}
    ON {{QualifiedRecordsTableName}} (segment, sequence)
    WHERE sequence > 0;

CREATE TABLE IF NOT EXISTS {{QualifiedHeadsTableName}}
(
    segment TEXT NOT NULL PRIMARY KEY,
    tenant_id TEXT NULL,
    attributes TEXT NOT NULL DEFAULT '{}',
    opened_at INTEGER NOT NULL,
    last_sequence INTEGER NOT NULL DEFAULT 0,
    last_hash TEXT NULL,
    document_count INTEGER NOT NULL DEFAULT 0,
    last_checkpoint_sequence INTEGER NULL,
    last_checkpoint_at INTEGER NULL,
    expired INTEGER NOT NULL DEFAULT 0,
    version INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS {{QualifiedCheckpointsTableName}}
(
    id TEXT NOT NULL PRIMARY KEY,
    segment TEXT NOT NULL,
    sequence INTEGER NOT NULL,
    document_count INTEGER NOT NULL,
    hash TEXT NOT NULL,
    hash_scheme TEXT NOT NULL,
    kind INTEGER NOT NULL,
    created_at INTEGER NOT NULL,
    signature_scheme TEXT NULL,
    signature_value TEXT NULL,
    label TEXT NULL,
    publish_state INTEGER NOT NULL DEFAULT 0,
    publish_attempts INTEGER NOT NULL DEFAULT 0,
    last_publish_error TEXT NULL,
    signatures TEXT NOT NULL DEFAULT '[]'
);
