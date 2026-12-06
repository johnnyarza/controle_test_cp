# Porting status: Probeta Control (Java → C# / WPF)

The legacy Java/JavaFX app (`legacy-java/`) is being rewritten as a WPF app on .NET Framework 4.8
in `dotnet/`, on branch `csharp-port`. The Java code stays untouched until the C# version reaches parity
and is signed off.

See also: [decisions](decisions.md) · [conventions, glossary and pitfalls](conventions.md) ·
[development setup](../README.md) · [help topics](help-notes.md) · [putting it into service](deployment.md).

_Last updated: 2026-12-05 (automatic backup and its history, script 015; "Copia de seguridad…" export; phase 10 started: screen-size sweep; phase 8: installer, connection file in ProgramData, production accounts script; phases 5 and 6 reviewed; LegacyImport --replace / --final)._

## Status

| Phase | Content | State |
|---|---|---|
| 1 | Solution, single-exe packing (Costura), theme (`Themes/`), shell window, async MVVM base | Done |
| 2 | Numbered schema scripts 001–010 (011, material type, added in phase 4; 015, backup history, in phase 10), `SchemaMigrator`, dev accounts, NUnit + throwaway databases | Done |
| 3 | Models, Dapper repositories (paging, audit, RowVersion, archive), services, business rules, login, DPAPI config, startup checks | Done |
| 4 | Screens, in six groups (review after each) | Done |
| 5 | PDF reports (PDFsharp), Excel export (ClosedXML), QR labels (QRCoder), in four groups | Done (reviewed 2026-12-05) |
| 6 | Built-in help (`Help/ayuda.html`), opened by "?" / F1. Topics: [help-notes.md](help-notes.md) | Done (reviewed 2026-12-05; pending help lines applied the same day) |
| 7 | Import of the legacy `cp_db` data | Done (tool tested; refreshable during a trial phase with `--replace`; the last import runs on switch day with `--final`) |
| 8 | Inno Setup 7 installer (with .NET 4.8 offline installer), production MySQL accounts script | Done (installed and uninstalled on the development PC; to review) |
| 9 | Phone page from the label's QR (ASP.NET Core): probeta data + photos, same users; photos also from the desktop probeta edit dialog ([decisions](decisions.md)) | Not in v1. Done: database (script 014) and the desktop photo panel in the probeta dialog |
| 10 | Release check (tests, 100–150 % scaling), retire the Java code | In progress: warnings, screen-size sweep and its fixes done; Java code after switch day |

### Phase 4 groups

1. Done: startup checks, connection settings, database update, login, forced password change, logout.
2. Done: Clientes, Proveedores, Materiales (list pages + edit dialogs).
3. Done: Dosificaciones: list + editor with fck, slump (optional) and a material table (add / remove /
   reorder rows, up to 8, total kg/m³, water/cement ratio from the material types), and the percentage
   calculator (target quantity = origin quantity × % / 100, previewed before applying). Designs used by
   ensayos show a warning and only an administrator can change them; "Duplicar" makes an editable
   copy. The list shows the selected design's materials in a resizable panel below it. Also added in
   this group: material type (Cemento / Agua / Agregado / Aditivo / Otro) and the "in use" rule for
   archiving.
4. Done: Ensayos (start page): newest first, "Para romper" badge (untested specimens due today or
   earlier), search, client filter, "Solo con probetas para romper (N)"; new / edit test header form
   (date field with calendar, client and concrete provider via the client search dialog, "Igual que el
   cliente", design, project, address); "Nuevo cliente" inside the client search. Locked tests open
   read-only for operators.
5. Done: Ensayo detail page (Abrir / double-click; "Nuevo" opens the new ensayo at once; "← Ensayos"
   returns to the list as it was). Layout chosen by the user from mockups: title with lock chip and
   "Editar datos" / "Desbloquear…", header on one line, indicator tiles (probetas, para romper, rotas,
   average strength + % fck), full-width probetas table (red = overdue, yellow = due today/tomorrow,
   Estado and % fck columns). Probeta form in sections (Moldeo + Edad = Rotura, Hoy, average of two
   readings, live density / strength / % fck, pre-filled from the newest probeta); "Registrar rotura"
   quick dialog with "Guardar y siguiente" (also double-click / Ctrl+R on an unbroken probeta).
   Copiar, Archivar, Desbloquear / Bloquear. Filter (reworked 2026-11-20, layout D chosen by the user from four mockups):
   a panel under "Filtrar" (Ctrl+F) with Estado, the ensayo's mold days, a date range on moldeo or rotura (Hoy / Esta
   semana / Próx. 7 días), Edad, Nº or description and archived ones, counts on every choice and "Mostrar N probetas";
   the active filter shows as removable chips. One rule (`SpecimenFilter.Matches`, in memory: a test holds tens of
   probetas) serves the page, the counts and Imprimir / Excel / Etiquetas.
