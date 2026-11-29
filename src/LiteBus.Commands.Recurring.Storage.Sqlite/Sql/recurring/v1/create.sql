CREATE TABLE IF NOT EXISTS {{QualifiedTableName}}
(
    lease_name  TEXT   NOT NULL,
    holder      TEXT   NOT NULL,
    acquired_at BIGINT NOT NULL,
    expires_at  BIGINT NOT NULL,
    renewed_at  BIGINT NOT NULL,
    PRIMARY KEY (lease_name)
);
