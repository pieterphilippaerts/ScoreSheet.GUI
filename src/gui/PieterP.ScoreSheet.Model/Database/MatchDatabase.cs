using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.Shared;
using PieterP.Shared.Services;

namespace PieterP.ScoreSheet.Model.Database {
    public class MatchDatabase {
        public MatchDatabase(string path) {
            _databasePath = path;
        }

        public Match? this[string? id] {
            get {
                if (string.IsNullOrEmpty(id))
                    return null;
                var encoded = EncodedPath(id);
                if (File.Exists(encoded))
                    return ReadMatching(encoded, id);
                return ReadMatching(LegacyPath(id), id);
            }
            set {
                if (string.IsNullOrEmpty(id))
                    return;
                var encoded = EncodedPath(id);
                var legacy = LegacyPath(id);
                if (value == null) {
                    if (ReadMatching(encoded, id) != null)
                        File.Delete(encoded);
                    if (ReadMatching(legacy, id) != null)
                        File.Delete(legacy);
                    return;
                }
                if (value.UniqueId != id)
                    throw new ArgumentException("The match ID must match the saved match's UniqueId.", nameof(value));
                Directory.CreateDirectory(EncodedDirectory);
                if (Match.ToFile(value, encoded) && ReadMatching(legacy, id) != null) {
                    try {
                        File.Delete(legacy);
                    } catch (IOException e) {
                        Logger.Log(e);
                    } catch (UnauthorizedAccessException e) {
                        Logger.Log(e);
                    }
                }
            }
        }

        private string EncodedDirectory => Path.Combine(_databasePath, "encoded");
        private string EncodedPath(string id) {
            var key = BitConverter.ToString(Encoding.UTF8.GetBytes(id)).Replace("-", "");
            return Path.Combine(EncodedDirectory, key + ".ssjs");
        }
        private string LegacyPath(string id) => Path.Combine(_databasePath, id.SanitizeForFilename() + ".ssjs");

        private static Match? ReadMatching(string path, string id) {
            var match = Match.FromFile(path);
            return match?.UniqueId == id ? match : null;
        }

        public IEnumerable<string> MatchIds {
            get {
                var files = Directory.GetFiles(_databasePath, "*.ssjs").AsEnumerable();
                if (Directory.Exists(EncodedDirectory))
                    files = files.Concat(Directory.GetFiles(EncodedDirectory, "*.ssjs"));
                return files.Select(Match.FromFile)
                    .Where(match => !string.IsNullOrEmpty(match?.UniqueId))
                    .Select(match => match!.UniqueId!)
                    .Distinct(StringComparer.Ordinal).ToList();
            }
        }

        private readonly string _databasePath;
    }
}
