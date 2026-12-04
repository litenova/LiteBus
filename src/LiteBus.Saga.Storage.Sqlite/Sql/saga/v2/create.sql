CREATE TABLE IF NOT EXISTS {{QualifiedTableName}}
(
    correlation_id          TEXT    NOT NULL,
    saga_type               TEXT    NOT NULL,
    tenant_id               TEXT    NOT NULL DEFAULT '',
    state_json              TEXT    NOT NULL,
    optimistic_lock_version INTEGER NOT NULL,
    status                  INTEGER NOT NULL DEFAULT 0,
    status_reason           TEXT    NULL,
    last_applied_message_id TEXT    NULL,
    created_at              INTEGER NOT NULL,
    updated_at              INTEGER NOT NULL,
    PRIMARY KEY (correlation_id, saga_type, tenant_id)
);
