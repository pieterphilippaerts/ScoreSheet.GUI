using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Connector;
using PieterP.ScoreSheet.Model.Database;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.ScoreSheet.Model.Database.Enums;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.ScoreSheet.ViewModels.Score;
using PieterP.ScoreSheet.ViewModels.Score.Export;

namespace PieterP.ScoreSheet.IntegrationTests
{
    [TestClass]
    public class SeasonUpdateTests
    {
        private const string MatchId = "N01/001";
        private static Club Home => new Club
        {
            UniqueIndex = "A176", Name = "Home", Province = Province.Antwerp, Venues = new List<string> { "Hall" }
        };

        // Keep the returned season independent of the application's fallback and
        // record which season the updater actually used for the competition data.
        private sealed class Competition : OfflineConnector
        {
            public List<int?> RequestedSeasons { get; } = new List<int?>();

            public Competition()
            {
                ActiveSeason = new TabTSeason(28, "2027-2028", true);
            }

            private Task<IEnumerable<T>> Reply<T>(TabTSeason? season, params T[] rows)
            {
                RequestedSeasons.Add(season?.Id);
                return Task.FromResult<IEnumerable<T>>(rows);
            }

            public override Task<IEnumerable<TabTClub>> GetClubsAsync(TabTSeason? season) => Reply(season,
                new TabTClub("Home", "Home", (int)Province.Antwerp, "Antwerp", "A176", new List<TabTVenue>()),
                new TabTClub("Away", "Away", (int)Province.Limburg, "Limburg", "LK084", new List<TabTVenue>()));

            public override Task<IEnumerable<TabTPlayerCategory>> GetPlayerCategoriesAsync(TabTSeason? season) =>
                Reply(season, new TabTPlayerCategory(37, "Men", "M", 1, "M", null, null, false, null));

            public override Task<IEnumerable<TabTDivision>> GetDivisions(TabTDivisionRegion? level, TabTSeason? season) =>
                level == TabTDivisionRegion.National
                    ? Reply(season, new TabTDivision(100, "Division 1 A", 37, (int)TabTDivisionRegion.National, 2))
                    : Reply<TabTDivision>(season);

            public override Task<IEnumerable<TabTTeam>> GetTeams(string clubId, TabTSeason? season) =>
                Reply(season, new TabTTeam(37, 100, "Division 1 A", "A", "1", 2));

            public override Task<IEnumerable<TabTMatch>> GetMatches(string clubId, TabTTeam team, TabTSeason? season)
            {
                var date = new DateTime(int.Parse(season!.Name.Substring(0, 4)), 10, 16);
                return Reply(season, new TabTMatch("Away A", date, true, "Home A", MatchId, "", date.AddHours(19),
                    true, "01", "A176", "LK084", 1, "A176"));
            }
        }

        private static void AssertSeason(DatabaseManager db, int id, string name)
        {
            Assert.IsFalse(db.Settings.ReadErrorOnInit);
            var season = db.Settings.CurrentSeason.Value;
            Assert.IsNotNull(season, "The profile lost its season.");
            Assert.AreEqual(id, season.Id);
            Assert.AreEqual(name, season.Name);
        }

        [TestMethod]
        public void ReopeningAnEmptyProfileDoesNotInventASeason()
        {
            using var env = new TestEnvironment();
            env.Database.Settings.CurrentSeason.Value = null;
            Assert.IsNull(env.OpenProfile("TestClub").Settings.CurrentSeason.Value);
        }

        [TestMethod]
        [DataRow(false, false, 28, "2027-2028")]
        [DataRow(true, false, 28, "2027-2028")]
        [DataRow(true, true, 26, "2025-2026")]
        public async Task UpdateUsesTheRequestedOrActiveSeasonAndPersistsIt(
            bool hasPreviousSeason, bool selectHistorical, int expected, string name)
        {
            var server = new Competition();
            using var env = new TestEnvironment(seedSeason: hasPreviousSeason, server: server);
            var db = env.Database;
            if (hasPreviousSeason) AssertSeason(db, 27, "2026-2027");
            else Assert.IsNull(db.Settings.CurrentSeason.Value);
            var selected = selectHistorical ? new Season { Id = 26, Name = "2025-2026" } : null;
            Assert.IsTrue(await db.UpdateMatches(Home, selected));
            AssertSeason(db, expected, name);
            Assert.AreEqual(selectHistorical ? 0 : 1, server.SeasonRequests);
            Assert.IsTrue(server.RequestedSeasons.Any());
            foreach (var id in server.RequestedSeasons) Assert.AreEqual(expected, id);

            var reopened = env.OpenProfile("TestClub");
            AssertSeason(reopened, expected, name);
            var fixture = reopened.MatchStartInfo[MatchId];
            Assert.IsNotNull(fixture);
            var csv = new CsvExporter().Export(new CompetitiveMatchViewModel(fixture), partial: true);
            StringAssert.Contains(csv, $"\r\nI;{expected};{MatchId};A176;LK084;");
        }

