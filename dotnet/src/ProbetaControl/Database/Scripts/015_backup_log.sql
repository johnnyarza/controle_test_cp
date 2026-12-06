-- 015: backup history. The server's nightly backup script (database/backup/backup-probeta.ps1) adds one row per
-- backup and per monthly restore check; "Copia de seguridad…" in the program adds one per export. The program shows
-- the history in Configuración and warns administrators when the last run failed or none succeeded lately.
-- Rows are only ever added: the backup account gets INSERT on this table and nothing else that writes.

CREATE TABLE BackupLog (
    Id          INT           NOT NULL AUTO_INCREMENT,
    RanAt       DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
    Kind        VARCHAR(20)   NOT NULL COMMENT 'backup | restore-check | export',
    Status      VARCHAR(10)   NOT NULL COMMENT 'ok | warning | failed',
    MachineName VARCHAR(64)   NOT NULL,
    Details     VARCHAR(1000) NULL COMMENT 'Files, sizes, counts or the error, in Spanish',
    SizeBytes   BIGINT        NULL,
    PRIMARY KEY (Id),
    KEY IX_BackupLog_RanAt (RanAt),
    CONSTRAINT CK_BackupLog_Kind CHECK (Kind IN ('backup', 'restore-check', 'export')),
    CONSTRAINT CK_BackupLog_Status CHECK (Status IN ('ok', 'warning', 'failed'))
) ENGINE = InnoDB DEFAULT CHARSET = utf8mb4 COLLATE = utf8mb4_0900_ai_ci;

INSERT INTO SchemaVersion (Version) VALUES (15);
