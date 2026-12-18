using System;
using System.Diagnostics;
using System.IO;

namespace PieterP.ScoreSheet.Model.Database {
    internal static class AtomicFile {
        public static void WriteAllBytes(string path, byte[] bytes, bool preserveOriginal = false) {
            path = Path.GetFullPath(path);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) {
                    var backup = preserveOriginal
                        ? path + ".recovery-" + Guid.NewGuid().ToString("N") + ".bak"
                        : path + ".bak";
                    File.Replace(temp, path, backup);
                } else {
                    File.Move(temp, path);
                }
            } finally {
                try {
                    File.Delete(temp);
                } catch (IOException e) {
                    Debug.WriteLine(e);
                } catch (UnauthorizedAccessException e) {
                    Debug.WriteLine(e);
                }
            }
        }
    }
}
