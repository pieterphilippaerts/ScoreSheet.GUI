using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.ScoreSheet.ViewModels.Score;
using PieterP.ScoreSheet.ViewModels.Score.Validations;

namespace PieterP.ScoreSheet.ViewModels.Tests
{
    [TestClass]
    public class ScoreTests
    {
        [TestMethod]
        [DataRow(1, 16, 2, 21)]
        [DataRow(2, 16, 3, 11)]
        [DataRow(3, 10, 2, 21)]
        [DataRow(4, 10, 3, 11)]
        [DataRow(5, 7, 3, 11)]
        [DataRow(6, 5, 3, 11)]
        [DataRow(7, 12, 3, 11)]
        [DataRow(8, 6, 3, 11)]
        [DataRow(9, 9, 3, 11)]
        [DataRow(-2, 5, 4, 11)]
        public void SystemsProducePlayableSchedules(int id, int matches, int sets, int points)
        {
            using var env = new TestEnvironment();
            var builder = new MatchBuilder().Configure(m => m.MatchSystemId = id);
            for (int i = 1; i <= matches; i++)
                builder.WithResult(i, Enumerable.Repeat($"{points}:0", sets).ToArray());
            var vm = builder.Open();
            Assert.AreEqual(matches, vm.Matches.Count);
            Assert.AreEqual(sets, vm.MatchSystem.SetCount);
            Assert.AreEqual(points, vm.MatchSystem.PointCount);
            Assert.AreEqual(matches, vm.Score.HomeMatchesWon.Value);
            Assert.AreEqual(0, vm.Score.AwayMatchesWon.Value);
            Assert.AreEqual(Winner.Home, vm.Score.Result.Value);
        }

        [TestMethod]
        [DataRow(2, 11)]
        [DataRow(1, 21)]
        public void EveryScorePairThroughExtendedDeuceObeysTheTwoPointRule(int system, int target)
        {
            using var env = new TestEnvironment();
            var score = new MatchBuilder().Configure(m => m.MatchSystemId = system).Open().Score;
            var set = new SetInfo(() => { });
            for (int left = 0; left <= target + 10; left++)
            for (int right = 0; right <= target + 10; right++)
            {
                set.LeftScore.Value = left.ToString();
                set.RightScore.Value = right.ToString();
                int winningScore = Math.Max(target, Math.Min(left, right) + 2);
                var expected = left == winningScore ? WonResult.Home :
                    right == winningScore ? WonResult.Away : WonResult.Error;
                Assert.AreEqual(expected, score.WhoWon(0, set), $"{left}:{right}");
            }
        }

        [TestMethod]
        [DataRow(0, "WO", "", WonResult.AwayWithWO)]
        [DataRow(0, "", "wo", WonResult.HomeWithWO)]
        [DataRow(0, "WO", "WO", WonResult.Neither)]
        [DataRow(1, "WO", "", WonResult.Error)]
        [DataRow(0, "WO", "5", WonResult.Error)]
        [DataRow(1, "", "FF", WonResult.HomeWithFF)]
        [DataRow(2, "ff", "", WonResult.AwayWithFF)]
        [DataRow(0, "-1", "11", WonResult.Error)]
        [DataRow(0, "11", "", WonResult.Error)]
        [DataRow(0, "abc", "11", WonResult.Error)]
        public void SpecialAndInvalidSets(int index, string left, string right, WonResult expected)
        {
            using var env = new TestEnvironment();
            var set = new SetInfo(() => { });
            set.LeftScore.Value = left;
            set.RightScore.Value = right;
            Assert.AreEqual(expected, new MatchBuilder().Open().Score.WhoWon(index, set));
        }

        [TestMethod]
        [DataRow(16, 0, Winner.Home)]
        [DataRow(8, 8, Winner.Draw)]
        [DataRow(0, 16, Winner.Away)]
        [DataRow(9, 6, Winner.Incomplete)]
        [DataRow(0, 0, Winner.Incomplete)]
        public void RefreshIsIdempotent(int home, int away, Winner winner)
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().WithWins(home, away).Open();
            for (int i = 0; i < 2; i++)
            {
                Assert.AreEqual(winner, vm.Score.Result.Value);
                Assert.AreEqual(home, vm.Score.HomeMatchesWon.Value);
                Assert.AreEqual(away, vm.Score.AwayMatchesWon.Value);
                vm.Score.Refresh();
            }
        }

        [TestMethod]
        public void FourthSetAfterThreeWinsIsRejected()
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().WithResult(1, "11:4", "11:8", "11:6", "6:11").Open();
            Assert.AreEqual(Winner.Error, vm.Score.Result.Value);
            Assert.IsFalse(vm.Matches[0].Sets[3].IsValid.Value);
            Assert.IsNotNull(new ScoreValidation().Run(vm));
        }

        [TestMethod]
        [DataRow(true, 0, 16)]
        [DataRow(false, 16, 0)]
        public void TeamForfeitAwardsAllGamesToOpponent(bool homeForfeits, int home, int away)
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().Configure(m =>
            {
                m.HomeTeamForfeit = homeForfeits;
                m.AwayTeamForfeit = !homeForfeits;
            }).Open();
            Assert.AreEqual(home, vm.Score.HomeMatchesWon.Value);
            Assert.AreEqual(away, vm.Score.AwayMatchesWon.Value);
            Assert.IsFalse(vm.MustBePlayed.Value);
        }

        [TestMethod]
        [DataRow(4, 0, true)]
        [DataRow(0, 4, true)]
        [DataRow(3, 3, false)]
        public void CupCanEndWhenOneTeamHasClinched(int home, int away, bool valid)
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().WithWins(home, away).Configure(m =>
            {
                m.Cup = true;
                m.Interclub = false;
                m.MatchSystemId = 5;
            }).Open();
            Assert.AreEqual(valid, new ScoreValidation().Run(vm) == null);
        }
    }
}
