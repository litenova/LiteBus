CREATE TABLE IF NOT EXISTS {{QualifiedOccurrenceTableName}}
(
    occurrence_key TEXT   NOT NULL,
    loop_name      TEXT   NOT NULL,
    tenant_id      TEXT   NULL,
    scheduled_at   BIGINT NOT NULL,
    recorded_at    BIGINT NOT NULL,
    PRIMARY KEY (occurrence_key)
);
