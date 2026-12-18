using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.Connector;
using PieterP.ScoreSheet.Model.Database.Enums;
using PieterP.ScoreSheet.Model.WebServer;

namespace PieterP.ScoreSheet.Model.Tests
{
    [TestClass]
    public class WebAndRegionTests
    {
        [TestMethod]
        [DataRow("html", "text/html")]
        [DataRow(".CSS", "text/css")]
        [DataRow("Js", "application/javascript")]
        [DataRow(".json", "application/json")]
        [DataRow(".XML", "text/xml")]
        [DataRow("txt", "text/plain")]
        [DataRow(".csv", "text/csv")]
        [DataRow("pdf", "application/pdf")]
        [DataRow("docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
        [DataRow("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
        [DataRow(".zip", "application/zip")]
        [DataRow(".ico", "image/x-icon")]
        [DataRow("png", "image/png")]
        [DataRow("svg", "image/svg+xml")]
        [DataRow("webp", "image/webp")]
        [DataRow("JPG", "image/jpeg")]
        [DataRow(".mp4", "video/mp4")]
        [DataRow("ttf", "application/font-sfnt")]
        public void SupportedContentTypesRoundTripThroughCanonicalExtension(string extension, string mime)
        {
            Assert.AreEqual(mime, MimeTypeMap.GetMimeType(extension));
            var canonical = MimeTypeMap.GetExtension(mime.ToUpperInvariant());
            StringAssert.StartsWith(canonical, ".");
            Assert.AreEqual(mime, MimeTypeMap.GetMimeType(canonical));
        }

        [TestMethod]
        [DataRow("application/xml", ".xml")]
        [DataRow("application/x-zip-compressed", ".zip")]
        [DataRow("image/jpeg", ".jpg")]
        [DataRow("text/html", ".html")]
        [DataRow("text/plain", ".txt")]
        public void AliasesUsePreferredExtensions(string mime, string expected) =>
            Assert.AreEqual(expected, MimeTypeMap.GetExtension(mime));

        [TestMethod]
        public void UnknownContentFallsBackToBinaryAndInvalidReverseLookupsFail()
        {
            Assert.AreEqual("application/octet-stream", MimeTypeMap.GetMimeType("unknown-scoresheet"));
            Assert.Throws<ArgumentNullException>(() => MimeTypeMap.GetMimeType(null!));
            Assert.Throws<ArgumentNullException>(() => MimeTypeMap.GetExtension(null!));
            Assert.Throws<ArgumentException>(() => MimeTypeMap.GetExtension(".html"));
            Assert.Throws<ArgumentException>(() => MimeTypeMap.GetExtension("unknown/unknown"));
        }

        [TestMethod]
        [DataRow(Province.FlemishBrabantBrussels, TabTDivisionRegion.VlaamsBrabant, true)]
        [DataRow(Province.WalloonBrabantBrussels, TabTDivisionRegion.BruxellesBrabantWallon, false)]
        [DataRow(Province.Antwerp, TabTDivisionRegion.Antwerpen, true)]
        [DataRow(Province.EastFlanders, TabTDivisionRegion.OostVlaanderen, true)]
        [DataRow(Province.WestFlanders, TabTDivisionRegion.WestVlaanderen, true)]
        [DataRow(Province.Limburg, TabTDivisionRegion.Limburg, true)]
        [DataRow(Province.Hainaut, TabTDivisionRegion.Hainaut, false)]
        [DataRow(Province.Luxemburg, TabTDivisionRegion.Luxembourg, false)]
        [DataRow(Province.Liege, TabTDivisionRegion.Liege, false)]
        [DataRow(Province.Namur, TabTDivisionRegion.Namur, false)]
        [DataRow(Province.Vttl, TabTDivisionRegion.RegionalVTTL, true)]
        [DataRow(Province.Aftt, TabTDivisionRegion.RegionalIWB, false)]
        public void ProvinceMapsToCorrectCompetitionAndFederation(Province province, TabTDivisionRegion region, bool vttl)
        {
            Assert.AreEqual(region, province.ToDivisionLevel());
            Assert.AreEqual(vttl, province.IsFlemish());
            Assert.AreEqual(!vttl, province.IsWalloon());
        }
    }
}
