using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Model.Database;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.Shared.Services;

namespace PieterP.ScoreSheet.Model.Tests
{
    [TestClass]
    public class PersistenceTests
    {
        [TestMethod]
        public void OfficialAndBackupStoresSurviveReopeningIndependently()
        {
            using var env = new TestEnvironment();
            var match = FixtureRepository.LoadMatch("Partial");
            env.Database.OfficialMatches[match.UniqueId] = match;
            match.Comments = "Unsaved edit";
            env.Database.MatchBackup[match.UniqueId] = match;
            var db = env.OpenProfile("TestClub");
            Assert.AreEqual(Path.Combine(env.Root, "profiles", "TestClub", "official", "27"), db.OfficialMatchesPath);
            var official = db.OfficialMatches[match.UniqueId];
            Assert.IsNotNull(official);
            Assert.AreEqual("Équipe • ploeg", official.Comments);
            Assert.AreEqual("15", official.Results![0].Sets[2].LeftScore);
            Assert.AreEqual("1001", official.HomePlayers![0].ComputerNumber);
            Assert.AreEqual("Unsaved edit", db.MatchBackup[match.UniqueId]?.Comments);
            db.MatchBackup[match.UniqueId] = null;
            Assert.IsNull(db.MatchBackup[match.UniqueId]);
            Assert.AreEqual(1, db.OfficialMatches.MatchIds.Count());
        }

        [TestMethod]
        public void ProfilesWithIdenticalFixtureIdsDoNotShareScoresOrSettings()
        {
            using var env = new TestEnvironment();
            env.Database.Settings.HomeClubId.Value = "A176";
            env.Database.OfficialMatches["X"] = new Match { UniqueId = "X", Comments = "A" };
            var other = env.OpenProfile("Other");
            Assert.IsNull(other.OfficialMatches["X"]);
            other.Settings.HomeClubId.Value = "LK084";
            other.OfficialMatches["X"] = new Match { UniqueId = "X", Comments = "B" };
            var first = env.OpenProfile("TestClub");
            Assert.AreEqual("A176", first.Settings.HomeClubId.Value);
            Assert.AreEqual("A", first.OfficialMatches["X"]?.Comments);
        }

        [TestMethod]
        public void ExplicitFoldersOverrideDefaultLayoutAndInvalidBackupFallsBackInsideProfile()
        {
            using var env = new TestEnvironment();
            var file = Path.Combine(env.Root, "file");
            File.WriteAllText(file, "unchanged");
            var directory = Path.Combine(env.Root, "results");
            var db = new DatabaseManager("Other", env.Root, directory, file);
            ServiceLocator.RegisterInstance(db);
            Assert.AreEqual(directory, db.OfficialMatchesPath);
            Assert.AreEqual(Path.Combine(env.Root, "profiles", "Other", "backup"), db.BackupPath);
            db.OfficialMatches["fixture"] = new Match { UniqueId = "fixture" };
            Assert.IsTrue(File.Exists(Path.Combine(directory, "fixture.ssjs")));
            Assert.AreEqual("unchanged", File.ReadAllText(file));
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("null")]
        [DataRow("{")]
        [DataRow("{\"Results\":[")]
        public void BrokenFilesAreNotRewrittenOnLoad(string content)
        {
            using var env = new TestEnvironment();
            var path = Path.Combine(env.Root, "broken.ssjs");
            File.WriteAllText(path, content);
            Assert.IsNull(Match.FromFile(path));
            Assert.AreEqual(content, File.ReadAllText(path));
        }

        [TestMethod]
        public void LockedFileReportsFailureAndCanBeSavedAfterUnlocking()
        {
            using var env = new TestEnvironment();
            var path = Path.Combine(env.Root, "locked.ssjs");
            var match = new MatchBuilder().Build();
            using (File.Open(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                Assert.IsFalse(Match.ToFile(match, path));
            Assert.IsTrue(env.Log.Entries.Any(e => e.Type == LogType.Exception));
            Assert.IsTrue(Match.ToFile(match, path));
            Assert.AreEqual(match.MatchId, Match.FromFile(path)?.MatchId);
        }

        [TestMethod]
        public void CleanupRemovesOnlyTheNestedTestDirectory()
        {
            using var outer = new TestEnvironment();
            string path;
            using (var inner = new TestEnvironment())
            {
                path = inner.Root;
                Assert.AreNotEqual(outer.Root, path);
                Assert.AreSame(inner.Database, DatabaseManager.Current);
            }
            Assert.IsFalse(Directory.Exists(path));
            Assert.IsTrue(Directory.Exists(outer.Root));
            Assert.AreSame(outer.Database, DatabaseManager.Current);
        }
    }
}
