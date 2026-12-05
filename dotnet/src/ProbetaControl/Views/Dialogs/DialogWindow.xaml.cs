using System;
using System.Windows;
using ProbetaControl.ViewModels;
using ProbetaControl.ViewModels.Infrastructure;

namespace ProbetaControl.Views.Dialogs
{
    public partial class DialogWindow : Window
    {
        private readonly DialogViewModel _viewModel;
        private bool _closing;

        public DialogWindow(DialogViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            DataContext = viewModel;

            // Set before showing (a binding would apply after the window has already been sized).
            Width = viewModel.PreferredWidth;
            WindowFit.ToWorkArea(this);
            viewModel.CloseRequested += OnCloseRequested;
            Loaded += OnLoaded;
            LayoutUpdated += PinButtons;
            Closing += (_, __) => _closing = true;
            Closed += (_, __) => viewModel.CloseRequested -= OnCloseRequested;
            Help.HelpKey.Attach(this, () => HelpTopics.For(_viewModel) ?? HelpTopics.For(Owner?.DataContext));
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                await _viewModel.InitializeAsync();
            }
            catch (Exception ex)
            {
                ErrorSink.Report(ex);
            }
        }

        /// <summary>
        /// Moves the button row into the bar under the form; a line above it shows while the form scrolls. Without a
        /// scroll bar the dialog looks as before (same spacing). Runs after each layout until the row exists: some
        /// forms (the dosificación) are not built yet when the window is loaded.
        /// </summary>
        private void PinButtons(object sender, EventArgs e)
        {
            if (!DialogFooter.MoveInto(Form, FooterBar))
            {
                return;
            }

            LayoutUpdated -= PinButtons;
            Form.Margin = new Thickness(24, 20, 24, 0);
            FooterBar.Visibility = Visibility.Visible;
            Scroller.ScrollChanged += (_, __) =>
                FooterBar.BorderThickness = new Thickness(0, Scroller.ScrollableHeight > 0 ? 1 : 0, 0, 0);
        }

        private void OnCloseRequested(bool accepted)
        {
            // An IsCancel button (or Esc) may already be closing the window.
            if (!_closing)
            {
                DialogResult = accepted;
            }
        }
    }
}
