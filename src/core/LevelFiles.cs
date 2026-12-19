using System;
using System.IO;
using System.Linq;

namespace BingChart
{
    // 游戏可能给出谱面文件路径，也可能只给关卡目录。避免把备份谱或预览音乐当作正片。
    internal static class LevelFiles
    {
        static readonly string[] Charts = { ".adofai", ".adofa" };
        static readonly string[] Audio = { ".ogg", ".wav", ".mp3", ".flac", ".m4a", ".opus" };

        static bool HasExtension(string file, string[] extensions)
        {
            return extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);
        }

        public static string Chart(string path)
        {
            if (File.Exists(path) && HasExtension(path, Charts)) return Path.GetFullPath(path);
            if (!Directory.Exists(path)) return null;
            return Directory.EnumerateFiles(path).Where(p => HasExtension(p, Charts))
                .OrderBy(p => {
                    string name = Path.GetFileNameWithoutExtension(p).ToLowerInvariant();
                    if (name == "level") return 0;
                    if (name == "main") return 1;
                    return name.Contains("backup") || name.Contains("备份") ? 3 : 2;
                })
                .ThenBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        }

        public static string Song(string chart, string declared, string live = null)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(chart));
            foreach (string name in new[] { live, declared })
            {
                if (string.IsNullOrWhiteSpace(name) || name.IndexOf('\0') >= 0) continue;
                string path = Path.GetFullPath(Path.Combine(dir, name));
                if (path.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && HasExtension(path, Audio) && File.Exists(path)) return path;
            }
            var files = Directory.EnumerateFiles(dir).Where(p => HasExtension(p, Audio)).ToArray();
            if (files.Length == 1) return files[0];
            // 文件扩展名变更时也优先同名曲目。多文件且无法识别时，交给无音频分支。
            foreach (string name in new[] { live, declared, "song" })
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                var matches = files.Where(p => string.Equals(Path.GetFileNameWithoutExtension(p),
                    Path.GetFileNameWithoutExtension(name), StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length == 1) return matches[0];
            }
            return null;
        }
    }
}
