using System;
using System.Collections.Generic;
using System.Linq;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.ScoreSheet.ViewModels.Score;

namespace PieterP.ScoreSheet.TestInfrastructure
{
    // Arrange the persisted model first. Mutating a live view model schedules a delayed save.
    public sealed class MatchBuilder
    {
        private readonly Match match = new Match
        {
            MatchId = "TEST01/001", UniqueId = "TEST01/001", MatchSystemId = 2,
            HomeClub = "A176", HomeTeam = "Home A", AwayClub = "Vl-B293", AwayTeam = "Away A",
            Date = "17/10/2026", StartHour = "19:30", EndHour = "22:15", Interclub = true,
            Men = true, PlayerCategory = 3, Results = new List<MatchResult>()
        };

        public MatchBuilder Configure(Action<Match> configure)
        {
            configure(match);
            return this;
        }

        public MatchBuilder WithResult(int position, params string[] scores)
        {
            if (position < 1) throw new ArgumentOutOfRangeException(nameof(position));
            var results = match.Results!;
            while (results.Count < position) results.Add(new MatchResult { Sets = new List<SetScore>() });
            results[position - 1].Sets = scores.Select(score =>
            {
                var parts = score.Split(':');
                if (parts.Length != 2) throw new FormatException("Expected left:right.");
                return new SetScore { LeftScore = parts[0], RightScore = parts[1] };
            }).ToList();
            return this;
        }

        public MatchBuilder WithWins(int home, int away)
        {
            for (int i = 1; i <= home + away; i++)
                WithResult(i, i <= home ? new[] { "11:4", "11:7", "12:10" } : new[] { "4:11", "7:11", "10:12" });
            return this;
        }

        public Match Build() => match;
        public CompetitiveMatchViewModel Open() => new CompetitiveMatchViewModel(match, null);
    }
}
