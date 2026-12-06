using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;
using ProbetaControl.Services;
using ProbetaControl.ViewModels.Infrastructure;

namespace ProbetaControl.LegacyImport
{
    /// <summary>What the import window does when run (the command line's no option, --replace, --replace --final).</summary>
    public enum ImportAction
    {
        First,
        Replace,
        Final,
    }

    /// <summary>
    /// The import window (LegacyImport.exe opened with a double click): both connections, the action, "Comprobar" (writes
    /// and checks everything, then rolls back) and "Importar" (for real; replacing asks to type the database name, as
    /// on the command line). Each run saves its report next to the tool with the date in the name.
    /// </summary>
    public sealed class ImportWindowViewModel : EditorViewModel
    {
        /// <summary>Runs the import (<see cref="ImportRunner.RunAsync"/>; tests pass their own).</summary>
        public delegate Task<string> Runner(ConnectionSettings source, ConnectionSettings target, ImportMode mode, Action<string> progress);

        private readonly Func<string, string, bool> _confirm;
        private readonly string _reportFolder;
        private readonly Runner _run;
        private readonly Action<string> _openFile;
        private ImportAction _action = ImportAction.First;
        private string _sourceHost = "localhost";
        private string _sourcePort = "3306";
        private string _sourceDatabase = "cp_db";
        private string _sourceUser = "root";
        private string _sourcePassword = "";
        private string _targetHost = "localhost";
        private string _targetPort = "3306";
        private string _targetDatabase = "probeta_control";
        private string _targetUser = "specimen_admin";
        private string _targetPassword = "";
        private string _log = "";
        private string _reportPath;

        /// <param name="confirm">Shows the warning (first argument) and returns true only if the database name
        /// (second argument) was typed.</param>
        /// <param name="reportFolder">Where reports are saved.</param>
        public ImportWindowViewModel(Func<string, string, bool> confirm, string reportFolder, Runner run = null, Action<string> openFile = null)
        {
            _confirm = confirm;
            _reportFolder = reportFolder;
            _run = run ?? ImportRunner.RunAsync;
            _openFile = openFile ?? (path => System.Diagnostics.Process.Start(path));
            CheckCommand = new AsyncRelayCommand(() => ExecuteAsync(commit: false), () => !IsBusy);
            ImportCommand = new AsyncRelayCommand(() => ExecuteAsync(commit: true), () => !IsBusy);
            OpenReportCommand = new RelayCommand(() => _openFile(ReportPath), () => ReportPath != null && !IsBusy);
        }

        public ICommand CheckCommand { get; }

        public ICommand ImportCommand { get; }

        public ICommand OpenReportCommand { get; }

        public ImportAction Action
        {
            get => _action;
            set
            {
                if (SetProperty(ref _action, value))
                {
                    OnPropertyChanged(nameof(IsFirst));
                    OnPropertyChanged(nameof(IsReplace));
                    OnPropertyChanged(nameof(IsFinal));
                    OnPropertyChanged(nameof(ImportText));
                }
            }
        }

        // Radio buttons: setting one to true picks it (the others turn false on their own).
        public bool IsFirst
        {
            get => Action == ImportAction.First;
            set { if (value) Action = ImportAction.First; }
        }

        public bool IsReplace
        {
            get => Action == ImportAction.Replace;
            set { if (value) Action = ImportAction.Replace; }
        }

        public bool IsFinal
        {
            get => Action == ImportAction.Final;
            set { if (value) Action = ImportAction.Final; }
        }

        /// <summary>The main button says what it will do.</summary>
        public string ImportText =>
            Action == ImportAction.First ? "Importar" : Action == ImportAction.Replace ? "Reemplazar…" : "Importación final…";

        public string SourceHost { get => _sourceHost; set => SetProperty(ref _sourceHost, value); }

        public string SourcePort { get => _sourcePort; set => SetProperty(ref _sourcePort, value); }

        public string SourceDatabase { get => _sourceDatabase; set => SetProperty(ref _sourceDatabase, value); }

        public string SourceUser { get => _sourceUser; set => SetProperty(ref _sourceUser, value); }

        public string SourcePassword { get => _sourcePassword; set => SetProperty(ref _sourcePassword, value); }

        public string TargetHost { get => _targetHost; set => SetProperty(ref _targetHost, value); }

        public string TargetPort { get => _targetPort; set => SetProperty(ref _targetPort, value); }

