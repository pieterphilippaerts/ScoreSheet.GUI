using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Connector;
using PieterP.ScoreSheet.Model.Database;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.ScoreSheet.ViewModels.Score;
using PieterP.ScoreSheet.ViewModels.Score.Export;
using TabTService;
using Player = PieterP.ScoreSheet.Model.Database.Entities.PlayerInfo;
using Person = PieterP.ScoreSheet.Model.Database.Entities.PersonInfo;

namespace PieterP.ScoreSheet.IntegrationTests
{
    [TestClass]
    [TestCategory("Season27")]
    public class SeasonReplayTests
    {
        private static readonly string[] Clubs = { "A176", "BBW165", "LK084", "OVL088", "Vl-B293" };
        private static readonly ConcurrentDictionary<string, TeamMatchEntryType[]> Cache = new();

        private static TeamMatchEntryType[] Entries(string club) => Cache.GetOrAdd(club, id =>
            FixtureRepository.ReadResponse<GetMatchesResponse>(
                FixtureRepository.PathFor("TabT", "27", id, "GetMatches.xml")).TeamMatchesEntries);

        private static bool HasPointScores(TeamMatchEntryType entry)
        {
            var results = entry.MatchDetails?.IndividualMatchResults;
            return results != null && results.Length > 0 && results.All(r => !string.IsNullOrEmpty(r.Scores));
        }

        [TestMethod]
        [DataRow("A176", 271, 135, 123)]
        [DataRow("BBW165", 865, 420, 198)]
        [DataRow("LK084", 314, 102, 86)]
        [DataRow("OVL088", 350, 162, 148)]
        [DataRow("Vl-B293", 261, 154, 109)]
        public void CaptureContainsBothPlayedAndUpcomingFixtures(string club, int total, int scored, int complete)
        {
            var rows = Entries(club);
            Assert.AreEqual(total, rows.Length);
            Assert.AreEqual(scored, rows.Count(m => !string.IsNullOrEmpty(m.Score)));
            Assert.AreEqual(complete, rows.Count(HasPointScores));
            var teams = FixtureRepository.ReadResponse<GetClubTeamsResponse>(
                FixtureRepository.PathFor("TabT", "27", club, "GetClubTeams.xml"));
            Assert.IsTrue(teams.TeamEntries.Length > 0);
        }

        public static IEnumerable<object[]> ScoredMatches()
        {
            foreach (var club in Clubs)
            {
                var entries = Entries(club);
                for (int i = 0; i < entries.Length; i++)
                    if (HasPointScores(entries[i]))
                        yield return new object[] { club, i, entries[i].MatchId };
            }
        }

