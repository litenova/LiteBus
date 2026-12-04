CREATE INDEX IF NOT EXISTS {{StatusIndexName}}
    ON {{QualifiedTableName}} (saga_type, status);
