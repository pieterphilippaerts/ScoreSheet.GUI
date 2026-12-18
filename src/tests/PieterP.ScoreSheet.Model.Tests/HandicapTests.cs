using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Model.Database.Entities;

namespace PieterP.ScoreSheet.Model.Tests
{
    [TestClass]
    public class HandicapTests
    {
        [TestMethod]
        [DataRow("A12", "NC", -9, -9)]
        [DataRow("NG", "A", 9, 9)]
        [DataRow("b0", "B4", -1, -2)]
        [DataRow("C4", "C4", 0, 0)]
        [DataRow("?", "D0", 0, 0)]
        public void AppliesEachOfficialTable(string home, string away, int men, int women)
        {
            Assert.AreEqual(men, HandicapTable.Men.Calculate(home, away));
            Assert.AreEqual(women, HandicapTable.Women.Calculate(home, away));
        }

        [TestMethod]
        public void AllRanksRoundTripAndSwappingPlayersReversesTheHandicap()
        {
            foreach (var table in new[] { HandicapTable.Men, HandicapTable.Women })
            for (int i = 0; i < 18; i++)
            {
                var rank = HandicapTable.IndexToRank(i);
                Assert.AreEqual(i, HandicapTable.RankToIndex(rank));
                for (int j = 0; j < 18; j++)
                {
                    Assert.AreEqual(-table.Calculate(j, i), table.Calculate(i, j));
                    Assert.AreEqual(table.Calculate(i, j), table.Calculate(rank, HandicapTable.IndexToRank(j)));
                }
            }
        }
    }
}
