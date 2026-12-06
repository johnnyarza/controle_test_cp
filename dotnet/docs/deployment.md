# Putting Probeta Control into service

Step by step, in order: what to do on the office server, on the first PC, on the other PCs, during the trial phase
and on switch day. Background and reasons: [porting-status.md](porting-status.md) (phases 7 and 8),
[decisions.md](decisions.md).

In the commands below, `SERVIDOR` is the office server's name on the lab network and `192.168.1.%` its network;
replace them with the real ones.

## What you need

| What | Where it comes from |
|---|---|
| `ProbetaControl-Setup-<version>.exe` | On the development PC: `powershell -ExecutionPolicy Bypass -File dotnet\installer\build-installer.ps1` → `dotnet\installer\output\` |
| `create-production-accounts.sql` | `dotnet\database\setup\` in this repository |
| The LegacyImport folder | On the development PC: `dotnet build dotnet\tools\LegacyImport -c Release` → copy the whole folder `dotnet\tools\LegacyImport\bin\Release\net48` (it runs on any PC with .NET 4.8, no SDK needed) |
| MySQL root password of the office server | You |
| The backup folder | `dotnet\database\backup\` in this repository (`create-backup-account.sql`, `install-backup-task.ps1`, `backup-probeta.ps1`) |
| Three new passwords | Choose them: one for `specimen_app` (the program), one for `specimen_admin` (structure updates and imports), one for `specimen_backup` (the automatic backup) |

Carry them on a USB stick. Don't save the passwords in the repository (it is public).

## 1. Office server (once)

1. **MySQL version.** The new program needs MySQL 8.0.20 or later. In the MySQL client: `SELECT VERSION();`.
2. **Network access.** If the old program already works from the other PCs, nothing to do. Otherwise: `my.ini` must
   not have `bind-address = 127.0.0.1`, and the Windows firewall must let the lab network reach the port (3306),
   e.g. in PowerShell as administrator:
   `New-NetFirewallRule -DisplayName "MySQL (laboratorio)" -Direction Inbound -Protocol TCP -LocalPort 3306 -RemoteAddress 192.168.1.0/24 -Action Allow`
3. **Database and accounts.** Make a copy of `create-production-accounts.sql`, put the two passwords in place of
   `CHANGE_ME_APP` and `CHANGE_ME_ADMIN`, and the lab network in place of every `192.168.1.%`. Run it as root:
   `"C:\Program Files\MySQL\MySQL Server 8.x\bin\mysql.exe" -u root -p --port=3306 < create-production-accounts.sql`
   Then delete the copy (it holds the passwords).
4. **Backups**: set up once the first PC has created the tables (step 2.6).

## 2. First PC (once)

1. Run the setup as administrator (accept the "Windows protected your PC" warning: "Más información" →
   "Ejecutar de todas formas"). If the PC lacks .NET 4.8, the setup installs it first and may ask to restart.
2. Start Probeta Control. The **Conexión** screen opens: Servidor `SERVIDOR`, Puerto `3306`, Base de datos
   `probeta_control`, Usuario de MySQL `specimen_app`, its password. **Probar conexión** says the database needs
   updating: that's expected. **Guardar**.
3. **La base de datos necesita actualizarse** → **Actualizar base de datos**: Usuario administrador de MySQL
   `specimen_admin` and its password (not saved). This creates the tables and the user `admin`.
4. **Iniciar sesión** as `admin` / `admin`; the program asks for a new password at once. Keep it safe.
5. **Configuración** (shared by every PC, done once):
   - *Datos del informe*: Nombre del laboratorio, Pie de página, Nota, Tamaño de papel.
   - *Logo y sello*: the images for the reports.
   - *Etiquetas*: Nombre del servidor (`SERVIDOR`, not its IP), the label sheet; print a **Hoja de prueba** and check
     it against a label sheet.
   - *Usuarios*: **Nuevo usuario** for each person (Rol: Operador or Administrador). They choose their password the first
     time they sign in.
6. **Automatic backup, back on the server** (it needs the tables step 3 created). From the repository's
   `dotnet\database\backup\` folder:
   1. Make a copy of `create-backup-account.sql`, put a third password in place of `CHANGE_ME_BACKUP`, run it as root
      (`mysql.exe -u root -p --port=3306 < create-backup-account.sql`), delete the copy. The account
      `specimen_backup` only works on the server itself, can read but not change data, and can only add rows to
      the backup history.
   2. PowerShell **as administrator**, in that folder:
      `powershell -ExecutionPolicy Bypass -File install-backup-task.ps1 -CopyTo E:\CopiaProbeta`
      It asks for the `specimen_backup` password, creates the scheduled task *Probeta Control - copia de seguridad*
      (Monday to Friday at 17:30; if the server was off then, as soon as it is on) and makes a first backup at once.
      Options: `-BackupFolder` (default `D:\Backups\ProbetaControl`, or `C:\…` without a D: drive), `-CopyTo` (a second
      disk or a synced cloud folder; better than nothing: a copy on the same disk doesn't survive a disk failure),
      `-Time 17:30`, `-Port 3306`. Running it again changes them.
   3. What it does every working day: backs up `probeta_control` and `cp_db` (while it exists) to
      `<database>-<date>_<time>.sql.zip`, copies them to `-CopyTo`, keeps the last 30 and the first of each month for a
      year, and once a month loads the backup into a scratch database and compares it with the real one. Each run is
      written to the history the program shows (Configuración → **Copias de seguridad**, administrators), to
      `backup.log` in the backup folder and, on errors, to the Windows event log (source *ProbetaControl Backup*).
      Administrators are warned at login when the last run failed, or no backup was made for 2 working days. Besides,
      an administrator can save a copy anywhere at any time (a USB stick, to keep one outside the server): Configuración
      → Copias de seguridad → **Copia de seguridad…**.
   4. A backup now (before an import, on switch day): Task Scheduler → *Probeta Control - copia de seguridad* →
      **Ejecutar**, or in PowerShell as administrator `Start-ScheduledTask 'Probeta Control - copia de seguridad'`.
   The script, its settings and the password file live in `C:\ProgramData\ProbetaControl\backup` (administrators only).
7. **Import the old data** (step 4, first import), before anybody types data into the new program.

## 3. Other PCs

Run the setup as administrator, start the program, fill in the same **Conexión** screen as on the first PC
(`specimen_app`), **Guardar**, sign in. Nothing else: settings, logo and users come from the database.

## 4. Importing the old data (`cp_db`)

On the office server, in the copied LegacyImport folder. Nobody may use the **new** program while it runs (the old
one can keep working). Take a backup first (step 2.6, "A backup now").

**Double-click `LegacyImport.exe`**: a window opens. Fill in the root password (to read `cp_db`, read only) and the
`specimen_admin` password (servers, ports and names are filled in for a server running both databases), pick what to
do, then **Comprobar** (does everything and shows the report, saves nothing) or the main button:

| When | Pick | Main button |
|---|---|---|
| First import (empty database, after step 2) | Primera importación | Importar |
| Trial phase: refresh with the latest old data | Reemplazar los datos de la fase de prueba | Reemplazar… (asks to type `probeta_control`) |
| Switch day: last import, for good | Importación final | Importación final… (asks to type `probeta_control`) |

"Comprobar" with "Reemplazar" picked shows what a refresh would remove. Each run saves its report next to the tool
(`import-report-<date>-<time>.txt`, also shown in the window; **Abrir informe** opens it): what was imported, what was
left out and why. Read it.

The same from a command window, for scripts: `LegacyImport.exe --check`, `LegacyImport.exe` (first import),
`--check --replace`, `--replace`, `--replace --final`; it asks for the passwords and writes `import-report.txt`.
Defaults are `localhost:3306`, `cp_db` as `root` and `probeta_control` as `specimen_admin`; other values with
`--source-host`, `--source-user`, `--target-host`, etc. (any unknown option, e.g. `LegacyImport.exe --help`, prints the
list).

## 5. Trial phase

The old program stays the official record: official reports and labels come from it. The new one is for practice;
what is typed in it (and its numbers, labels and photos) is thrown away at each refresh. Users, report texts, logo,
stamp and label settings are kept, so no PC needs reconfiguring. Refresh whenever wanted with "Reemplazar" (step 4).
Fix mistakes in the old data (material types, empty dosificaciones) in the old program, so each import brings them in
right.

## 6. Switch day

1. Everyone closes the old program and the new one.
2. A backup now (step 2.6): it saves `cp_db` and `probeta_control`.
3. LegacyImport: "Importación final" (or `LegacyImport.exe --replace --final`); read the report.
4. Open the new program, check a few recent ensayos against the old one; fix by hand what the report lists
   (e.g. materials typed "Otro", dosificaciones without materials).
5. From now on only the new program is used. The tool refuses any further import into `probeta_control`. Remove the
   old program's shortcuts on the PCs; keep `cp_db` on the server (don't drop it) as the historical copy.

## Restoring a backup

Only when data was really lost or damaged; on the server, as root. `mysql.exe` is in
`C:\Program Files\MySQL\MySQL Server 8.x\bin`.

1. Everyone closes the program. Make a backup of the current state anyway ("A backup now", step 2.6): it may still
   hold data typed since the backup you are going to restore.
2. Pick the file in the backup folder (`probeta_control-<date>_<time>.sql.zip`; the history in Configuración →
   Copias de seguridad lists them), or a copy an administrator made with **Copia de seguridad…** in that section
   (same kind of file, wherever it was saved), and unzip it. Both load the same way. A copy from the program only
   loads into an empty database: it stops at once, changing nothing, if the database already has tables.
3. To look before replacing anything, load it into a scratch database and compare:
   `mysql.exe -u root -p -e "CREATE DATABASE probeta_revision CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci"`, then
   `mysql.exe -u root -p probeta_revision < probeta_control-<date>_<time>.sql`. Drop it afterwards
   (`DROP DATABASE probeta_revision`).
4. Replace: `mysql.exe -u root -p -e "DROP DATABASE probeta_control; CREATE DATABASE probeta_control CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci"`,
   then `mysql.exe -u root -p probeta_control < probeta_control-<date>_<time>.sql`. The accounts and their rights stay
   (MySQL keeps them when a database is dropped). Automatic backups: `specimen_admin` must exist, it owns the stored
   procedure; a copy from the program creates it with root as owner.
5. Start the program. If the backup is from an older version, it asks for **Actualizar base de datos** (step 2.3).
   Everything typed after the backup's date must be typed again.

`cp_db` backups restore the same way into `cp_db` (with the old program closed).

## Updating the program later

On the development PC raise `<Version>` in `src/ProbetaControl/ProbetaControl.csproj`, build the setup, run it on each
PC (it replaces the old version and keeps the connection). If the new version needs a database change, the first PC
to start it shows **La base de datos necesita actualizarse** (`specimen_admin`, as in step 2.3); PCs still on the old
version are told to update.
