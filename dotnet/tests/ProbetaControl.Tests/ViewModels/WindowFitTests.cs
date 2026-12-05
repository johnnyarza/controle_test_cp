using System.Threading;
using System.Windows;
using NUnit.Framework;
using ProbetaControl.Views;

namespace ProbetaControl.Tests.ViewModels
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class WindowFitTests
    {
        // 1366 × 768 at 150 %, without the taskbar.
        private static readonly Size SmallScreen = new Size(910, 472);

        [Test]
        public void A_window_larger_than_a_small_screen_starts_inside_it()
        {
            var window = new Window { Width = 1100, Height = 760, MinWidth = 700, MinHeight = 480 };

            WindowFit.ToArea(window, SmallScreen);

            Assert.That(window.Width, Is.EqualTo(910));
            Assert.That(window.Height, Is.EqualTo(472));
            Assert.That(window.MinWidth, Is.EqualTo(700));
            Assert.That(window.MinHeight, Is.EqualTo(472), "a minimum taller than the screen would push it under the taskbar");
        }

        [Test]
        public void A_window_that_fits_keeps_its_size_and_a_sized_to_content_height_stays_automatic()
        {
            var window = new Window { Width = 480, MinWidth = 380, MinHeight = 200, SizeToContent = SizeToContent.Height };

            WindowFit.ToArea(window, SmallScreen);

            Assert.That(window.Width, Is.EqualTo(480));
            Assert.That(double.IsNaN(window.Height), Is.True);
            Assert.That(window.MinWidth, Is.EqualTo(380));
            Assert.That(window.MinHeight, Is.EqualTo(200));
        }
    }
}
