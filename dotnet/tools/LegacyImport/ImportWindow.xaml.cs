using System.Windows;
using System.Windows.Controls;
using ProbetaControl.Views;

namespace ProbetaControl.LegacyImport
{
    public partial class ImportWindow : Window
    {
        private readonly ImportWindowViewModel _viewModel;

        public ImportWindow(ImportWindowViewModel viewModel)
        {
            InitializeComponent();
            WindowFit.ToWorkArea(this);
            _viewModel = viewModel;
            DataContext = viewModel;

            // Stopping half way would leave the next numbers unchecked: wait for the end.
            Closing += (_, e) =>
            {
                if (_viewModel.IsBusy)
                {
                    e.Cancel = true;
                    MessageBox.Show(this, "Espere a que termine la importación.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                }
            };
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();

        private void OnLogChanged(object sender, TextChangedEventArgs e) => LogBox.ScrollToEnd();

        /// <summary>
        /// Before a replace: the warning, and the database name to type (as on the command line). True only when the
        /// name was typed exactly and "Continuar" pressed.
        /// </summary>
        internal bool ConfirmByName(string warning, string databaseName)
        {
            var typed = new TextBox { Margin = new Thickness(0, 0, 0, 16) };
            typed.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Nombre de la base de datos");
            var go = new Button { Content = "Continuar", IsDefault = true, IsEnabled = false, Style = (Style)FindResource("PrimaryButton") };
            var cancel = new Button { Content = "Cancelar", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            typed.TextChanged += (_, __) => go.IsEnabled = typed.Text.Trim() == databaseName;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(cancel);
            buttons.Children.Add(go);

            var body = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
            body.Children.Add(new TextBlock { Text = "Reemplazar los datos", Style = (Style)FindResource("SectionTitle") });
            body.Children.Add(new TextBlock { Text = warning, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 16) });
            body.Children.Add(new TextBlock
            {
                Text = $"Para continuar escriba el nombre de la base de datos ({databaseName}):",
                Style = (Style)FindResource("FieldLabel"),
                TextWrapping = TextWrapping.Wrap,
            });
            body.Children.Add(typed);
            body.Children.Add(buttons);

            var dialog = new Window
            {
                Title = "Confirmar",
                Style = (Style)FindResource("AppWindow"),
                Owner = this,
                Width = 520,
                MinWidth = 380,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false },
            };
            go.Click += (_, __) => dialog.DialogResult = true;
            dialog.Loaded += (_, __) => typed.Focus();
            WindowFit.ToWorkArea(dialog);
            return dialog.ShowDialog() == true;
        }
    }
}
