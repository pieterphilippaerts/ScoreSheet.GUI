using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Connector;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.ScoreSheet.ViewModels.Score;
using PieterP.ScoreSheet.ViewModels.Score.Export;
using static PieterP.ScoreSheet.IntegrationTests.RecordedTabT;
using Player = PieterP.ScoreSheet.Model.Database.Entities.PlayerInfo;
using Person = PieterP.ScoreSheet.Model.Database.Entities.PersonInfo;

namespace PieterP.ScoreSheet.IntegrationTests
{
    [TestClass]
    public class ResultSubmissionTests
    {
        // Written independently of CsvExporter. Game three is doubles. Losing an
        // away-won set without scoring a point must survive as negative zero.
        private const string Header = "C;Match result exported by Scoresheet, Copyright (c) PieterP.be\r\n";
        private const string YouthTeams = "I;27;Y01/001;A176;VLB293;101,102,1-2;201,202,1-2;";
        private const string YouthScores = "P0/-10/13/9,-0/-7/-10,5/-6/7/-8/10,6/-9/4/1,-3/-6/-8";
        private const string Officials = ";102,201,301,302;19:30,22:15";
        private const string Notes = ";\"Équipe A & B; 'OK'\\\\table\\nLine 2\"\r\n";
        private const string YouthRow = YouthTeams + YouthScores + Officials + Notes;
        private const string MenTeams = "I;27;M01/002;VLB293;A176;201,202,203,204;101,102,103,104;";
        private const string MenRow = MenTeams +
            "P4/7/10,4/7/10,4/7/10,4/7/10,4/7/10,4/7/10,4/7/10,4/7/10," +
            "-4/-7/-10,-4/-7/-10,-4/-7/-10,-4/-7/-10,-4/-7/-10,-4/-7/-10,-4/-7/-10,-4/-7/-10" +
            ";201,102,301,-;19:30,22:15\r\n";

        private static List<Player> Lineup(params string[] ids) =>
            ids.Select(id => new Player { ComputerNumber = id }).ToList();

        private static MatchBuilder Youth() => new MatchBuilder().Configure(m =>
        {
            m.IsOfficial = true;
            m.MatchSystemId = 6;
            m.MatchId = m.UniqueId = "Y01/001";
            m.HomePlayers = Lineup("101", "102");
            m.AwayPlayers = Lineup("201", "202");
            m.HomeCaptain = new Person { ComputerNumber = "102" };
            m.AwayCaptain = new Person { ComputerNumber = "201" };
            m.ChiefReferee = new Person { ComputerNumber = "301" };
            m.RoomCommissioner = new Person { ComputerNumber = "302" };
            m.Comments = "Équipe A & B; \"OK\"\\table\r\nLine 2";
        })
        .WithResult(1, "11:0", "10:12", "15:13", "11:9")
        .WithResult(2, "0:11", "7:11", "10:12")
        .WithResult(3, "11:5", "6:11", "11:7", "8:11", "12:10")
        .WithResult(4, "11:6", "9:11", "11:4", "11:1")
        .WithResult(5, "3:11", "6:11", "8:11");

        private static MatchBuilder Men() => new MatchBuilder().Configure(m =>
        {
            m.IsOfficial = true;
            m.MatchId = m.UniqueId = "M01/002";
            m.HomeClub = "Vl-B293";
            m.AwayClub = "A176";
            m.HomePlayers = Lineup("201", "202", "203", "204");
            m.AwayPlayers = Lineup("101", "102", "103", "104");
            m.HomeCaptain = new Person { ComputerNumber = "201" };
            m.AwayCaptain = new Person { ComputerNumber = "102" };
            m.ChiefReferee = new Person { ComputerNumber = "301" };
        }).WithWins(8, 8);

        private static byte[] UploadReply(string action, bool accepted)
        {
            if (action != "Upload") throw new InvalidOperationException(action);
            var result = new XElement(Api + "Result", accepted);
            return accepted ? Response(action, result) : Response(action, result,
                new XElement(Api + "ErrorLines", "Invalid lineup"), new XElement(Api + "ErrorLines", "Check game 3"));
        }

        private static void CheckRequest(XElement request, string expected)
        {
            Assert.AreEqual(Api + "UploadRequest", request.Name);
            Assert.AreEqual("test-club", request.Descendants(Api + "Account").Single().Value);
            // XML parsers can normalize CRLF. Check exact line endings before serialization separately.
            Assert.AreEqual(expected.Replace("\r\n", "\n"), request.Elements(Api + "Data").Single().Value.Replace("\r\n", "\n"));
        }

