using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ProbetaControl.Views.Dialogs
{
    /// <summary>
    /// Marks a dialog's button row (the DialogButtons style sets it). DialogWindow moves that row out of the scrolling
    /// form into a bar fixed at the bottom, so Guardar / Cancelar stay in sight when the form is taller than the screen
    /// (a dosificación with 8 materials on a 1366 × 768 screen).
    /// </summary>
    public static class DialogFooter
    {
        public static readonly DependencyProperty IsFooterProperty = DependencyProperty.RegisterAttached(
            "IsFooter", typeof(bool), typeof(DialogFooter), new PropertyMetadata(false));

        public static bool GetIsFooter(DependencyObject element) => (bool)element.GetValue(IsFooterProperty);

        public static void SetIsFooter(DependencyObject element, bool value) => element.SetValue(IsFooterProperty, value);

        /// <summary>
        /// Takes the first marked row out of <paramref name="content"/>'s panel and puts it in <paramref name="bar"/>.
        /// The row keeps its data context. False when the dialog has no marked row (its buttons then stay in the form).
        /// </summary>
        internal static bool MoveInto(DependencyObject content, Border bar)
        {
            var row = Find(content);
            if (row == null || !(VisualTreeHelper.GetParent(row) is Panel panel))
            {
                return false;
            }

            var dataContext = row.DataContext;
            panel.Children.Remove(row);
            row.DataContext = dataContext;
            bar.Child = row;
            return true;
        }

        private static FrameworkElement Find(DependencyObject parent)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is FrameworkElement element && GetIsFooter(element))
                {
                    return element;
                }

                var found = Find(child);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
