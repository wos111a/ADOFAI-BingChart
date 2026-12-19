using System;
using System.IO;

namespace BingChart
{
    public static class IceChartBuilder
    {
        // 把可预期的输入和文件错误统一交给游戏 UI 显示。
        public static BuildResult Build(ParsedChart chart, string audioPath, string icePcmPath,
                                        string ffmpegPath, string outDir, IceOptions opt)
        {
            if (chart == null || chart.Notes == null || chart.Notes.Count < 2)
                return Failed("谱面没有可用的音符（缺少 angleData / pathData，或全是非音符砖）");
            if (!File.Exists(icePcmPath)) return Failed("找不到冰音样本: " + icePcmPath);
            bool useAudio = File.Exists(audioPath);
            if (!useAudio && !opt.ChartOnlyFallback)
                return Failed("关卡没有音频，且未开启「没有音频时只按轨道转」备用方案");
            if (useAudio && opt.PitchRelativeToOpening && !(opt.PitchLowHz > 0 && opt.PitchHighHz > opt.PitchLowHz))
                return Failed("基频上限必须高于下限");
            try
            {
                Report(opt, "1/4 解析谱面…", 0.05f);
                float[] ice = Wav.ReadFromFile(icePcmPath, out int iceRate);
                if (ice == null || ice.Length < 256) return Failed("冰音样本读不出来（需要 16-bit PCM WAV）");
                double attack = opt.AttackAlignSec >= 0 ? opt.AttackAlignSec : Dsp.DetectAttack(ice, iceRate);
                var output = new IceChart
                {
                    InstrumentHz = opt.ConcertPitch ? LeadVoice.SamplePitch(ice,iceRate) : 0,
                    IceSampleRate = iceRate, SongTitle = chart.Song, TimelineSource = opt.TimelineLabel,
                    AudioOrigin = chart.GameAudioOrigin ?? 0,
                    UsedAudio = useAudio, SongKey = MakeKey(chart), CalibOffsetSec = opt.ExtraOffsetSec
                };
                float[] pcm = null, side = null;
                double[] onsets = Array.Empty<double>();
                double sampleShift = opt.PitchTimeShiftSec;
                if (useAudio)
                {
                    Report(opt, "2/4 解码原曲…", 0.15f);
                    pcm = Decode(audioPath, ffmpegPath, opt.ConcertPitch, out side);
                    if (pcm.Length < Dsp.Rate) return Failed("音频太短，不像是完整歌曲");
                    Report(opt, "2/4 分析音频…（检测节拍点）", 0.30f);
                    onsets = Dsp.Onsets(pcm, Dsp.Rate, (int)opt.OnsetHop, (int)opt.OnsetWin,
                                        opt.OnsetMinGap, opt.OnsetSensitivity);
                    output.OnsetCount = onsets.Length;
                    if (onsets.Length < 8 && !opt.SkipAudioCalibration)
                        return Failed("音频里检测不到足够的起始点（" + onsets.Length + " 个），无法标定，拒绝转换");
                    Report(opt, "3/4 对齐时间轴…（已检出 " + onsets.Length + " 个节拍点）", 0.45f);
                    sampleShift = Align(chart, output, opt, onsets);
                }
                ComputePressCounts(chart, onsets, opt, sampleShift);
                PitchMapper.Apply(output, chart, opt, pcm, onsets, sampleShift, attack, side);
                output.DurationSec = Math.Max(pcm == null ? 0 : pcm.Length / (double)Dsp.Rate,
                    chart.Notes[chart.Notes.Count - 1].Time + output.CalibOffsetSec + opt.DurationTailSec);
                Report(opt, "4/4 合成冰谱…（" + chart.Notes.Count + " 个音符）", 0.70f);
                double peak = Export(output, ice, pcm, opt, outDir, ffmpegPath);
                ChartReport.Write(outDir, output, chart, opt, attack, peak);
                Report(opt, "完成", 1f);
                return new BuildResult { Ok = true, Chart = output };
            }
            catch (OperationCanceledException) { return Failed("已取消转换"); }
            catch (IOException ex) { return Failed(ex.Message); }
            catch (UnauthorizedAccessException ex) { return Failed(ex.Message); }
        }

        static BuildResult Failed(string message) { return new BuildResult { Error = message }; }