        [TestMethod]
        [TestCategory("Autosave")]
        public async Task NewSeasonSurvivesRestartScoreEntryAndUpload()
        {
            var server = new Competition();
            using var env = new TestEnvironment(seedSeason: false, server: server);
            env.Database.Settings.HomeClubId.Value = "A176";
            Assert.IsNull(env.Database.Settings.CurrentSeason.Value);
            Assert.IsTrue(await env.Database.UpdateMatches(Home, null));

            var db = env.OpenProfile("TestClub");
            AssertSeason(db, 28, "2027-2028");
            Assert.AreEqual(Path.Combine(db.ActiveProfilePath, "official", "28"), db.OfficialMatchesPath);
            var fixture = db.MatchStartInfo[MatchId];
            Assert.IsNotNull(fixture);
            env.Clock.Now = new DateTime(2027, 10, 16, 22, 15, 0);
            var vm = new CompetitiveMatchViewModel(fixture);
            Assert.AreEqual(16, vm.Matches.Count);
            var saved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            vm.Dirty.ValueChanged += () => { if (vm.Dirty.Value) saved.TrySetResult(true); };
            for (int i = 0; i < 4; i++)
            {
                ((SinglePlayerInfo)vm.HomeTeam.Players[i]).ComputerNumber.Value = (101 + i).ToString();
                ((SinglePlayerInfo)vm.AwayTeam.Players[i]).ComputerNumber.Value = (201 + i).ToString();
            }
            vm.HomeCaptain.ComputerNumber.Value = "101";
            vm.AwayCaptain.ComputerNumber.Value = "201";
            vm.ChiefReferee.ComputerNumber.Value = "301";
            foreach (var game in vm.Matches)
            {
                foreach (var set in game.Sets.Take(3))
                {
                    set.LeftScore.Value = "11";
                    set.RightScore.Value = "5";
                }
            }
            await Task.WhenAny(saved.Task, Task.Delay(TimeSpan.FromSeconds(10)));
            Assert.IsTrue(saved.Task.IsCompleted, "Timed out waiting for the season 28 match file.");
            Assert.AreEqual(Winner.Home, vm.Score.Result.Value);
            Assert.IsNotNull(db.OfficialMatches[MatchId]);
            var (code, errors) = await new MatchUploader(false).Upload(vm);
            Assert.AreEqual(TabTErrorCode.NoError, code);
            Assert.IsFalse(errors.Any());
            var row = server.Uploads.Single().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Single(line => line.StartsWith("I;", StringComparison.Ordinal)).Split(';');
            Assert.AreEqual("28", row[1]);
            Assert.AreEqual(MatchId, row[2]);
            Assert.AreEqual("101,102,103,104", row[5]);
            Assert.AreEqual("201,202,203,204", row[6]);
            Assert.AreEqual("P" + string.Join(",", Enumerable.Repeat("5/5/5", 16)), row[7]);
            Assert.AreEqual("101,201,301,-", row[8]);
            AssertSeason(env.OpenProfile("TestClub"), 28, "2027-2028");
        }

        [TestMethod]
        public async Task FailedSeasonLookupPreservesLastSavedSeason()
        {
            using var env = new TestEnvironment();
            env.Server.SeasonFailuresRemaining = 1;
            var db = env.OpenProfile("TestClub");
            AssertSeason(db, 27, "2026-2027");
            try
            {
                Assert.IsFalse(await db.UpdateMatches(Home, null));
            }
            catch (IOException)
            {
                // Both a propagated lookup error and a reported failure must leave the profile intact.
            }
            Assert.AreEqual(1, env.Server.SeasonRequests);
            AssertSeason(env.OpenProfile("TestClub"), 27, "2026-2027");
            AssertSeason(db, 27, "2026-2027");
        }

        [TestMethod]
        public async Task CancelledUpdatePreservesLastSavedSeason()
        {
            using var env = new TestEnvironment(server: new Competition());
            var db = env.OpenProfile("TestClub");
            AssertSeason(db, 27, "2026-2027");
            Assert.IsFalse(await db.UpdateMatches(Home, null, (_, _) => db.CancelUpdate()));
            AssertSeason(env.OpenProfile("TestClub"), 27, "2026-2027");
            AssertSeason(db, 27, "2026-2027");
        }
    }
}
