using System;
using System.IO;
using UnityEngine;

namespace BingChart
{
    public static partial class ModMain
    {
        static readonly ChartSession session = new ChartSession();
        static bool editorHasPlayState;

        static object ChartData(Component component)
        {
            var data = GetInstanceMember(component, "levelData");
            if (data != null) return data;
            var game = GetInstanceMember(component, "customLevel");
            return game == null ? null : GetInstanceMember(game, "levelData");
        }

        static string CurrentPath(Component component)
        {
            if (component == null) return null;
            var game = lastScene=="scnEditor" ? GetInstanceMember(component, "customLevel") : null;
            return GetInstanceMember(game ?? component, "levelPath") as string;
        }

        // 先核对归属，再接收线程结果，最后才允许驱动音源。不使用播放头归零来猜是否退出。
        static void WatchLevel()
        {
            if (CurrentSongKey.Length == 0) return;
            bool editor = lastScene == "scnEditor";
            var component = levelComponent;
            bool loading = component == null || ToBool(GetInstanceMember(component,"isLoading"));
            object data = loading ? null : ChartData(component);
            if (!loading && !editor && data == null) data = component;
            string file = data == null ? null : GetInstanceMember(data,"songFilename") as string;
            bool? playing = editor && component != null ? GetInstanceMember(component,"playMode") as bool? : null;
            bool paused = editor && component != null && ToBool(GetInstanceMember(component,"pausedInPlayMode"));
            editorHasPlayState = playing.HasValue;
            var change = session.Observe(data, CurrentPath(component), file, loading, playing, paused);
            if (change == SessionChange.ReplaceChart)
            {
                QueueLog("[BingChart] 关卡已关闭或更换，卸载旧冰音 " + CurrentSongTitle);
                LeaveLevel();
                nextBindTry = Time.unscaledTime + .12f;
            }
            else if (change == SessionChange.StopPlay)
            {
                QueueLog("[BingChart] 已退出试玩，保留本谱冰音 " + CurrentSongTitle);
                EndPlaytest();
            }
        }

        static void UnloadTrack()
        {
            CancelConversion();
            StopPlayback();
            ReleaseOutput(ConvertDir);
            pendingManualAttach = false;
            convertedOrigin = 0;
            SongConverted = false;
            lastTrack = null;
            lastPitch = lastSource = ConvertDir = LastReport = LastError = "";
            ConvertProgress01 = 0;
            ConvertProgress = ConvertStep = "";
            UiAction = "";
        }
    }
}
