using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Model.Database;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.ScoreSheet.TestInfrastructure;

namespace PieterP.ScoreSheet.Model.Tests
{
    [TestClass]
    public class FixtureCalendarTests
    {
        private static readonly DateTime Monday = new DateTime(2026, 10, 12);

        private static MatchStartInfoDatabase Calendar(TestEnvironment env)
        {
            env.Database.Settings.HomeClubId.Value = "A176";
            var records = new[]
            {
                new MatchStartInfo { MatchId = "home", HomeClub = "A176", AwayClub = "OVL088", Date = "17/10/2026" },
                new MatchStartInfo { MatchId = "away", HomeClub = "OVL088", AwayClub = "A176", Date = "17/10/2026" },
                new MatchStartInfo { MatchId = "bye", HomeClub = "A176", AwayClub = "-", WeekStart = Monday },
                new MatchStartInfo { MatchId = "alone", HomeClub = "A176", AwayClub = "-", WeekStart = Monday.AddDays(7) },
                new MatchStartInfo { MatchId = "unknown", HomeClub = "A176", Date = "invalid" }
            };
            File.WriteAllText(Path.Combine(env.Database.ActiveProfilePath, "matchinfo.ssjs"), DataSerializer.Serialize(records));
            return env.OpenProfile("TestClub").MatchStartInfo;
        }

        [TestMethod]
        [DataRow(true, false, "home")]
        [DataRow(true, true, "bye,home")]
        [DataRow(false, false, "away,home")]
        [DataRow(false, true, "away,bye,home")]
        public void HomeAndByeFiltersCanBeCombined(bool homeOnly, bool includeBye, string expected)
        {
            using var env = new TestEnvironment();
            var calendar = Calendar(env);
            var results = calendar.GetMatchesAtDate(Monday.AddDays(5), homeOnly, includeBye);
            CollectionAssert.AreEquivalent(expected.Split(','), results.Select(m => m.MatchId).ToArray());
            CollectionAssert.AreEqual(new[] { Monday.AddDays(5) }, calendar.GetMatchDates().ToArray());
        }

        [TestMethod]
        [DataRow(0, "bye")]
        [DataRow(6, "bye")]
        [DataRow(7, "alone")]
        public void UndatedByesFollowTheCompetitionWeek(int offset, string id)
        {
            using var env = new TestEnvironment();
            var calendar = Calendar(env);
            var match = calendar.GetMatchesAtDate(Monday.AddDays(offset), false, true).Single();
            Assert.AreEqual(id, match.MatchId);
            Assert.IsTrue(match.IsBye);
            Assert.AreSame(calendar[id], match);
        }

        [TestMethod]
        public void ReschedulingRebuildsDateAndOrphanIndexesOnDisk()
        {
            using var env = new TestEnvironment();
            var calendar = Calendar(env);
            CollectionAssert.AreEquivalent(new[] { "alone", "unknown" }, calendar.GetOrphanMatches().Select(m => m.MatchId).ToArray());
            calendar["unknown"]!.Date = "25/10/2026";
            calendar.RefreshAndSave();
            var reopened = env.OpenProfile("TestClub").MatchStartInfo;
            Assert.IsFalse(reopened.GetOrphanMatches().Any());
            CollectionAssert.AreEquivalent(new[] { "alone", "unknown" },
                reopened.GetMatchesAtDate(Monday.AddDays(13), false, true).Select(m => m.MatchId).ToArray());
        }

        [TestMethod]
        public void ClearingTheCalendarPublishesTheEmptyIndexesAndPersistsThem()
        {
            using var env = new TestEnvironment();
            var calendar = Calendar(env);
            int changes = 0;
            calendar.DataUpdated += source =>
            {
                changes++;
                Assert.AreSame(calendar, source);
                Assert.IsFalse(calendar.ContainsKey("home"));
                Assert.IsFalse(calendar.GetMatchDates().Any());
                Assert.IsFalse(calendar.GetOrphanMatches().Any());
            };
            calendar.Clear();
            Assert.AreEqual(1, changes);
            var reopened = env.OpenProfile("TestClub").MatchStartInfo;
            Assert.IsFalse(reopened.ReadErrorOnInit);
            Assert.IsNull(reopened["bye"]);
            Assert.IsFalse(reopened.GetMatchesAtDate(Monday.AddDays(5), false, true).Any());
        }
    }
}
