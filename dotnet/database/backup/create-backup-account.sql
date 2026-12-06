-- =====================================================================
-- MySQL account for the automatic backup on the office server (database/backup/install-backup-task.ps1).
-- Run ONCE as root, AFTER the first "Actualizar base de datos" (the BackupLog table must exist):
--
--   "C:\Program Files\MySQL\MySQL Server 8.x\bin\mysql.exe" -u root -p --port=3306 < create-backup-account.sql
--
-- Before running it, in a copy of this file (never commit real passwords; this repository is public), replace
-- CHANGE_ME_BACKUP with a strong password. install-backup-task.ps1 asks for it once and keeps it in a file only
-- administrators can read.
-- =====================================================================

-- Only on the server itself: the backup runs there.
CREATE USER IF NOT EXISTS 'specimen_backup'@'localhost' IDENTIFIED BY 'CHANGE_ME_BACKUP';

-- Read everything for mysqldump (consistent snapshot, no locks), including the stored procedure (SHOW_ROUTINE,
-- MySQL 8.0.20+). It can't change any data.
GRANT SELECT, SHOW VIEW, TRIGGER, LOCK TABLES ON probeta_control.* TO 'specimen_backup'@'localhost';
GRANT SHOW_ROUTINE ON *.* TO 'specimen_backup'@'localhost';

-- Writes its result where the program shows it: rows can only be added to this one table.
GRANT INSERT ON probeta_control.BackupLog TO 'specimen_backup'@'localhost';

-- Monthly restore check: loads the backup into this scratch database, compares it, then drops it.
GRANT ALL PRIVILEGES ON `probeta\_restore\_check`.* TO 'specimen_backup'@'localhost';

-- Trial phase: the old program's database is backed up too. Leave it while cp_db exists (it does no harm after).
GRANT SELECT, SHOW VIEW, TRIGGER, LOCK TABLES ON cp_db.* TO 'specimen_backup'@'localhost';
