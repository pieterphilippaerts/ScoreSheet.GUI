using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.TestInfrastructure;

namespace PieterP.ScoreSheet.Connector.Tests
{
    [TestClass]
    public class RetryTests
    {
        [TestMethod]
        [DataRow(0, 1)]
        [DataRow(1, 2)]
        [DataRow(2, 3)]
        public async Task DownloadsStopRetryingAfterSuccess(int failures, int expected)
        {
            using var env = new TestEnvironment();
            env.Server.SeasonFailuresRemaining = failures;
            var connector = new AutoRetryConnector(env.Server, 3);
            var season = await connector.GetActiveSeason();
            Assert.AreEqual(27, season.Id);
            Assert.AreEqual(expected, env.Server.SeasonRequests);
        }

        [TestMethod]
        public async Task ExhaustedRetryBudgetPropagatesTheFailure()
        {
            using var env = new TestEnvironment();
            env.Server.SeasonFailuresRemaining = 10;
            var connector = new AutoRetryConnector(env.Server, 2);
            await Assert.ThrowsAsync<IOException>(() => connector.GetActiveSeason());
            Assert.AreEqual(2, env.Server.SeasonRequests);
        }

        [TestMethod]
        public async Task UploadsAreNeverRetried()
        {
            using var env = new TestEnvironment();
            env.Server.UploadResult = TabTErrorCode.NetworkError;
            var connector = new AutoRetryConnector(env.Server, 5);
            var result = await connector.UploadAsync("sample");
            Assert.AreEqual(TabTErrorCode.NetworkError, result.Item1);
            CollectionAssert.AreEqual(new[] { "sample" }, env.Server.Uploads);
        }
    }
}
