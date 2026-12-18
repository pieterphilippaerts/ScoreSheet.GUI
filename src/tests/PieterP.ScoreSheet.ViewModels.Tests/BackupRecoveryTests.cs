using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Localization;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.ScoreSheet.ViewModels.Notifications;
using PieterP.ScoreSheet.ViewModels.Wizards;
using PieterP.Shared.Services;

namespace PieterP.ScoreSheet.ViewModels.Tests
{
    [TestClass]
    public class BackupRecoveryTests
    {
        [TestMethod]
        public void RecoverySkipsUnreadableJsonAndUsesFileKeyForRenamedSheet()
        {
            using var env = new TestEnvironment();
            var db = env.Database;
            db.MatchBackup["renamed"] = new MatchBuilder().WithResult(1, "14:12").Build();
            var broken = Path.Combine(db.BackupPath, "truncated.ssjs");
            File.WriteAllText(broken, "{");
            var wizard = new RestoreBackupsViewModel(new WizardViewModel(), _ => Assert.Fail());
            var found = wizard.FoundMatches.Single();
            Assert.AreEqual("renamed", found.UniqueId);
            Assert.AreEqual("TEST01/001", found.MatchId);
            Assert.AreEqual("14", found.Results![0].Sets[0].LeftScore);
            Assert.IsFalse(File.Exists(broken));
            Assert.IsNotNull(db.MatchBackup["renamed"]);
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(1)]
        [DataRow(2)]
        public void RestoreOnlyOpensSelectedBackupsAndPreservesOfficialFiles(int keep)
        {
            using var env = new TestEnvironment();
            var db = env.Database;
            foreach (var id in new[] { "game1", "game2" })
            {
                var sheet = new MatchBuilder().Configure(m => m.UniqueId = id).Build();
                sheet.Comments = "official";
                db.OfficialMatches[id] = sheet;
                sheet.Comments = "draft";
                db.MatchBackup[id] = sheet;
            }

            var opened = new List<Match>();
            var closed = new List<bool>();
            NotificationManager.Current.RegisterFor<CloseDialogNotification>(n => closed.Add(n.Result));
            var wizard = new RestoreBackupsViewModel(new WizardViewModel(), opened.Add);
            var all = wizard.FoundMatches.OrderBy(m => m.UniqueId).ToArray();
            Assert.AreEqual(2, all.Length);
            wizard.EnsureMatchesAreSetToRestore(all);
            wizard.EnsureMatchesAreSetToRestore(all);
            Assert.AreEqual(2, wizard.MatchesToRestore.Count);
            var multiple = Safe.Format(Strings.RestoreBackup_RestoreMultiple, 2);
            Assert.AreEqual(multiple, wizard.RestoreText.Value);
            var discard = all.Skip(keep).ToArray();
            wizard.EnsureMatchesAreSetToDestroy(discard);
            wizard.EnsureMatchesAreSetToDestroy(discard);
            CollectionAssert.AreEquivalent(discard, wizard.MatchesToDestroy.ToArray());
            Assert.AreEqual(keep switch
            {
                0 => Strings.RestoreBackup_RestoreNothing,
                1 => Strings.RestoreBackup_RestoreOne,
                _ => multiple
            }, wizard.RestoreText.Value);

            wizard.Restore.Execute(null!);
            CollectionAssert.AreEqual(new[] { true }, closed);
            CollectionAssert.AreEqual(all.Take(keep).ToArray(), opened);
            foreach (var sheet in opened) Assert.AreEqual("draft", sheet.Comments);
            var reopened = env.OpenProfile("TestClub");
            CollectionAssert.AreEquivalent(all.Take(keep).Select(m => m.UniqueId).ToArray(), reopened.MatchBackup.MatchIds.ToArray());
            foreach (var sheet in all) Assert.AreEqual("official", reopened.OfficialMatches[sheet.UniqueId]?.Comments);
        }

        [TestMethod]
        public void FailedRestoreLeavesBothSelectedAndUnselectedBackupsAvailable()
        {
            using var env = new TestEnvironment();
            var db = env.Database;
            db.MatchBackup["first"] = new MatchBuilder().Build();
            db.MatchBackup["second"] = new MatchBuilder().Build();
            var wizard = new RestoreBackupsViewModel(new WizardViewModel(), _ => throw new IOException("Cannot open"));
            wizard.EnsureMatchesAreSetToRestore(new[] { wizard.FoundMatches.First() });
            Assert.Throws<IOException>(() => wizard.Restore.Execute(null!));
            CollectionAssert.AreEquivalent(new[] { "first", "second" }, db.MatchBackup.MatchIds.ToArray());
        }
    }
}
