using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ProbetaControl.Data;
using ProbetaControl.Models;

namespace ProbetaControl.Services
{
    /// <summary>
    /// The backup history for Configuración → Copias de seguridad, and whether administrators should be warned at
    /// login (<see cref="BackupStatus.Evaluate"/>).
    /// </summary>
    public sealed class BackupStatusService
    {
        /// <summary>Rows shown in Configuración.</summary>
        public const int HistoryRows = 60;

        private readonly BackupLogRepository _repository;
        private readonly IClock _clock;

        public BackupStatusService(BackupLogRepository repository, IClock clock)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        public async Task<BackupStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            var (lastBackup, lastMade, lastCheck) = await _repository.GetLatestAsync(cancellationToken).ConfigureAwait(false);
            return BackupStatus.Evaluate(lastBackup, lastMade, lastCheck, _clock.Today);
        }

        /// <summary>Newest first.</summary>
        public Task<IReadOnlyList<BackupLogEntry>> GetHistoryAsync(CancellationToken cancellationToken = default) =>
            _repository.GetRecentAsync(HistoryRows, cancellationToken);
    }

    /// <summary>
    /// The state of the server's automatic backup. The backup runs Monday to Friday in the evening, so
    /// "missed" counts working days (holidays are not known: after a long weekend a warning may show once).
    /// </summary>
    public sealed class BackupStatus
    {
        /// <summary>Warn when this many working days or more passed without a backup.</summary>
        public const int MissedDaysToWarn = 2;

        private BackupStatus(BackupLogEntry lastBackup, BackupLogEntry lastMadeBackup, BackupLogEntry lastRestoreCheck,
            IReadOnlyList<string> problems)
        {
            LastBackup = lastBackup;
            LastMadeBackup = lastMadeBackup;
            LastRestoreCheck = lastRestoreCheck;
            Problems = problems;
        }

        public BackupLogEntry LastBackup { get; }

        /// <summary>The latest backup that wrote its files (ok or warning).</summary>
        public BackupLogEntry LastMadeBackup { get; }

        public BackupLogEntry LastRestoreCheck { get; }

        /// <summary>What an administrator should look at, in Spanish; empty when all is well.</summary>
        public IReadOnlyList<string> Problems { get; }

        public bool NeedsAttention => Problems.Count > 0;

        /// <summary>"Última copia: 05/12/2026 17:30 · correcta".</summary>
        public string LastBackupText => LastBackup == null
            ? "Última copia: ninguna"
            : "Última copia: " + When(LastBackup) + " · " + StatusText(LastBackup.Status);

        /// <summary>"Última prueba de restauración: 01/12/2026 17:31 · correcta".</summary>
        public string LastRestoreCheckText => LastRestoreCheck == null
            ? "Última prueba de restauración: ninguna todavía (se hace una vez al mes)"
            : "Última prueba de restauración: " + When(LastRestoreCheck) + " · " + StatusText(LastRestoreCheck.Status);

        /// <summary>The rules; <paramref name="today"/> is the PC's date.</summary>
        public static BackupStatus Evaluate(BackupLogEntry lastBackup, BackupLogEntry lastMadeBackup, BackupLogEntry lastRestoreCheck,
            DateTime today)
        {
            var problems = new List<string>();
            if (lastBackup == null)
            {
                problems.Add("No hay ninguna copia de seguridad registrada. La copia automática del servidor no está instalada " +
                             "o todavía no se ejecutó.");
            }
            else
            {
                if (lastBackup.Status == BackupStatuses.Failed)
                {
                    problems.Add(AppCulture.Format("La última copia de seguridad falló ({0}): {1}", When(lastBackup), Details(lastBackup)));
                }
                else if (lastBackup.Status == BackupStatuses.Warning)
                {
                    problems.Add(AppCulture.Format("La última copia de seguridad terminó con avisos ({0}): {1}", When(lastBackup), Details(lastBackup)));
                }

                if (lastMadeBackup == null)
                {
                    problems.Add("Ninguna copia de seguridad terminó bien todavía.");
                }
                else
                {
                    var missed = MissedWorkingDays(lastMadeBackup.RanAt, today);
                    if (missed >= MissedDaysToWarn)
                    {
                        problems.Add(AppCulture.Format(
                            "No se hizo ninguna copia desde el {0:dd/MM/yyyy} ({1} días hábiles sin copia). ¿Está encendido el servidor?",
                            lastMadeBackup.RanAt, missed));
                    }
                }
            }

            if (lastRestoreCheck != null && lastRestoreCheck.Status == BackupStatuses.Failed)
            {
                problems.Add(AppCulture.Format("La última prueba de restauración falló ({0}): {1}", When(lastRestoreCheck), Details(lastRestoreCheck)));
            }

            return new BackupStatus(lastBackup, lastMadeBackup, lastRestoreCheck, problems);
        }

        /// <summary>Monday-to-Friday days after <paramref name="lastBackup"/>'s day and before <paramref name="today"/>.</summary>
        public static int MissedWorkingDays(DateTime lastBackup, DateTime today)
        {
            var missed = 0;
            for (var day = lastBackup.Date.AddDays(1); day < today.Date; day = day.AddDays(1))
            {
                if (day.DayOfWeek != DayOfWeek.Saturday && day.DayOfWeek != DayOfWeek.Sunday)
                {
                    missed++;
                }
            }

            return missed;
        }

        public static string StatusText(string status)
        {
            switch (status)
            {
                case BackupStatuses.Ok:
                    return "correcta";
                case BackupStatuses.Warning:
                    return "con avisos";
                case BackupStatuses.Failed:
                    return "fallida";
                default:
                    return status;
            }
        }

        public static string KindText(string kind)
        {
            switch (kind)
            {
                case BackupKinds.Backup:
                    return "Copia automática";
                case BackupKinds.RestoreCheck:
                    return "Prueba de restauración";
                case BackupKinds.Export:
                    return "Copia desde el programa";
                default:
                    return kind;
            }
        }

        /// <summary>"1,2 MB".</summary>
        public static string SizeText(long? bytes)
        {
            if (!bytes.HasValue)
            {
                return string.Empty;
            }

            var units = new[] { "B", "KB", "MB", "GB" };
            double value = bytes.Value;
            var unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return AppCulture.Number(value, 0, unit == 0 ? 0 : 1) + " " + units[unit];
        }

        private static string When(BackupLogEntry entry) => AppCulture.Format("{0:dd/MM/yyyy HH:mm}", entry.RanAt);

        private static string Details(BackupLogEntry entry) =>
            string.IsNullOrWhiteSpace(entry.Details) ? "sin detalles" : entry.Details;
    }
}
