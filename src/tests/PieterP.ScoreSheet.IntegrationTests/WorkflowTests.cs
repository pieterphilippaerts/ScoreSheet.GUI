using System;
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
using PieterP.ScoreSheet.ViewModels.Services;

namespace PieterP.ScoreSheet.IntegrationTests
{
    [TestClass]
    public class WorkflowTests
    {
        [TestMethod]
        [TestCategory("Autosave")]
        public async Task CompletingTheFinalGameUsesTheClockAndSavesTheBackup()
        {
            using var env = new TestEnvironment();
            var vm = new MatchBuilder().WithWins(9, 6)
                .WithResult(16, "4:11", "5:11", "6:")
                .Configure(m => m.EndHour = "").Open();
            Assert.AreEqual("", vm.EndHour.Value);
            Assert.IsFalse(vm.Dirty.Value);
            var saved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            vm.Dirty.ValueChanged += () => saved.TrySetResult(vm.Dirty.Value);
            env.Clock.Advance(TimeSpan.FromHours(3));
            vm.Matches[15].Sets[2].RightScore.Value = "11";
            // Dirty is currently published by the delayed save. Await it before disposing the scope.
            await Task.WhenAny(saved.Task, Task.Delay(TimeSpan.FromSeconds(10)));
            Assert.IsTrue(saved.Task.IsCompleted, "Timed out waiting for the delayed save.");
            Assert.IsTrue(await saved.Task);
            Assert.AreEqual(env.Clock.Now.ToString("HH:mm"), vm.EndHour.Value);
            var backup = env.Database.MatchBackup[vm.UniqueId];
            Assert.IsNotNull(backup);
            Assert.AreEqual(vm.EndHour.Value, backup.EndHour);
            Assert.AreEqual("11", backup.Results![15].Sets[2].RightScore);
            Assert.IsNull(env.Database.OfficialMatches[vm.UniqueId]);
            vm.Close();
            Assert.IsNull(env.Database.MatchBackup[vm.UniqueId]);
        }

        [TestMethod]
        public async Task SuccessfulUploadSendsOneBatchAndPersistsTheClubCounter()
        {
            using var env = new TestEnvironment();
            env.Database.Settings.HomeClubId.Value = "A176";
            var vm = new MatchBuilder().WithWins(9, 7).Configure(m => m.IsOfficial = true).Open();
            vm.Dirty.Value = true;
            var expected = new CsvExporter().Export(vm);
            var (code, errors) = await new MatchUploader(false).Upload(vm);
            Assert.AreEqual(TabTErrorCode.NoError, code);
            Assert.IsFalse(errors.Any());
            CollectionAssert.AreEqual(new[] { expected }, env.Server.Uploads);
            Assert.IsFalse(vm.Dirty.Value);
            Assert.AreEqual(UploadStatus.Uploaded, vm.UploadStatus.Value);
            Assert.AreEqual(MatchStatus.Uploaded, vm.MatchStatus.Value);
            var reopened = env.OpenProfile("TestClub");
            Assert.AreEqual(1, reopened.Settings.SuccessfulUploads.Value);
            Assert.AreEqual("A176", reopened.Settings.LatestUploadClubId.Value);
        }

        [TestMethod]
        [DataRow(TabTErrorCode.NetworkError)]
        [DataRow(TabTErrorCode.InvalidCredentials)]
        [DataRow(TabTErrorCode.DataError)]
        public async Task RejectedUploadKeepsUnsyncedWork(TabTErrorCode failure)
        {
            using var env = new TestEnvironment();
            env.Server.UploadResult = failure;
            var vm = new MatchBuilder().WithWins(9, 7).Open();
            vm.Dirty.Value = true;
            var result = await new MatchUploader(false).Upload(vm);
            Assert.AreEqual(failure, result.Item1);
            Assert.AreEqual(1, env.Server.Uploads.Count);
            Assert.IsTrue(vm.Dirty.Value);
            Assert.AreEqual(UploadStatus.Failed, vm.UploadStatus.Value);
            Assert.AreEqual(0, env.Database.Settings.SuccessfulUploads.Value);
        }

        [TestMethod]
        public async Task LoginFailureNeverSubmitsData()
        {
            using var env = new TestEnvironment();
            env.Server.LoginResult = TabTErrorCode.InvalidCredentials;
            var result = await new MatchUploader(false).Upload(new MatchBuilder().Open());
            Assert.AreEqual(TabTErrorCode.InvalidCredentials, result.Item1);
            Assert.AreEqual(0, env.Server.Uploads.Count);
        }

        [TestMethod]
        public async Task MemberRefreshFiltersInactivePlayersAndUsesTheScopedClock()
        {
            using var env = new TestEnvironment();
            env.Server.Members = new[] {
                new TabTMember("A", "A", 101, 1, "C0", 1, "A"),
                new TabTMember("B", "B", 102, 2, "C2", 2, "M"),
                new TabTMember("C", "C", 103, 3, "C4", 3, "S")
            };
            var db = env.Database;
            Assert.IsTrue(await db.RefreshMemberList("A176", 3));
            Assert.AreEqual(env.Clock.Now, db.Members["A176", 3]?.LastUpdated);
            Assert.IsNull(db.Members.FindMember("A176", 102));
            Assert.AreEqual(2, db.Members.FindMember("A176", 103)?.Position);
            Assert.IsTrue(await db.RefreshMemberList("A176", 3));
            Assert.AreEqual(1, env.Server.MemberRequests.Count);
            env.Clock.Advance(TimeSpan.FromDays(2));
            Assert.IsTrue(await db.RefreshMemberList("A176", 3));
            Assert.AreEqual(2, env.Server.MemberRequests.Count);
        }

        [TestMethod]
        public void EveningStartupRefreshesOnlyTodaysHomeFixture()
        {
            using var env = new TestEnvironment();
            env.Database.Settings.HomeClubId.Value = "A176";
            var fixtures = new[] {
                new MatchStartInfo { Date = "17/10/2026", HomeClub = "A176", AwayClub = "LK084", PlayerCategory = 3 },
                new MatchStartInfo { Date = "18/10/2026", HomeClub = "A176", AwayClub = "BBW165", PlayerCategory = 3 },
                new MatchStartInfo { Date = "17/10/2026", HomeClub = "OVL088", AwayClub = "A176", PlayerCategory = 3 }
            };
            File.WriteAllText(Path.Combine(env.Database.ActiveProfilePath, "matchinfo.ssjs"), DataSerializer.Serialize(fixtures));
            // All offline responses are completed tasks, so startup finishes synchronously.
            using var updater = new MemberListUpdater();
            CollectionAssert.AreEqual(new[] { ("A176", 3), ("LK084", 3) }, env.Server.MemberRequests);
            var reopened = env.OpenProfile("TestClub");
            Assert.IsTrue(reopened.Members.ContainsKey("LK084", 3));
            Assert.IsFalse(reopened.Members.ContainsKey("BBW165", 3));
        }
    }
}
