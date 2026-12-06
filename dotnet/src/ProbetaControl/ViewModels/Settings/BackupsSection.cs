using System;
using System.Collections.Generic;
using System.Linq;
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
        private BackupStatus _status;
        private IReadOnlyList<BackupRow> _rows = Array.Empty<BackupRow>();

        public BackupsSectionViewModel(BackupStatusService backups)
            : base(SettingsPageViewModel.AdminGroup, "Copias de seguridad", "Icon.Save")
        {
            _backups = backups ?? throw new ArgumentNullException(nameof(backups));
            RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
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
