using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Connector;
using PieterP.ScoreSheet.TestInfrastructure;
using static PieterP.ScoreSheet.IntegrationTests.RecordedTabT;

namespace PieterP.ScoreSheet.IntegrationTests
{
    [TestClass]
    public class ConnectorResponseTests
    {
        [TestMethod]
        [DataRow("nl", "2.3", "2.3", true)]
        [DataRow("fr", "unknown", "0.0.0", false)]
        [DataRow("en", "1.0.1", "1.0.1", true)]
        public async Task ServerInformationHandlesMissingQuotasAndUnrecognizedVersions(
            string language, string version, string expected, bool hasQuotas)
        {
            using var env = new TestEnvironment();
            using var replay = new RecordedTabT((action, _) => Response(action,
                new XElement(Api + "ApiVersion", version),
                new XElement(Api + "IsValidAccount", true),
                new XElement(Api + "Language", language),
                new XElement(Api + "Database", "competition"),
                new XElement(Api + "CurrentQuota", hasQuotas ? "128" : ""),
                new XElement(Api + "AllowedQuota", hasQuotas ? "5000000000" : "")));
            var (code, info) = await replay.Connector.TestAsync();
            Assert.AreEqual(TabTErrorCode.NoError, code);
            Assert.IsNotNull(info);
            Assert.AreEqual(new Version(expected), info.ApiVersion);
            Assert.AreEqual(language, info.Culture.Name);
            Assert.AreEqual("competition", info.DatabaseName);
            Assert.AreEqual(hasQuotas ? 128L : -1L, info.CurrentQuota);
            Assert.AreEqual(hasQuotas ? 5000000000L : -1L, info.AllowedQuota);
        }

        [TestMethod]
        public async Task RejectedAccountDoesNotReturnServerInformation()
        {
            using var env = new TestEnvironment();
            using var replay = new RecordedTabT((action, _) => Response(action,
                new XElement(Api + "IsValidAccount", false)));
            replay.Connector.SetDefaultCredentials("example", "synthetic");
            var (code, info) = await replay.Connector.TestAsync();
            Assert.AreEqual(TabTErrorCode.InvalidCredentials, code);
            Assert.IsNull(info);
            Assert.AreEqual("example", replay.Requests.Single().Descendants(Api + "Account").Single().Value);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task UploadPreservesCsvAndReturnsServerErrorsInOrder(bool accepted)
        {
            using var env = new TestEnvironment();
            using var replay = new RecordedTabT((action, _) => Response(action,
                new XElement(Api + "Result", accepted),
                new XElement(Api + "ErrorLines", "Unknown player"),
                new XElement(Api + "ErrorLines", "Invalid score")));
            const string csv = "TEST/007;A & B;11;5\nTEST/008;C;12;10";
            var (code, errors) = await replay.Connector.UploadAsync(csv);
            Assert.AreEqual(csv, replay.Requests.Single().Element(Api + "Data")?.Value);
            Assert.AreEqual(accepted ? TabTErrorCode.NoError : TabTErrorCode.DataError, code);
            CollectionAssert.AreEqual(accepted ? Array.Empty<string>() : new[] { "Unknown player", "Invalid score" }, errors.ToArray());
        }

        [TestMethod]
        public async Task DroppedConnectionDoesNotRepeatAnUpload()
        {
            using var env = new TestEnvironment();
            using var replay = new RecordedTabT((_, _) => throw new IOException("Disconnected"));
            var (code, errors) = await replay.Connector.UploadAsync("TEST/007");
            Assert.AreEqual(TabTErrorCode.NetworkError, code);
            Assert.AreEqual(1, replay.Requests.Count);
            Assert.AreEqual(1, errors.Count());
        }
    }
}
