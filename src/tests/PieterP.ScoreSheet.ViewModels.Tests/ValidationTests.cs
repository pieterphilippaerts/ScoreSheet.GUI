using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Model.Database;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.ScoreSheet.Model.Database.Enums;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.ScoreSheet.ViewModels.Score;
using PieterP.ScoreSheet.ViewModels.Score.Validations;
using PieterP.Shared.Services;
using Player = PieterP.ScoreSheet.Model.Database.Entities.PlayerInfo;
using Person = PieterP.ScoreSheet.Model.Database.Entities.PersonInfo;
using static PieterP.ScoreSheet.Localization.Errors;

namespace PieterP.ScoreSheet.ViewModels.Tests
{
    [TestClass]
    public class ValidationTests
    {
        private static void SeedRoster(TestEnvironment env)
        {
            var category = env.Database.PlayerCategories.Default;
            var lists = new[]
            {
                new MemberList { ClubId = "A176", Category = category, Entries = new List<Member> {
                    new Member { ComputerNumber = 101, Firstname = "J", Lastname = "V", Position = 2, RankIndex = 5, Ranking = "B4" }
                }},
                new MemberList { ClubId = "Vl-B293", Category = category, Entries = new List<Member> {
                    new Member { ComputerNumber = 202, Firstname = "L", Lastname = "P" }
                }}
            };
            File.WriteAllText(Path.Combine(env.Database.ActiveProfilePath, "members.ssjs"), DataSerializer.Serialize(lists));
        }

        [TestMethod]
        [DataRow("V J", "101", "2", "5", "B4", true)]
        [DataRow("v j", "101", "2", "5", "B4", true)]
        [DataRow("", "101", "2", "5", "B4", false)]
        [DataRow("V J", "x", "2", "5", "B4", false)]
        [DataRow("V J", "101", "-1", "5", "B4", false)]
        [DataRow("V J", "101", "2", "", "B4", false)]
        [DataRow("V J", "101", "2", "5", "", false)]
        [DataRow("V J", "404", "2", "5", "B4", false)]
        [DataRow("J V", "101", "2", "5", "B4", false)]
        [DataRow("V J", "101", "3", "5", "B4", false)]
        [DataRow("V J", "101", "2", "6", "B4", false)]
        [DataRow("V J", "101", "2", "5", "C4", false)]
        public void PlayerMustMatchTheRegisteredRoster(string name, string number, string position, string index, string ranking, bool valid)
        {
            using var env = new TestEnvironment();
            SeedRoster(env);
            var vm = new MatchBuilder().Configure(m =>
            {
                m.PlayerCategory = env.Database.PlayerCategories.Default;
                m.HomePlayers = new List<Player> { new Player
                    { Name = name, ComputerNumber = number, Position = position, Index = index, Ranking = ranking } };
            }).Open();
            var rule = new PlayerValidation("Home 1", v => (SinglePlayerInfo)v.HomeTeam.Players[0]);
            Assert.AreEqual(valid, rule.Run(vm) == null);
        }

        [TestMethod]
        [DataRow("-", false, "?", "", true)]
        [DataRow("-", false, "101", "", false)]
        [DataRow("-", false, "?", "V J", false)]
        [DataRow("A176", true, "?", "", true)]
        [DataRow("A176", true, "?", "V J", false)]
        public void ByeAndForfeitPlaceholdersCannotContainPlayerData(string id, bool forfeit, string number, string name, bool valid)
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().Configure(m =>
            {
                m.HomeClub = id;
                m.HomeTeamForfeit = forfeit;
                m.HomePlayers = new List<Player> { new Player { ComputerNumber = number, Name = name } };
            }).Open();
            Assert.AreEqual(valid, new PlayerValidation("H", v => (SinglePlayerInfo)v.HomeTeam.Players[0]).Run(vm) == null);
        }

        [TestMethod]
        [DataRow("101", true, false, false)]
        [DataRow("101", true, true, true)]
        [DataRow("202", true, false, false)]
        [DataRow("202", false, false, true)]
        [DataRow("303", true, false, true)]
        public void RefereeEligibilityDependsOnClubAndCaptainRole(string number, bool official, bool captain, bool valid)
        {
            using var env = new TestEnvironment();
            SeedRoster(env);
            var vm = new MatchBuilder().Configure(m =>
            {
                m.IsOfficial = official;
                m.HomePlayers = new List<Player> { new Player { ComputerNumber = "101" } };
                m.HomeCaptain = new Person { ComputerNumber = captain ? "101" : "102" };
                m.ChiefReferee = new Person { Name = "Referee", ComputerNumber = number };
            }).Open();
            Assert.AreEqual(valid, new ChiefRefereeValidValidation().Run(vm) == null);
        }

        [TestMethod]
        [DataRow("17/10/2026", true, false)]
        [DataRow("17/10/2026", false, false)]
        [DataRow("16/10/2026", true, true)]
        public void RefereeAvailabilityIncludesOtherSavedSheets(string date, bool playsAtHome, bool available)
        {
            using var env = new TestEnvironment();
            SeedRoster(env);
            env.Database.Settings.HomeClubId.Value = "A176";
            var other = new MatchBuilder().Configure(m =>
            {
                m.MatchId = m.UniqueId = "OTHER";
                m.Date = date;
                m.IsOfficial = true;
                var players = new List<Player> { new Player { ComputerNumber = "101" } };
                if (playsAtHome) m.HomePlayers = players;
                else m.AwayPlayers = players;
            }).Build();
            env.Database.OfficialMatches[other.UniqueId] = other;
            var calendar = new[] { new MatchStartInfo { MatchId = other.MatchId, HomeClub = other.HomeClub, Date = date } };
            File.WriteAllText(Path.Combine(env.Database.ActiveProfilePath, "matchinfo.ssjs"), DataSerializer.Serialize(calendar));
            env.OpenProfile("TestClub");
            var vm = new MatchBuilder().Configure(m =>
            {
                m.IsOfficial = true;
                m.ChiefReferee = new Person { Name = "Referee", ComputerNumber = "101" };
            }).Open();
            var error = new ChiefRefereeValidValidation().Run(vm);
            if (available) Assert.IsNull(error);
            else Assert.AreEqual(PieterP.ScoreSheet.Localization.Safe.Format(Validation_ChiefRefereeNotAvailable, "Home A - Away A"), error);
        }