6. Done: layouts chosen by the user from mockups (A for Configuración, D for the warning).
   "Probetas para romper" warning after login (probetas due today, tomorrow, then overdue for at most
   30 days, grouped by ensayo; older overdue ones are one line with "Ver en Ensayos"; "Abrir ensayo";
   "No volver a mostrar hoy en este equipo" kept in `local.ini`). Its list is one flat virtualized list
   (headings + rows), so 2,000 probetas open in about 0.2 s.
   Configuración with a side menu: Administración (Usuarios: new / edit / reset password / archive;
   Logo y sello: PNG or JPG up to 2 MB, checked by its first bytes, stored in the DB), Este equipo
   (Conexión: shows the settings; "Cambiar conexión…" signs out and opens the startup connection form),
   Mi cuenta (Mi contraseña, Acerca de: versions, machine, log folder). Operators see only Este equipo and
   Mi cuenta. The placeholder page is gone. Admin-only rules (archive/restore everywhere, users, images)
   are enforced in the services; an administrator can't change their own role.

### Phase 5 groups

1. Done: report engine, preview window and the ensayo report. One MigraDoc layout is drawn three
   ways (`Services/Reports/ReportRenderer`): screen images for the preview, straight onto a Windows printer
   (print dialog, page range; picks the report's paper, shrinks to fit when the printer lacks it) and a PDF
   file. The preview (`ReportPreviewWindow`) needs no PDF viewer or PDF printer: Imprimir…, Guardar PDF…,
   zoom, "Ancho de página"; pages are drawn when scrolled into view, at most 12 kept in memory.
   Ensayo report (landscape, "Imprimir" / Ctrl+P on the ensayo page): header with logo, title, lab name,
   ensayo Nº, date, printed date, "Hoja X de Y"; test data with design fck, slump ± legacy tolerance and a/c;
   the mix (materials, providers, kg/m³, total); the probetas table (heading repeated on each page, "—" for
   unbroken); summary by age (count, minimum, average, % fck) beside the strength-vs-age chart; note and
   stamp at the end; lab address in the footer. It prints what the page's filter shows, never archived
   probetas. "Incluir en el informe" (2026-12-05, layout A on canvas https://claude.ai/artifact/9Qytr5CmUzMartaEGQvZNA):
   a row of checkboxes under the preview toolbar ("Dosificación por m³", "Resumen por edad", "Gráfico"; `ReportOption`,
   `TestReportSections`) lays the report out again when one changes; without the mix the test data takes two
   columns, the chart alone is headed "Resistencia por edad", fck / slump / a/c always stay. The choice is kept
   per Windows user in local.ini (`TestReportHidden`, the parts left out). Excel still exports everything.
   Configuración → "Datos del informe" (administrators): lab name, footer, note, paper A4 / Carta,
   stored in `AppSettings` (script 012, starting with the legacy text).
2. Done: report by client and the list reports. Every list page has a print button
   (`ListPageViewModel.SupportsPrint` / `Print`, Ctrl+P). Clientes, Proveedores, Materiales and Dosificaciones:
   "Imprimir" → "Listado de …" (portrait, `ListReports`) with everything the search and "Mostrar archivados"
   find, read again page by page, not only the rows on screen. Ensayos: "Informe por cliente…" → the client of
   the filter, or one chosen in "Buscar cliente" → dates of the ensayos to print (`ClientReportOptionsViewModel`,
   both optional and inclusive) → `ClientReport` (landscape): client data and period, then the active
   probetas of the client's active ensayos, oldest ensayo first, under a line per ensayo (Nº, date, project,
   fck) with the ensayo report's columns, then note and stamp. Both stop at `ReportService.MaxRows` (3,000
   rows, about 100 pages) and say so. The Dosificaciones list is a block per design (title line with fck, slump and a/c, then its
   materials table and total; layout A chosen by the user from two mockups), never split between pages.
