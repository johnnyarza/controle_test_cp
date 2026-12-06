using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using ProbetaControl.Models;

namespace ProbetaControl.Data
{
    /// <summary>The backup history (BackupLog): the server's backup script writes most rows, the program adds its exports.</summary>
    public sealed class BackupLogRepository : RepositoryBase
    {
        private const string Columns = "Id, RanAt, Kind, Status, MachineName, Details, SizeBytes";

        public BackupLogRepository(DbConnectionFactory db, IAuditContext audit)
            : base(db, audit)
        {
        }

        /// <summary>The newest <paramref name="count"/> rows, newest first.</summary>
        public async Task<IReadOnlyList<BackupLogEntry>> GetRecentAsync(int count, CancellationToken cancellationToken = default)
        {
            using (var connection = await Db.OpenAsync(cancellationToken).ConfigureAwait(false))
            {
                var rows = await connection.QueryAsync<BackupLogEntry>(Cmd(
                    $"SELECT {Columns} FROM BackupLog ORDER BY RanAt DESC, Id DESC LIMIT @count", new { count }, null, cancellationToken))
                    .ConfigureAwait(false);
                return rows.AsList();
            }
        }

        /// <summary>Adds a row (an export from the program); <see cref="BackupLogEntry.RanAt"/> is the server's time.</summary>
        public async Task AddAsync(BackupLogEntry entry, CancellationToken cancellationToken = default)
        {
            var details = entry.Details != null && entry.Details.Length > 1000 ? entry.Details.Substring(0, 1000) : entry.Details;
            var machine = entry.MachineName != null && entry.MachineName.Length > 64 ? entry.MachineName.Substring(0, 64) : entry.MachineName;
            using (var connection = await Db.OpenAsync(cancellationToken).ConfigureAwait(false))
            {
                await connection.ExecuteAsync(Cmd(
                    "INSERT INTO BackupLog (Kind, Status, MachineName, Details, SizeBytes) VALUES (@Kind, @Status, @machine, @details, @SizeBytes)",
                    new { entry.Kind, entry.Status, machine, details, entry.SizeBytes }, null, cancellationToken)).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// What the status rules need: the latest backup, the latest backup that made its files (ok or warning) and
        /// the latest restore check. Each null when there is none.
        /// </summary>
        public async Task<(BackupLogEntry LastBackup, BackupLogEntry LastMadeBackup, BackupLogEntry LastRestoreCheck)> GetLatestAsync(
            CancellationToken cancellationToken = default)
        {
            var latest = $"SELECT {Columns} FROM BackupLog WHERE {{0}} ORDER BY RanAt DESC, Id DESC LIMIT 1;";
            var sql = string.Format(latest, "Kind = @backup")
                      + string.Format(latest, "Kind = @backup AND Status <> @failed")
                      + string.Format(latest, "Kind = @restoreCheck");
            var parameters = new { backup = BackupKinds.Backup, failed = BackupStatuses.Failed, restoreCheck = BackupKinds.RestoreCheck };

            using (var connection = await Db.OpenAsync(cancellationToken).ConfigureAwait(false))
            using (var results = await connection.QueryMultipleAsync(Cmd(sql, parameters, null, cancellationToken)).ConfigureAwait(false))
            {
                var lastBackup = await results.ReadSingleOrDefaultAsync<BackupLogEntry>().ConfigureAwait(false);
                var lastMade = await results.ReadSingleOrDefaultAsync<BackupLogEntry>().ConfigureAwait(false);
                var lastCheck = await results.ReadSingleOrDefaultAsync<BackupLogEntry>().ConfigureAwait(false);
                return (lastBackup, lastMade, lastCheck);
            }
        }
    }
}
