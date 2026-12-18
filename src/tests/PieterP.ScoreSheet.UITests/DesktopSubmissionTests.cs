using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PieterP.ScoreSheet.UITests
{
    [TestClass]
    [TestCategory("Desktop")]
    [DoNotParallelize]
    public class DesktopSubmissionTests
    {
        private Application app = null!;
        private UIA3Automation automation = null!;
        private Window window = null!;

        [TestInitialize]
        public void RequireInteractiveDesktop()
        {
            if (Environment.GetEnvironmentVariable("SCORESHEET_RUN_DESKTOP") != "1" || !Environment.UserInteractive)
                Assert.Inconclusive("Desktop automation requires an unlocked desktop and SCORESHEET_RUN_DESKTOP=1.");
        }

        private void Start(string scenario = "accept")
        {
            var path = Path.Combine(AppContext.BaseDirectory, "PieterP.ScoreSheet.DesktopHost.exe");
            Assert.IsTrue(File.Exists(path), path);
            automation = new UIA3Automation();
            app = Application.Launch(new ProcessStartInfo(path, scenario)
            {
                UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory
            });
            var main = app.GetMainWindow(automation, TimeSpan.FromSeconds(20));
            Assert.IsNotNull(main, "The offline host did not open a window.");
            window = main;
            Assert.AreEqual("ScoreSheetHost", window.AutomationId);
            window.SetForeground();
            Expect("MatchId", "TEST01/001");
        }

        [TestCleanup]
        public void Stop()
        {
            try
            {
                if (app != null && !app.HasExited) app.Close(killIfCloseFails: true);
            }
            finally
            {
                app?.Dispose();
                automation?.Dispose();
            }
        }

        private void WaitFor(Func<bool> ready, string condition)
        {
            var watch = Stopwatch.StartNew();
            while (!ready())
            {
                if (app.HasExited) Assert.Fail("Host exited while waiting for " + condition);
                if (watch.Elapsed > TimeSpan.FromSeconds(10)) Assert.Fail("Timed out waiting for " + condition);
                Thread.Sleep(50);
            }
        }

        private AutomationElement Find(string id, Window? owner = null)
        {
            AutomationElement? found = null;
            WaitFor(() => (found = (owner ?? window).FindFirstDescendant(f => f.ByAutomationId(id))) != null, id);
            return found!;
        }

        private void Expect(string id, string value)
        {
            var box = Find(id).AsTextBox();
            WaitFor(() => box.Text == value, $"{id} to display {value}");
        }

        private AutomationElement? FocusedEditor()
        {
            var element = automation.FocusedElement();
            return element != null && element.Properties.ProcessId.ValueOrDefault == app.ProcessId &&
                element.Properties.AutomationId.ValueOrDefault == "PointEditor" ? element : null;
        }

        private void TypePoint(params VirtualKeyShort[] keys)
        {
            // Keyboard events go to the foreground process. Never send a score to another application.
            foreach (var key in keys)
            {
                Assert.IsNotNull(FocusedEditor(), "The offline score editor lost keyboard focus.");
                Keyboard.Type(key);
            }
        }

        private void LastSet(params VirtualKeyShort[] home)
        {
            Find("Game16Set3Left").Click();
            WaitFor(() => FocusedEditor() != null, "home score editor");
            TypePoint(home);
            TypePoint(VirtualKeyShort.TAB);
            WaitFor(() => FocusedEditor()?.AsTextBox().Text == "", "away score editor");
            TypePoint(VirtualKeyShort.KEY_1, VirtualKeyShort.KEY_1);
            Expect("PointEditor", "11");
        }

        private void Complete()
        {
            Expect("Home", "9");
            Expect("Away", "6");
            LastSet(VirtualKeyShort.KEY_6);
            Expect("Winner", "Home");
            Expect("Away", "7");
            Expect("EndHour", "22:15");
            Expect("Status", "Dirty");
        }

        private void Submit(bool confirm = true)
        {
            Find("Review").AsButton().Invoke();
            var export = Find("TheExportButton");
            WaitFor(() => export.IsEnabled, "selected match");
            export.Click();
            // The synthetic sheet deliberately lacks player names and rankings.
            Window? dialog = null;
            WaitFor(() => (dialog = app.GetAllTopLevelWindows(automation)
                .FirstOrDefault(w => w.Properties.AutomationId.ValueOrDefault == "Validation")) != null, "validation warning");
            Find(confirm ? "Continue" : "Cancel", dialog).AsButton().Invoke();
            WaitFor(() => window.IsEnabled, "validation dialog to close");
        }

        private string[] SubmittedFields()
        {
            var lines = Find("Payload").AsTextBox().Text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
            Assert.AreEqual(2, lines.Length);
            Assert.AreEqual("C;Match result exported by Scoresheet, Copyright (c) PieterP.be", lines[0]);
            return lines[1].Split(';');
        }

        [TestMethod]
        public void OfficialFixtureProtectsMatchNumberButAllowsPlayerEntry()
        {
            Start();
            Assert.IsFalse(Find("MatchId").IsEnabled);
            Assert.IsTrue(Find("HomePlayer1").IsEnabled);
            Expect("HomePlayer1", "101");
            Expect("AwayPlayer4", "204");
            Expect("Requests", "0");
        }

        [TestMethod]
        public void KeyboardEntryCompletesMatchAndSubmitsAllSixteenGames()
        {
            Start();
            Complete();
            Submit();
            Expect("Outcome", "Accepted");
            Expect("Status", "Uploaded");
            Expect("Requests", "1");
            var games = Enumerable.Repeat("4/7/10", 9).Concat(Enumerable.Repeat("-4/-7/-10", 6)).Concat(new[] { "-4/-5/-6" });
            CollectionAssert.AreEqual(new[]
            {
                "I", "28", "TEST01/001", "A176", "VLB293", "101,102,103,104", "201,202,203,204",
                "P" + string.Join(",", games), "101,201,301,-", "19:30,22:15"
            }, SubmittedFields());
        }

        [TestMethod]
        public void CorrectingAnInvalidDeuceScoreUpdatesTheResultAndCsv()
        {
            Start();
            LastSet(VirtualKeyShort.KEY_1, VirtualKeyShort.KEY_0);
            Expect("Winner", "Error");
            Expect("Away", "6");
            Expect("EndHour", "");
            TypePoint(VirtualKeyShort.BACK, VirtualKeyShort.KEY_2);
            Expect("PointEditor", "12");
            Expect("Winner", "Home");
            Expect("Away", "7");
            Expect("Status", "Dirty");
            Submit();
            Expect("Outcome", "Accepted");
            StringAssert.EndsWith(SubmittedFields()[7], ",-4/-5/-10");
        }

        [TestMethod]
        public void CancellingTheValidationWarningLeavesTheSelectionOpenWithoutUploading()
        {
            Start();
            Submit(confirm: false);
            Assert.IsTrue(Find("TheExportButton").IsEnabled);
            Expect("Requests", "0");
            Expect("Payload", "");
        }

        [TestMethod]
        public void DeselectingTheOnlyMatchDisablesSubmission()
        {
            Start();
            Find("Review").AsButton().Invoke();
            var list = Find("TheListBox").AsListBox();
            var export = Find("TheExportButton");
            WaitFor(() => list.Items.Length == 1 && list.Items[0].IsSelected && export.IsEnabled, "initial selection");
            list.Items[0].RemoveFromSelection();
            WaitFor(() => !export.IsEnabled, "disabled upload button");
            list.Items[0].Select();
            WaitFor(() => export.IsEnabled, "re-enabled upload button");
            Expect("Requests", "0");
        }

        [TestMethod]
        public void EditedPlayerNumberReachesTheOutgoingLineup()
        {
            Start();
            Find("HomePlayer4").AsTextBox().Text = "405";
            Expect("HomePlayer4", "405");
            Complete();
            Submit();
            Expect("Outcome", "Accepted");
            Assert.AreEqual("101,102,103,405", SubmittedFields()[5]);
        }

        [TestMethod]
        public void RejectedResultRemainsAvailableForExplicitRetry()
        {
            Start("reject-first");
            Complete();
            Submit();
            Expect("Outcome", "Upload failed");
            Expect("Status", "UploadError");
            Expect("Requests", "1");
            var first = SubmittedFields();
            Submit();
            Expect("Outcome", "Accepted");
            Expect("Requests", "2");
            Expect("Status", "Uploaded");
            CollectionAssert.AreEqual(first, SubmittedFields());
        }
    }
}
