using System.Windows;

namespace ProbetaControl.Views
{
    public partial class ShellWindow : Window
    {
        public ShellWindow()
        {
            InitializeComponent();
            WindowFit.ToWorkArea(this);
        }
    }
}
