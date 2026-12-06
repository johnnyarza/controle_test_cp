using System;

namespace ProbetaControl.Models
{
    /// <summary>
    /// One row of BackupLog: a run of the server's automatic backup (database/backup/backup-probeta.ps1), its monthly
    /// restore check, or an export made from the program. Rows are only ever added.
    /// </summary>
    public sealed class BackupLogEntry
    {
        public int Id { get; set; }

        /// <summary>Server time of the run.</summary>
        public DateTime RanAt { get; set; }

        /// <summary><see cref="BackupKinds"/>.</summary>
        public string Kind { get; set; }

        /// <summary><see cref="BackupStatuses"/>.</summary>
        public string Status { get; set; }

        /// <summary>The PC that ran it (the server for the automatic backup).</summary>
        public string MachineName { get; set; }

        /// <summary>Files, sizes, counts or the error, in Spanish.</summary>
        public string Details { get; set; }

        /// <summary>Size of the files written, if any.</summary>
        public long? SizeBytes { get; set; }
    }

    /// <summary>Stored values of <see cref="BackupLogEntry.Kind"/>.</summary>
    public static class BackupKinds
    {
        public const string Backup = "backup";
        public const string RestoreCheck = "restore-check";
        public const string Export = "export";
    }

    /// <summary>Stored values of <see cref="BackupLogEntry.Status"/>.</summary>
    public static class BackupStatuses
    {
        public const string Ok = "ok";
        public const string Warning = "warning";
        public const string Failed = "failed";
    }
}
