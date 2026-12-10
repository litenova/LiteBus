CREATE TABLE IF NOT EXISTS {{QualifiedTableName}}
(
    message_id        TEXT    PRIMARY KEY,
    contract_name     TEXT    NOT NULL,
    contract_version  INTEGER NOT NULL,
    payload           TEXT    NOT NULL,
    topic             TEXT    NULL,
    handler           TEXT    NULL,
    created_at        BIGINT  NOT NULL,
    visible_after     BIGINT  NULL,
    status            INTEGER NOT NULL,
    attempt_count     INTEGER NOT NULL,
    lease_owner       TEXT    NULL,
    lease_expires_at  BIGINT  NULL,
    last_error        TEXT    NULL,
    correlation_id    TEXT    NULL,
    causation_id      TEXT    NULL,
    tenant_id         TEXT    NULL,
    idempotency_key   TEXT    NULL,
    trace_context     TEXT    NULL,
    published_at      BIGINT  NULL,
    last_attempted_at BIGINT  NULL,
    first_failed_at   BIGINT  NULL,
    dead_lettered_at  BIGINT  NULL,
    last_lease_owner  TEXT    NULL,
    error_type        TEXT    NULL,
    lease_generation  BIGINT  NOT NULL DEFAULT 0
);

CREATE UNIQUE INDEX IF NOT EXISTS {{IdempotencyIndexName}}
    ON {{QualifiedTableName}} (tenant_id, idempotency_key)
    WHERE idempotency_key IS NOT NULL;

CREATE INDEX IF NOT EXISTS {{LeaseIndexName}}
    ON {{QualifiedTableName}} (status, visible_after, lease_expires_at, created_at);

CREATE INDEX IF NOT EXISTS {{TopicIndexName}}
    ON {{QualifiedTableName}} (topic)
    WHERE topic IS NOT NULL;
