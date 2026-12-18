using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.Shared.Services;

namespace PieterP.ScoreSheet.Shared.Tests
{
    [TestClass]
    public class ServiceTests
    {
        private sealed class Notice : Notification { }

        [TestMethod]
        public void SubscriptionsAddedDuringDispatchApplyToTheNextRaise()
        {
            var bus = new NotificationManager();
            var notice = new Notice();
            var calls = new List<string>();
            notice.BeforeRaise += _ => calls.Add("before");
            notice.AfterRaise += _ => calls.Add("after");
            bus.RegisterFor<Notice>(_ =>
            {
                calls.Add("first");
                bus.RegisterFor<Notice>(next => calls.Add("later"));
            });
            bus.Raise(notice);
            bus.Raise(notice);
            CollectionAssert.AreEqual(new[] { "before", "first", "after", "before", "first", "later", "after" }, calls);
        }

        [TestMethod]
        public void DebugFilteringAndDiskLoggingRespectSeverity()
        {
            using var env = new TestEnvironment();
            var path = Path.Combine(env.Root, "test.log");
            var errors = new List<string>();
            env.Log.OnError += message => errors.Add(message);
            env.Log.LogMessage(LogType.Debug, "ignored");
            env.Log.LogMessage(LogType.Warning, "visible");
            Assert.IsFalse(File.Exists(path));
            Assert.AreEqual("visible", env.Log.LatestMessage.Value);
            env.Log.LogMessage(LogType.Exception, "failure");
            CollectionAssert.AreEqual(new[] { "failure" }, errors);
            Assert.AreEqual(2, env.Log.Entries.Count);
            StringAssert.Contains(File.ReadAllText(path), "failure");
            Assert.IsFalse(File.ReadAllText(path).Contains("visible"));
        }

        [TestMethod]
        public void WrappedNetworkErrorReportsTheUnderlyingStatus()
        {
            using var env = new TestEnvironment();
            Logger.Log(new IOException("Download", new WebException("Offline", WebExceptionStatus.Timeout)));
            Assert.IsTrue(env.Log.Entries.Any(e => e.Message.Contains("Timeout")));
            Assert.AreEqual(LogType.Informational, env.Log.Entries.Last().Type);
        }

        [TestMethod]
        [DataRow(LogType.Warning, "W")]
        [DataRow(LogType.Informational, "I")]
        [DataRow(LogType.Exception, "E")]
        [DataRow(LogType.Debug, "D")]
        public void LogWindowTruncatesOnlyTheDisplayedText(LogType type, string code)
        {
            var message = new string('x', 1600);
            var when = new DateTime(2026, 9, 1, 21, 5, 0);
            var entry = new Logger.LogEntry(type, message, when);
            Assert.AreEqual($"[{when:HH:mm}-{code}] " + new string('x', 1023) + "⋯", entry.LogWindowString);
            Assert.AreEqual(message, entry.Message);
        }
    }
}
