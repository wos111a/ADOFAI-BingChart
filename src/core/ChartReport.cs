using System;
using System.Collections.Generic;
using System.IO;

namespace BingChart
{
    internal static class ChartReport
    {
        internal static void Pitch(IceChart iceChart, ParsedChart chart, IceOptions opt, double[] hzArr, int pitchClamped)
        {
            int nn = hzArr.Length;
            double refHz = iceChart.RefHz;
            var hs = new List<double>();
            var s = new List<double>();
            foreach (var note in iceChart.Notes)
            {
                if (note.AudioHz > 0) hs.Add(note.AudioHz);
                s.Add(note.Semitone);
            }
            hs.Sort();
            int detected = hs.Count;
            int pitchUsed = refHz > 0 ? detected : 0;
            s.Sort();
            Func<double, double> q = f => s.Count == 0 ? 0 : s[Math.Min(s.Count - 1, (int)(s.Count * f))];
            iceChart.PitchInfo = string.Format(
                "音高: 基准 {0:F0}Hz | 测到基频 {1}/{2} ({3:F0}%) 参与定调 {4} 测不到 {5} | " +
                "半音 min {6:+0.0;-0.0;0} P5 {7:+0.0;-0.0;0} 中位 {8:+0.0;-0.0;0} " +
                "P95 {9:+0.0;-0.0;0} max {10:+0.0;-0.0;0} | 触顶 {11}/{12} ({13:F1}%)",
                refHz, detected, nn, 100.0 * detected / nn, pitchUsed, nn - detected,
                q(0), q(0.05), q(0.5), q(0.95), q(1),
                pitchClamped, Math.Max(1, pitchUsed), 100.0 * pitchClamped / Math.Max(1, pitchUsed));
            if (opt.ConcertPitch)
                iceChart.PitchInfo += iceChart.InstrumentHz>0 ? " | 原调跟奏，基准来自冰音样本" : " | 冰音无稳定基音，按相对音程跟奏";
            else if (opt.PitchRelativeToOpening)
                iceChart.PitchInfo += string.Format(" | 压缩 {0:F1} 上限 ±{1:F1} 低通 {2:F0}Hz", opt.PitchCompress, opt.PitchMaxSemitone, opt.PitchLowPassHz);
            else
                iceChart.PitchInfo += " | 固定音高";
            if (iceChart.BassOctaves>0) iceChart.PitchInfo += " | 低音整体升八度数 " + iceChart.BassOctaves;
            double medHz = hs.Count > 0 ? hs[hs.Count / 2] : 0;
            var stages = new System.Text.StringBuilder("PITCHSTAGES=P5/P50/P95 ");
            stages.Append(!opt.PitchRelativeToOpening ? "固定音高" : opt.ConcertPitch ? "原调跟奏" : opt.ReferenceTuning ? "冰镇调音" : "连续调音");
            stages.AppendFormat(" 原曲起点差{0:F1}ms 取样偏移{1:F1}ms",1000*iceChart.AudioOrigin,1000*iceChart.SampleShift);
            foreach (double p in new[] { 0.05, 0.50, 0.95 })
            {
                if (hs.Count == 0) break;
                double hz = hs[(int)(hs.Count * p)];
                stages.AppendFormat(" | {0:F1}Hz", hz);
                if (refHz <= 0) continue;
                double raw = 12 * Math.Log(hz / refHz, 2.0);
                double scaled = opt.ConcertPitch ? raw : raw * opt.PitchCompress / 12.0;
                double limited = PitchMapper.MapPitch(hz*Math.Pow(2,iceChart.BassOctaves), refHz, opt, out _);
                stages.AppendFormat(" 原始{0:F2} 压缩{1:F2} 调音及限幅后{2:F2}半音", raw, scaled, limited);
            }
            iceChart.PitchStages = stages.ToString();
            if (medHz <= 0)
            {
                iceChart.PitchJumps = "（没测到音高，无法定位偏高区段）";
            }
            else
            {
                var runs = new List<int[]>();          // {起点下标, 终点下标}
                int a = -1;
                for (int i = 0; i <= nn; i++)
                {
                    bool high = i < nn && hzArr[i] > 2.0 * medHz;
                    if (high && a < 0) a = i;
                    if (!high && a >= 0)
                    {
                        if (i - a >= 2) runs.Add(new int[] { a, i - 1 });
                        a = -1;
                    }
                }
                if (runs.Count == 0)
                {
                    iceChart.PitchJumps = "没有「整段偏高」的区段（整首中位音高 " + medHz.ToString("0") + "Hz）";
                }
                else
                {
                    var jb = new System.Text.StringBuilder();
                    for (int k = 0; k < Math.Min(8, runs.Count); k++)
                    {
                        int s0 = runs[k][0], e0 = runs[k][1];
                        jb.Append(k > 0 ? " | " : "")
                          .Append("第").Append(chart.Notes[s0].TileIndex + 1).Append("~")
                          .Append(chart.Notes[e0].TileIndex + 1).Append("块砖");
                    }
                    iceChart.PitchJumps = "共 " + runs.Count + " 段「整段偏高」（全谱 " + chart.TileCount
                        + " 块砖，整首中位音高 " + medHz.ToString("0") + "Hz）：" + jb;
                }
            }
        }

