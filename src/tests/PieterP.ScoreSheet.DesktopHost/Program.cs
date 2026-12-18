using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using PieterP.ScoreSheet.Connector;
using PieterP.ScoreSheet.GUI.Views.Score;
using PieterP.ScoreSheet.GUI.Views.Wizards;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.ScoreSheet.ViewModels.Notifications;
using PieterP.ScoreSheet.ViewModels.Score;
using PieterP.ScoreSheet.ViewModels.Score.Export;
using PieterP.ScoreSheet.ViewModels.Wizards;
using PieterP.Shared.Services;
using Player = PieterP.ScoreSheet.Model.Database.Entities.PlayerInfo;
using Person = PieterP.ScoreSheet.Model.Database.Entities.PersonInfo;
using SinglePlayer = PieterP.ScoreSheet.ViewModels.Score.SinglePlayerInfo;

namespace PieterP.ScoreSheet.DesktopHost
{
    // Keep the host independent of the production App and its startup services.
    internal sealed class DesktopApp : Application
    {
        private readonly TestEnvironment env;
        private DesktopApp(TestEnvironment env) => this.env = env;

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length != 1 || (args[0] != "accept" && args[0] != "reject-first")) return 2;
            using var env = new TestEnvironment();
            var app = new DesktopApp(env);
            app.Resources = new ResourceDictionary { Source = new Uri("/HostResources.xaml", UriKind.Relative) };
            int exitCode = 0;
            ServiceLocator.RunWithTestScopeOnCurrentThread(() => exitCode = app.Run());
            return exitCode;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            MainWindow = new MatchWindow(env, e.Args.Single() == "reject-first");
            MainWindow.Show();
            MainWindow.Activate();
        }
    }

    internal sealed class MatchWindow : Window
    {
        private readonly TestEnvironment env;
        private readonly CompetitiveMatchViewModel vm;
        private readonly ContentControl view = new ContentControl();
        private readonly TextBox outcome = Readout("Outcome", 120);
        private readonly TextBox requests = Readout("Requests", 38);
        private readonly TextBox payload = Readout("Payload", 240);
        private readonly Button review = Identify(new Button { Content = "Review upload", Padding = new Thickness(8, 3, 8, 3) }, "Review");

        public MatchWindow(TestEnvironment env, bool rejectFirst)
        {
            this.env = env;
            Title = "ScoreSheet | Offline automation";
            Identify(this, "ScoreSheetHost");
            Width = Math.Min(1160, SystemParameters.WorkArea.Width);
            Height = Math.Min(850, SystemParameters.WorkArea.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            env.Clock.Now = new DateTime(2027, 10, 16, 22, 15, 0);
            env.Database.Settings.CurrentSeason.Value = new Model.Database.Entities.Season { Id = 28, Name = "2027-2028" };
            env.Database.Settings.ProtectMatchInfo.Value = true;
            env.Database.Settings.HomeClubId.Value = "A176";
            env.Server.UploadResult = rejectFirst ? TabTErrorCode.DataError : TabTErrorCode.NoError;
            vm = new MatchBuilder().WithWins(9, 6).WithResult(16, "4:11", "5:11").Configure(m =>
            {
                m.IsOfficial = true;
                m.Date = "16/10/2027";
                m.EndHour = "";
                m.HomePlayers = Players(101);
                m.AwayPlayers = Players(201);
                m.HomeCaptain = new Person { ComputerNumber = "101" };
                m.AwayCaptain = new Person { ComputerNumber = "201" };
                m.ChiefReferee = new Person { ComputerNumber = "301" };
            }).Open();
            NotificationManager.Current.RegisterFor<ShowMessageNotification>(n =>
            {
                if (n.Buttons == NotificationButtons.YesNo) n.Result = Confirm(n.Message);
            });

            var layout = new DockPanel();
            var tools = new WrapPanel { Margin = new Thickness(5) };
            DockPanel.SetDock(tools, Dock.Top);
            layout.Children.Add(tools);
            layout.Children.Add(view);
            Content = layout;
            review.Click += (_, _) => Review();
            tools.Children.Add(review);
            foreach (var binding in new[] {
                ("Winner", "Score.Result.Value"), ("Status", "MatchStatus.Value"), ("Home", "Score.HomeMatchesWon.Value"),
                ("Away", "Score.AwayMatchesWon.Value") })
            {
                var field = Readout(binding.Item1, binding.Item1 == "Home" || binding.Item1 == "Away" ? 36 : 100);
                field.SetBinding(TextBox.TextProperty, new Binding(binding.Item2) { Source = vm, Mode = BindingMode.OneWay });
                tools.Children.Add(field);
            }
            requests.Text = "0";
            tools.Children.Add(requests);
            tools.Children.Add(outcome);
            tools.Children.Add(payload);
            ShowSheet();
        }

        private static List<Player> Players(int start) => Enumerable.Range(start, 4)
            .Select(i => new Player { ComputerNumber = i.ToString() }).ToList();

        private static T Identify<T>(T element, string id) where T : UIElement
        {
            AutomationProperties.SetAutomationId(element, id);
            return element;
        }

        private static TextBox Readout(string id, int width) => Identify(new TextBox
        {
            Width = width, Margin = new Thickness(3), IsReadOnly = true, IsTabStop = false,
            ToolTip = id, Height = 24
        }, id);

        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T found) yield return found;
                foreach (var nested in Descendants<T>(child)) yield return nested;
            }
        }

        private void ShowSheet()
        {
            review.IsEnabled = true;
            var sheet = new CompetitiveMatch { DataContext = vm };
            // Assign stable UIA selectors in this process only. The production
            // score grid replaces its text blocks with shared editors on click.
            sheet.Loaded += (_, _) =>
            {
                var grid = Descendants<FastMatches>(sheet).Single();
                var last = (FastMatches.MatchPanel)grid.Children[15];
                var left = last[2].Children.OfType<TextBlock>().Single(t =>
                    BindingOperations.GetBinding(t, TextBlock.TextProperty)?.Path.Path == "LeftScore.Value");
                Identify(left, "Game16Set3Left");
                left.Background = Brushes.Transparent;
                AutomationProperties.SetName(left, "Game 16 set 3 home points");
                grid.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) =>
                {
                    if (e.NewFocus is TextBox editor) Identify(editor, "PointEditor");
                }), true);
                foreach (var box in Descendants<TextBox>(sheet))
                {
                    var path = BindingOperations.GetBinding(box, TextBox.TextProperty)?.Path.Path;
                    if (path == "MatchId.Value" || path == "EndHour.Value") Identify(box, path.Split('.')[0]);
                    if (path == "ComputerNumber.Value" && box.DataContext is SinglePlayer player)
                    {
                        var team = player.ParentTeam;
                        var side = team == vm.HomeTeam ? "Home" : "Away";
                        Identify(box, side + "Player" + (team.Players.IndexOf(player) + 1));
                    }
                }
            };
            view.Content = new Viewbox { Child = sheet, StretchDirection = StretchDirection.DownOnly };
        }

        private void Review()
        {
            review.IsEnabled = false;
            var panel = new SelectMatchesViewModel(new WizardViewModel(), new[] { vm },
                "Upload", "Results", "Select the match to submit to the offline connector.",
                ExportTypes.Upload, Submit);
            view.Content = new SelectMatchesPanel { DataContext = panel };
        }

        private bool Confirm(string message)
        {
            var dialog = Identify(new Window
            {
                Title = "Validation", Owner = this, Width = 440, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            }, "Validation");
            var stack = new StackPanel { Margin = new Thickness(16) };
            stack.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
            foreach (var choice in new[] { "Continue", "Cancel" })
            {
                var button = Identify(new Button { Content = choice, Margin = new Thickness(4) }, choice);
                button.Click += (_, _) => dialog.DialogResult = choice == "Continue";
                stack.Children.Add(button);
            }
            dialog.Content = stack;
            return dialog.ShowDialog() == true;
        }

        private async void Submit(IEnumerable<CompetitiveMatchViewModel> selected)
        {
            var (code, errors) = await new MatchUploader(true).Upload(selected.ToArray());
            requests.Text = env.Server.Uploads.Count.ToString();
            payload.Text = env.Server.Uploads.LastOrDefault() ?? "";
            outcome.Text = code == TabTErrorCode.NoError ? "Accepted" : string.Join(", ", errors);
            env.Server.UploadResult = TabTErrorCode.NoError;
            ShowSheet();
        }
    }
}
