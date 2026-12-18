using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text;
using PieterP.ScoreSheet.Connector;
using PieterP.ScoreSheet.Localization;
using PieterP.ScoreSheet.Model.Database;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.ScoreSheet.Model.Interfaces;
using PieterP.Shared;
using PieterP.Shared.Cells;
using PieterP.Shared.Interfaces;
using PieterP.Shared.Services;

namespace PieterP.ScoreSheet.ViewModels.Services {
    public class MatchTrackerService : IDisposable {
        public MatchTrackerService() {
            _timer = ServiceLocator.Resolve<ITimerService>();
            this.AwayMatches = new ObservableCollection<AwayMatchInfo>();
            this.TrackCount = Cell.Create(0);

            _settings = DatabaseManager.Current.Settings;
            _fixtures = DatabaseManager.Current.MatchStartInfo;
            _observedSettings = new INotifyPropertyChanged[] {
                _settings.HomeClubId, _settings.FollowAway, _settings.EnableLiveUpdates,
                _settings.EnableLiveUpdatesForSuperOnly, _settings.CurrentSeason
            };
            foreach (var setting in _observedSettings)
                setting.PropertyChanged += SettingChanged;
            _fixtures.DataUpdated += FixturesChanged;
            _timer.Tick += Timer_Tick;
            Initialize();
        }

        private void SettingChanged(object sender, PropertyChangedEventArgs e) => Initialize();
        private void FixturesChanged(AbstractDatabase<List<MatchStartInfo>> source) => Initialize();

        private void Initialize() {
            if (_disposed)
                return;
            _generation++;
            _timer.Stop();
            AwayMatches.Clear();
            _matches = new List<MatchStartInfo>();
            string? homeClub = _settings.HomeClubId.Value;
            if (!string.IsNullOrEmpty(homeClub)) {
                _matches = _fixtures.GetMatchesAtDate(ServiceLocator.Today, false, false)
                    .Where(m => m.HomeClub != homeClub && !MatchStartInfo.IsByeIndex(m.HomeClub)).ToList();
            }
            TrackCount.Value = _matches.Count;
            _enabled = _matches.Count > 0 && _settings.FollowAway.Value && _settings.EnableLiveUpdates.Value
                && !_settings.EnableLiveUpdatesForSuperOnly.Value;
            if (_enabled) {
                _timer.Start(new TimeSpan(0, 5, 0));
                Timer_Tick(_timer);
            }
        }

        public ObservableCollection<AwayMatchInfo> AwayMatches { get; private set; }
        public Cell<int> TrackCount { get; private set; }

        private async void Timer_Tick(ITimerService obj) {
            if (_disposed || !_enabled || _pollingGeneration == _generation || _matches == null)
                return;
            var generation = _generation;
            var matches = _matches;
            string? home = DatabaseManager.Current.Settings.HomeClubId.Value;
            if (home == null)
                return;

            if (!ServiceLocator.Resolve<INetworkAvailabilityService>().IsNetworkAvailable.Value)
                return; // no network connection available

            _pollingGeneration = generation;
            try {
                var connector = ServiceLocator.Resolve<IConnector>();
                connector.SetDefaultCredentials(DatabaseManager.Current.Settings.TabTUsername.Value, DatabaseManager.Current.Settings.TabTPassword.Value);

                foreach (var m in matches) {
                    if (generation != _generation)
                        return;
                    if (m.MatchId != null) {
                        try {
                            var storedSeason = DatabaseManager.Current.Settings.CurrentSeason.Value;
                            var season = storedSeason != null
                                ? new TabTSeason(storedSeason.Id, storedSeason.Name, false)
                                : await connector.GetActiveSeason();
                            if (generation != _generation)
                                return;
                            var match = await connector.GetMatchDetails(home, m.MatchId, season);
                            if (generation != _generation)
                                return;
                            if (match != null && match.Details != null) {
                                var am = AwayMatches.Where(c => c.MatchId == m.MatchId).FirstOrDefault();
                                if (am == null) {
                                    am = new AwayMatchInfo(m.MatchId, m.HomeTeam ?? Strings.MatchTracker_Home, m.HomeClub ?? "", m.AwayTeam ?? Strings.MatchTracker_Away, m.AwayClub ?? "");
                                    AwayMatches.Add(am);
                                }
                                am.HomeMatchesWon.Value = match.Details.HomeScore;
                                am.AwayMatchesWon.Value = match.Details.AwayScore;
                                am.HomePlayers.Value = match.Details.HomePlayers;
                                am.AwayPlayers.Value = match.Details.AwayPlayers;
                            }
                        } catch (Exception e) {
                            Logger.Log(e);
                        }
                    }
                }
            } catch (Exception e) {
                Logger.Log(e);
            } finally {
                if (_pollingGeneration == generation)
                    _pollingGeneration = -1;
            }
        }

        public void Dispose() {
            _disposed = true;
            _generation++;
            _enabled = false;
            _timer.Stop();
            _timer.Tick -= Timer_Tick;
            foreach (var setting in _observedSettings)
                setting.PropertyChanged -= SettingChanged;
            _fixtures.DataUpdated -= FixturesChanged;
            AwayMatches.Clear();
            TrackCount.Value = 0;
        }

        private readonly ITimerService _timer;
        private readonly SettingsDatabase _settings;
        private readonly MatchStartInfoDatabase _fixtures;
        private readonly INotifyPropertyChanged[] _observedSettings;
        private bool _enabled, _disposed;
        private int _generation, _pollingGeneration = -1;
        private IList<MatchStartInfo>? _matches;
    }

    public class AwayMatchInfo {
        public AwayMatchInfo(string matchId, string homeTeam, string homeClub, string awayTeam, string awayClub) {
            this.MatchId = matchId;
            this.HomeTeam = homeTeam;
            this.HomeClubId = homeClub;
            this.AwayTeam = awayTeam;
            this.AwayClubId = awayClub;
            this.HomeMatchesWon = Cell.Create(0);
            this.AwayMatchesWon = Cell.Create(0);
            this.HomePlayers = Cell.Create<MatchPlayer[]?>(null);
            this.AwayPlayers = Cell.Create<MatchPlayer[]?>(null);
        }
        public string MatchId { get; private set; }
        public string HomeTeam { get; private set; }
        public string HomeClubId { get; private set; }
        public string AwayTeam { get; private set; }
        public string AwayClubId { get; private set; }
        public Cell<int> HomeMatchesWon { get; private set; }
        public Cell<int> AwayMatchesWon { get; private set; }
        public Cell<MatchPlayer[]?> HomePlayers { get; private set; }
        public Cell<MatchPlayer[]?> AwayPlayers { get; private set; }
    }
}

