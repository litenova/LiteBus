CREATE SCHEMA IF NOT EXISTS {{QuotedSchemaName}};

CREATE TABLE IF NOT EXISTS {{QualifiedTableName}}
(
    correlation_id          text        NOT NULL,
    saga_type               text        NOT NULL,
    tenant_id               text        NOT NULL DEFAULT '',
    state_json              jsonb       NOT NULL,
    optimistic_lock_version integer     NOT NULL,
    status                  integer     NOT NULL DEFAULT 0,
    status_reason           text        NULL,
    last_applied_message_id uuid        NULL,
    created_at              timestamptz NOT NULL,
    updated_at              timestamptz NOT NULL,
    PRIMARY KEY
(
    correlation_id,
    saga_type,
    tenant_id
)
    );
