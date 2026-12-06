using System;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using NUnit.Framework;
using ProbetaControl.Models;
using ProbetaControl.Services;
using ProbetaControl.Tests.Infrastructure;
using ProbetaControl.ViewModels;
using ProbetaControl.ViewModels.Infrastructure;
using ProbetaControl.ViewModels.Settings;

namespace ProbetaControl.Tests.ViewModels
{
    /// <summary>The backup history in Configuración and the administrators' warning after login.</summary>
    public class BackupWarningTests : ServiceFixture
    {
        public BackupWarningTests(TestServer server)
            : base(server)
        {
        }

        [SetUp]
        public async Task StartWithAnEmptyHistory()
        {
            LocalSettings.BackupWarningHiddenOn = null;
            SignInAsAdmin();
            using (var connection = await OpenAsAdminAsync())
            {
                await connection.ExecuteAsync("DELETE FROM BackupLog");
            }
        }

        /// <summary>As the server's backup script does (the app's account only reads).</summary>
        private async Task AddAsync(DateTime ranAt, string status, string kind = BackupKinds.Backup, string details = "probeta_control-x.sql.zip")
        {
            using (var connection = await OpenAsAdminAsync())
            {
                await connection.ExecuteAsync(
                    "INSERT INTO BackupLog (RanAt, Kind, Status, MachineName, Details, SizeBytes) VALUES (@ranAt, @kind, @status, 'SERVIDOR', @details, 2048)",
                    new { ranAt, kind, status, details });
            }
        }

        private ShellViewModel NewShell(ScriptedDialogs dialogs) => new ShellViewModel(Services, dialogs, logout: () => { });

        [Test]
        public async Task Failed_backup_warns_the_administrator_and_opens_the_section()
        {
            await AddAsync(Today.AddDays(-4).AddHours(17.5), BackupStatuses.Ok);
            await AddAsync(Today.AddDays(-1).AddHours(17.5), BackupStatuses.Failed, details: "mysqldump terminó con el código 2");
            var dialogs = new ScriptedDialogs();
            dialogs.Answer(dialog =>
            {
                var warning = (BackupWarningViewModel)dialog;
                Assert.That(warning.Problems.Single(), Does.StartWith("La última copia de seguridad falló").And.EndWith("código 2"));
                Assert.That(HelpTopics.For(warning), Is.EqualTo("config-copias"));
                warning.ShowDetailsCommand.Execute(null);
                return true;
            });
            var shell = NewShell(dialogs);

            await shell.ShowBackupWarningAsync();

            Assert.That(dialogs.Shown, Has.Count.EqualTo(1));
            var settings = (SettingsPageViewModel)shell.CurrentPage;
            var section = (BackupsSectionViewModel)settings.SelectedSection;
            await section.LoadAsync();
            Assert.That(section.NeedsAttention, Is.True);
            Assert.That(section.Heading, Is.EqualTo("Revise las copias de seguridad"));
            Assert.That(section.Rows.Select(r => r.StatusText), Is.EqualTo(new[] { "fallida", "correcta" }), "newest first");
            Assert.That(section.Rows[0].SizeText, Is.EqualTo(BackupStatus.SizeText(2048)));
            Assert.That(section.CountText, Is.EqualTo("2 registros"));
        }

        [Test]
        public async Task No_warning_when_all_is_well_or_for_operators_or_when_hidden_today()
        {
            await AddAsync(Today.AddDays(-1).AddHours(17.5), BackupStatuses.Ok);
            var dialogs = new ScriptedDialogs();
            await NewShell(dialogs).ShowBackupWarningAsync();
            Assert.That(dialogs.Shown, Is.Empty, "last night's copy is fine");

            await AddAsync(Today.AddHours(-6), BackupStatuses.Warning, details: "Poco espacio libre en D:\\");
            await SignInNewOperatorAsync();
            await NewShell(dialogs).ShowBackupWarningAsync();
            Assert.That(dialogs.Shown, Is.Empty, "operators are never warned");

            SignInAsAdmin();
            dialogs.Answer(dialog =>
            {
                ((BackupWarningViewModel)dialog).HideToday = true;
                return false;
            });
            var shell = NewShell(dialogs);
            await shell.ShowBackupWarningAsync();
            Assert.That(dialogs.Shown, Has.Count.EqualTo(1));
            Assert.That(shell.CurrentPage, Is.Not.InstanceOf<SettingsPageViewModel>(),
                "Cerrar stays where it was");
            Assert.That(LocalSettings.BackupWarningHiddenOn, Is.EqualTo(Today));

            await NewShell(dialogs).ShowBackupWarningAsync();
            Assert.That(dialogs.Shown, Has.Count.EqualTo(1), "hidden until tomorrow");
        }

        [Test]
        public async Task Empty_history_says_no_backup_is_registered()
        {
            var section = new SettingsPageViewModel(Services, new ScriptedDialogs(), () => { }).Find<BackupsSectionViewModel>();

            await ((AsyncRelayCommand)section.RefreshCommand).ExecuteAsync();

            Assert.That(section.Rows, Is.Empty);
            Assert.That(section.Status.Problems.Single(), Does.StartWith("No hay ninguna copia de seguridad registrada."));
            Assert.That(section.Status.LastRestoreCheckText, Does.Contain("ninguna todavía"));
        }
    }
}
