using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using ProbetaControl.Models;

namespace ProbetaControl.Data
{
    /// <summary>Reads the backup history (BackupLog), which the server's backup script writes.</summary>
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
