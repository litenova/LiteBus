CREATE TABLE IF NOT EXISTS {{QualifiedTableName}}
(
    idempotency_key TEXT    NOT NULL,
    payload         TEXT    NULL,
    fingerprint     TEXT    NULL,
    is_completed    INTEGER NOT NULL DEFAULT 0,
    claimed_at      BIGINT  NOT NULL,
    completed_at    BIGINT  NULL,
    claim_token     TEXT    NULL,
    PRIMARY KEY (idempotency_key)
);