        [TestMethod]
        [DataRow(Level.Super, "", false)]
        [DataRow(Level.Super, "101", true)]
        [DataRow(Level.Super, "202", false)]
        [DataRow(Level.Provincial, "", true)]
        [DataRow(Level.Provincial, "bad", false)]
        public void RoomCommissionerMustBelongToHomeClub(Level level, string number, bool accepted)
        {
            using var env = new TestEnvironment();
            SeedRoster(env);
            var vm = new MatchBuilder().Configure(m =>
            {
                m.Level = level;
                m.PlayerCategory = env.Database.PlayerCategories.Men;
                m.RoomCommissioner = new Person { ComputerNumber = number };
            }).Open();
            Assert.AreEqual(accepted, new RoomCommissionerNumberValidation().Run(vm) == null);
            Assert.AreEqual(level == Level.Super, new RoomCommissionerNameValidation().Run(vm) != null);
            Assert.AreEqual(level == Level.Super, new LevelValidation().Run(vm) != null);
        }

        [TestMethod]
        [DataRow("3", "1", Level.National, false)]
        [DataRow("3", "1", Level.Super, true)]
        [DataRow("1", "1", Level.Regional, true)]
        [DataRow("1", "10", Level.Provincial, true)]
        public void LineupOrderFollowsStrengthIndicesExceptInSuper(string first, string second, Level level, bool valid)
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().Configure(m =>
            {
                m.Level = level;
                m.HomePlayers = new List<Player> { new Player { Index = first }, new Player { Index = second } };
            }).Open();
            Assert.AreEqual(valid, new TeamIndexValidation("Home", v => v.HomeTeam).Run(vm) == null);
        }

        [TestMethod]
        [DataRow("", false, false)]
        [DataRow("25:10", false, false)]
        [DataRow("20u15", false, true)]
        [DataRow("19:30", false, true)]
        [DataRow("", true, true)]
        public void TimesAreRequiredOnlyForPlayedMatches(string time, bool forfeit, bool valid)
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().Configure(m =>
            {
                m.StartHour = m.EndHour = time;
                m.HomeTeamForfeit = forfeit;
            }).Open();
            Assert.AreEqual(valid, new StartHourValidation().Run(vm) == null);
            Assert.AreEqual(valid, new EndHourValidation().Run(vm) == null);
        }

        [TestMethod]
        [DataRow(true, false, false, false)]
        [DataRow(true, true, true, false)]
        [DataRow(true, true, false, true)]
        [DataRow(true, false, true, true)]
        [DataRow(false, false, false, true)]
        public void OfficialSheetsRequireExactlyOneCategoryAndCompetitionType(bool official, bool first, bool second, bool valid)
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().Configure(m =>
            {
                m.IsOfficial = official;
                m.Men = m.Interclub = first;
                m.Women = m.Cup = second;
            }).Open();
            Assert.AreEqual(valid, new GenderValidation().Run(vm) == null);
            Assert.AreEqual(valid, new MatchTypeValidation().Run(vm) == null);
        }

        [TestMethod]
        [DataRow("Home A", "1A", "TEST/007", true)]
        [DataRow("Changed", "2B", "TEST/008", false)]
        public void FixtureIdentityComesFromTheOfficialCalendar(string team, string series, string id, bool valid)
        {
            using var env = new TestEnvironment();
            var calendar = new[] { new MatchStartInfo { MatchId = "TEST/007", HomeTeam = "Home A", AwayTeam = "Away A", Series = "1A" } };
            File.WriteAllText(Path.Combine(env.Database.ActiveProfilePath, "matchinfo.ssjs"), DataSerializer.Serialize(calendar));
            var vm = new MatchBuilder().Configure(m =>
            {
                m.UniqueId = "TEST/007";
                m.MatchId = id;
                m.Series = series;
                m.HomeTeam = team;
            }).Open();
            Assert.AreEqual(valid, new TeamNameValidation("H", v => v.HomeTeam.Name).Run(vm) == null);
            Assert.AreEqual(valid, new SeriesValidation().Run(vm) == null);
            Assert.AreEqual(valid, new MatchIdValidation().Run(vm) == null);
        }

        [TestMethod]
        public void AggregatedErrorsIncludeMissingFieldsAndAnIncompleteScore()
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().Configure(m => { m.MatchId = ""; m.Date = ""; }).Open();
            var errors = new MatchValidator().Validate(vm);
            Assert.IsNotNull(errors);
            foreach (var expected in new[] { Validation_NoDate, Validation_NoAddress, Validation_NoMatchId, Validation_NoSeries, Validation_ScoreIncomplete })
                Assert.IsTrue(errors.Contains(expected), expected);
            Assert.IsFalse(env.Log.Entries.Any(e => e.Type == LogType.Exception));
        }
    }
}
