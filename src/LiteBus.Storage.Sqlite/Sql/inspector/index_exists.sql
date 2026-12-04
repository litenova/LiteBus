SELECT EXISTS (
    SELECT 1
    FROM sqlite_master
    WHERE type = 'index'
      AND tbl_name = @tableName
      AND name = @indexName
);
