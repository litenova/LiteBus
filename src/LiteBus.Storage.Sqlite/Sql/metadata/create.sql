CREATE TABLE IF NOT EXISTS {{QualifiedMetadataTableName}}
(
    component   TEXT    NOT NULL,
    schema_name TEXT    NOT NULL,
    table_name  TEXT    NOT NULL,
    version     INTEGER NOT NULL,
    applied_at  INTEGER NOT NULL,
    PRIMARY KEY (component, schema_name, table_name)
);