        internal static void Write(string outDir, IceChart iceChart, ParsedChart chart, IceOptions opt,
                                   double attack, double peak)
        {
            int multi = iceChart.MultiNotes, maxPress = iceChart.MaxPress;
            double calib = iceChart.CalibOffsetSec, total = iceChart.DurationSec;
            bool noAudio = !iceChart.UsedAudio;
            iceChart.Report = string.Format(
                "{0} | 时间轴 {1} | 音符 {2} | 起始点 {3} | 对齐命中 {4} | 匀速段 {5} | 多押砖 {6} | 最高押数 {7} | " +
                "偏移 {8:F1}ms | attack {9:F1}ms | 时长 {10:F2}s | 峰值 {11:F3} | {12}",
                noAudio ? "★无音频，仅按轨道转换"
                        : (opt.KeepOriginal ? "叠加(原曲" + (opt.OriginalVolume * 100).ToString("0")
                                              + "% + 冰音" + (opt.IceVolume * 100).ToString("0") + "%)"
                                            : "替换(只有冰音" + (opt.IceVolume * 100).ToString("0") + "%)"),
                iceChart.TimelineSource,
                iceChart.Notes.Count, iceChart.OnsetCount, iceChart.MatchedNotes,
                iceChart.ConstantNotes, multi, maxPress, calib * 1000.0, attack * 1000.0,
                total, peak,
                noAudio ? "基准音 0Hz" : iceChart.PitchInfo);

            iceChart.Report += string.Format(" | 紧密连击 {0} 组，后续 {1} 砖，{2} | 取样偏移 {3:F1}ms",
                iceChart.CloseGroups, iceChart.CloseFollowers,
                opt.ClusterMode==1?"合成一声":opt.ClusterMode==2?"逐砖发声":"突出首音",1000*iceChart.SampleShift);
            iceChart.Report += string.Format(" | 雪花段 {0} 处，共 {1} 砖 | 上行重音 {2} 组",
                iceChart.PulseRuns,iceChart.PulseNotes,iceChart.RaisedGroups);
            try
            {
                File.WriteAllText(Path.Combine(outDir, "report.txt"),
                    string.Format(System.Globalization.CultureInfo.InvariantCulture, "KEY=note0={0:F6};calib={1:F6};attack={2:F6};notes={3};onsets={4};matched={5};constant={6};multi={7};maxpress={8};dur={9:F3};peak={10:F4};audio={11}\n{12}\nPITCH={13}\n{15}\nPITCHJUMPS={14}\n",
                        chart.Notes[0].Time, calib, attack, iceChart.Notes.Count, iceChart.OnsetCount,
                        iceChart.MatchedNotes, iceChart.ConstantNotes, multi, maxPress, total, peak,
                        noAudio ? 0 : 1, iceChart.Report, iceChart.PitchInfo, iceChart.PitchJumps, iceChart.PitchStages),
                    new System.Text.UTF8Encoding(false));
            }
            catch (IOException ex) { iceChart.Report += " | 报告未写入 " + ex.Message; }

        }
    }
}
