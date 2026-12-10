CREATE TABLE IF NOT EXISTS {{QualifiedTableName}}
(
    message_id        TEXT    PRIMARY KEY,
    contract_name     TEXT    NOT NULL,
    contract_version  INTEGER NOT NULL,
    payload           TEXT    NOT NULL,
    created_at        INTEGER NOT NULL,
    visible_after     INTEGER NULL,
    attempt_count     INTEGER NOT NULL,
    status            INTEGER NOT NULL,
    idempotency_key   TEXT    NULL,
    lease_owner       TEXT    NULL,
    lease_expires_at  INTEGER NULL,
    last_error        TEXT    NULL,
    correlation_id    TEXT    NULL,
    causation_id      TEXT    NULL,
    tenant_id         TEXT    NULL,
    trace_context     TEXT    NULL,
    completed_at      INTEGER NULL,
    last_attempted_at INTEGER NULL,
    first_failed_at   INTEGER NULL,
    dead_lettered_at  INTEGER NULL,
    last_lease_owner  TEXT    NULL,
    error_type        TEXT    NULL,
    lease_generation  INTEGER NOT NULL DEFAULT 0
);

CREATE UNIQUE INDEX IF NOT EXISTS {{IdempotencyIndexName}}
    ON {{QualifiedTableName}} (tenant_id, idempotency_key)
    WHERE idempotency_key IS NOT NULL;

CREATE INDEX IF NOT EXISTS {{LeaseIndexName}}
    ON {{QualifiedTableName}} (status, visible_after, lease_expires_at, created_at);
