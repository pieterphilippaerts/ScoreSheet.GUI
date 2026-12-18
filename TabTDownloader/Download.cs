using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceModel.Channels;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Serialization;
using TabTService;

namespace TabTDownloader
{
    internal sealed class Download : IDisposable
    {
        private readonly TabTAPI_PortTypeClient client = new TabTAPI_PortTypeClient();
        private readonly CredentialsType credentials;
        private readonly Action<string> log;
        private readonly CancellationToken stop;
        private readonly int limit;
        private int calls;
        private byte[]? response;
        private string folder = "";

        public Download(string user, string password, int limit, CancellationToken stop, Action<string> log)
        {
            this.limit = limit;
            this.stop = stop;
            this.log = log;
            credentials = new CredentialsType { Account = user, Password = password };
            var binding = new CustomBinding(client.Endpoint.Binding);
            var encoder = binding.Elements.Find<MessageEncodingBindingElement>();
            binding.Elements[binding.Elements.IndexOf(encoder)] = new ResponseCapture(encoder, bytes => response = bytes);
            binding.SendTimeout = TimeSpan.FromMinutes(3);
            client.Endpoint.Binding = binding;
        }

        public void Dispose()
        {
            credentials.Password = null;
            client.Abort();
        }

        // Calls are sequential. Never retry a failed request automatically.
        private async Task BeginCall(string label)
        {
            stop.ThrowIfCancellationRequested();
            if (calls >= limit)
                throw new InvalidOperationException("Request limit reached. Resume later to fetch the remaining files.");
            if (calls > 0) await Task.Delay(1000, stop);
            response = null;
            log($"[{++calls}/{limit}] {label}");
        }

