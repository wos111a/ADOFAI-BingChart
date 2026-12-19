using System;
using System.IO;
using BingChart.UI;

namespace BingChart
{
    public static partial class ModMain
    {
        static Config lastTrack;
        static string lastPitch = "", lastSource = "";
        static float[] density;
        static readonly Status view = new Status();

        static float[] GetDensity(ParsedChart chart)
        {
            if (chart.Notes.Count == 0) return null;
            var counts = new float[38];
            double last = Math.Max(.1, chart.Notes[chart.Notes.Count-1].Time);
            float peak = 1;
            foreach (var note in chart.Notes)
            {
                int i = Math.Max(0, Math.Min(counts.Length-1, (int)(note.Time * counts.Length / last)));
                peak = Math.Max(peak, ++counts[i]);
            }
            for (int i = 0; i < counts.Length; i++) counts[i] = (float)Math.Sqrt(counts[i]/peak);
            return counts;
        }

        internal static Status ReadStatus()
        {
            view.Title = string.IsNullOrEmpty(CurrentSongTitle) ? CurrentSongKey : CurrentSongTitle;
            view.Audio = Path.GetFileName(CurrentAudioPath) ?? "";
            view.File = Path.GetFileName(CurrentChartPath) ?? "";
            view.Version = Version;
            view.Loaded = !string.IsNullOrEmpty(CurrentChartPath);
            view.Playing = view.Loaded && GameIsPlaying();
            view.Busy = Converting;
            view.Progress = ConvertProgress01;
            view.Step = Loc.T(ConvertStep);
            view.Ready = SongConverted;
            view.NeedAttach = pendingManualAttach;
            view.Previewing = SoloPreviewSource != null && SoloPreviewSource.isPlaying;
            view.Changed = SongConverted && !cfg.SameTrack(lastTrack);
            view.HasError = CardMode == 3;
            view.Message = Loc.T(LastError);
            view.Notes = CurrentNoteCount;
            view.Hotkey = HotkeyText();
            view.Capture = CaptureMode;
            view.Alignment = musicAlign.Ready ? (musicAlign.Offset*1000).ToString("+0;-0;0")+" ms" : "—";
            view.Drift = IceSource == null ? "—" : lastDriftMs.ToString("+0;-0;0")+" ms";
            view.Pitch = lastPitch;
            view.Source = Loc.T(lastSource);
            view.Density = density;
            return view;
        }

        static void CancelConversion()
        {
            var job = activeConversion;
            activeConversion = null;
            Converting = false;
            if (job == null) return;
            job.Discard = true;
            if (job.Done) ReleaseOutput(job.Directory);
        }
    }
}
