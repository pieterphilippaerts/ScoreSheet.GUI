using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace PieterP.ScoreSheet.Model.Database {
    /// <summary>Stages complete files before replacing any live database file.</summary>
    internal sealed class ProfileFileTransaction : IDisposable {
        private readonly List<Entry> _entries = new List<Entry>();
        private bool _committed;

        public void Stage<T>(AbstractDatabase<T> database, T data) where T : new() {
            var entry = new Entry(database.StoragePath, database.ReadErrorOnInit);
            _entries.Add(entry);
            var bytes = DataSerializer.SerializeToBytes(data);
            using (var stream = new FileStream(entry.Temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
        }

        public void Commit() {
            try {
                foreach (var entry in _entries) {
                    entry.Existed = File.Exists(entry.Path);
                    if (entry.Existed)
                        File.Replace(entry.Temp, entry.Path, entry.Backup);
                    else
                        File.Move(entry.Temp, entry.Path);
                    entry.Replaced = true;
                }
                _committed = true;
            } catch (Exception original) {
                var errors = new List<Exception> { original };
                for (int i = _entries.Count - 1; i >= 0; i--) {
                    var entry = _entries[i];
                    if (!entry.Replaced)
                        continue;
                    try {
                        if (entry.Existed) {
                            if (File.Exists(entry.Path))
                                File.Replace(entry.Backup, entry.Path, null);
                            else
                                File.Move(entry.Backup, entry.Path);
                        } else {
                            File.Delete(entry.Path);
                        }
                    } catch (Exception rollbackError) {
                        errors.Add(rollbackError);
                    }
                }
                if (errors.Count > 1)
                    throw new AggregateException("The update failed and some files could not be restored. Recovery files have been retained.", errors);
                throw;
            }
        }

        public void Dispose() {
            foreach (var entry in _entries) {
                DeleteTemporary(entry.Temp);
                if (_committed && !entry.PreserveBackup)
                    DeleteTemporary(entry.Backup);
            }
        }

        private static void DeleteTemporary(string path) {
            try {
                File.Delete(path);
            } catch (IOException e) {
                Debug.WriteLine(e);
            } catch (UnauthorizedAccessException e) {
                Debug.WriteLine(e);
            }
        }

        private sealed class Entry {
            public Entry(string path, bool preserveBackup) {
                Path = path;
                var suffix = "." + Guid.NewGuid().ToString("N");
                Temp = path + suffix + ".tmp";
                Backup = path + suffix + ".recovery.bak";
                PreserveBackup = preserveBackup;
            }
            public string Path { get; }
            public string Temp { get; }
            public string Backup { get; }
            public bool PreserveBackup { get; }
            public bool Existed { get; set; }
            public bool Replaced { get; set; }
        }
    }
}
