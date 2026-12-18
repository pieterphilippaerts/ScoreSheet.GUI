using System;

namespace PieterP.ScoreSheet.Model.Information {
    public static class Branding {
        public const string Name = "PPong.be";
        public const string WindowTitle = "ScoreSheet - " + Name;
        public const string Website = "https://score.ppong.be";
        public const string SupportEmail = "score@pieterp.be";
        public const string SmtpTestEmail = "score_fttest@pieterp.be";

        public static readonly Uri BaseUri = new Uri(Website);
        public static Uri GetUrl(string path) => new Uri(BaseUri, path);
    }
}
