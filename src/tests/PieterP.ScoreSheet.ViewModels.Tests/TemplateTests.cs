using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Connector;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.ScoreSheet.ViewModels.Templates;
using PieterP.Shared.Services;

namespace PieterP.ScoreSheet.ViewModels.Tests
{
    [TestClass]
    public class TemplateTests
    {
        private sealed class Region : IRegionFinder
        {
            public bool IsVttl { get; set; }
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void PrintTemplateUsesRegionAndCalculatedTotals(bool vttl)
        {
            using var env = new TestEnvironment();
            ServiceLocator.RegisterInstance<IRegionFinder>(new Region { IsVttl = vttl });
            var match = new MatchBuilder().WithWins(9, 7).Open();
            var template = match.MatchSystem.GenerateTemplate(match);
            Assert.AreEqual(vttl, template.IsLandscape);
            if (vttl)
            {
                Assert.IsInstanceOfType<VttlScoreTemplate>(template);
            }
            else
            {
                Assert.IsInstanceOfType<AfttScoreTemplate>(template);
                var sheet = (AfttScoreTemplate)template;
                Assert.AreEqual("9-7", sheet.FinalScore);
                Assert.AreEqual("27-21", sheet.TotalSets);
            }
        }
    }
}
