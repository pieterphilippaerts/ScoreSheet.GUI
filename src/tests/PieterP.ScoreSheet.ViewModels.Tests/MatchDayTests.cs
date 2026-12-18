using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.ScoreSheet.ViewModels.Score;
using PieterP.ScoreSheet.ViewModels.Score.Export;
using PieterP.ScoreSheet.ViewModels.Score.Validations;

namespace PieterP.ScoreSheet.ViewModels.Tests
{
    [TestClass]
    public class MatchDayTests
    {
        [TestMethod]
        [DataRow("17/10/2026", true)]
        [DataRow("16/10/2026", true)]
        [DataRow("15/10/2026", false)]
        [DataRow("18/10/2026", false)]
        [DataRow("31/02/2026", false)]
        [DataRow("", false)]
        public void OnlyTodayAndYesterdayAreAccepted(string date, bool expected)
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().Configure(m => m.Date = date).Open();
            Assert.AreEqual(expected, new DateValidation().Run(vm) == null);
        }

        [TestMethod]
        public void ValidationTracksMidnightWithoutReopeningTheMatch()
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().Configure(m => m.Date = "16/10/2026").Open();
            var validator = new DateValidation();
            Assert.IsNull(validator.Run(vm));
            env.Clock.Advance(TimeSpan.FromHours(5));
            Assert.IsNotNull(validator.Run(vm));
        }

        [TestMethod]
        public void PartialFixturePreservesSetOrderAndMissingGames()
        {
            using var env = new TestEnvironment();
            var vm = new CompetitiveMatchViewModel(FixtureRepository.LoadMatch("Partial"), null);
            Assert.AreEqual(Winner.Incomplete, vm.Score.Result.Value);
            Assert.AreEqual(1, vm.Score.HomeMatchesWon.Value);
            var json = new JsonExporter().ToJson(vm);
            Assert.AreEqual(1, json.WonCount);
            Assert.AreEqual(0, json.LostCount);
            Assert.AreEqual("TEST/007", json.MatchNr);
            CollectionAssert.AreEqual(new[] { "11", "0", "10", "12", "15", "13", "11", "9", "", "" },
                json.Matches.First().Points.ToArray());
            var csv = new CsvExporter().Export(vm, partial: true);
            var lines = File.ReadAllLines(FixtureRepository.PathFor("ExpectedResults", "Partial.csv"));
            Assert.AreEqual(string.Join("\r\n", lines) + "\r\n", csv);
        }
    }
}
