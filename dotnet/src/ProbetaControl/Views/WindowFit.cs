using System;
using System.Windows;

namespace ProbetaControl.Views
{
    /// <summary>
    /// Keeps a window's starting size (and its minimum) inside the screen's work area, so a window made for a large
    /// screen never opens past the edges or under the taskbar of a small one: 1366 × 768 at 150 % leaves about
    /// 910 × 470. The work area is the main screen's; the lab PCs have one screen.
    /// Call it in the constructor, after the size is set and before the window is shown.
    /// </summary>
    internal static class WindowFit
    {
        public static void ToWorkArea(Window window) => ToArea(window, SystemParameters.WorkArea.Size);

        internal static void ToArea(Window window, Size area)
        {
            window.MinWidth = Math.Min(window.MinWidth, area.Width);
            window.MinHeight = Math.Min(window.MinHeight, area.Height);
            if (!double.IsNaN(window.Width) && window.Width > area.Width)
            {
                window.Width = area.Width;
            }

            if (!double.IsNaN(window.Height) && window.Height > area.Height)
            {
                window.Height = area.Height;
            }
        }
    }
}
