using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PieterP.ScoreSheet.Connector;
using PieterP.ScoreSheet.Localization;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.ScoreSheet.Model.Database.Enums;
using PieterP.ScoreSheet.Model.Database.MatchSystems;
using PieterP.Shared;
using PieterP.Shared.Services;
using static PieterP.ScoreSheet.Localization.Errors;
using static PieterP.ScoreSheet.Localization.Strings;

namespace PieterP.ScoreSheet.Model.Database.Updater {
    public class TabTUpdater {
        private bool _hasDownloadedExtendedDivisions;

        public TabTUpdater() {
            UpdateProgress += (str, error) => Logger.Log(error ? LogType.Exception : LogType.Informational, str);
            _hasDownloadedExtendedDivisions = false;
        }

        private async Task<TabTSeason> FindActiveSeason(IConnector connector, Season? selected = null, bool useStored = true) {
            if (selected == null && useStored)
                selected = DatabaseManager.Current.Settings.CurrentSeason.Value;
            return selected == null
                ? await connector.GetActiveSeason()
                : new TabTSeason(selected.Id, selected.Name, false);
        }

        public async Task<List<Club>?> DownloadClubs(CancellationToken cancellationToken, Season? season) {
            var connectorFactory = ServiceLocator.Resolve<IConnectorFactory>();
            var result = await connectorFactory.Create(true);
            if (result.Connector == null)
                return null;
            try {
                var selectedSeason = await FindActiveSeason(result.Connector, season);
                return await DownloadClubs(result.Connector, selectedSeason, cancellationToken);
            } catch (Exception e) {
                Logger.Log(e);
                return null;
            }
        }

        public async Task<bool> UpdateClubs(CancellationToken cancellationToken, Season? season) {
            var clubs = await DownloadClubs(cancellationToken, season);
            if (clubs == null || cancellationToken.IsCancellationRequested)
                return false;
            DatabaseManager.Current.Clubs.Update(clubs);
            return true;
        }

        private async Task<List<Club>?> DownloadClubs(IConnector connector, TabTSeason season, CancellationToken cancellationToken) {
            UpdateProgress?.Invoke(TabTUpdater_BeginClubUpdate, false);
            if (connector.IsAnonymous)
                UpdateProgress?.Invoke(TabTUpdater_Warning, true);
            var newClubs = new List<Club>();
            try {
                var clubs = await connector.GetClubsAsync(season);
                foreach (var club in clubs) {
                    if (cancellationToken.IsCancellationRequested) {
                        Cancelled();
                        return null;
                    }
                    if (club.UniqueIndex != null && club.UniqueIndex.Length > 0) {
                        var newClub = new Club();
                        newClub.UniqueIndex = club.UniqueIndex;
                        newClub.Province = (Province)club.Region;
                        newClub.Name = club.Name;
                        newClub.LongName = club.LongName;
                        newClub.Venues = club.Venues.Select(v => v.ToString()).ToList();
                        if (newClub.Name == null || newClub.Name.Length == 0)
                            newClub.Name = newClub.LongName;
                        if (newClub.LongName == null || newClub.LongName.Length == 0)
                            newClub.LongName = newClub.Name;
                        newClubs.Add(newClub);
                        Logger.Log(LogType.Debug, Safe.Format(TabTUpdater_AddedClub, newClub.Name, newClub.UniqueIndex));
                    } else {
                        Logger.Log(LogType.Warning, TabTUpdater_NoUniqueId);
                    }
                }
            } catch (Exception e) {
                Logger.Log(e);
                return null;
            }
            if (newClubs.Count == 0) {
                Logger.Log(LogType.Warning, TabTUpdater_NoClubs);
                return null;
            }
            if (cancellationToken.IsCancellationRequested) {
                Cancelled();
                return null;
            }
            UpdateProgress?.Invoke(TabTUpdater_ClubsUpdated, false);
            LogStats(connector.Statistics);
            return newClubs;
        }