        [TestMethod]
        [DataRow("A176", 115)]
        [DataRow("BBW165", 398)]
        [DataRow("LK084", 178)]
        [DataRow("OVL088", 168)]
        [DataRow("Vl-B293", 91)]
        public void ScheduledFixturesRemainUnplayedInTheMatchCalendar(string club, int expected)
        {
            using var env = new TestEnvironment();
            env.Database.Settings.HomeClubId.Value = club;
            var scheduled = Entries(club).Where(m => string.IsNullOrEmpty(m.Score) &&
                !m.IsHomeForfeited && !m.IsAwayForfeited && !string.IsNullOrEmpty(m.MatchId) && m.DateSpecified &&
                !MatchStartInfo.IsByeIndex(m.HomeClub) && !MatchStartInfo.IsByeIndex(m.AwayClub) &&
                (m.MatchDetails?.IndividualMatchResults?.Length ?? 0) == 0).ToArray();
            Assert.AreEqual(expected, scheduled.Length);
            var fixtures = scheduled.Select(m => new MatchStartInfo
            {
                MatchId = m.MatchId, HomeClub = m.HomeClub, AwayClub = m.AwayClub,
                HomeTeam = m.HomeTeam, AwayTeam = m.AwayTeam, MatchSystemId = int.Parse(m.MatchDetails.MatchSystem),
                Date = m.Date.ToString("dd'/'MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture),
                IsOfficial = true
            }).ToArray();
            File.WriteAllText(Path.Combine(env.Database.ActiveProfilePath, "matchinfo.ssjs"), DataSerializer.Serialize(fixtures));
            var calendar = env.Database.MatchStartInfo;
            foreach (var day in scheduled.GroupBy(m => m.Date.Date))
            {
                var matches = calendar.GetMatchesAtDate(day.Key, false, false).ToList();
                CollectionAssert.AreEquivalent(day.Select(m => m.MatchId).ToArray(), matches.Select(m => m.MatchId).ToArray());
                CollectionAssert.AreEquivalent(day.Where(m => m.HomeClub == club).Select(m => m.MatchId).ToArray(),
                    calendar.GetMatchesAtDate(day.Key, true, false).Select(m => m.MatchId).ToArray());
                foreach (var fixture in matches)
                {
                    var vm = new CompetitiveMatchViewModel(fixture);
                    Assert.AreEqual(Winner.Incomplete, vm.Score.Result.Value, fixture.MatchId);
                    Assert.AreEqual("", vm.EndHour.Value);
                    Assert.IsNull(env.Database.OfficialMatches[fixture.MatchId]);
                }
            }
        }

        private static MatchBuilder Reconstruct(TeamMatchEntryType row)
        {
            var details = row.MatchDetails;
            var builder = new MatchBuilder().Configure(m =>
            {
                m.MatchSystemId = int.Parse(details.MatchSystem);
                m.HomeClub = row.HomeClub;
                m.AwayClub = row.AwayClub;
                m.HomeTeam = row.HomeTeam;
                m.AwayTeam = row.AwayTeam;
                m.UniqueId = m.MatchId = row.MatchId;
                m.Date = row.Date.ToString("dd/MM/yyyy");
            });

            foreach (var result in details.IndividualMatchResults)
                builder.WithResult(int.Parse(result.Position), result.Scores.Split(',').Select(DecodeSet).ToArray());
            return builder;
        }

        [TestMethod]
        [DynamicData(nameof(ScoredMatches))]
        public void RecalculatePlayedScoreAndExportSets(string club, int index, string id)
        {
            using var env = new TestEnvironment();
            var row = Entries(club)[index];
            Assert.AreEqual(id, row.MatchId);
            var details = row.MatchDetails;
            var results = details.IndividualMatchResults.OrderBy(r => int.Parse(r.Position)).ToArray();
            var vm = Reconstruct(row).Open();
            Assert.AreEqual(results.Length, vm.Matches.Count);
            // Administrative rulings can change the published score after play.
            Assert.AreEqual(details.HomeScore, vm.Score.HomeMatchesWon.Value.ToString());
            Assert.AreEqual(details.AwayScore, vm.Score.AwayMatchesWon.Value.ToString());
            Assert.IsFalse(vm.Score.Result.Value == Winner.Error || vm.Score.Result.Value == Winner.Incomplete);
            for (int i = 0; i < results.Length; i++)
            {
                Assert.AreEqual(results[i].HomeSetCount, vm.Matches[i].HomeSets.Value, $"Home, game {i + 1}");
                Assert.AreEqual(results[i].AwaySetCount, vm.Matches[i].AwaySets.Value, $"Away, game {i + 1}");
            }
            var expected = results.Select(r => string.Join("/", r.Scores.Split(',').Select(s => s.Split('|')[1])));
            var csv = new CsvExporter().Export(vm);
            StringAssert.Contains(csv, ";P" + string.Join(",", expected) + ";");

            var saved = new MatchExporter().ToMatch(vm);
            env.Database.OfficialMatches[id] = saved;
            var restored = env.Database.OfficialMatches[id];
            Assert.IsNotNull(restored);
            var reopened = new CompetitiveMatchViewModel(restored, null);
            Assert.AreEqual(csv, new CsvExporter().Export(reopened));
        }

        private static bool HasFourPlayersPerSide(TeamMatchEntryType row)
        {
            bool FullTeam(TeamMatchPlayerEntryType[]? team) =>
                team != null && team.Select(p => p.Position).SequenceEqual(new[] { "1", "2", "3", "4" }) &&
                team.All(p => int.TryParse(p.UniqueIndex, out _));
            var d = row.MatchDetails;
            return HasPointScores(row) && d.MatchSystem == "2" && d.IndividualMatchResults.Length == 16 &&
                FullTeam(d.HomePlayers?.Players) && FullTeam(d.AwayPlayers?.Players) &&
                int.TryParse(d.HomeCaptain, out _) && int.TryParse(d.AwayCaptain, out _) && int.TryParse(d.Referee, out _);
        }

        [TestMethod]
        [DataRow("A176", 103)]
        [DataRow("BBW165", 157)]
        [DataRow("LK084", 86)]
        [DataRow("OVL088", 114)]
        [DataRow("Vl-B293", 87)]
        public async Task SubmitRecordedLineupsAndScoresToOfflineConnector(string club, int count)
        {
            using var env = new TestEnvironment();
            env.Database.Settings.HomeClubId.Value = club;
            var fixtures = Entries(club).Where(HasFourPlayersPerSide).ToArray();
            Assert.AreEqual(count, fixtures.Length);
            var uploader = new MatchUploader(false);
            foreach (var row in fixtures)
            {
                var d = row.MatchDetails;
                var vm = Reconstruct(row).Configure(m =>
                {
                    m.IsOfficial = true;
                    m.HomePlayers = d.HomePlayers.Players.Select(p => new Player { ComputerNumber = p.UniqueIndex }).ToList();
                    m.AwayPlayers = d.AwayPlayers.Players.Select(p => new Player { ComputerNumber = p.UniqueIndex }).ToList();
                    m.HomeCaptain = new Person { ComputerNumber = d.HomeCaptain };
                    m.AwayCaptain = new Person { ComputerNumber = d.AwayCaptain };
                    m.ChiefReferee = new Person { ComputerNumber = d.Referee };
                }).Open();
                vm.Dirty.Value = true;
                var (code, errors) = await uploader.Upload(vm);
                Assert.AreEqual(TabTErrorCode.NoError, code, row.MatchId);
                Assert.IsFalse(errors.Any());
                Assert.AreEqual(UploadStatus.Uploaded, vm.UploadStatus.Value);
                var lines = env.Server.Uploads.Single().Split(new[] { "\r\n" }, StringSplitOptions.None);
                env.Server.Uploads.Clear();
                Assert.AreEqual(3, lines.Length, row.MatchId);
                Assert.AreEqual("", lines[2]);
                var scores = d.IndividualMatchResults.OrderBy(r => int.Parse(r.Position))
                    .Select(r => string.Join("/", r.Scores.Split(',').Select(s => s.Split('|')[1])));
                // Times are the builder's fixed values. No commissioner is reconstructed.
                var expected = new[]
                {
                    "I", "27", row.MatchId, row.HomeClub.Replace("Vl-B", "VLB"), row.AwayClub.Replace("Vl-B", "VLB"),
                    string.Join(",", d.HomePlayers.Players.Select(p => p.UniqueIndex)),
                    string.Join(",", d.AwayPlayers.Players.Select(p => p.UniqueIndex)),
                    "P" + string.Join(",", scores), $"{d.HomeCaptain},{d.AwayCaptain},{d.Referee},-", "19:30,22:15"
                };
                var fields = lines[1].Split(';');
                Assert.AreEqual(expected.Length, fields.Length, row.MatchId);
                // Keep archived identifiers out of the assertion output.
                for (int i = 0; i < fields.Length; i++)
                    Assert.IsTrue(expected[i] == fields[i], $"{row.MatchId}, CSV field {i + 1}");
            }
            Assert.AreEqual(count, env.Database.Settings.SuccessfulUploads.Value);
        }

        // TabT encodes set number and the loser's points. Preserve the sign of "-0".
        private static string DecodeSet(string encoded)
        {
            var value = encoded.Split('|')[1];
            int loser = Math.Abs(int.Parse(value));
            int winner = Math.Max(11, loser + 2);
            return value.StartsWith("-", StringComparison.Ordinal) ? $"{loser}:{winner}" : $"{winner}:{loser}";
        }

        [TestMethod]
        [DataRow("A176", 108)]
        [DataRow("BBW165", 272)]
        [DataRow("LK084", 94)]
        [DataRow("OVL088", 96)]
        [DataRow("Vl-B293", 93)]
        public async Task RosterRefreshPersistsRenumberedEligibleMembers(string club, int expected)
        {
            using var env = new TestEnvironment();
            var response = FixtureRepository.ReadResponse<GetMembersResponse>(
                FixtureRepository.PathFor("TabT", "27", club, "GetMembers-37.xml"));
            env.Server.Members = response.MemberEntries
                .Where(m => int.TryParse(m.Position, out _) && int.TryParse(m.UniqueIndex, out _))
                .Select(m => new TabTMember(m.FirstName, m.LastName, int.Parse(m.UniqueIndex),
                    int.Parse(m.Position), m.Ranking, null, m.Status)).ToArray();
            Assert.IsTrue(await env.Database.RefreshMemberList(club, 37));
            env.Database.Members.Save();
            var list = env.OpenProfile("TestClub").Members[club, 37];
            Assert.IsNotNull(list);
            Assert.AreEqual(expected, list.Entries!.Count);
            CollectionAssert.AreEqual(Enumerable.Range(1, expected).ToArray(),
                list.Entries.Select(m => m.Position!.Value).ToArray());
        }

        [TestMethod]
        public void AllRosterResponsesDeserializeAndRetainInitialsOnly()
        {
            var files = Directory.GetFiles(FixtureRepository.PathFor("TabT", "27"), "GetMembers-*.xml", SearchOption.AllDirectories);
            Assert.AreEqual(275, files.Length);
            int total = 0;
            foreach (var file in files)
            {
                var roster = FixtureRepository.ReadResponse<GetMembersResponse>(file);
                var members = roster.MemberEntries ?? Array.Empty<MemberEntryType>();
                Assert.AreEqual(int.Parse(roster.MemberCount), members.Length, file);
                foreach (var member in members)
                {
                    AssertInitial(member.FirstName);
                    AssertInitial(member.LastName);
                    total++;
                }
            }
            Assert.AreEqual(15431, total);
            foreach (var match in Clubs.SelectMany(Entries))
            {
                var home = match.MatchDetails?.HomePlayers?.Players ?? Array.Empty<TeamMatchPlayerEntryType>();
                var away = match.MatchDetails?.AwayPlayers?.Players ?? Array.Empty<TeamMatchPlayerEntryType>();
                foreach (var player in home.Concat(away))
                {
                    AssertInitial(player.FirstName);
                    AssertInitial(player.LastName);
                }
            }
        }

        private static void AssertInitial(string? name)
        {
            Assert.IsTrue(string.IsNullOrEmpty(name) || System.Text.RegularExpressions.Regex.IsMatch(name, @"^\p{L}\p{M}*$"),
                "Unexpected full name in a captured response.");
        }
    }
}