        public string TargetDatabase { get => _targetDatabase; set => SetProperty(ref _targetDatabase, value); }

        public string TargetUser { get => _targetUser; set => SetProperty(ref _targetUser, value); }

        public string TargetPassword { get => _targetPassword; set => SetProperty(ref _targetPassword, value); }

        /// <summary>Progress lines, then the report.</summary>
        public string Log
        {
            get => _log;
            private set => SetProperty(ref _log, value);
        }

        /// <summary>The last report saved; null until a run finishes.</summary>
        public string ReportPath
        {
            get => _reportPath;
            private set => SetProperty(ref _reportPath, value);
        }

        private async Task ExecuteAsync(bool commit)
        {
            var errors = new Dictionary<string, string>();
            var source = Connection(SourceHost, SourcePort, nameof(SourcePort), SourceDatabase, nameof(SourceDatabase), SourceUser, SourcePassword, errors);
            var target = Connection(TargetHost, TargetPort, nameof(TargetPort), TargetDatabase, nameof(TargetDatabase), TargetUser, TargetPassword, errors);
            var mode = new ImportMode { Commit = commit, Replace = Action != ImportAction.First, Final = Action == ImportAction.Final };

            await RunAsync(async () =>
            {
                if (errors.Count > 0)
                {
                    throw new ValidationException(errors);
                }

                if (commit && mode.Replace && !_confirm(Warning(source, target, mode), target.Database))
                {
                    ShowMessage(MessageKind.Info, "Cancelado: no se cambió nada.");
                    return;
                }

                Log = "";
                var progress = new Progress<string>(line => Log += line + Environment.NewLine);
                try
                {
                    var report = await Task.Run(() => _run(source, target, mode, ((IProgress<string>)progress).Report));
                    var path = Path.Combine(_reportFolder, string.Format(CultureInfo.InvariantCulture,
                        "import-report-{0:yyyyMMdd-HHmmss}.txt", DateTime.Now));
                    File.WriteAllText(path, report, Encoding.UTF8);
                    ReportPath = path;
                    Log += Environment.NewLine + report;
                    ShowMessage(MessageKind.Success, Done(mode) + " Informe: " + Path.GetFileName(path));
                }
                catch (ImportException ex)
                {
                    ShowMessage(MessageKind.Error, ex.Message);
                }
            });
        }

        /// <summary>The connection, or null when a field is wrong (its message goes to <paramref name="errors"/>).</summary>
        private static ConnectionSettings Connection(string host, string port, string portField, string database, string databaseField,
            string user, string password, Dictionary<string, string> errors)
        {
            var ok = true;
            if (!uint.TryParse(port?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number == 0 || number > 65535)
            {
                errors[portField] = "Un número entre 1 y 65535.";
                ok = false;
            }

            if (string.IsNullOrWhiteSpace(database))
            {
                errors[databaseField] = "Escriba el nombre de la base de datos.";
                ok = false;
            }

            return ok
                ? new ConnectionSettings { Host = host?.Trim(), Port = number, Database = database.Trim(), UserName = user?.Trim(), Password = password }
                : null;
        }

        private static string Done(ImportMode mode) =>
            !mode.Commit ? "Comprobación terminada: no se guardó nada."
            : mode.Final ? "Importación final realizada."
            : mode.Replace ? "Datos reemplazados."
            : "Importación realizada.";

        /// <summary>The warning shown before a replace (also printed by the command line).</summary>
        internal static string Warning(ConnectionSettings source, ConnectionSettings target, ImportMode mode)
        {
            var name = target.Database;
            var text = new StringBuilder();
            text.AppendLine($"Se borrarán todos los clientes, proveedores, materiales, dosificaciones, ensayos, probetas y fotos de " +
                $"{name} en {target.Host} (lo cargado en la fase de prueba) y se importará {source.Database} de nuevo.");
            text.AppendLine("Se conservan los usuarios, los datos del informe, el logo, el sello y la configuración de etiquetas.");
            text.AppendLine("Nadie debe estar usando el programa nuevo mientras tanto. Se recomienda una copia de seguridad antes (mysqldump).");
            if (mode.Final)
            {
                text.AppendLine();
                text.AppendLine($"IMPORTACIÓN FINAL: después {name} queda como base de datos de producción y la herramienta ya no la " +
                    "reemplazará ni volverá a importar en ella. Cierre antes el programa anterior en todos los equipos.");
            }

            return text.ToString().TrimEnd();
        }
    }
}
