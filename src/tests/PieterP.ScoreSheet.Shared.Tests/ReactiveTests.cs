using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.Shared.Cells;

namespace PieterP.ScoreSheet.Shared.Tests
{
    [TestClass]
    public class ReactiveTests
    {
        [TestMethod]
        public void InvalidInputIsRejectedWithoutChangingTheLastValidValue()
        {
            var cell = new ValidatedCell<int>(0, value => value >= 0);
            var dirty = Flag.Create(cell);
            Assert.Throws<ArgumentException>(() => cell.Value = -1);
            Assert.AreEqual(0, cell.Value);
            Assert.IsFalse(dirty.Status);
            cell.Value = 2;
            Assert.IsTrue(dirty.Status);
        }

        [TestMethod]
        [DataRow(-3, 0)]
        [DataRow(0, 0)]
        [DataRow(5, 5)]
        [DataRow(22, 11)]
        public void CorrectionOccursBeforeNotification(int input, int expected)
        {
            var cell = new ValidatedCell<int>(0, n => Math.Min(11, Math.Max(0, n)));
            var seen = new List<int>();
            cell.ValueChanged += () => seen.Add(cell.Value);
            cell.Value = input;
            Assert.AreEqual(expected, cell.Value);
            CollectionAssert.AreEqual(expected == 0 ? Array.Empty<int>() : new[] { expected }, seen);
        }

        [TestMethod]
        public void ValidationCombinesErrorsAndSignalsRecoveryOnlyOnce()
        {
            var cell = new ValidationNotificationCell<string>("123",
                s => s.Length < 3 ? new[] { "short" } : null,
                s => s.All(char.IsDigit) ? null : new[] { "digits" });
            var changes = new List<string>();
            cell.ErrorsChanged += (_, e) => changes.Add(e.PropertyName);
            cell.Value = "x";
            Assert.IsTrue(cell.HasErrors);
            CollectionAssert.AreEqual(new[] { "short", "digits" }, cell.GetErrors("Value")!.Cast<string>().ToArray());
            cell.Value = "12";
            CollectionAssert.AreEqual(new[] { "short" }, cell.GetErrors("Value")!.Cast<string>().ToArray());
            cell.Value = "456";
            cell.Value = "789";
            Assert.IsFalse(cell.HasErrors);
            CollectionAssert.AreEqual(new[] { "Value", "Value", "Value" }, changes);
        }

        [TestMethod]
        public void SignalsUpdateDependentCellsWithoutDuplicatingChanges()
        {
            var factory = new SignalFactory<bool>(false);
            var enable = factory.CreateSignal(true);
            var disable = factory.CreateSignal(false);
            var inverse = factory.Cell.Negate();
            var notifications = new List<bool>();
            inverse.ValueChanged += () => notifications.Add(inverse.Value);
            enable.Send();
            enable.Send();
            disable.Send();
            CollectionAssert.AreEqual(new[] { false, true }, notifications);
        }

        [TestMethod]
        public void TwoWayDerivedCellPropagatesEditsInBothDirections()
        {
            var value = Cell.Create(7);
            var displayed = Cell.Derived<int, string>(value, n => n.ToString("D2"), s => int.Parse(s));
            Assert.AreEqual("07", displayed.Value);
            displayed.Value = "13";
            Assert.AreEqual(13, value.Value);
            value.Value = 1;
            Assert.AreEqual("01", displayed.Value);
        }

        [TestMethod]
        public void AllSixInputsInvalidateTheDerivedValue()
        {
            var cells = Enumerable.Range(1, 6).Select(i => Cell.Create(i)).ToArray();
            var six = Cell.Derived(cells[0], cells[1], cells[2], cells[3], cells[4], cells[5],
                (a,b,c,d,e,f) => a+b+c+d+e+f);
            var total = Cell.Derived<int, int>(cells, values => values.Sum());
            foreach (var cell in cells)
            {
                cell.Value += 10;
                Assert.AreEqual(cells.Sum(c => c.Value), six.Value);
                Assert.AreEqual(six.Value, total.Value);
            }
            Assert.Throws<InvalidOperationException>(() => total.Value = 0);
        }

        [TestMethod]
        public void InterceptedReadsDoNotReplaceTheStoredValue()
        {
            var cell = new InterceptedCell<string>("A");
            cell.SetValue += e => e.Value = e.Value.Trim();
            void Mask(InterceptedEventArgs<string> e) => e.Value = "***";
            cell.GetValue += Mask;
            cell.Value = " B ";
            Assert.AreEqual("***", cell.Value);
            cell.GetValue -= Mask;
            Assert.AreEqual("B", cell.Value);
        }

        [TestMethod]
        public void FutureCanBeBoundOnlyOnce()
        {
            var future = Cell.CreateFuture<string>();
            future.Value = "first";
            Assert.Throws<InvalidOperationException>(() => future.Value = "second");
            Assert.AreEqual("first", future.Value);
            Assert.Throws<InvalidOperationException>(() => future.Refresh());
        }

        [TestMethod]
        public void ManualReadsSeeTheSourceBeforeRefreshPublishesIt()
        {
            int value = 2;
            var cell = new ReadonlyManualCell<int>(() => value);
            int changes = 0;
            cell.ValueChanged += () => changes++;
            value = 5;
            Assert.AreEqual(5, cell.Value);
            Assert.IsTrue(cell.IsDirty);
            Assert.AreEqual(0, changes);
            cell.Refresh();
            Assert.IsFalse(cell.IsDirty);
            Assert.AreEqual(1, changes);
            Assert.Throws<InvalidOperationException>(() => cell.Value = 7);
        }
    }
}
