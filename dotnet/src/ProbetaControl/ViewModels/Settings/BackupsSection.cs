using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using ProbetaControl.Models;
using ProbetaControl.Services;
using ProbetaControl.ViewModels.Infrastructure;

namespace ProbetaControl.ViewModels.Settings
{
    /// <summary>
    /// Configuración → Copias de seguridad (administrators): the state of the server's automatic backup and its
    /// history (backups, monthly restore checks), as the backup script recorded them in BackupLog.
    /// </summary>
    public sealed class BackupsSectionViewModel : SettingsSection
    {
        private readonly BackupStatusService _backups;
        private readonly BackupExportService _export;
        private readonly IDialogService _dialogs;
        private BackupStatus _status;
        private IReadOnlyList<BackupRow> _rows = Array.Empty<BackupRow>();
        private CancellationTokenSource _exportCancellation;
        private string _exportProgress;

        public BackupsSectionViewModel(BackupStatusService backups, BackupExportService export, IDialogService dialogs)
            : base(SettingsPageViewModel.AdminGroup, "Copias de seguridad", "Icon.Save")
        {
            _backups = backups ?? throw new ArgumentNullException(nameof(backups));
            _export = export ?? throw new ArgumentNullException(nameof(export));
            _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
            RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
            ExportCommand = new AsyncRelayCommand(ExportAsync, () => !IsBusy);
            CancelExportCommand = new RelayCommand(() => _exportCancellation?.Cancel(), () => IsExporting);
        }

        /// <summary>"Copia de seguridad…": asks where, then writes the whole database there.</summary>
        public ICommand ExportCommand { get; }

        /// <summary>"Cancelar" while exporting: stops and leaves no file.</summary>
        public ICommand CancelExportCommand { get; }

        public bool IsExporting => _exportCancellation != null;

        /// <summary>"Copiando Specimens: 12000 filas…" while exporting.</summary>
        public string ExportProgress
        {
            get => _exportProgress;
            private set => SetProperty(ref _exportProgress, value);
        }

        private async Task ExportAsync()
        {
            var path = _dialogs.ChooseSaveFile("Copia de seguridad", "Copia de Probeta Control (*.sql.zip)|*.sql.zip",
                _export.SuggestedFileName(DateTime.Now));
            if (path == null)
            {
                return;
            }

            ExportResult result = null;
            var cancelled = false;
            _exportCancellation = new CancellationTokenSource();
            OnPropertyChanged(nameof(IsExporting));
            ExportProgress = "Preparando la copia…";
            try
            {
                await RunAsync(async () =>
                {
                    try
                    {
                        var progress = new Progress<string>(text => ExportProgress = "Copiando " + text + "…");
                        result = await _export.ExportAsync(path, progress, _exportCancellation.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled = true;
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException
                                               || ex is ArgumentException)
                    {
                        ShowMessage(MessageKind.Error, "No se pudo guardar el archivo: " + ex.Message);
                    }
                });
            }
            finally
            {
                _exportCancellation.Dispose();
                _exportCancellation = null;
                OnPropertyChanged(nameof(IsExporting));
                ExportProgress = null;
            }

            if (result == null)
            {
                if (cancelled)
                {
                    ShowMessage(MessageKind.Info, "Copia cancelada: no se guardó ningún archivo.");
                }

                return;
            }

            // The history shows the new row; the message stays above it.
            await LoadAsync();
            ShowMessage(MessageKind.Success, result.Recorded
                ? "Copia guardada: " + result.Details
                : "Copia guardada: " + result.Details + " (no se pudo anotar en el historial).");
        }

        public BackupStatus Status
        {
            get => _status;
            private set
            {
                if (SetProperty(ref _status, value))
                {
                    OnPropertyChanged(nameof(IsLoaded));
                    OnPropertyChanged(nameof(IsUpToDate));
                    OnPropertyChanged(nameof(NeedsAttention));
                    OnPropertyChanged(nameof(Heading));
                }
            }
        }

        public bool IsLoaded => _status != null;

        public bool IsUpToDate => _status != null && !_status.NeedsAttention;

        public bool NeedsAttention => _status != null && _status.NeedsAttention;

        public string Heading => _status == null ? string.Empty
            : _status.NeedsAttention ? "Revise las copias de seguridad" : "Las copias de seguridad están al día";

        /// <summary>Newest first.</summary>
        public IReadOnlyList<BackupRow> Rows
        {
            get => _rows;
            private set
            {
                if (SetProperty(ref _rows, value))
                {
                    OnPropertyChanged(nameof(CountText));
                }
            }
        }

        public string CountText => _rows.Count >= BackupStatusService.HistoryRows
            ? $"Últimos {BackupStatusService.HistoryRows} registros"
            : _rows.Count == 1 ? "1 registro" : $"{_rows.Count} registros";

        /// <summary>"Actualizar".</summary>
        public ICommand RefreshCommand { get; }

        public override Task LoadAsync() => RunAsync(async () =>
        {
            Status = await _backups.GetStatusAsync();
            Rows = (await _backups.GetHistoryAsync()).Select(entry => new BackupRow(entry)).ToList();
        });
    }

    /// <summary>One run in the history list.</summary>
    public sealed class BackupRow
    {
        public BackupRow(BackupLogEntry entry)
        {
            Entry = entry;
        }

        public BackupLogEntry Entry { get; }

        public DateTime RanAt => Entry.RanAt;

        public string KindText => BackupStatus.KindText(Entry.Kind);

        public string StatusText => BackupStatus.StatusText(Entry.Status);

        /// <summary>For the row colour: ok, warning, failed.</summary>
        public string Status => Entry.Status;

        public string MachineName => Entry.MachineName;

        public string SizeText => BackupStatus.SizeText(Entry.SizeBytes);

        public string Details => Entry.Details;

        /// <summary>Accessible name of the row.</summary>
        public override string ToString() => $"{KindText} {RanAt:dd/MM/yyyy HH:mm} {StatusText}";
    }
}