        static float[] Decode(string path, string ffmpeg, bool stereo, out float[] side)
        {
            side = null;
            string tmp = Path.Combine(Path.GetTempPath(), "BingChart_" + Guid.NewGuid().ToString("N") + ".wav");
            try
            {
                var decoded = Ffmpeg.ToWav(ffmpeg, path, tmp, stereo: stereo);
                if (!decoded.Ok) throw new IOException("音频解码失败：" + decoded.Error);
                int rate = Wav.ReadPcm(File.ReadAllBytes(tmp), out var pcm, out int channels, out int count);
                if (pcm == null || rate != Dsp.Rate || channels < 1 || channels > 2)
                    throw new IOException("解码后的 WAV 读不出来");
                if (channels == 1) return pcm;
                var mid = new float[count];
                side = new float[count];
                for (int i=0;i<count;i++)
                {
                    mid[i] = (pcm[2*i]+pcm[2*i+1])*.5f;
                    side[i] = (pcm[2*i]-pcm[2*i+1])*.5f;
                }
                return mid;
            }
            finally { File.Delete(tmp); }
        }

        // 谱面时钟已知时只校准取样。缺失时间设置时才按起音估计整条轨的偏移。
        internal static double Align(ParsedChart chart, IceChart output, IceOptions opt, double[] onsets)
        {
            bool gameClock = opt.SkipAudioCalibration && opt.PitchShiftFromOnsets && chart.GameAudioOrigin.HasValue;
            if (gameClock || (!opt.SkipAudioCalibration && chart.HasTiming))
            {
                double origin = chart.GameAudioOrigin ?? opt.PitchTimeShiftSec;
                if (onsets.Length < 8) return origin;
                var expected = new double[chart.Notes.Count];
                for (int i = 0; i < expected.Length; i++) expected[i] = chart.Notes[i].Time + origin;
                // 仅校正检测峰与实际起音相差的几个分析帧，不跨拍搜索。
                return origin + Dsp.CalibrateOffset(expected, onsets, Math.Min(.032, opt.SearchSec));
            }
            if (onsets.Length < 8 || (opt.SkipAudioCalibration && !opt.PitchShiftFromOnsets))
                return opt.PitchTimeShiftSec;
            var times = new double[chart.Notes.Count];
            for (int i = 0; i < times.Length; i++) times[i] = chart.Notes[i].Time;
            double shift = Dsp.CalibrateOffset(times, onsets, opt.SearchSec);
            if (opt.SkipAudioCalibration) return shift;
            if (Math.Abs(shift) > opt.SearchSec) throw new IOException("时间轴标定失败");
            output.CalibOffsetSec = shift + opt.ExtraOffsetSec;
            return opt.PitchTimeShiftSec;
        }

        static double Export(IceChart chart, float[] ice, float[] pcm, IceOptions opt, string dir, string ffmpeg)
        {
            Directory.CreateDirectory(dir);
            float[] solo = IceSynth.RenderLayer(chart, ice, pcm, opt, IceSynth.LiveGain);
            // 先给导出文件应用一次玩家音量。游戏播放的独立轨保留调音量所需的余量。
            float gain = opt.IceVolume / IceSynth.LiveGain;
            // 游戏独立轨保留 entryTime。混合导出时才把冰音移动到原曲的时间坐标。
            int offset = pcm != null && opt.KeepOriginal && Math.Abs(chart.AudioOrigin)<chart.DurationSec
                ? (int)Math.Round(chart.AudioOrigin*chart.SampleRate) : 0;
            var mix = new float[solo.Length + Math.Max(0, offset)];
            for (int i = Math.Max(0,-offset); i < solo.Length; i++) mix[i+offset] = solo[i] * gain;
            if (IceSynth.Normalize(solo) < 0.0005) throw new IOException("合成冰音几乎无声，已中止");
            IceSynth.MixOriginal(mix, pcm, opt);
            double peak = IceSynth.Normalize(mix);
            Wav.Write(Path.Combine(dir, "ice_only.wav"), solo, chart.SampleRate);
            string wav = Path.Combine(dir, "ice.wav");
            Wav.Write(wav, mix, chart.SampleRate);
            Report(opt, "4/4 导出 OGG…", 0.88f);
            var encoded = Ffmpeg.ToOgg(ffmpeg, wav, Path.Combine(dir, "ice.ogg"), opt.OggQuality);
            if (!encoded.Ok) throw new IOException("OGG 编码失败：" + encoded.Error);
            return peak;
        }

        static void Report(IceOptions o, string step, float p)
        {
            if (o?.Canceled != null && o.Canceled()) throw new OperationCanceledException();
            if (o != null && o.Progress != null)
            {
                try { o.Progress(step, p); } catch { }
            }
        }

