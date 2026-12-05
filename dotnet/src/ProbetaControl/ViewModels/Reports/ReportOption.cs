using System;
using ProbetaControl.ViewModels.Infrastructure;

namespace ProbetaControl.ViewModels.Reports
{
    /// <summary>
    /// One "Incluir en el informe" checkbox of the preview window (e.g. "Gráfico"); ticking or unticking it lays the
    /// report out again.
    /// </summary>
    public sealed class ReportOption : ObservableObject
    {
        private bool _isChecked;

        public ReportOption(string text, string toolTip, bool isChecked)
        {
            Text = text;
            ToolTip = toolTip;
            _isChecked = isChecked;
        }

        public string Text { get; }

        public string ToolTip { get; }

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (SetProperty(ref _isChecked, value))
                {
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        /// <summary>Raised after <see cref="IsChecked"/> changes (the preview rebuilds the report).</summary>
        public event EventHandler Changed;
    }
}