3. Done: Excel export of an ensayo (what the legacy app exported). "Excel" (Ctrl+E) on the
   ensayo page asks where to save (same suggested name as the PDF) and writes an .xlsx with what the page's
   filter shows, never archived probetas (`TestExcelExport`, same data as the ensayo report). Since 2026-11-18
   one sheet "Ensayo" laid out like the report (asked by the user): logo, title, lab name, Nº and dates; the
   test's data beside the mix; the probetas as an Excel table "Probetas" (filter arrows, headings shown in place
   of the column letters when scrolling) with real numbers and dates (dd/mm/yyyy), plus "% fck"; probetas not
   broken yet leave load, strength and % fck empty (the legacy file had 0); summary by age with the chart as a
   picture (ClosedXML can't write Excel charts); note and stamp. Prints landscape on the report's paper, one
   page wide, table heading repeated, footer and "Hoja X de Y". A file that can't be written (open in Excel) is
   explained in a warning; "Archivo guardado" is a plain information dialog (`IDialogService.Inform`).
4. Done: QR labels, one per probeta; layout B chosen by the user from three mockups (QR on
   the left; big "Nº 345", a rule, "Ensayo 12", "Rotura 12/11/2026 · 7 d", the client cut to one line).
   "Etiquetas" (Ctrl+L) on the ensayo page labels the probetas the page shows (never archived ones; "Solo
   probetas sin romper" ticked by default); right-click "Imprimir etiqueta…" labels one probeta, broken or not.
   The dialog (`LabelOptionsViewModel`) draws the first sheet: click a label to start there on a used sheet.
   `SpecimenLabels` lays out one MigraDoc table per sheet with the labels' exact row and column sizes (gaps are
   empty rows / columns, no borders, so nothing drifts); fonts are fitted to the longest number and date line.
   Configuración → Etiquetas (administrators): server name and the sheet (six A4 presets or custom), with
   "Hoja de prueba" (label outlines as page-positioned frames, for plain paper) to check the measurements
   before saving. Script 013 adds `Specimens.PublicCode` (filled for existing probetas) and the two settings.

### Phase 6: built-in help

Done (reviewed 2026-12-05). Layout A chosen by the user: the program's own help window (contents on the left with a
search box, the topic on the right), not the PC's browser. `Help/ayuda.html` (Spanish, inside the exe) has 20
topics from help-notes.md plus the startup screens, keyboard shortcuts and common problems. "?" and F1 open it
at the topic of the screen: the page on screen (Configuración: its section), any dialog (a message box falls back
to the screen behind it), the report preview and every startup step (`ViewModels/HelpTopics.cs`).
`Views/Help/HelpViewer` shows it in the Windows web control (IE11, on every Windows, offline) on a UI thread of
its own, so it stays usable while a dialog is open; one window, moved to the new topic on each F1; zoomed to the
screen's scaling (also when moved to another screen). The search ignores accents and case, shows only the topics
with every word typed and marks them. Tests check the ids and links, that every screen has a topic, and run the
page's script in the real web control (IE11 mode, topics, search, layout).


### Phase 7: legacy data import (tool built and tested with the office dump of 28/02/2026)

Decided with the user on 2026-11-15:

- A tool (`dotnet/tools/LegacyImport`, like DemoSeed; a window when double-clicked, added 2026-12-05) reads a copy of `cp_db` and writes through the
  program's services (audit rows, `PublicCode` for every probeta). It refuses a database that already has data
  (unless `--replace`, below) and writes a report of what it imported and what it couldn't, with reasons.
- The source is a dump of the office server's `cp_db`, provided by the user. It holds real client data and the repo
  is public: it stays outside the repository and is loaded into a local scratch database, never the office server.
- Keep the legacy ensayo and probeta numbers, so printed reports and labels still match.
- Probetas the legacy app stored with load 0 ("not broken") are imported as not broken (`RuptureLoadTon` NULL),
  old ones included: they show as overdue until someone deals with them (option B; archiving them was declined).
- Users are not imported: the new database starts with `admin` only.
- Source: root is fine (the tool opens `cp_db` in a read-only session, so MySQL refuses any write); target:
  `specimen_admin` (needed for `ALTER TABLE … AUTO_INCREMENT`). Passwords are asked for, never saved.
- The next number of every table is set from `cp_db`'s own counter (`information_schema.TABLES.AUTO_INCREMENT`), so
  numbers of deleted legacy rows are never handed out again. The data is one transaction, checked before the
  commit; the counters are set right after it (ALTER commits by itself), then checked.
- `cp_db` is read in one consistent snapshot (`START TRANSACTION WITH CONSISTENT SNAPSHOT, READ ONLY`), so the old
  program can keep working during the trial phase.