        private bool Cancelled() {
            UpdateProgress?.Invoke(TabTUpdater_Canceled, true);
            return false;
        }
        private async Task<List<PlayerCategory>?> DownloadPlayerCategories(IConnector connector, TabTSeason season) {
            var categories = await connector.GetPlayerCategoriesAsync(season);
            if (categories == null || categories.Count() == 0)
                return null;

            var data = new List<PlayerCategory>();
            foreach(var cat in categories) {
                data.Add(new PlayerCategory() {
                    UniqueIndex = cat.UniqueIndex,
                    Name = cat.Name,
                    ShortName = cat.ShortName,
                    RankingCategory = cat.RankingCategory,
                    Sex = cat.Sex,
                    MinimumAge = cat.MinimumAge,
                    MaximumAge = cat.MaximumAge,
                    IsGroup = cat.IsGroup,
                    GroupMembers = cat.GroupMembers
                });
            }
            return data;
        }
        public async Task<bool> UpdateMatches(Club club, Season? selectedSeason, CancellationToken cancellationToken) {
            
            UpdateProgress?.Invoke(TabTUpdater_BeginMatchUpdate, false);

            var connectorFactory = ServiceLocator.Resolve<IConnectorFactory>();
            var connectorResult = await connectorFactory.Create(true);
            var connector = connectorResult.Connector;
            if (connector == null)
                return false;
            if (connector.IsAnonymous)
                UpdateProgress?.Invoke(TabTUpdater_Warning, true);

            try {
                bool everythingOk = true;
                var database = DatabaseManager.Current;
                var previousSeason = database.Settings.CurrentSeason.Value;
                var season = await FindActiveSeason(connector, selectedSeason, false);
                UpdateProgress?.Invoke(Safe.Format(TabTUpdater_DownloadingSeason, season.Name), false);
                if (cancellationToken.IsCancellationRequested)
                    return Cancelled();

                var newClubs = await DownloadClubs(connector, season, cancellationToken);
                if (newClubs == null)
                    return false;
                var downloadedClub = newClubs.FirstOrDefault(c => c.UniqueIndex == club.UniqueIndex);
                if (downloadedClub == null) {
                    UpdateProgress?.Invoke(TabTUpdater_NoClubs, true);
                    return false;
                }
                club = downloadedClub;

                var newCategories = await DownloadPlayerCategories(connector, season);
                if (newCategories == null) {
                    UpdateProgress?.Invoke(Safe.Format(TabTUpdater_MembersListError, 0), true);
                    return false;
                }
                if (cancellationToken.IsCancellationRequested)
                    return Cancelled();

                // get the divisions
                var divisions = new List<TabTDivision>();
                var divList = new List<TabTDivisionRegion> { TabTDivisionRegion.Super, TabTDivisionRegion.National };
                if (club.Province != null) {
                    divList.Add(club.Province.Value.ToDivisionLevel());
                    if (club.Province.Value.IsFlemish())
                        divList.Add(TabTDivisionRegion.RegionalVTTL);
                    else if (club.Province.Value.IsWalloon())
                        divList.Add(TabTDivisionRegion.RegionalIWB);
                }
                foreach (var div in divList) {
                    if (cancellationToken.IsCancellationRequested) {
                        return Cancelled();
                    }
                    try {
                        divisions.AddRange(await connector.GetDivisions(div, season));
                    } catch (Exception e) {
                        Logger.Log(e);
                        UpdateProgress?.Invoke(Safe.Format(TabTUpdater_DivisionError, div.ToString()), true);
                        everythingOk = false;
                    }
                }
                UpdateProgress?.Invoke(TabTUpdater_DivisionsDownloaded, false);

                if (cancellationToken.IsCancellationRequested) {
                    return Cancelled();
                }
                var teams = (await connector.GetTeams(club.UniqueIndex!, season)).ToList();
                if (teams.Count == 0) {
                    UpdateProgress?.Invoke(TabTUpdater_NoTeams, true);
                    return false;
                }
                UpdateProgress?.Invoke(Safe.Format(TabTUpdater_TeamsDownloaded, club.UniqueIndex), false);

                var newMembers = previousSeason?.Id == season.Id
                    ? database.Members.Database.ToList()
                    : new List<MemberList>();

                // Download same-province members into the staged member collection.
                foreach (var ce in newClubs) {
                    if (ce.Province == club.Province) {
                        if (cancellationToken.IsCancellationRequested) {
                            return Cancelled();
                        }
                        if (!await RefreshMemberList(connector, ce.UniqueIndex!, PlayerCategoryDatabase.GetDefaultCategory(newCategories), season, newMembers, newClubs)) {
                            everythingOk = false;
                            UpdateProgress?.Invoke(Safe.Format(TabTUpdater_MembersListError, ce.UniqueIndex), true);
                        }
                    }
                }
                UpdateProgress?.Invoke(TabTUpdater_MemberListsDownloaded, false);

                var newMatchList = new List<MatchStartInfo>();
                foreach (var team in teams) {
                    if (cancellationToken.IsCancellationRequested) {
                        return Cancelled();
                    }
                    team.Team = team.Team?.Trim();
                    var matches = await connector.GetMatches(club.UniqueIndex!, team, season);
                    UpdateProgress?.Invoke(Safe.Format(TabTUpdater_MatchDetailsDownloaded, team.Team, team.DivisionName), false);
                    bool hasWarned = false;
                    foreach (var match in matches) {
                        if (cancellationToken.IsCancellationRequested) {
                            return Cancelled();
                        }
                        if (!await RefreshMemberList(connector, match.HomeClub, team.DivisionCategory, season, newMembers, newClubs)) {
                            everythingOk = false;
                            UpdateProgress?.Invoke(Safe.Format(TabTUpdater_MembersListError, match.HomeClub), true);
                        }
                        if (cancellationToken.IsCancellationRequested) {
                            return Cancelled();
                        }
                        if (!await RefreshMemberList(connector, match.AwayClub, team.DivisionCategory, season, newMembers, newClubs)) {
                            everythingOk = false;
                            UpdateProgress?.Invoke(Safe.Format(TabTUpdater_MembersListError, match.AwayClub), true);
                        }
                        var m = await CreateMatch(connector, club, team, match, divisions, season, newClubs, newCategories);
                        if (m != null) {
                            newMatchList.Add(m);
                        } else {
                            everythingOk = false;
                            if (!hasWarned) {
                                UpdateProgress?.Invoke(Safe.Format(TabTUpdater_MatchDetailsError, team.Team), true);
                                hasWarned = true;
                            }
                        }
                    }
                }
                if (cancellationToken.IsCancellationRequested) {
                    return Cancelled();
                }
                if (!everythingOk) {
                    UpdateProgress?.Invoke(TabTUpdater_UpdateFailed, true);
                    return false;
                }
                database.ApplyClubData(club.LongName, club.UniqueIndex, new Season { Id = season.Id, Name = season.Name },
                    newMembers, newClubs, newMatchList, newCategories);
                UpdateProgress?.Invoke(TabTUpdater_Finished, false);
                UpdateProgress?.Invoke(TabTUpdater_UpdateSucceeded, false);
                LogStats(connector.Statistics);
                return true;
            } catch (Exception e) {
                Logger.Log(e);
                UpdateProgress?.Invoke(TabTUpdater_UpdateFailed, true);
                return false;
            }
        }
        private async Task<MatchStartInfo?> CreateMatch(IConnector connector, Club club, TabTTeam team, TabTMatch match, IList<TabTDivision> divisions, TabTSeason season, IList<Club> clubs, IList<PlayerCategory> categories) {
            var ms = ServiceLocator.Resolve<MatchSystemFactory>()[team.MatchType];
            if (ms == null) {
                Logger.Log(LogType.Exception, Safe.Format(TabTUpdater_MatchSystemNotFound, team.MatchType, match.MatchId, team.Team, team.DivisionId));
                return null;
            }
            var newMatch = new MatchStartInfo();
            newMatch.IsOfficial = true;
            newMatch.MatchSystemId = ms.Id;
            newMatch.AwayClub = match.AwayClub;
            newMatch.AwayTeam = match.AwayTeam.Trim();  // team names in super have a trailing space
            newMatch.HomeClub= match.HomeClub;
            newMatch.HomeTeam = match.HomeTeam.Trim();  // team names in super have a trailing space
            newMatch.MatchId = match.MatchId;
            newMatch.Series = team.DivisionName;

            if (match.VenueId != null) {
                Club? vc = null;
                if (match.VenueClub != null && match.VenueClub.Length > 0) {
                    vc = clubs.FirstOrDefault(c => c.UniqueIndex == match.VenueClub);
                }
                if (vc == null)
                    vc = club;
                if (club.Venues != null && match.VenueId > 0 && match.VenueId <= club.Venues.Count) {
                    newMatch.Venue = club.Venues[match.VenueId.Value - 1];
                }
            } 
            if (newMatch.Venue == null) {
                newMatch.Venue = club.Venues.FirstOrDefault();
            }
            
            var wn = match.WeekName;
            if (match.DateSpecified) {
                newMatch.Date = match.Date.ToFormattedDate();
                newMatch.WeekStart = match.Date.FindStartOfWeek();
            } else {
                if (match.HomeClub != "-" && match.AwayClub != "-") {
                    UpdateProgress?.Invoke(Safe.Format(TabTUpdater_InvalidMatchDate, team.Team), true);
                }
                newMatch.WeekStart = await GuessWeek(connector, team.DivisionId, season, match.WeekName, divisions);
                if (newMatch.WeekStart == null) {
                    UpdateProgress?.Invoke(Safe.Format(TabTUpdater_NoWeek, team.Team, team.DivisionName), false);
                    UpdateProgress?.Invoke(Safe.Format(TabTUpdater_InvalidDateInfo, match.HomeTeam, match.AwayTeam, match.MatchId), false);
                } else if (match.HomeClub == "-" || match.AwayClub == "-") {
                    UpdateProgress?.Invoke(Safe.Format(TabTUpdater_MatchPlanned, match.HomeTeam, match.AwayTeam, match.MatchId, newMatch.WeekStart.Value.ToString("D")), false);
                }
            }
            if (match.TimeSpecified)
                newMatch.StartHour = match.Time.ToFormattedTime();
            var div = divisions.Where(d => d.Id == team.DivisionId).FirstOrDefault();
            if (div == null) {
                if (await DownloadAllDivisions(connector, divisions, season))
                    div = divisions.Where(d => d.Id == team.DivisionId).FirstOrDefault(); // try again, onw with all divisions downloaded
            }

            if (div != null) {
                newMatch.Region = (Region)div.Region;
                newMatch.Level = newMatch.Region.Value.ToLevel();
                newMatch.PlayerCategory = div.PlayerCategory;

                // parse series; we can't get this directly from the webservice
                int startFrom = -1;
                if (div.Name.StartsWith("Afdeling ") || div.Name.StartsWith("Division ")) {
                    startFrom = 9;
                } else if (div.Name.StartsWith("Reeks ") || div.Name.StartsWith("Série ") || div.Name.StartsWith("Serie ")) {
                    startFrom = 6;
                }
                if (startFrom >= 0 && newMatch.Level != Level.Super) {
                    int seriesEnd = div.Name.IndexOf(' ', startFrom);
                    if (seriesEnd != -1) {
                        newMatch.Series = div.Name.Substring(startFrom, seriesEnd - startFrom);
                    }
                } else {
                    newMatch.Series = string.Empty;
                }

                // parse men/women, interclub/super/youth/cup/veterans
                // we can't get this information directly from the webservice
                GuessTypeInfo(newMatch, div.PlayerCategory, div.Name, categories);
            } else {
                UpdateProgress?.Invoke(Safe.Format(TabTUpdater_CannotFindDivision, match.MatchId), true);
                Logger.Log(LogType.Exception, Safe.Format(TabTUpdater_CannotFindDivisionWMatchWTeam, team.DivisionId, match.MatchId, team.Team));
                return null;
            }            

            return newMatch;
        }
        private async Task<bool> DownloadAllDivisions(IConnector connector, IList<TabTDivision> divisions, TabTSeason season) {
            if (_hasDownloadedExtendedDivisions)
                return false;
            try {
                divisions.AddRange(await connector.GetDivisions(null, season));
            } catch (Exception e) {
                Logger.Log(e);
                UpdateProgress?.Invoke(TabTUpdater_AdditionalDivisionError, true);
                return false;
            }
            UpdateProgress?.Invoke(TabTUpdater_AdditionalDivisionsDownloaded, false);
            _hasDownloadedExtendedDivisions = true;
            return true;
        }
        private async Task<MatchStartInfo?> CreateMatch(IConnector connector, TabTMatch match, Division division, TabTSeason season) {
            var ms = ServiceLocator.Resolve<MatchSystemFactory>()[division.MatchSystemId];
            if (ms == null) {
                //Logger.Log(LogType.Exception, Safe.Format(TabTUpdater_MatchSystemNotFound, team.MatchType, match.MatchId, team.Team, team.DivisionId));
                return null;
            }
            var newMatch = new MatchStartInfo();
            newMatch.IsOfficial = true;
            newMatch.MatchSystemId = ms.Id;
            newMatch.AwayClub = match.AwayClub;
            newMatch.AwayTeam = match.AwayTeam.Trim();  // team names in super have a trailing space
            newMatch.HomeClub = match.HomeClub;
            newMatch.HomeTeam = match.HomeTeam.Trim();  // team names in super have a trailing space
            newMatch.MatchId = match.MatchId;
            newMatch.Series = division.Name;

            var club = DatabaseManager.Current.Clubs[match.HomeClub];
            if (match.VenueId != null) {
                Club? vc = null;
                if (match.VenueClub != null && match.VenueClub.Length > 0) {
                    vc = DatabaseManager.Current.Clubs[match.VenueClub];
                }
                if (vc == null)
                    vc = club;
                if (club?.Venues != null && match.VenueId > 0 && match.VenueId <= club.Venues.Count) {
                    newMatch.Venue = club.Venues[match.VenueId.Value - 1];
                }
            }
            if (newMatch.Venue == null) {
                newMatch.Venue = club?.Venues.FirstOrDefault();
            }

            var wn = match.WeekName;
            if (match.DateSpecified) {
                newMatch.Date = match.Date.ToFormattedDate();
                newMatch.WeekStart = match.Date.FindStartOfWeek();
            } else {
                if (match.HomeClub != "-" && match.AwayClub != "-") {
                    //UpdateProgress?.Invoke(Safe.Format(TabTUpdater_InvalidMatchDate, team.Team), true);
                }
                newMatch.WeekStart = await GuessWeek(connector, division.Id, season, match.WeekName);
                if (newMatch.WeekStart == null) {
                    //UpdateProgress?.Invoke(Safe.Format(TabTUpdater_NoWeek, team.Team, division.Name), true);
                    //UpdateProgress?.Invoke(Safe.Format(TabTUpdater_InvalidDateInfo, match.HomeTeam, match.AwayTeam), true);
                } else if (match.HomeClub == "-" || match.AwayClub == "-") {
                    //UpdateProgress?.Invoke(Safe.Format(TabTUpdater_MatchPlanned, match.HomeTeam, match.AwayTeam, newMatch.WeekStart.Value.ToString("D")), false);
                }
            }
            if (match.TimeSpecified)
                newMatch.StartHour = match.Time.ToFormattedTime();

            newMatch.Region = division.Region;
            newMatch.Level = newMatch.Region.Value.ToLevel();
            newMatch.PlayerCategory = division.PlayerCategory;

            // parse series; we can't get this directly from the webservice
            int startFrom = -1;
            if (division.Name.StartsWith("Afdeling ") || division.Name.StartsWith("Division ")) {
                startFrom = 9;
            } else if (division.Name.StartsWith("Reeks ") || division.Name.StartsWith("Série ") || division.Name.StartsWith("Serie ")) {
                startFrom = 6;
            }
            if (startFrom >= 0 && newMatch.Level != Level.Super) {
                int seriesEnd = division.Name.IndexOf(' ', startFrom);
                if (seriesEnd != -1) {
                    newMatch.Series = division.Name.Substring(startFrom, seriesEnd - startFrom);
                }
            } else {
                newMatch.Series = string.Empty;
            }

            // parse men/women, interclub/super/youth/cup/veterans
            // we can't get this information directly from the webservice
            GuessTypeInfo(newMatch, division.PlayerCategory, division.Name);

            return newMatch;
        }