        public static void ComputePressCounts(ParsedChart chart, double[] onsets, IceOptions opt, double sampleShift=0)
        {
            var notes = chart.Notes;
            for (int i = 0; i < notes.Count; i++) { notes[i].PressCount = 1; notes[i].GeometricTap = false; }
            if (notes.Count < 2) return;

            // ★游戏已经给了权威押数 → 只沿用，不再跑启发式
            if (opt.MultitapFromGame)
            {
                for (int i = 0; i < notes.Count; i++)
                    notes[i].PressCount = Math.Max(1, Math.Min(Math.Max(2, opt.MultiTapMaxCluster), notes[i].Multitap));
                return;
            }

            int maxCluster = Math.Max(2, opt.MultiTapMaxCluster);
            const double near = 0.002;      // "同一时刻"的容差（2ms）

            // ---- 1) 谱面显式标记的事件（唯一无条件采信的来源）----
            for (int i = 0; i < notes.Count; i++)
            {
                var n = notes[i];
                if (n.Multitap >= 2) n.PressCount = Math.Max(n.PressCount, Math.Min(maxCluster, n.Multitap));
            }

            // ---- 2) + 3) 都是「按毫秒猜」的启发式 ----
            //   gap <= 0 表示**不做多押加成**（默认）。理由见 MultiTapGapMs 的说明。
            //   ★「≤2ms 同刻」看着像防御性检查，其实和「≤gap 近」是同一类启发式，
            //     只是阈值取了 2ms。离线时间轴在极密集段落会算出 0.26ms 的间隔
            //     （need≈0° @ BPM 640），照样会误判 —— 实测 43 个真实谱面上误加了 305 个。
            //     所以默认一并关掉，只留第 1) 步的谱面显式标记。
            double gap = opt.MultiTapGapMs / 1000.0;
            if (gap <= 0.0) return;
            if (gap < 0.001) gap = 0.001;

            // ---- 2) 顺带线性扫一遍同时刻落砖 ----
            int k2 = 0;
            for (int i = 0; i < notes.Count; i++)
            {
                var n = notes[i];
                if (k2 < i) k2 = i;
                while (k2 + 1 < notes.Count && notes[k2 + 1].Time - notes[i].Time <= near) k2++;
                int same = k2 - i + 1;
                if (same > 1) n.PressCount = Math.Max(n.PressCount, Math.Min(maxCluster, same));
            }

            // ---- 3) 主判据：把"连着挨得极近"的一串砖聚成一簇，簇的大小就是押数 ----
            int a = 0;
            while (a < notes.Count)
            {
                int b = a;
                while (b + 1 < notes.Count
                       && (b + 1 - a) < maxCluster
                       && notes[b + 1].Time - notes[b].Time > 1e-6
                       && notes[b + 1].Time - notes[b].Time <= gap)
                    b++;
                int size = b - a + 1;
                if (size >= 2 && PressesConfirmByAudio(onsets, notes, a, b, opt, sampleShift))
                {
                    for (int k = a; k <= b; k++)
                    {
                        notes[k].PressCount = Math.Max(notes[k].PressCount, size);
                        notes[k].GeometricTap = true;
                    }
                }
                a = Math.Max(b + 1, a + 1);   // 一定要跳过整簇，否则最后一簇会被重复吞
            }
        }

        /// <summary>可选：用音频起始点确认这一簇确实是个重音（"必须结合谱面和音频两种因素"）。</summary>
        static bool PressesConfirmByAudio(double[] onsets, System.Collections.Generic.List<Note> notes,
                                          int a, int b, IceOptions opt, double sampleShift)
        {
            if (!opt.MultiTapUseAudio) return true;
            if (onsets == null || onsets.Length == 0) return true;   // 没有音频就不拦
            for (int k = a; k <= b; k++)
                if (HasOnsetNear(onsets, notes[k].Time + sampleShift, 0.09)) return true;
            return false;
        }

        public static bool HasOnsetNear(double[] onsets, double t, double tol)
        {
            if (onsets == null || onsets.Length == 0) return false;
            int lo = 0, hi = onsets.Length - 1;
            if (t < onsets[0]) return onsets[0] - t <= tol;
            if (t > onsets[hi]) return t - onsets[hi] <= tol;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (onsets[mid] < t) lo = mid; else hi = mid;
            }
            return (t - onsets[lo] <= tol) || (onsets[hi] - t <= tol);
        }

        public static double SemitoneForPress(int press, IceOptions o)
        {
            if (press <= 1) return 0;
            if (press == 2) return o.PressSemitone2;
            if (press == 3) return o.PressSemitone3;
            return o.PressSemitone4;
        }

        public static string MakeKey(ParsedChart c)
        {
            string s = !string.IsNullOrEmpty(c.Song) ? c.Song : Path.GetFileNameWithoutExtension(c.FilePath) ?? "";
            var sb = new System.Text.StringBuilder();
            foreach (char ch in s)
                if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch > 127) sb.Append(ch);
            string k = sb.ToString().Trim();
            return k.Length > 60 ? k.Substring(0, 60) : k;
        }
    }
}
