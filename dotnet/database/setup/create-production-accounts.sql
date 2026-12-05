-- =====================================================================
-- Production database and MySQL accounts for Probeta Control (office server).
-- Run ONCE as root on the office MySQL server (8.0.20 or later), before installing the program on the PCs:
--
--   "C:\Program Files\MySQL\MySQL Server 8.x\bin\mysql.exe" -u root -p --port=3306 < create-production-accounts.sql
--
-- Before running it, in a copy of this file (never commit real passwords; this repository is public):
--   1. Replace CHANGE_ME_APP and CHANGE_ME_ADMIN with two different strong passwords. Keep them somewhere safe:
--      CHANGE_ME_APP is typed once on each PC (Conexión screen); CHANGE_ME_ADMIN only for "Actualizar base de
--      datos" and for LegacyImport, and is never saved by the program.
--   2. Replace every 192.168.1.% with the lab network's addresses (e.g. 192.168.0.% or 10.0.0.%): the PCs that
--      run the program connect from there.
-- The server must accept network connections (bind-address in my.ini) and its firewall must allow the port.
-- =====================================================================

CREATE DATABASE IF NOT EXISTS probeta_control
    CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;

-- The program on every PC: read, insert, update. No DELETE, no DDL (the program refuses an account that has them).
-- EXECUTE runs the stored procedures, the only way to delete anything (DeleteSpecimenPhoto, script 014).
CREATE USER IF NOT EXISTS 'specimen_app'@'192.168.1.%' IDENTIFIED BY 'CHANGE_ME_APP';
GRANT SELECT, INSERT, UPDATE, EXECUTE ON probeta_control.* TO 'specimen_app'@'192.168.1.%';
-- The same account when the program also runs on the server itself.
CREATE USER IF NOT EXISTS 'specimen_app'@'localhost' IDENTIFIED BY 'CHANGE_ME_APP';
GRANT SELECT, INSERT, UPDATE, EXECUTE ON probeta_control.* TO 'specimen_app'@'localhost';

-- Schema owner: "Actualizar base de datos" (from a PC) creates and updates the tables, and LegacyImport (on the
-- server) imports cp_db. Its stored procedures run as this account, so never drop it.
CREATE USER IF NOT EXISTS 'specimen_admin'@'localhost' IDENTIFIED BY 'CHANGE_ME_ADMIN';
GRANT ALL PRIVILEGES ON probeta_control.* TO 'specimen_admin'@'localhost';
CREATE USER IF NOT EXISTS 'specimen_admin'@'192.168.1.%' IDENTIFIED BY 'CHANGE_ME_ADMIN';
GRANT ALL PRIVILEGES ON probeta_control.* TO 'specimen_admin'@'192.168.1.%';

-- Then, on the first PC: install the program, enter the connection (server name, port, probeta_control,
-- specimen_app), "Actualizar base de datos" with specimen_admin, and sign in as admin / admin (a new password is
-- asked at once). For a trial next to the old program, import cp_db with LegacyImport (docs/porting-status.md, phase 7).