        private void GuessTypeInfo(PlayerCategory playerCategory, out bool veterans, out bool youth, out bool women, out bool men) {
            youth = false;
            if (playerCategory.MaximumAge != null && playerCategory.MaximumAge <= 21)
                youth = true;
            veterans = false;
            if (playerCategory.MinimumAge != null && playerCategory.MinimumAge >= 39)
                veterans = true;
            women = false;
            men = false;
            if (playerCategory.Sex == "F")
                women = true;
            else
                men = true;
        }
        private void GuessGroupInfo(PlayerCategory playerCategory, out bool veterans, out bool youth, out bool women, out bool men, IList<PlayerCategory>? categories) {
            var groups = playerCategory.GroupMembers?.Split(',');
            if (groups != null) {
                veterans = true;
                youth = true;
                women = true;
                men = true;
                // make sure all subcategories agree on which type of category this is
                foreach (var groupStr in groups) {
                    if (int.TryParse(groupStr, out int group)) {
                        var cat = categories == null ? DatabaseManager.Current.PlayerCategories[group] : categories.FirstOrDefault(c => c.UniqueIndex == group);
                        if (cat != null) {
                            bool v, y, m, w;
                            GuessTypeInfo(cat, out v, out y, out w, out m);
                            veterans &= v;
                            youth &= y;
                            women &= w;
                            men &= m;
                        }
                    }
                }
            } else { // invalid data
                veterans = false;
                youth = false;
                women = false;
                men = false;
            }
        }
        private void GuessTypeInfo(MatchStartInfo match, int category, string? divisionTitle, IList<PlayerCategory>? categories = null) {
            divisionTitle = divisionTitle?.ToLower();
            bool super = match.Level == Level.Super;
            bool cup = divisionTitle?.Contains("beker") ?? false;
            bool youth = false, veterans = false, men = false, women = false;

            var playerCategory = categories == null ? DatabaseManager.Current.PlayerCategories[category] : categories.FirstOrDefault(c => c.UniqueIndex == category);
            if (playerCategory != null) {
                if (playerCategory.IsGroup) {
                    GuessGroupInfo(playerCategory, out veterans, out youth, out women, out men, categories);
                } else {
                    GuessTypeInfo(playerCategory, out veterans, out youth, out women, out men);
                }
            }
            //switch (category) {
            //    // hack omdat er nog wat fouten in de online database zitten
            //    // (geen MaximumAge en MinimumAge ingevuld bij bepaalde categorieen)
            //    case 3:
            //    case 4:
            //    case 41:
            //    case 42:
            //    case 43:
            //    case 44:
            //        veterans = (category == 3 || category == 4);
            //        youth = (category == 41 || category == 42);
            //        women = (category == 44 || category == 42 || category == 4);
            //        men = !women;
            //        break;

            //    default:
            //}
            bool interclub = !super && !cup && !youth && !veterans;
            match.Men = men;
            match.Women = women;
            match.Interclub = interclub;
            match.Super = super;
            match.Cup = cup;
            match.Youth = youth;
            match.Veterans = veterans;
        }

