using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Model.Database.Entities;

namespace PieterP.ScoreSheet.Model.Tests
{
    [TestClass]
    public class CalendarTests
    {
        [TestMethod]
        [DataRow("29/02/2024", 2024, 2, 29)]
        [DataRow("1-9-2026", 2026, 9, 1)]
        [DataRow("05/10/26", 2026, 10, 5)]
        [DataRow("31-12-2026", 2026, 12, 31)]
        public void ParsesBelgianDates(string input, int year, int month, int day)
        {
            Assert.AreEqual(new DateTime(year, month, day), input.ToDate());
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("29/02/2025")]
        [DataRow("31/04/2026")]
        [DataRow("not a date")]
        public void InvalidDatesReturnNull(string input) => Assert.IsNull(input.ToDate());

        [TestMethod]
        [DataRow("9:05", 9, 5)]
        [DataRow("09u05", 9, 5)]
        [DataRow("00:00", 0, 0)]
        [DataRow("23:59", 23, 59)]
        public void AcceptsClockAndBelgianTimeFormats(string input, int hour, int minute)
        {
            Assert.AreEqual(new TimeSpan(hour, minute, 0), input.ToTime()?.TimeOfDay);
        }

        [TestMethod]
        [DataRow("24:00")]
        [DataRow("18:60")]
        [DataRow("")]
        public void RejectsInvalidTimes(string input) => Assert.IsNull(input.ToTime());

        [TestMethod]
        public void MatchWeekStartsOnMondayEvenAcrossYearBoundary()
        {
            var monday = new DateTime(2025, 12, 29);
            for (int day = 0; day < 7; day++)
                Assert.AreEqual(monday, monday.AddDays(day).AddHours(19).FindStartOfWeek());
            Assert.AreEqual(monday.AddDays(7), monday.AddDays(7).FindStartOfWeek());
        }

        [TestMethod]
        [DataRow("BYE", true)]
        [DataRow("vrij", true)]
        [DataRow("-", true)]
        [DataRow("", false)]
        [DataRow("A176", false)]
        public void RecognizesByeIdentifiers(string club, bool bye) =>
            Assert.AreEqual(bye, MatchStartInfo.IsByeIndex(club));
    }
}