- More gaps found in the schema and handled the same way (all listed in the report): ensayo without provider → the
  client; without date → first mold date of its probetas (left out if none); probeta with neither rupture date nor
  age → left out; dosificación without fck → 0; repeated or missing material in a slot → row dropped.

**Trial phase (decided 2026-12-05, option 1):** the new program runs in the office on the database it will use in
production while the old one stays the official record (official reports and labels come from the old program;
what is typed in the new one is practice, and its numbers, labels and photos are thrown away at the next refresh).
`--replace` deletes the new database's clients, providers, materials, dosificaciones, ensayos, probetas, photos and
their audit rows in the import's own transaction and imports `cp_db` again; users, report texts, logo, stamp and
label settings stay, so no PC needs reconfiguring. Next numbers come back down to the legacy ones. On switch day
everyone closes the old program and the last replace runs with `--final`: it stores `LegacyImportFinal` (date) in
`AppSettings`, and from then on the tool refuses to import into or replace that database. Corrections (material
types, empty dosificaciones) are best made in the old program, so each import brings them in already right.

How to run (on the office server; to test, point `--source-db` at a local copy of the dump). `--replace` and
`--final` ask to type the database name; nobody may use the new program meanwhile; take a `mysqldump` first:

```
dotnet run --project dotnet/tools/LegacyImport -- --check --source-db cp_db               (report only, nothing saved)
dotnet run --project dotnet/tools/LegacyImport -- --source-db cp_db                       (first import, empty database)
dotnet run --project dotnet/tools/LegacyImport -- --check --replace --source-db cp_db     (what a refresh would remove)
dotnet run --project dotnet/tools/LegacyImport -- --replace --source-db cp_db             (refresh during the trial)
dotnet run --project dotnet/tools/LegacyImport -- --replace --final --source-db cp_db     (switch day)
```

Options: `--check`, `--replace`, `--final`, `--source-host/-port/-db/-user`, `--target-host/-port/-db/-user`,
`--report file` (default `import-report.txt`).
Tests: `tests/ProbetaControl.Tests/Import` build a small legacy database with the awkward rows and import it end to end.

The office server's MySQL accounts are created with `database/setup/create-production-accounts.sql` (phase 8).

Test run with the office dump of 28/02/2026 (2026-11-15): everything imports (139 clients, 28 providers, 46 materials,
90 dosificaciones, 396 ensayos, 2,190 probetas), next numbers 402 (ensayos) and 2297 (probetas), in about 8 s. Left
for the switch day: 2 materials typed "Otro" (Paver, "0") and 14 dosificaciones without materials (all at 0 kg/m³ in
the legacy data) to fix by hand afterwards. The real import runs on the office server with the latest data.

### Phase 8: installer and production setup

Decided with the user on 2026-12-05: the connection file moves to ProgramData; Inno Setup 7; the .NET Framework 4.8
offline installer goes inside the setup (some lab PCs are old, maybe without it, maybe without internet).

- **Build:** `powershell -ExecutionPolicy Bypass -File dotnet\installer\build-installer.ps1` compiles Release, runs
  `--selftest`, downloads `ndp48-x86-x64-allos-enu.exe` once to `installer/redist` (git-ignored, Microsoft
  signature checked) and compiles `installer/ProbetaControl.iss` with ISCC (Inno Setup 7: `winget install
  JRSoftware.InnoSetup.7`). Result: `installer/output/ProbetaControl-Setup-<version>.exe` (git-ignored, about 125 MB
  with .NET inside). The version comes from `<Version>` in `ProbetaControl.csproj` (1.0.0): raise it before a release.
- **What the setup does:** needs an administrator; installs `ProbetaControl.exe` in `C:\Program Files\Probeta Control`
  (64-bit folder on 64-bit Windows), Start-menu shortcut, optional desktop shortcut, Spanish wizard. If .NET 4.8 is
  missing it runs Microsoft's installer first (restart offered at the end when .NET asks for one). It creates
  `C:\ProgramData\ProbetaControl`, writable by the PC's users. Running a newer setup updates in place (same AppId,
  a running copy is closed first); uninstalling leaves the ProgramData folder, so a reinstall keeps the connection.
- **Connection file:** `ProbetaControl.config` next to the exe still wins if it exists (development, demo-app,
  a copy run from a USB stick); otherwise `C:\ProgramData\ProbetaControl\ProbetaControl.config` (`ConfigStore`).
