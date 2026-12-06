using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using ProbetaControl.LegacyImport;
using ProbetaControl.Services;
using ProbetaControl.ViewModels.Infrastructure;

namespace ProbetaControl.Tests.Import
{
    /// <summary>The import window's logic (LegacyImport.exe opened with a double click), with a stand-in import.</summary>
    public class ImportWindowTests
    {
        private string _folder;
        private List<(ConnectionSettings Source, ConnectionSettings Target, ImportMode Mode)> _runs;
        private List<(string Warning, string Name)> _questions;
        private bool _answer;
        private Exception _failure;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "import-window-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _runs = new List<(ConnectionSettings, ConnectionSettings, ImportMode)>();
            _questions = new List<(string, string)>();
            _answer = false;
            _failure = null;
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        private ImportWindowViewModel NewWindow() => new ImportWindowViewModel(
            (warning, name) =>
            {
                _questions.Add((warning, name));
                return _answer;
            },
            _folder,
            (source, target, mode, progress) =>
            {
                _runs.Add((source, target, mode));
                progress("Leyendo…");
                if (_failure != null)
                {
                    throw _failure;
                }

                return Task.FromResult("INFORME");
            });

        private static Task Press(System.Windows.Input.ICommand command) => ((AsyncRelayCommand)command).ExecuteAsync();

        [Test]
        public async Task Comprobar_a_replace_asks_nothing_saves_nothing_and_keeps_the_report()
        {
            var window = NewWindow();
            window.Action = ImportAction.Replace;
            window.SourcePassword = "root-secret";
            window.TargetPassword = "admin-secret";

            await Press(window.CheckCommand);

            Assert.That(_questions, Is.Empty);
            var run = _runs[0];
            Assert.That((run.Mode.Commit, run.Mode.Replace, run.Mode.Final), Is.EqualTo((false, true, false)));
            Assert.That((run.Source.Host, run.Source.Port, run.Source.Database, run.Source.UserName, run.Source.Password),
                Is.EqualTo(("localhost", 3306u, "cp_db", "root", "root-secret")));
            Assert.That((run.Target.Database, run.Target.UserName, run.Target.Password),
                Is.EqualTo(("probeta_control", "specimen_admin", "admin-secret")));
            Assert.That(window.MessageKind, Is.EqualTo(MessageKind.Success));
            Assert.That(window.Message, Does.StartWith("Comprobación terminada: no se guardó nada."));
            Assert.That(File.ReadAllText(window.ReportPath), Is.EqualTo("INFORME"));
            Assert.That(Path.GetFileName(window.ReportPath), Does.Match(@"^import-report-\d{8}-\d{6}\.txt$"));
            Assert.That(Path.GetDirectoryName(window.ReportPath), Is.EqualTo(_folder));
        }

        [Test]
        public async Task Reemplazar_asks_for_the_database_name_and_does_nothing_when_not_confirmed()
        {
            var window = NewWindow();
            window.Action = ImportAction.Replace;
            Assert.That(window.ImportText, Is.EqualTo("Reemplazar…"));

            await Press(window.ImportCommand);

            Assert.That(_questions[0].Name, Is.EqualTo("probeta_control"));
            Assert.That(_questions[0].Warning, Does.StartWith("Se borrarán todos los clientes").And.Not.Contain("IMPORTACIÓN FINAL"));
            Assert.That(_runs, Is.Empty);
            Assert.That(window.Message, Is.EqualTo("Cancelado: no se cambió nada."));
            Assert.That(window.ReportPath, Is.Null);
        }

        [Test]
        public async Task Importacion_final_replaces_and_marks_the_database_after_confirmation()
        {
            _answer = true;
            var window = NewWindow();
            window.IsFinal = true;

            await Press(window.ImportCommand);

            Assert.That(_questions[0].Warning, Does.Contain("IMPORTACIÓN FINAL"));
            var mode = _runs[0].Mode;
            Assert.That((mode.Commit, mode.Replace, mode.Final), Is.EqualTo((true, true, true)));
            Assert.That(window.Message, Does.StartWith("Importación final realizada."));
        }

        [Test]
        public async Task The_first_import_goes_ahead_without_a_question()
        {
            var window = NewWindow();
            Assert.That(window.IsFirst, Is.True, "the default");
            Assert.That(window.ImportText, Is.EqualTo("Importar"));

            await Press(window.ImportCommand);

            Assert.That(_questions, Is.Empty);
            var mode = _runs[0].Mode;
            Assert.That((mode.Commit, mode.Replace, mode.Final), Is.EqualTo((true, false, false)));
            Assert.That(window.Message, Does.StartWith("Importación realizada."));
        }

        [Test]
        public async Task A_wrong_port_or_an_empty_database_name_stops_before_connecting()
        {
            var window = NewWindow();
            window.SourcePort = "33o6";
            window.TargetDatabase = " ";

            await Press(window.CheckCommand);

            Assert.That(_runs, Is.Empty);
            Assert.That(window.Errors["SourcePort"], Is.EqualTo("Un número entre 1 y 65535."));
            Assert.That(window.Errors["TargetDatabase"], Is.EqualTo("Escriba el nombre de la base de datos."));
            Assert.That(window.Errors["TargetPort"], Is.Null);
        }

        [Test]
        public async Task An_import_error_shows_in_the_banner_and_saves_no_report()
        {
            _failure = new ImportException("La base de datos nueva ya tiene datos (Clients).");
            var window = NewWindow();

            await Press(window.ImportCommand);

            Assert.That(window.MessageKind, Is.EqualTo(MessageKind.Error));
            Assert.That(window.Message, Is.EqualTo("La base de datos nueva ya tiene datos (Clients)."));
            Assert.That(window.ReportPath, Is.Null);
            Assert.That(window.IsBusy, Is.False);
            Assert.That(Directory.GetFiles(_folder), Is.Empty);
        }
    }
}