        [TestMethod]
        [TestCategory("Autosave")]
        public async Task EnteringTheLastPointSavesAndSubmitsTheCompleteOfficialSheet()
        {
            using var env = new TestEnvironment();
            using var server = new RecordedTabT((action, _) => UploadReply(action, true));
            server.Connector.SetDefaultCredentials("test-club", "synthetic");
            env.Database.Settings.HomeClubId.Value = "A176";
            var vm = Youth().WithResult(5, "3:11", "6:11", "8:").Configure(m => m.EndHour = "").Open();
            var exporter = new CsvExporter();
            Assert.AreEqual(Header + YouthTeams + "P0/-10/13/9,-0/-7/-10,5/-6/7/-8/10,6/-9/4/1,?\r\n",
                exporter.Export(vm, partial: true));

            var saved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            vm.Dirty.ValueChanged += () => { if (vm.Dirty.Value) saved.TrySetResult(true); };
            env.Clock.Advance(TimeSpan.FromMinutes(165));
            vm.Matches[4].Sets[2].RightScore.Value = "11";
            await Task.WhenAny(saved.Task, Task.Delay(TimeSpan.FromSeconds(10)));
            Assert.IsTrue(saved.Task.IsCompleted, "Official match was not saved after score entry.");
            Assert.AreEqual(Winner.Home, vm.Score.Result.Value);
            Assert.AreEqual(3, vm.Score.HomeMatchesWon.Value);
            Assert.AreEqual(2, vm.Score.AwayMatchesWon.Value);
            Assert.AreEqual(Header + YouthRow, exporter.Export(vm, partial: true));
            var before = env.Database.OfficialMatches[vm.UniqueId];
            Assert.IsNotNull(before);
            Assert.AreEqual("11", before.Results![4].Sets[2].RightScore);
            Assert.IsFalse(before.DisablePartialUpload ?? false);

            var (code, errors) = await new MatchUploader(true).Upload(vm);
            Assert.AreEqual(TabTErrorCode.NoError, code);
            Assert.IsFalse(errors.Any());
            CheckRequest(server.Requests.Single(), Header + YouthRow);
            Assert.IsFalse(vm.Dirty.Value);
            Assert.AreEqual(MatchStatus.Uploaded, vm.MatchStatus.Value);
            var persisted = env.OpenProfile("TestClub").OfficialMatches[vm.UniqueId];
            Assert.IsNotNull(persisted);
            Assert.AreEqual(true, persisted.DisablePartialUpload);
            var reopened = new CompetitiveMatchViewModel(persisted, null);
            Assert.AreEqual(Header + YouthRow, exporter.Export(reopened));
            Assert.IsTrue(reopened.DisablePartialUpload.Value);
        }

        [TestMethod]
        [DataRow("WO:", "8")]
        [DataRow(":WO", "9")]
        [DataRow("WO:WO", "-")]
        [DataRow("11:5,6:11,:FF", "5/-6/0/0")]
        [DataRow("11:5,6:11,FF:", "5/-6/-0/-0")]
        [DataRow("11:5,6:11,11:7,8:11,FF:", "5/-6/7/-8/-0")]
        public async Task ExceptionalDoublesResultKeepsItsPlaceBetweenSingles(string sets, string expected)
        {
            using var env = new TestEnvironment();
            var vm = Youth().WithResult(3, sets.Split(',')).Open();
            var result = await new MatchUploader(false).Upload(vm);
            Assert.AreEqual(TabTErrorCode.NoError, result.Item1);
            Assert.AreEqual(Header + YouthTeams + "P0/-10/13/9,-0/-7/-10," + expected +
                ",6/-9/4/1,-3/-6/-8" + Officials + Notes, env.Server.Uploads.Single());
        }

        [TestMethod]
        [DataRow(true, "-101,-102,1-2;201,202,1-2;P8,8,8,8,8")]
        [DataRow(false, "101,102,1-2;-201,-202,1-2;P9,9,9,9,9")]
        public async Task TeamForfeitMarksOnlyTheAbsentSideAndSuppressesOfficials(bool home, string expected)
        {
            using var env = new TestEnvironment();
            var vm = Youth().Configure(m =>
            {
                m.Results!.Clear();
                m.HomeTeamForfeit = home;
                m.AwayTeamForfeit = !home;
            }).Open();
            var result = await new MatchUploader(false).Upload(vm);
            Assert.AreEqual(TabTErrorCode.NoError, result.Item1);
            Assert.AreEqual(Header + "I;27;Y01/001;A176;VLB293;" + expected + ";-,-,-,-;19:30,22:15" + Notes,
                env.Server.Uploads.Single());
        }

