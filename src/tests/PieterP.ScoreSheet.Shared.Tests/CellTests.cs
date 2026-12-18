using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.Shared.Cells;

namespace PieterP.ScoreSheet.Shared.Tests
{
    [TestClass]
    public class CellTests
    {
        [TestMethod]
        public void DerivedScoreReactsToEitherTeamAndSuppressesUnchangedValues()
        {
            var home = Cell.Create(0);
            var away = Cell.Create(0);
            var score = Cell.Derived(home, away, (h, a) => $"{h}-{a}");
            int updates = 0;
            score.ValueChanged += () => updates++;
            home.Value = 1;
            home.Value = 1;
            Assert.AreEqual("1-0", score.Value);
            away.Value = 1;
            Assert.AreEqual("1-1", score.Value);
            Assert.AreEqual(2, updates);
        }

        [TestMethod]
        public void ReadOnlyWrapperForwardsChangesButRejectsWrites()
        {
            var source = Cell.Create("A");
            var view = source.AsReadOnly();
            int updates = 0;
            view.ValueChanged += () => updates++;
            source.Value = "B";
            Assert.AreEqual(1, updates);
            Assert.AreEqual("B", view.Value);
            Assert.Throws<InvalidOperationException>(() => view.Value = "C");
            Assert.AreEqual("B", source.Value);
        }

        [TestMethod]
        public void DeferredCellPublishesOnlyTheFinalValueOnce()
        {
            var cell = new DeferredCell<int>(0);
            int updates = 0;
            cell.ValueChanged += () => updates++;
            cell.Value = 1;
            cell.Value = 2;
            Assert.AreEqual(0, updates);
            cell.BroadcastChange();
            cell.BroadcastChange();
            Assert.AreEqual(1, updates);
            Assert.AreEqual(2, cell.Value);
        }
    }
}