- **Production accounts:** `database/setup/create-production-accounts.sql` (root, once, on a copy with the real
  passwords and the lab's subnet): database `probeta_control`, `specimen_app` and `specimen_admin` from the lab
  network and from the server itself. Then on the first PC: connection, "Actualizar base de datos" with
  `specimen_admin`, sign in as admin / admin.
- **Tested 2026-12-05 on the development PC** (Windows 10, .NET 4.8.1): silent install, exe 1.0.0.0, shortcuts,
  uninstall entry, ProgramData permissions; the program, started without administrator rights, saved its
  connection in ProgramData and reached the login; reinstall kept the connection; uninstall removed the program and
  kept ProgramData. **Not tested:** the .NET 4.8 install on a PC without it (no such PC or VM here); try the setup
  on one of the lab's oldest PCs before the switch.

### Phase 10: release check

Started 2026-12-05.

- **Build:** Release build of the whole solution with no warnings (two unused fields removed from `TestEditorViewModel`).
- **Screen sizes (100–150 %)**, checked by window size on the demo database (see [conventions](conventions.md),
  "Checking screens"): every page at 910 × 472 (1366 × 768 at 150 %) and 1280 × 680 (1920 × 1080 at 150 %), every
  main dialog at its natural size and dragged down to 472 high. Found and fixed:
  - The probeta dialog (1000 wide) cut off its photo panel below 928: the form now narrows to 520, so it fits 910.
  - Windows opened larger than a small screen (main window when restored, report preview 1100 × 760, help 1060 × 760,
    dialogs wider than the screen): `WindowFit` keeps the starting size and minimum inside the work area; the startup
    window's height is capped like the dialogs'.
  - In a dialog taller than the screen (a dosificación with 8 materials is about 830 high, more than 1366 × 768 at
    100 % allows), Guardar / Cancelar scrolled out of sight: the button row is now in a bar fixed under the form.
  - Pages scroll as a whole at small sizes (the ensayo page's probeta list then shows few rows); left as is.
- **Automatic backup** (2026-12-05, [decisions](decisions.md)): `database/backup/` holds `backup-probeta.ps1` (the
  backup), `install-backup-task.ps1` (installs it on the server as a scheduled task) and `create-backup-account.sql`
  (its MySQL account). Script 015 adds `BackupLog`; the program shows it in Configuración → Copias de seguridad
  (administrators) and warns administrators at login (`BackupStatus` rules). Procedure: [deployment.md](deployment.md),
  step 2.6; restoring: "Restoring a backup". Tested on the test server: backup of two databases, zip, copy, restore
  check, retention (435 fake days → 40 kept), warning (copy folder missing) and failure (folder not writable) paths,
  history rows. `install-backup-task.ps1` tested elevated on the development PC (then removed): private folder (SYSTEM +
  Administrators only), task as SYSTEM Monday–Friday 17:30 with catch-up, first run through the task with restore check, a
  second run with a missing copy folder (warning, event log entry), rows in BackupLog. It found one bug, fixed:
  `-Databases a,b` from `powershell -File` arrives as one string (now split on commas; no positional parameters).
- **"Copia de seguridad…"** (2026-12-05): Configuración → Copias de seguridad, administrators. `DatabaseExporter`
  (one consistent read-only snapshot with the app's account; SHOW CREATE TABLE + rows as multi-row INSERTs, blobs in
  hex; stored procedures from the embedded scripts; empty-database guard), `BackupExportService` (zip, "*.parcial"
  renamed when complete, history row). Tested: round trip into an empty database (every table's CHECKSUM and
  AUTO_INCREMENT equal, the procedure works), the guard, cancel, operators refused; the demo database exported (3 MB)
  and loaded with the mysql client; the user restored an export of the demo database on the development PC (deployment.md steps). The tests found that `EXTRA LIKE '%GENERATED%'` also matches
  `DEFAULT CURRENT_TIMESTAMP` columns (would have reset every date): computed columns are found by
  GENERATION_EXPRESSION. Table names come out lower case from a Windows server (as with mysqldump): restore on Windows.
- **Left:**
  - retire the Java code (`legacy-java/`) after switch day, while the old program is still the official record;
  - `database/backup/restore-backup.ps1` (to do, asked 2026-12-05): restore on the server in one command (unzip, check
    the file is complete, create the database, load it; refuse to overwrite without the typed database name). Today the
    manual steps in [deployment.md](deployment.md), "Restoring a backup", do it (tried on the development PC).