        [TestMethod]
        [DataRow(TabTErrorCode.InvalidCredentials)]
        [DataRow(TabTErrorCode.NetworkError)]
        public async Task FailedLoginPreservesBothSheetsAndThePreviousClubsCounter(TabTErrorCode reason)
        {
            using var env = new TestEnvironment();
            var settings = env.Database.Settings;
            settings.HomeClubId.Value = "A176";
            settings.LatestUploadClubId.Value = "OVL088";
            settings.SuccessfulUploads.Value = 7;
            var sheets = new[] { Youth().Open(), Men().Open() };
            foreach (var sheet in sheets) sheet.Dirty.Value = true;
            var uploader = new MatchUploader(true);
            env.Server.LoginResult = reason;
            var (code, errors) = await uploader.Upload(sheets);
            Assert.AreEqual(reason, code);
            Assert.IsFalse(string.IsNullOrWhiteSpace(errors.Single()));
            Assert.AreEqual(0, env.Server.Uploads.Count);
            Assert.AreEqual(7, settings.SuccessfulUploads.Value);
            Assert.AreEqual("OVL088", settings.LatestUploadClubId.Value);
            foreach (var sheet in sheets)
            {
                Assert.IsTrue(sheet.Dirty.Value);
                Assert.AreEqual(MatchStatus.Dirty, sheet.MatchStatus.Value);
                Assert.IsFalse(sheet.DisablePartialUpload.Value);
            }

            env.Server.LoginResult = TabTErrorCode.NoError;
            var retry = await uploader.Upload(sheets);
            Assert.AreEqual(TabTErrorCode.NoError, retry.Item1);
            Assert.AreEqual(Header + YouthRow + MenRow, env.Server.Uploads.Single());
            Assert.AreEqual(1, settings.SuccessfulUploads.Value);
            Assert.AreEqual("A176", settings.LatestUploadClubId.Value);
        }

        [TestMethod]
        public async Task RejectedBatchRetainsBothSheetsUntilExplicitRetrySucceeds()
        {
            using var env = new TestEnvironment();
            bool accepted = false;
            using var server = new RecordedTabT((action, _) => UploadReply(action, accepted));
            server.Connector.SetDefaultCredentials("test-club", "synthetic");
            var settings = env.Database.Settings;
            settings.HomeClubId.Value = "A176";
            settings.LatestUploadClubId.Value = "A176";
            settings.SuccessfulUploads.Value = 4;
            var sheets = new[] { Men().Open(), Youth().Open() };
            foreach (var sheet in sheets) sheet.Dirty.Value = true;
            const string expected = Header + MenRow + YouthRow;
            var path = Path.Combine(env.Root, "matchday.csv");
            new CsvExporter().Export(sheets, path);
            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(expected), File.ReadAllBytes(path));

            var uploader = new MatchUploader(false);
            var (code, errors) = await uploader.Upload(sheets);
            Assert.AreEqual(TabTErrorCode.DataError, code);
            CollectionAssert.AreEqual(new[] { "Invalid lineup", "Check game 3" }, errors.ToArray());
            CheckRequest(server.Requests.Single(), expected);
            Assert.AreEqual(4, settings.SuccessfulUploads.Value);
            foreach (var sheet in sheets)
            {
                Assert.IsTrue(sheet.Dirty.Value);
                Assert.IsFalse(sheet.DisablePartialUpload.Value);
                Assert.AreEqual(MatchStatus.UploadError, sheet.MatchStatus.Value);
            }

            accepted = true;
            var retry = await uploader.Upload(sheets);
            Assert.AreEqual(TabTErrorCode.NoError, retry.Item1);
            Assert.AreEqual(2, server.Requests.Count);
            CheckRequest(server.Requests.Last(), expected);
            foreach (var sheet in sheets)
            {
                Assert.IsFalse(sheet.Dirty.Value);
                Assert.IsTrue(sheet.DisablePartialUpload.Value);
                Assert.AreEqual(UploadStatus.Uploaded, sheet.UploadStatus.Value);
                Assert.AreEqual(MatchStatus.Uploaded, sheet.MatchStatus.Value);
            }
            Assert.AreEqual(5, env.OpenProfile("TestClub").Settings.SuccessfulUploads.Value);
        }
    }
}
