using System;
using System.Collections.Generic;

namespace BingChart
{
    // 纯计算。时间表已经在调用方校准，不改玩家配置。
    internal static class PitchMapper
    {
        // 在多押加成之前完成旋律映射。参考调音是可选风格，并非对原作者参数的推断。
        internal static double MapPitch(double hz, double refHz, IceOptions opt, out bool clamped)
        {
            if (opt.ConcertPitch)
            {
                // 保留实际音程。只有超出采样器四倍变速范围的极端音才整八度移回。
                double interval=12*Math.Log(hz/refHz,2);
                clamped=Math.Abs(interval)>24;
                if (!double.IsInfinity(interval) && !double.IsNaN(interval))
                {
                    while (interval < -24) interval += 12;
                    while (interval > 24) interval -= 12;
                    return interval;
                }
                return 0;
            }
            double semi = opt.PitchCompress * Math.Log(hz / refHz, 2.0);
            if (opt.ReferenceTuning)
            {
                // 中心下移三个半音，音程较小时保留起伏，极端高低音渐进收窄。
                semi = -3.0 + 7.0 * Math.Tanh(semi / 7.0);
                semi = Math.Round(2.0 * semi, MidpointRounding.AwayFromZero) / 2.0;
            }
            double limit = Math.Max(0, opt.PitchMaxSemitone);
            clamped = Math.Abs(semi) > limit;
            return Math.Max(-limit, Math.Min(limit, semi));
        }

        static double Reference(double[] times, double[] hz, double opening)
        {
            var all = new List<double>();
            var early = new List<double>();
            for (int i = 0; i < times.Length; i++)
            {
                if (hz[i] <= 0) continue;
                all.Add(hz[i]);
                if (times[i] - times[0] <= opening) early.Add(hz[i]);
            }
            var selected = early.Count >= 3 ? early : all;
            if (selected.Count < 3) return 0;
            selected.Sort();
            return selected[selected.Count / 2];
        }

        // 低音独奏穿过四分之一倍速边界时，逐音折返会把上行音阶变成向下跳八度。
        // 只有低音区占主导且音色确实无法下潜时，才整体移到能演奏的最近八度。
        internal static int BassOctaves(double[] frequencies, double sample)
        {
            if (sample<=0) return 0;
            var voiced=new List<double>();
            foreach(double hz in frequencies) if(hz>0)voiced.Add(hz);
            if(voiced.Count<3)return 0;
            voiced.Sort();
            if(voiced[voiced.Count/2]>=sample*.5)return 0;
            double lo=voiced[voiced.Count/20],hi=voiced[(int)(voiced.Count*.95)];
            int up=0;
            while(lo<sample*.25 && hi<=sample*2 && up<4) { lo*=2; hi*=2; up++; }
            return up;
        }

        internal static void Apply(IceChart output, ParsedChart chart, IceOptions opt, float[] pcm,
                                   double[] onsets, double sampleShift, double attack, float[] side = null)
        {
            int rate = output.SampleRate;
            double calib = output.CalibOffsetSec;
            output.SampleShift = sampleShift;
            var times = new double[chart.Notes.Count];
            for (int i = 0; i < times.Length; i++) times[i] = chart.Notes[i].Time + (calib-opt.ExtraOffsetSec) + sampleShift;
            var groups = StrikeGroups.Detect(times);
            var runs = PulseRuns.Detect(chart,times);
            float[] dynamics = null;
            double[] hz = new double[times.Length];
            if (pcm != null && opt.PitchRelativeToOpening)
            {
                var signal = opt.PitchLowPassHz > 1 ? Dsp.LowPass(pcm, rate, opt.PitchLowPassHz) : pcm;
                if (opt.ConcertPitch) dynamics=PulseRuns.Dynamics(runs,times,pcm,side,rate);
                hz = opt.ConcertPitch ? LeadVoice.Track(signal,side,rate,times,opt,runs,groups,()=>output.RaisedGroups++)
                    : MelodyTrack.Track(signal, rate, times, Math.Max(4096, opt.PitchWindowSamples),
                                        opt.PitchLowHz, opt.PitchHighHz);
                output.RefHz = opt.ConcertPitch && output.InstrumentHz>0 ? output.InstrumentHz
                    : Reference(times, hz, pcm.Length / (double)rate * opt.OpeningSeconds);
            }

            output.BassOctaves=opt.ConcertPitch ? BassOctaves(hz,output.InstrumentHz) : 0;
            double transpose=Math.Pow(2,output.BassOctaves);
            int limited = 0;
            output.MaxPress = 1;
            for (int i = 0; i < times.Length; i++)
            {
                var tile = chart.Notes[i];
                int presses = Math.Max(1, tile.PressCount);
                int index = Math.Max(0,-groups[i]);
                int size = groups[i-index];
                if (index==0 && size>1) { output.CloseGroups++; output.CloseFollowers+=size-1; }
                double shift = opt.PressPitch ? IceChartBuilder.SemitoneForPress(presses, opt) : 0;
                if (hz[i] > 0 && output.RefHz > 0)
                {
                    shift += MapPitch(hz[i]*transpose, output.RefHz, opt, out bool clamped);
                    if (clamped) limited++;
                }
                if (index>0 && opt.ClusterMode!=2)
                {
                    // 同一重音内的后续敲击只增强节奏，不叠出新的音程。
                    shift = output.Notes[i-index].Semitone;
                    hz[i] = hz[i-index];
                }
                var note = new IceNote
                {
                    Time = Math.Max(0, tile.Time + calib - attack / IceSynth.PitchRatio(shift)),
                    GroupIndex = index, GroupSize = size,
                    PulseGain = dynamics==null ? 0 : dynamics[i],
                    AudioHz = hz[i], Semitone = shift, PressCount = presses,
                    ConstantSegment = tile.ConstantBpm, NeededAngle = tile.NeededAngle, Bpm = tile.Bpm,
                    FromAudio = IceChartBuilder.HasOnsetNear(onsets, times[i], 0.030)
                };
                output.Notes.Add(note);
                if (note.PulseGain>0)
                {
                    if(i==0 || dynamics[i-1]<=0) output.PulseRuns++;
                    output.PulseNotes++;
                }
                if (note.ConstantSegment) output.ConstantNotes++;
                if (note.FromAudio) output.MatchedNotes++;
                if (presses > 1) output.MultiNotes++;
                output.MaxPress = Math.Max(output.MaxPress, presses);
            }
            ChartReport.Pitch(output, chart, opt, hz, limited);
        }
    }
}
