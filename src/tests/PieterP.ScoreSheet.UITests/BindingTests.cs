using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.GUI.Converters;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.ScoreSheet.ViewModels.Score;
using TeamControl = PieterP.ScoreSheet.GUI.Views.Score.TeamInfo;

namespace PieterP.ScoreSheet.UITests
{
    [TestClass]
    [DoNotParallelize]
    public class BindingTests
    {
        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                if (child is T found) yield return found;
                foreach (var nested in Descendants<T>(child)) yield return nested;
            }
        }

        [STATestMethod]
        public void TeamFieldsBindInBothDirectionsAndRespectProtection()
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().Open();
            // The callback records changes without scheduling a real delayed save.
            int changes = 0;
            var team = new TeamInfo(vm, () => changes++);
            team.Name.Value = "Home A";
            var view = new TeamControl { DataContext = team };
            void FlushBindings() => view.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            FlushBindings();
            var name = Descendants<TextBox>(view).Single(t =>
                BindingOperations.GetBinding(t, TextBox.TextProperty)?.Path.Path == "Name.Value");
            Assert.AreEqual("Home A", name.Text);
            name.SetCurrentValue(TextBox.TextProperty, "Home B");
            FlushBindings();
            Assert.AreEqual("Home B", team.Name.Value);
            Assert.AreEqual(2, changes);
            view.EnableProtectedItems = false;
            FlushBindings();
            Assert.IsFalse(name.IsEnabled);
            view.DataContext = vm.AwayTeam;
            FlushBindings();
            Assert.AreEqual("Away A", name.Text);
        }

        [STATestMethod]
        public void PrintMeasurementsUseDeviceIndependentUnits()
        {
            var converter = new IntCmToDoubleConverter();
            var width = converter.Convert(21, typeof(double), null!, CultureInfo.InvariantCulture);
            Assert.AreEqual(21 * 96 / 2.54, (double)width, 0.001);
        }

        [STATestMethod]
        public void WeekLabelUsesTheSameRangeAcrossNewYear()
        {
            var converter = new DateToWeekConverter();
            string Label(DateTime date) => (string)converter.Convert(date, typeof(string), null!, CultureInfo.CurrentCulture);
            var monday = new DateTime(2025, 12, 29);
            Assert.AreEqual(Label(monday), Label(monday.AddDays(6)));
            Assert.AreNotEqual(Label(monday), Label(monday.AddDays(7)));
            StringAssert.StartsWith(Label(monday), "29 ");
        }
    }
}