        public async Task Run(string root, string diest, bool opponents, Func<string, bool> confirm)
        {
            await BeginCall("Checking account and quota");
            var login = (await client.TestAsync(new TestRequest { Credentials = credentials })).TestResponse;
            if (login == null || !login.IsValidAccount)
                throw new InvalidOperationException("TabT rejected the login.");
            var quota = $"TabT quota used: {login.CurrentQuota} / {login.AllowedQuota}";
            log(quota);
            if (long.TryParse(login.CurrentQuota, out var used) &&
                long.TryParse(login.AllowedQuota, out var allowed) && allowed > 0 && used >= allowed)
                throw new InvalidOperationException("Quota exhausted. Resume later.");
            if (!confirm(quota)) return;

            await BeginCall("Reading the current season");
            var seasons = (await client.GetSeasonsAsync(new GetSeasonsRequest { Credentials = credentials })).GetSeasonsResponse;
            var season = seasons.CurrentSeason;
            if (string.IsNullOrEmpty(season))
                season = seasons.SeasonEntries?.SingleOrDefault(s => s.IsCurrent)?.Season;
            if (string.IsNullOrEmpty(season) || !Regex.IsMatch(season, @"^[0-9]+$"))
                throw new InvalidDataException("No unique current season in the response.");
            folder = Path.Combine(root, season);
            Directory.CreateDirectory(folder);
            log($"Season {season} {seasons.CurrentSeasonName} — {folder}");
            var seasonFile = Path.Combine(folder, "GetSeasons.xml");
            if (!File.Exists(seasonFile)) Save(seasonFile);

            var directory = await Fetch("GetClubs", async () =>
                (await client.GetClubsAsync(new GetClubs { Credentials = credentials, Season = season })).GetClubsResponse);
            var clubs = directory.ClubEntries ?? Array.Empty<ClubEntryType>();
            string Resolve(string code)
            {
                var found = clubs.Where(c => code.Length == 0
                    ? Regex.IsMatch(c.Name + " " + c.LongName, @"\bDiest\b", RegexOptions.IgnoreCase)
                    : string.Equals(c.UniqueIndex, code, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (found.Length != 1)
                    throw new InvalidDataException(code.Length == 0
                        ? "Could not uniquely identify Diest. Enter its club ID and resume."
                        : $"Club {code} was not found uniquely in this season.");
                log($"{found[0].UniqueIndex} — {found[0].Name}");
                return SafeId(found[0].UniqueIndex);
            }

            var selected = new[] { "A176", diest, "BBW165", "LK084", "OVL088" }.Select(Resolve).ToArray();
            if (selected.Distinct().Count() != 5)
                throw new InvalidDataException("The selected clubs must be distinct.");

            await Fetch("GetPlayerCategories", async () =>
                (await client.GetPlayerCategoriesAsync(new GetPlayerCategories { Credentials = credentials, Season = season })).GetPlayerCategoriesResponse);
            await Fetch("GetMatchSystems", async () =>
                (await client.GetMatchSystemsAsync(new GetMatchSystems { Credentials = credentials })).GetMatchSystemsResponse);
            await Fetch("GetDivisions", async () =>
                (await client.GetDivisionsAsync(new GetDivisions { Credentials = credentials, Season = season })).GetDivisionsResponse);

            var rosters = new HashSet<(string club, string category)>();
            var known = new HashSet<string>(clubs.Select(c => c.UniqueIndex), StringComparer.OrdinalIgnoreCase);
            foreach (var club in selected)
            {
                var teams = await Fetch($"{club}/GetClubTeams", async () =>
                    (await client.GetClubTeamsAsync(new GetClubTeamsRequest
                    {
                        Credentials = credentials, Season = season, Club = club
                    })).GetClubTeamsResponse);
                var categories = new Dictionary<string, string>();
                foreach (var team in teams.TeamEntries ?? Array.Empty<TeamEntryType>())
                {
                    if (string.IsNullOrEmpty(team.DivisionCategory)) continue;
                    if (!string.IsNullOrEmpty(team.DivisionId)) categories[team.DivisionId] = team.DivisionCategory;
                    rosters.Add((club, team.DivisionCategory));
                }

                var matches = await Fetch($"{club}/GetMatches", async () =>
                    (await client.GetMatchesAsync(new GetMatchesRequest
                    {
                        Credentials = credentials, Season = season, Club = club,
                        WithDetails = true, WithDetailsSpecified = true
                    })).GetMatchesResponse);
                var rows = matches.TeamMatchesEntries ?? Array.Empty<TeamMatchEntryType>();
                log($"{club}: {rows.Length} fixtures, {rows.Count(m => !string.IsNullOrWhiteSpace(m.Score))} with scores, " +
                    $"{rows.Count(m => m.MatchDetails != null)} with detail blocks.");
                if (rows.Length == 0) log("Warning: no fixtures returned. Check the club and season.");
                if (!opponents) continue;
                foreach (var match in rows)
                {
                    var category = match.DivisionCategory;
                    if (string.IsNullOrEmpty(category) && match.DivisionId != null)
                        categories.TryGetValue(match.DivisionId, out category);
                    foreach (var id in new[] { match.HomeClub, match.AwayClub })
                        if (known.Contains(id) && !string.IsNullOrEmpty(category))
                            rosters.Add((id, category));
                }
            }

            log($"{rosters.Count} distinct club/category rosters including cached files.");
            foreach (var item in rosters.OrderByDescending(r => selected.Contains(r.club)).ThenBy(r => r.club).ThenBy(r => r.category))
            {
                await Fetch($"{SafeId(item.club)}/GetMembers-{SafeId(item.category)}", async () =>
                    (await client.GetMembersAsync(new GetMembersRequest
                    {
                        Credentials = credentials, Season = season, Club = item.club, PlayerCategory = item.category
                    })).GetMembersResponse);
            }
            log($"Finished. {calls} requests this run.");
        }

        private static string SafeId(string value)
        {
            if (string.IsNullOrEmpty(value) || !Regex.IsMatch(value, @"^[a-zA-Z0-9_-]+$"))
                throw new InvalidDataException("Unexpected club or category ID.");
            return value;
        }

        private async Task<T> Fetch<T>(string key, Func<Task<T>> fetch) where T : class
        {
            stop.ThrowIfCancellationRequested();
            var path = Path.Combine(folder, key + ".xml");
            if (File.Exists(path))
            {
                log("Cached: " + key);
                return Read<T>(path);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await BeginCall(key);
            var result = await fetch() ?? throw new InvalidDataException("Missing response for " + key);
            Save(path);
            return result;
        }

        private void Save(string path)
        {
            if (response == null || response.Length == 0)
                throw new InvalidDataException("No SOAP response captured.");
            File.WriteAllBytes(path + ".part", response);
            File.Move(path + ".part", path);
        }

        // Rehydrate the generated payload type directly from the saved SOAP body.
        public static T Read<T>(string path) where T : class
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            if (!reader.ReadToFollowing("Body", "http://schemas.xmlsoap.org/soap/envelope/"))
                throw new InvalidDataException("Missing SOAP body in " + path);
            reader.ReadStartElement();
            reader.MoveToContent();
            return (T)Payload<T>.Serializer.Deserialize(reader);
        }

        private static class Payload<T>
        {
            public static readonly XmlSerializer Serializer = new XmlSerializer(typeof(T),
                new XmlRootAttribute(typeof(T).Name) { Namespace = "http://api.frenoy.net/TabTAPI" });
        }
    }
}
