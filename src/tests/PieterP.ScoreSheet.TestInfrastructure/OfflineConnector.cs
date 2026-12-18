using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using PieterP.ScoreSheet.Connector;
using PieterP.ScoreSheet.Model.Interfaces;
using PieterP.Shared.Cells;

namespace PieterP.ScoreSheet.TestInfrastructure
{
    // Deliberately never constructs a WCF client. Unexpected operations fail immediately.
    public class OfflineConnector : IConnector, IConnectorFactory, INetworkAvailabilityService
    {
        public TabTErrorCode LoginResult { get; set; } = TabTErrorCode.NoError;
        public TabTErrorCode UploadResult { get; set; } = TabTErrorCode.NoError;
        public List<string> Uploads { get; } = new List<string>();
        public int SeasonFailuresRemaining { get; set; }
        public TabTSeason ActiveSeason { get; set; } = new TabTSeason(27, "2026-2027", true);
        public int SeasonRequests { get; private set; }
        public List<(string Club, int Category)> MemberRequests { get; } = new List<(string, int)>();
        public IEnumerable<TabTMember> Members { get; set; } = Array.Empty<TabTMember>();
        public bool IsAnonymous => false;
        public IDictionary<string, int> Statistics { get; } = new Dictionary<string, int>();
        public ReadonlyManualCell<bool> IsNetworkAvailable { get; } = new ReadonlyManualCell<bool>(() => true);
        public void TriggerManually() => IsNetworkAvailable.Refresh();
        public void SetDefaultCredentials(string? username, string? password) { }

        public Task<(IConnector?, TabTErrorCode)> Create(bool allowAnonymous = false, bool showUi = true) =>
            Task.FromResult<(IConnector?, TabTErrorCode)>((LoginResult == TabTErrorCode.NoError ? this : null, LoginResult));

        public Task<(TabTErrorCode, IEnumerable<string>)> UploadAsync(string csv)
        {
            Uploads.Add(csv);
            return Task.FromResult<(TabTErrorCode, IEnumerable<string>)>((UploadResult,
                UploadResult == TabTErrorCode.NoError ? Array.Empty<string>() : new[] { "Upload failed" }));
        }

        public Task<TabTSeason> GetActiveSeason()
        {
            SeasonRequests++;
            if (SeasonFailuresRemaining > 0)
            {
                SeasonFailuresRemaining--;
                return Task.FromException<TabTSeason>(new IOException("Simulated network failure"));
            }
            return Task.FromResult(ActiveSeason);
        }

        public Task<IEnumerable<TabTMember>> GetMembers(string clubId, int category, TabTSeason? season, bool extendedInfo = false)
        {
            MemberRequests.Add((clubId, category));
            return Task.FromResult(Members);
        }

        public Task<(TabTErrorCode, TabTInfo?)> TestAsync() => throw new NotSupportedException();
        public Task<IEnumerable<TabTSeason>> GetSeasonsAsync() => throw new NotSupportedException();
        public virtual Task<IEnumerable<TabTClub>> GetClubsAsync(TabTSeason? season) => throw new NotSupportedException();
        public virtual Task<IEnumerable<TabTTeam>> GetTeams(string clubId, TabTSeason? season) => throw new NotSupportedException();
        public virtual Task<IEnumerable<TabTMatch>> GetMatches(string clubId, TabTTeam team, TabTSeason? season) => throw new NotSupportedException();
        public Task<IEnumerable<TabTMatch>> GetMatches(int divisionId, TabTSeason? season, string? weekName = null) => throw new NotSupportedException();
        public Task<TabTMatch?> GetMatchDetails(string club, string matchId, TabTSeason? season) => throw new NotSupportedException();
        public virtual Task<IEnumerable<TabTDivision>> GetDivisions(TabTDivisionRegion? level, TabTSeason? season) => throw new NotSupportedException();
        public Task<IEnumerable<TabTMatchSystem>> GetMatchSystemsAsync() => throw new NotSupportedException();
        public virtual Task<IEnumerable<TabTPlayerCategory>> GetPlayerCategoriesAsync(TabTSeason? season) => throw new NotSupportedException();
    }
}
