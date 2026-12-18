using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Connector;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.ScoreSheet.Model.Database.Updater;
using PieterP.ScoreSheet.TestInfrastructure;

namespace PieterP.ScoreSheet.IntegrationTests
{
    [TestClass]
    [TestCategory("Season27")]
    public class RecordedConnectorTests
    {
        private static readonly TabTSeason Season = new TabTSeason(27, "2026-2027", true);
        private static string? Field(XElement body, string name) =>
            body.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

        // Replay one real fixture and its two clubs. Narrow the season-wide replies
        // to the requested division so the updater cannot import unrelated teams.
        private static byte[] Recorded(string action, XElement request)
        {
            string root = FixtureRepository.PathFor("TabT", "27");
            string club = Field(request, "Club") ?? "A176";
            if (action == "GetMembers")
                return File.ReadAllBytes(Path.Combine(root, club, "GetMembers-37.xml"));
            if (action == "GetMatches" || action == "GetClubTeams")
                root = Path.Combine(root, "A176");
            var document = XDocument.Load(Path.Combine(root, action + ".xml"));
            void Filter(string entry, string count, Func<XElement, bool> include)
            {
                var rows = document.Descendants().Where(e => e.Name.LocalName == entry).ToArray();
                var kept = rows.Where(include).ToList();
                rows.Except(kept).Remove();
                document.Descendants().Single(e => e.Name.LocalName == count).Value = kept.Count.ToString();
            }
            switch (action)
            {
                case "GetClubs":
                    Filter("ClubEntries", "ClubCount", e => Field(e, "UniqueIndex") is "A176" or "Vl-B293");
                    break;
                case "GetClubTeams":
                    Filter("TeamEntries", "TeamCount", e => Field(e, "DivisionId") == "9695");
                    break;
                case "GetMatches":
                    var id = Field(request, "MatchId") ?? "SH01/002";
                    Filter("TeamMatchesEntries", "MatchCount", e => Field(e, "MatchId") == id);
                    break;
                case "GetDivisions":
                    var level = Field(request, "Level");
                    Filter("DivisionEntries", "DivisionCount", e => level == null || Field(e, "Level") == level);
                    break;
            }
            return Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting));
        }

        [TestMethod]
        public async Task ClubUpdatePopulatesCalendarAndSurvivesAProfileExport()
        {
            using var env = new TestEnvironment();
            using var replay = new RecordedTabT(Recorded);
            var season = new Season { Id = 27, Name = "2026-2027" };
            var db = env.Database;
            db.Settings.HomeClubId.Value = "A176";
            db.Settings.HomeClub.Value = "Sokah";
            Assert.IsTrue(await db.UpdateClubs(season));
            var club = db.Clubs["A176"];
            Assert.IsNotNull(club);
            Assert.IsTrue(club.Venues!.Count > 0);
            Assert.AreEqual(2, db.Clubs.Count());
            Assert.IsTrue(await db.UpdateMatches(club, season, null));
            var fixture = db.MatchStartInfo["SH01/002"];
            Assert.IsNotNull(fixture);
            Assert.AreEqual("Sokah", fixture.HomeTeam);
            Assert.AreEqual("Diest", fixture.AwayTeam);
            Assert.AreEqual(8, fixture.MatchSystemId);
            Assert.AreEqual(37, fixture.PlayerCategory);
            Assert.AreEqual(true, fixture.Super);
            Assert.AreEqual(new DateTime(2026, 9, 21), fixture.WeekStart);
            Assert.AreEqual("20:00", fixture.StartHour);
            Assert.AreEqual(1, db.MatchStartInfo.GetMatchesAtDate(new DateTime(2026, 9, 24), true, false).Count());

            var file = Path.Combine(env.Root, "club.ssjsu");
            db.Export(file);
            var copy = env.OpenProfile("Copy");
            copy.Import(file);
            copy = env.OpenProfile("Copy");
            Assert.AreEqual("A176", copy.Settings.HomeClubId.Value);
            Assert.AreEqual(27, copy.Settings.CurrentSeason.Value?.Id);
            Assert.AreEqual(fixture.AwayClub, copy.MatchStartInfo["SH01/002"]?.AwayClub);
            Assert.AreEqual(club.LongName, copy.Clubs["A176"]?.LongName);
            Assert.IsNotNull(copy.PlayerCategories[37]);
            Assert.IsTrue(copy.Members.ContainsKey("Vl-B293", 37));
        }

        [TestMethod]
        public async Task CancelledRefreshPreservesPreviouslySavedClubs()
        {
            using var env = new TestEnvironment();
            using var replay = new RecordedTabT(Recorded);
            Assert.IsTrue(await env.Database.UpdateClubs(null));
            var updater = new TabTUpdater();
            Assert.IsFalse(await updater.UpdateClubs(new CancellationToken(true), null));
            Assert.AreEqual(2, env.OpenProfile("TestClub").Clubs.Count());
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task MatchLookupSendsTheRequestedSeasonAndReturnsIndividualPlayers(bool vttl)
        {
            using var env = new TestEnvironment();
            using var replay = new RecordedTabT(Recorded, vttl);
            var match = await replay.Connector.GetMatchDetails("A176", "SH01/002", Season);
            Assert.IsNotNull(match);
            Assert.AreEqual("Vl-B293", match.AwayClub);
            Assert.AreEqual(1, match.VenueId);
            Assert.IsNotNull(match.Details);
            Assert.AreEqual(1, match.Details.HomeScore);
            Assert.AreEqual(5, match.Details.AwayScore);
            Assert.AreEqual(3, match.Details.HomePlayers!.Length);
            var request = replay.Requests.Single();
            Assert.AreEqual("27", Field(request, "Season"));
            Assert.AreEqual("A176", Field(request, "Club"));
            Assert.AreEqual("true", Field(request, "WithDetails"));
            Assert.IsNull(await replay.Connector.GetMatchDetails("A176", "MISSING", Season));
        }

        [TestMethod]
        public async Task ReferenceTablesAreConvertedAndSeasonsAreCached()
        {
            using var env = new TestEnvironment();
            using var replay = new RecordedTabT(Recorded);
            var connector = replay.Connector;
            var seasons = await connector.GetSeasonsAsync();
            Assert.AreEqual(27, seasons.Single(s => s.IsCurrent).Id);
            await connector.GetSeasonsAsync();
            Assert.AreEqual(1, replay.Requests.Count);
            var systems = await connector.GetMatchSystemsAsync();
            var system = systems.Single(x => x.UniqueIndex == 2);
            Assert.AreEqual(11, system.PointCount);
            Assert.AreEqual(3, system.SetCount);
            Assert.IsTrue(system.MatchDefinitions.Any());
            var categories = await connector.GetPlayerCategoriesAsync(Season);
            Assert.AreEqual("Seniors Heren", categories.Single(c => c.UniqueIndex == 37).Name);
            Assert.IsTrue(categories.Any(c => c.IsGroup));
            var division = (await connector.GetDivisions(TabTDivisionRegion.Super, Season)).Single(d => d.Id == 9695);
            Assert.AreEqual(8, division.MatchSystemId);
            Assert.AreEqual(37, division.PlayerCategory);
            var matches = await connector.GetMatches(division.Id, Season, "01");
            Assert.AreEqual("SH01/002", matches.Single().MatchId);
            Assert.AreEqual("01", Field(replay.Requests.Last(), "WeekName"));
        }

        [TestMethod]
        public async Task ExtendedMemberInformationRequiresCredentials()
        {
            using var env = new TestEnvironment();
            using var replay = new RecordedTabT(Recorded);
            var connector = replay.Connector;
            Assert.IsTrue(connector.IsAnonymous);
            var members = await connector.GetMembers("A176", 37, Season, true);
            Assert.IsTrue(members.Any(m => m.Position == 1));
            Assert.IsNull(Field(replay.Requests.Last(), "ExtendedInformation"));
            connector.SetDefaultCredentials("example", "synthetic");
            Assert.IsFalse(connector.IsAnonymous);
            await connector.GetMembers("A176", 37, Season, true);
            Assert.AreEqual("true", Field(replay.Requests.Last(), "ExtendedInformation"));
            connector.SetDefaultCredentials("", null);
            Assert.IsTrue(connector.IsAnonymous);
        }
    }
}
