using System;

namespace BingChart
{
    // 编辑器在一个场景中打开多张谱。谱面对象、文件名、进入试玩与离开试玩分别检查。
    internal enum SessionChange { None, ReplaceChart, StopPlay }
    internal sealed class ChartSession
    {
        private object data;
        private string path, song;
        private bool bound, played;
        internal bool Running { get; private set; }
        internal bool Paused { get; private set; }

        internal SessionChange Observe(object levelData, string levelPath, string audio,
                                       bool loading, bool? play, bool paused)
        {
            if (loading || levelData == null)
            {
                bool hadLevel = bound;
                Reset();
                return hadLevel ? SessionChange.ReplaceChart : SessionChange.None;
            }
            var change = SessionChange.None;
            if (bound && (!ReferenceEquals(data, levelData)
                || !string.Equals(song, audio, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(path, levelPath, StringComparison.OrdinalIgnoreCase)))
            {
                change = SessionChange.ReplaceChart;
                played = false;
            }
            data = levelData; path = levelPath; song = audio; bound = true;
            Paused = paused;
            Running = play == true && !paused;
            if (Running || paused) played = true;
            else if (played && play == false)
            {
                played = false;
                if (change == SessionChange.None) change = SessionChange.StopPlay;
            }
            return change;
        }

        internal void Reset()
        {
            data = null;
            path = song = null;
            bound = played = Running = Paused = false;
        }
    }
}