        private async Task<DateTime?> GuessWeek(IConnector connector, int divisionId, TabTSeason season, string weekName, IList<TabTDivision>? divisions = null) {
            var matches = await connector.GetMatches(divisionId, season, weekName);
            var dates = new Dictionary<DateTime, int>();
            // count which week starts are most common
            foreach (var m in matches) {
                if (m.DateSpecified) {
                    var d = m.Date.FindStartOfWeek();
                    if (dates.TryGetValue(d, out int value)) {
                        dates[d] = value + 1;
                    } else {
                        dates[d] = 1;
                    }
                }
            }
            if (dates.Keys.Count == 0) {
                return null; // we can't guess a week if there are no matches with a date
            }
            var keys = dates.Keys.OrderByDescending(k => dates[k]).ToList();
            var max = dates[keys[0]];
            var maxDates = keys.Where(k => dates[k] == max); // filter out all the dates that have the maximum number of matchcounts
            if (maxDates.Count() == 1) { // if we have only one date that sticks out as the most likely, use this one
                return maxDates.First();
            } // else: there are multiple dates that are equally likely; in this case, we don't have a good result

            //////////////////////////////////////////////////////////
            // worst case, let's do a last ditch effort to find a date
            if (divisions == null || keys.Count() == 0)
                return null; // we can't do this if we don't have the divisions or dates
            var division = divisions.FirstOrDefault(c => c.Id == divisionId);
            if (division == null)
                return null; // we can't find the division in the division list (weird)

            // go through all the divisions with the same category, find the matches for each of these divisions for the same week, and see
            // if we can find a weekstart that is common
            foreach (var d in divisions) {
                if (d.Id == divisionId || d.PlayerCategory != division.PlayerCategory || d.MatchSystemId != division.MatchSystemId || d.Region != division.Region)
                    continue; // skip irrelevant divisions
                // we have a relevant division; get the matches for this division for the same week
                var otherMatches = await connector.GetMatches(d.Id, season, weekName);
                // if otherMatches is not empty, loop through the matches and see if we can find a weekstart that is common with the original matches; if so, add 1 to the value in the dates dictionary for this weekstart
                if (otherMatches != null) {
                    foreach (var m in otherMatches) {
                        if (m.DateSpecified) {
                            var date = m.Date.FindStartOfWeek();
                            if (dates.TryGetValue(date, out int value)) {
                                dates[date] = value + 1;
                            }
                        }
                    }
                }
            }
            // search 
            keys = dates.Keys.OrderByDescending(k => dates[k]).ToList();
            max = dates[keys[0]];
            maxDates = keys.Where(k => dates[k] == max); // filter out all the dates that have the maximum number of matchcounts
            if (maxDates.Count() == 1) { // if we have only one date that sticks out as the most likely, use this one
                return maxDates.First();
            } // else: there are multiple dates that are equally likely; in this case, we don't have a good result
            return null;
        }
        public async Task<bool> RefreshMemberList(string clubId, int category) {
            var connectorFactory = ServiceLocator.Resolve<IConnectorFactory>();
            var connectorResult = await connectorFactory.Create(true, false);
            var connector = connectorResult.Connector;
            if (connector == null)
                return false;
            return await RefreshMemberList(connector, clubId, category, await FindActiveSeason(connector));
        }
        private async Task<bool> RefreshMemberList(IConnector connector, string clubId, int category, TabTSeason season,
            List<MemberList>? stagedMembers = null, IList<Club>? stagedClubs = null) {
            var ml = stagedMembers == null ? DatabaseManager.Current.Members[clubId, category] :
                stagedMembers.FirstOrDefault(m => m.ClubId == clubId && m.Category == category);
            if (clubId == "-" || ml != null && ml.LastUpdated != null && (ServiceLocator.Today - ml.LastUpdated.Value.Date) < UpdateInterval) {
                // do not download the same member list multiple times per day
                return true;
            }

            try {
                var members = await connector.GetMembers(clubId, category, season);
                var list = new MemberList();
                list.ClubId = clubId;
                list.Category = category;
                list.LastUpdated = ServiceLocator.Now;
                list.Entries = new List<Member>();
                members = FixMembers(members);
                foreach (var m in members) {
                    var newMember = new Member();
                    newMember.ComputerNumber = m.VttlIndex;
                    newMember.Firstname = m.Firstname;
                    newMember.Lastname = m.Lastname;
                    newMember.Position = m.Position;
                    newMember.RankIndex = m.RankIndex;
                    newMember.Ranking = m.Ranking;
                    newMember.Status = ToPlayerStatus(m.Status);
                    list.Entries.Add(newMember);
                }
                if (stagedMembers == null) {
                    DatabaseManager.Current.Members.Update(list, false);
                } else {
                    if (ml != null)
                        stagedMembers.Remove(ml);
                    stagedMembers.Add(list);
                }
            } catch (Exception e) {
                Logger.Log(e);
                return false;
            }
            var club = stagedClubs == null ? DatabaseManager.Current.Clubs[clubId] : stagedClubs.FirstOrDefault(c => c.UniqueIndex == clubId);
            string clubName = clubId;
            if (club != null) {
                clubName = $"{ club.Name } ({ clubName })";
            }
            UpdateProgress?.Invoke(Safe.Format(TabTUpdater_MemberListDownloaded, clubName), false);
            return true;

            static IEnumerable<TabTMember> FixMembers(IEnumerable<TabTMember> members) {
                if (members == null)
                    return Enumerable.Empty<TabTMember>();

                var activeMembers = members.Where(c => c.Status == "A" /* actief */
                || c.Status == "V"  /* recreant reserve */
                || c.Status == "S"  /* super */
                || c.Status == "T"  /* dubbele aansluiting (super) */
                || c.Status == "O"  /* half seizoen */
                || c.Status == "P" /* vrijetijdsspeler */
                || c.Status == "D" /* dubbele aansluiting (super dames) */).ToList();
                if (activeMembers.Count == 0) {
                    return members; // weird
                } else {
                    for (int i = 0; i < activeMembers.Count; i++) {
                        activeMembers[i].Position = i + 1; // fix player positions if we've filtered out non-active players
                    }
                }
                return activeMembers;
            }

            static PlayerStatus ToPlayerStatus(string status) {
                return status switch
                {
                    "V" => PlayerStatus.RecreantReserve,
                    "S" => PlayerStatus.Super,
                    "T" => PlayerStatus.DoubleAffiliationSuper,
                    "O" => PlayerStatus.MidSeason,
                    "P" => PlayerStatus.FreeTime,
                    _ => PlayerStatus.Active,
                };
            }
        }

