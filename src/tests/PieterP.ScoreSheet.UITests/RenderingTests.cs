using System;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PdfSharp.Pdf.IO;
using PieterP.ScoreSheet.GUI.Services;
using PieterP.ScoreSheet.GUI.Views.Score;
using PieterP.ScoreSheet.TestInfrastructure;

namespace PieterP.ScoreSheet.UITests
{
    [TestClass]
    [DoNotParallelize]
    public class RenderingTests
    {
        // WPF allows just one Application per AppDomain, even after shutdown.
        // Keep application resources and the controls' static converters off the test host.
        private static void InApplication(CrossAppDomainDelegate check)
        {
            var setup = new AppDomainSetup
            {
                ApplicationBase = Path.GetDirectoryName(typeof(RenderingTests).Assembly.Location),
                ConfigurationFile = AppDomain.CurrentDomain.SetupInformation.ConfigurationFile
            };
            var domain = AppDomain.CreateDomain("ScoreSheet rendering", null, setup);
            try
            {
                domain.DoCallBack(CreateApplication);
                domain.DoCallBack(check);
            }
            finally
            {
                AppDomain.Unload(domain);
            }
        }

        private static void CreateApplication()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources["EditableBackgroundBrush"] = Brushes.White;
            app.Resources["TextBrush"] = Brushes.Black;
            app.Resources["ErrorBrush"] = Brushes.Pink;
            app.Resources["ErrorTextBrush"] = Brushes.Red;
        }

        [STATestMethod]
        public void StandardGridRebindsWhenSwitchingMatchSystems() => InApplication(CheckStandardGrid);

        [STATestMethod]
        public void FastGridRebindsWhenSwitchingMatchSystems() => InApplication(CheckFastGrid);

        private static void CheckStandardGrid() => CheckGrid(new Matches());
        private static void CheckFastGrid() => CheckGrid(new FastMatches());

        private static void CheckGrid(Panel grid)
        {
            using var env = new TestEnvironment();
            void Bind(int system, int count, string score)
            {
                grid.DataContext = new MatchBuilder().Configure(m => m.MatchSystemId = system)
                    .WithResult(1, score).Open();
                grid.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                grid.Measure(new Size(1200, 900));
                grid.Arrange(new Rect(grid.DesiredSize));
                Assert.AreEqual(count, grid.Children.Count);
                Assert.AreEqual(17 * count, grid.DesiredSize.Height, 0.01);
                var first = grid.Children[0];
                Panel set = first is Matches.MatchPanel normal ? normal[0] : ((FastMatches.MatchPanel)first)[0];
                var values = set.Children.OfType<TextBlock>().Select(block => block.Text).ToArray();
                foreach (var value in score.Split(':')) CollectionAssert.Contains(values, value);
                for (int i = 0; i < count; i++)
                {
                    var row = grid.Children[i];
                    Assert.AreEqual(i * 17, row.TranslatePoint(new Point(), grid).Y, 0.01);
                }
            }

            Bind(2, 16, "11:4");
            Bind(6, 5, "6:11");
            Bind(2, 16, "14:12");
        }

        // Exercise the real paginator and converters without loading the desktop shell.
        private static object[] Pages()
        {
            var view = new FrameworkElementFactory(typeof(ContentControl));
            view.SetBinding(ContentControl.ContentProperty, new Binding("Caption"));
            view.SetValue(Control.FontSizeProperty, 18.0);
            view.SetValue(Control.BackgroundProperty, Brushes.LightGray);
            var template = new DataTemplate(typeof(Sheet)) { VisualTree = view };
            Application.Current.Resources.Add(template.DataTemplateKey, template);
            return new[] { new Sheet("Home 9"), new Sheet("Away 7") };
        }

        public sealed class Sheet
        {
            public Sheet(string caption) => Caption = caption;
            public string Caption { get; }
        }

        [STATestMethod]
        public void XpsReplacesOldFileWithPortraitPagesInOrder() => InApplication(CheckXps);

        private static void CheckXps()
        {
            using var env = new TestEnvironment();
            string path = Path.Combine(env.Root, "match.xps");
            File.WriteAllText(path, "old file");
            Assert.IsTrue(new ExportService().ToXpsFile(Pages(), path, false));
            using var package = Package.Open(path, FileMode.Open, FileAccess.Read);
            var pages = package.GetParts().Where(p => p.Uri.OriginalString.EndsWith(".fpage"))
                .OrderBy(p => p.Uri.OriginalString).ToArray();
            Assert.AreEqual(2, pages.Length);
            for (int i = 0; i < pages.Length; i++)
            {
                using var stream = pages[i].GetStream();
                var page = XElement.Load(stream);
                Assert.AreEqual(794, (double)page.Attribute("Width")!, 1);
                Assert.AreEqual(1122, (double)page.Attribute("Height")!, 1);
                string text = string.Concat(page.Descendants().Attributes("UnicodeString").Select(a => a.Value));
                StringAssert.Contains(text, i == 0 ? "Home 9" : "Away 7");
            }
        }

        [STATestMethod]
        public void LandscapePdfCanBeReopenedWithBothPages() => InApplication(CheckPdf);

        private static void CheckPdf()
        {
            using var env = new TestEnvironment();
            string path = Path.Combine(env.Root, "match.pdf");
            Assert.IsTrue(new ExportService().ToPdfFile(Pages(), path));
            using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
            Assert.AreEqual(2, pdf.PageCount);
            for (int i = 0; i < pdf.PageCount; i++)
            {
                var page = pdf.Pages[i];
                Assert.AreEqual(842, page.Width.Point, 1);
                Assert.AreEqual(595, page.Height.Point, 1);
                Assert.IsTrue(page.Contents.Elements.Count > 0);
            }
        }
    }
}
