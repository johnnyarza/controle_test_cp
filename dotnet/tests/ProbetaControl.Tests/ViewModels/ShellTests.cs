using System.Linq;
using NUnit.Framework;
using ProbetaControl.Tests.Infrastructure;
using ProbetaControl.ViewModels;
using ProbetaControl.ViewModels.Infrastructure;

namespace ProbetaControl.Tests.ViewModels
{
    /// <summary>The main window's own questions.</summary>
    public class ShellTests : ServiceFixture
    {
        public ShellTests(TestServer server)
            : base(server)
        {
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Closing_the_program_asks_first(bool answer)
        {
            var dialogs = new ScriptedDialogs();
            dialogs.AnswerConfirm(answer);
            var shell = new ShellViewModel(Services, dialogs, logout: () => { });

            Assert.That(shell.ConfirmClose(), Is.EqualTo(answer));

            var question = (ConfirmDialogViewModel)dialogs.Shown.Single();
            Assert.That(question.Title, Is.EqualTo(ShellViewModel.CloseQuestionTitle));
            Assert.That(question.ConfirmText, Is.EqualTo("Cerrar programa"));
            Assert.That(question.IsDestructive, Is.False);
        }
    }
}