        public async Task<IList<Division>?> GetDivisions(Region level) {
            var connectorFactory = ServiceLocator.Resolve<IConnectorFactory>();
            var connectorResult = await connectorFactory.Create(true);
            var connector = connectorResult.Connector;
            if (connector == null)
                return null;

            var divisionList = new List<Division>();
            try {                
                var divisions = await connector.GetDivisions((TabTDivisionRegion)level, await FindActiveSeason(connector));
                foreach (var division in divisions) {
                    var d = new Division();
                    d.Id = division.Id;
                    d.Name = division.Name;
                    d.MatchSystemId = division.MatchSystemId;
                    d.PlayerCategory = division.PlayerCategory;
                    d.Region = (Region)division.Region;
                    divisionList.Add(d);
                }
            } catch (Exception e) {
                Logger.Log(e);
                return null;
            }

            if (divisionList.Count == 0) {
                return null;
            } else {
                LogStats(connector.Statistics);
                return divisionList;
            }
        }
        public async Task<IList<MatchStartInfo>?> GetDivisionMatches(Division division) {
            var connectorFactory = ServiceLocator.Resolve<IConnectorFactory>();
            var connectorResult = await connectorFactory.Create(true);
            var connector = connectorResult.Connector;
            if (connector == null)
                return null;

            var matchList = new List<MatchStartInfo>();
            try {
                var season = await FindActiveSeason(connector);
                var matches = await connector.GetMatches(division.Id, season);
                foreach (var match in matches) {
                    var club = DatabaseManager.Current.Clubs[match.HomeClub];
                    var m = await CreateMatch(connector, match, division, season);
                    if (m != null)
                        matchList.Add(m);
                }
            } catch (Exception e) {
                Logger.Log(e);
                return null;
            }

            if (matchList.Count == 0) {
                return null;
            } else {
                LogStats(connector.Statistics);
                return matchList;
            }
        }

        private void LogStats(IDictionary<string, int> stats) {
            var output = string.Join(",", stats.Keys.Select(k => $"{ k } ({ stats[k] }x)"));
            Logger.Log(LogType.Debug, Safe.Format(TabTUpdater_Stats, output));
        }

        public event Action<string, bool> UpdateProgress;

        private static readonly TimeSpan UpdateInterval = new TimeSpan(12, 0, 0); // do not update member lists that are younger than 12 hours
    }
}
