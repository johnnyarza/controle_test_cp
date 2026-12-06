using System;
using System.Collections.Generic;
using System.Windows.Input;
using ProbetaControl.Services;
using ProbetaControl.ViewModels.Infrastructure;

namespace ProbetaControl.ViewModels
{
    /// <summary>
    /// "Copias de seguridad", shown to administrators after login when the server's automatic backup needs a look
    /// (<see cref="BackupStatus.Problems"/>). "Ver copias de seguridad" opens Configuración → Copias de seguridad;
    /// "No volver a mostrar hoy en este equipo" keeps it closed until tomorrow.
    /// </summary>
    public sealed class BackupWarningViewModel : DialogViewModel
    {
        public BackupWarningViewModel(BackupStatus status)
        {
            Status = status ?? throw new ArgumentNullException(nameof(status));
            CloseCommand = new RelayCommand(() => Close(false));
            ShowDetailsCommand = new RelayCommand(() =>
            {
                ShowDetailsRequested = true;
                Close(true);
            });
        }

        public override string Title => "Copias de seguridad";

        public override double PreferredWidth => 600;

        public BackupStatus Status { get; }

        public IReadOnlyList<string> Problems => Status.Problems;

        /// <summary>"No volver a mostrar hoy en este equipo".</summary>
        public bool HideToday { get; set; }

        /// <summary>"Ver copias de seguridad" was chosen.</summary>
        public bool ShowDetailsRequested { get; private set; }

        public ICommand CloseCommand { get; }

        public ICommand ShowDetailsCommand { get; }
    }
}
