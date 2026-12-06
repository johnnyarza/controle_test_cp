using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ProbetaControl.Data;
using ProbetaControl.Models;

namespace ProbetaControl.Services
{
    /// <summary>
    /// "Copia de seguridad…" (Configuración → Copias de seguridad, administrators): the whole database to a .sql.zip
    /// file chosen on this PC (e.g. a USB stick), written by the program itself (<see cref="DatabaseExporter"/>), and a
    /// row in the backup history. The file is written next to the target as "*.parcial" and renamed when complete, so
    /// a cancelled or failed export never leaves a half file under the chosen name.
    /// </summary>
    public sealed class BackupExportService
    {
        public const string AdminOnly = "Solo un administrador puede hacer una copia de seguridad.";

        private readonly DatabaseExporter _exporter;
        private readonly BackupLogRepository _log;
        private readonly AppSession _session;
        private readonly string _database;

        public BackupExportService(DatabaseExporter exporter, BackupLogRepository log, AppSession session, string database)
        {
            _exporter = exporter ?? throw new ArgumentNullException(nameof(exporter));
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _database = string.IsNullOrWhiteSpace(database) ? "probeta_control" : database;
        }

        /// <summary>"probeta_control-2026-12-05_1805.sql.zip".</summary>
        public string SuggestedFileName(DateTime now) =>
            _database + "-" + now.ToString("yyyy-MM-dd_HHmm", System.Globalization.CultureInfo.InvariantCulture) + ".sql.zip";

        /// <summary>A chosen name without ".zip" gets it ("copia" → "copia.zip", "copia.sql" → "copia.sql.zip").</summary>
        public static string WithZipExtension(string path) =>
            path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? path : path + ".zip";

        /// <summary>
        /// Writes the copy to <paramref name="path"/> (replacing it) and records it. On failure a "failed" row is
        /// recorded if the database can still be reached; a cancelled export records nothing.
        /// </summary>
        public async Task<ExportResult> ExportAsync(string path, IProgress<string> progress, CancellationToken cancellationToken)
        {
            _session.RequireAdmin(AdminOnly);
            path = WithZipExtension(Path.GetFullPath(path));
            var partial = path + ".parcial";
            var user = _session.CurrentUser?.UserName;
            ExportSummary summary;
            try
            {
                using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
                {
                    var entryName = Path.GetFileNameWithoutExtension(path);
                    if (!entryName.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                    {
                        entryName += ".sql";
                    }

                    var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                    using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false), 1 << 16) { NewLine = "\n" })
                    {
                        var header = new[]
                        {
                            "Probeta Control: copia de seguridad hecha desde el programa",
                            AppCulture.Format("{0:dd/MM/yyyy HH:mm} · equipo {1} · usuario {2}", DateTime.Now, _session.MachineName, user),
                        };
                        summary = await _exporter.ExportAsync(writer, header, progress, cancellationToken).ConfigureAwait(false);
                    }
                }

                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                File.Move(partial, path);
            }
            catch (Exception ex)
            {
                TryDelete(partial);
                if (!(ex is OperationCanceledException))
                {
                    AppLog.Error("Backup export failed", ex);
                    await TryLogAsync(BackupStatuses.Failed, $"No se pudo guardar {path}: {ex.Message}", null).ConfigureAwait(false);
                }

                throw;
            }

            var size = new FileInfo(path).Length;
            var details = AppCulture.Format("{0} ({1}) en {2}, por {3}: {4} tablas, {5}, {6}, {7}, {8}.",
                Path.GetFileName(path), BackupStatus.SizeText(size), Path.GetDirectoryName(path), user, summary.RowCounts.Count,
                Count(summary.Rows("CompressionTests"), "ensayo", "ensayos"), Count(summary.Rows("Specimens"), "probeta", "probetas"),
                Count(summary.Rows("SpecimenPhotos"), "foto", "fotos"), Count(summary.Rows("Clients"), "cliente", "clientes"));
            AppLog.Info("Backup export " + path + " " + size + " bytes");
            var logged = await TryLogAsync(BackupStatuses.Ok, details, size).ConfigureAwait(false);
            return new ExportResult(path, size, details, logged);
        }

        /// <summary>"1 foto", "1.656 probetas".</summary>
        private static string Count(long count, string one, string many) =>
            AppCulture.Format("{0:#,##0} {1}", count, count == 1 ? one : many);

        private async Task<bool> TryLogAsync(string status, string details, long? size)
        {
            try
            {
                await _log.AddAsync(new BackupLogEntry
                {
                    Kind = BackupKinds.Export,
                    Status = status,
                    MachineName = _session.MachineName,
                    Details = details,
                    SizeBytes = size,
                }).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not record the backup export", ex);
                return false;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not delete " + path, ex);
            }
        }
    }

    /// <summary>A finished export.</summary>
    public sealed class ExportResult
    {
        public ExportResult(string path, long sizeBytes, string details, bool recorded)
        {
            Path = path;
            SizeBytes = sizeBytes;
            Details = details;
            Recorded = recorded;
        }

        public string Path { get; }

        public long SizeBytes { get; }

        /// <summary>As recorded in the history.</summary>
        public string Details { get; }

        /// <summary>False when the history row could not be written (the file is fine).</summary>
        public bool Recorded { get; }
    }
}
