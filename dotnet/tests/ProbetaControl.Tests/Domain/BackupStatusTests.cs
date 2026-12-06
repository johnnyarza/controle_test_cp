using System;
using NUnit.Framework;
using ProbetaControl.Models;
using ProbetaControl.Services;

namespace ProbetaControl.Tests.Domain
{
    /// <summary>When administrators are warned about the server's automatic backup (no database needed).</summary>
    public class BackupStatusTests
    {
        /// <summary>A Tuesday.</summary>
        private static readonly DateTime Today = new DateTime(2026, 3, 10);

        private static BackupLogEntry Entry(DateTime ranAt, string status, string kind = BackupKinds.Backup, string details = "detalle") =>
            new BackupLogEntry { RanAt = ranAt, Kind = kind, Status = status, MachineName = "SERVIDOR", Details = details };

        private static BackupStatus Evaluate(BackupLogEntry last, BackupLogEntry lastMade = null, BackupLogEntry check = null) =>
            BackupStatus.Evaluate(last, lastMade, check, Today);

        [Test]
        public void No_backup_at_all_means_the_server_task_is_missing()
        {
            var status = Evaluate(null);

            Assert.That(status.NeedsAttention, Is.True);
            Assert.That(status.Problems, Has.Count.EqualTo(1));
            Assert.That(status.Problems[0], Does.StartWith("No hay ninguna copia de seguridad registrada."));
            Assert.That(status.LastBackupText, Is.EqualTo("Última copia: ninguna"));
        }

        [Test]
        public void Last_evening_backup_ok_is_all_well()
        {
            var ok = Entry(Today.AddDays(-1).AddHours(17.5), BackupStatuses.Ok);
            var check = Entry(new DateTime(2026, 3, 2, 17, 31, 0), BackupStatuses.Ok, BackupKinds.RestoreCheck);

            var status = Evaluate(ok, ok, check);

            Assert.That(status.NeedsAttention, Is.False);
            Assert.That(status.LastBackupText, Is.EqualTo("Última copia: 09/03/2026 17:30 · correcta"));
            Assert.That(status.LastRestoreCheckText, Is.EqualTo("Última prueba de restauración: 02/03/2026 17:31 · correcta"));
        }

        [Test]
        public void A_failed_or_warning_last_run_is_reported_with_its_details()
        {
            var made = Entry(new DateTime(2026, 3, 6, 17, 30, 0), BackupStatuses.Ok);
            var failed = Entry(new DateTime(2026, 3, 9, 17, 30, 0), BackupStatuses.Failed, details: "mysqldump terminó con el código 2");

            var status = Evaluate(failed, made);

            Assert.That(status.Problems, Is.EqualTo(new[]
            {
                "La última copia de seguridad falló (09/03/2026 17:30): mysqldump terminó con el código 2",
            }), "one working day (Monday) without a copy is not yet a warning");

            var warning = Entry(new DateTime(2026, 3, 9, 17, 30, 0), BackupStatuses.Warning, details: "No se pudo copiar a E:\\Copia");
            Assert.That(Evaluate(warning, warning).Problems, Is.EqualTo(new[]
            {
                "La última copia de seguridad terminó con avisos (09/03/2026 17:30): No se pudo copiar a E:\\Copia",
            }));
        }

        [Test]
        public void Two_working_days_without_a_copy_warn_but_weekends_do_not_count()
        {
            // Thursday's copy, today Tuesday: Friday and Monday missed.
            var thursday = Entry(new DateTime(2026, 3, 5, 17, 30, 0), BackupStatuses.Ok);
            var status = Evaluate(thursday, thursday);
            Assert.That(status.Problems, Has.Count.EqualTo(1));
            Assert.That(status.Problems[0], Does.StartWith("No se hizo ninguna copia desde el 05/03/2026 (2 días hábiles sin copia)."));

            // Friday's copy: only Monday missed. Friday's copy seen on Monday: nothing missed.
            var friday = Entry(new DateTime(2026, 3, 6, 17, 30, 0), BackupStatuses.Ok);
            Assert.That(Evaluate(friday, friday).NeedsAttention, Is.False);
            Assert.That(BackupStatus.MissedWorkingDays(friday.RanAt, new DateTime(2026, 3, 9)), Is.EqualTo(0));
            Assert.That(BackupStatus.MissedWorkingDays(friday.RanAt, Today), Is.EqualTo(1));
        }

        [Test]
        public void Only_failed_runs_and_a_failed_restore_check_are_both_reported()
        {
            var failed = Entry(Today.AddDays(-1).AddHours(17.5), BackupStatuses.Failed);
            var check = Entry(new DateTime(2026, 3, 2, 17, 31, 0), BackupStatuses.Failed, BackupKinds.RestoreCheck, "Prueba de restauración fallida: x");

            var status = Evaluate(failed, null, check);

            Assert.That(status.Problems, Has.Count.EqualTo(3));
            Assert.That(status.Problems[1], Is.EqualTo("Ninguna copia de seguridad terminó bien todavía."));
            Assert.That(status.Problems[2], Is.EqualTo("La última prueba de restauración falló (02/03/2026 17:31): Prueba de restauración fallida: x"));
        }

        [Test]
        public void Texts_for_the_history_list()
        {
            Assert.That(BackupStatus.KindText(BackupKinds.Backup), Is.EqualTo("Copia automática"));
            Assert.That(BackupStatus.KindText(BackupKinds.RestoreCheck), Is.EqualTo("Prueba de restauración"));
            Assert.That(BackupStatus.StatusText(BackupStatuses.Warning), Is.EqualTo("con avisos"));
            Assert.That(BackupStatus.SizeText(null), Is.Empty);
            Assert.That(BackupStatus.SizeText(500), Is.EqualTo("500 B"));
            Assert.That(BackupStatus.SizeText(3L * 1024 * 1024), Is.EqualTo(AppCulture.Number(3.0, 0, 1) + " MB"));
        }
    }
}
