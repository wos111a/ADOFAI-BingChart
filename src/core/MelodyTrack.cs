// 逐砖提取频谱峰。在复杂混音中，结合邻近几砖的声部证据选出旋律。
using System;
using System.Collections.Generic;

namespace BingChart
{
    public static class MelodyTrack
    {
        public static double At(float[] y, int sr, double t, int win, double loHz, double hiHz)
        {
            return At(y, sr, t, win, loHz, hiHz, out _);
        }

        /// <summary>单帧估计。conf 为次优与最优分数的比值，越小越明确。</summary>
        public static double At(float[] y, int sr, double t, int win,
                                double loHz, double hiHz, out double conf, double combWinSec = 0.045)
        {
            var frame = Analyze(y, sr, t, win, loHz, hiHz, combWinSec, new Spectrum());
            if (frame.Peaks == null) { conf = 1; return 0; }
            Rank(frame.Peaks, 0);
            conf = frame.Peaks.Count == 1 ? 0 : frame.Peaks[1].Score / frame.Peaks[0].Score;
            return frame.Peaks[0].Hz;
        }

        internal static double Window(double[] times, int i, int sr, int win)
        {
            double gap = i + 1 < times.Length ? times[i + 1] - times[i] : 1;
            return Math.Max(0.020, Math.Min(gap + 0.010, win / (double)sr));
        }

        struct State
        {
            public double Hz, Semitone, Value;
            public int Previous;
        }

        // 每帧只保留真实谱峰。复杂混音中，逐帧取最大值常在贝斯和主奏之间来回跳，
        // 因此用动态规划选一条累计得分最高的路径。没有补音、移调或对频率求平均。
        internal static double[] Track(float[] y, int sr, double[] times, int win, double loHz, double hiHz,
                                     List<Candidate>[] trace = null)
        {
            var result = new double[times.Length];
            var frames = new Frame[times.Length];
            var spectrum = new Spectrum();
            int first = 0;
            for (int i = 0; i < times.Length; i++)
            {
                frames[i] = Analyze(y, sr, times[i], win, loHz, hiHz, Window(times, i, sr, win), spectrum);
                if (trace != null) trace[i] = frames[i].Peaks;
                bool rest = frames[i].Peaks == null;
                if (rest || (i > first && (times[i] - times[i - 1] >= 0.6 || times[i] < times[i - 1])))
                {
                    SelectPath(frames, times, first, i, result);
                    first = rest ? i + 1 : i;
                }
            }
            SelectPath(frames, times, first, times.Length, result);
            return result;
        }

        struct Frame
        {
            public List<Candidate> Peaks;
            public double Complexity, UpperPower;
        }

        static double Unit(double v) { return Math.Min(1, Math.Max(0, v)); }

        static void SelectPath(Frame[] frames, double[] times, int first, int end, double[] result)
        {
            if (first >= end) return;
            var path = new State[end - first][];
            for (int i = first; i < end; i++)
            {
                // 局部音区取决于附近的谱能量分布。限制在两侧各 8 砖、1.5 秒内。
                // 低音主导的段落不因偶发的亮峰被切换到高声部。
                double upper = 0, texture = 0;
                int count = 0;
                for (int k = Math.Max(first, i - 8); k < Math.Min(end, i + 9); k++)
                {
                    if (Math.Abs(times[k] - times[i]) > 1.5) continue;
                    upper += frames[k].UpperPower;
                    texture += frames[k].Complexity;
                    count++;
                }
                double mix = Unit((texture / count - 0.12) / 0.35);
                double weight = mix * Unit((upper / count - 0.10) / 0.20);
                var candidates = frames[i].Peaks;
                Rank(candidates, weight);
                // 单音或简单和声只信本帧。复杂混音最多比较 8 个可信选项。
                int n = 1;
                double floor = candidates[0].Score * (1.0 - 0.92 * mix);
                while (n < candidates.Count && n < 8 && candidates[n].Score >= floor) n++;
                var current = path[i - first] = new State[n];
                for (int j = 0; j < n; j++)
                {
                    var c = candidates[j];
                    double pitch = 12 * Math.Log(c.Hz, 2);
                    int previous = 0;
                    double value = 0;
                    if (i > first)
                    {
                        value = double.NegativeInfinity;
                        var prior = path[i - first - 1];
                        double gap = times[i] - times[i - 1];
                        for (int k = 0; k < prior.Length; k++)
                        {
                            // 跳进代价在八度处封顶，音间距大时衰减，保留真实大跳。
                            double distance = Math.Abs(pitch - prior[k].Semitone);
                            double penalty = Math.Min(1.8, 0.15 * distance) * Unit((0.6 - gap) / 0.4);
                            double v = prior[k].Value - penalty;
                            if (v > value) { previous = k; value = v; }
                        }
                    }
                    current[j] = new State { Hz = c.Hz, Semitone = pitch, Previous = previous,
                        Value = value + Math.Log(c.Score / candidates[0].Score) };
                }
            }
            int index = 0;
            var last = path[path.Length - 1];
            for (int j = 1; j < last.Length; j++)
                if (last[j].Value > last[index].Value) index = j;
            for (int j = end - 1; j >= first; j--)
            {
                var state = path[j - first][index];
                result[j] = state.Hz;
                index = state.Previous;
            }
        }

        internal struct Candidate
        {
            public double Hz, H1, H2, H3, H4, Score;
        }

        struct Peak
        {
            public double Hz, Power;
        }

        static double Harmonic(List<Peak> peaks, double hz, double resolution)
        {
            // 允许峰位有一个频谱分辨单元左右的误差。越偏离整数倍，贡献越小。
            double width = Math.Max(0.9 * resolution, 0.015 * hz);
            double best = 0;
            foreach (var peak in peaks)
            {
                if (peak.Hz > hz + width) break;
                double distance = (peak.Hz - hz) / width;
                if (Math.Abs(distance) < 1)
                    best = Math.Max(best, peak.Power * (1 - distance * distance));
            }
            return best;
        }

        static double Score(Candidate c, double mix)
        {
            // 泛音的贡献不能超过基频本身。H3 给奇次谐波音色有限加分，
            // 不强求 H2 存在，也不允许弱峰靠借用邻近强音赢得整帧。
            double h1 = c.H1;
            double h2 = Math.Min(c.H2, h1);
            double h3 = Math.Min(c.H3, h1);
            double h4 = Math.Min(c.H4, h1);
            double bonus = Math.Min(1, 10 * h3 / h1);
            double salience = h1 * (1 + 2 * bonus) + 0.15 * h2 + 0.20 * h3 + 0.15 * h4;
            // 混音中有持续的中高音声部时，软性偏好主奏常见的音区。
            // 两侧均留有权重，mix 为 0 时不施加频率偏好。
            double weight = 0.01 + 0.99 / (1 + Math.Pow(420 / c.Hz, 3)) / (1 + Math.Pow(c.Hz / 950, 4));
            return salience * Math.Pow(weight, mix);
        }

        static void Rank(List<Candidate> candidates, double weight)
        {
            for (int j = 0; j < candidates.Count; j++)
            {
                var c = candidates[j];
                c.Score = Score(c, weight);
                candidates[j] = c;
            }
            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
        }

        // 每次转换各自复用 FFT 缓冲，不跨线程共享。
        sealed class Spectrum
        {
            public float[] Real, Imag;
            public readonly List<Peak> Peaks = new List<Peak>();
            public void Reset(int n)
            {
                if (Real == null || Real.Length != n)
                {
                    Real = new float[n];
                    Imag = new float[n];
                }
                else
                {
                    Array.Clear(Real, 0, n);
                    Array.Clear(Imag, 0, n);
                }
                Peaks.Clear();
            }
        }

        static Frame Analyze(float[] y, int sr, double t, int win, double loHz, double hiHz,
                             double combWinSec, Spectrum spectrum)
        {
            var frame = new Frame();
            if (y == null || sr <= 0 || win < 256 || !(t >= 0 && t * sr < y.Length) ||
                !(loHz > 0 && hiHz > loHz)) return frame;
            int start = Math.Max(0, (int)(t * sr) - Math.Min(win / 4, sr / 100));
            int len = Math.Min(y.Length - start, Math.Min(win, Math.Max(512, (int)Math.Round(combWinSec * sr))));
            if (len < 256) return frame;
            double mean = 0, energy = 0, windowEnergy = 0;
            for (int i = 0; i < len; i++) mean += y[start + i];
            mean /= len;
            int n = 1;
            while (n < 2 * len) n <<= 1;
            spectrum.Reset(n);
            var re = spectrum.Real;
            var im = spectrum.Imag;
            for (int i = 0; i < len; i++)
            {
                double x = y[start + i] - mean;
                energy += x * x;
                re[i] = (float)(x * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (len - 1))));
                windowEnergy += re[i] * re[i];
            }
            if (energy < 0.004 * 0.004 * len) return frame;
            Fft.Forward(re, im);
            int end = Math.Min(n / 2, (int)Math.Ceiling(4.1 * hiHz * n / sr) + 1);
            for (int i = 0; i <= end; i++) re[i] = re[i] * re[i] + im[i] * im[i];
            double pmax = 0;
            var peaks = spectrum.Peaks;
            double resolution = sr / (double)len;
            // 边界留半个分辨单元给短窗低音，最多 20%。否则 50Hz 刚滑出
            // 55Hz 下限时，它的一个极弱分音会突然变成全帧最响的候选。
            double minPeak = loHz - Math.Min(0.2 * loHz, 0.5 * resolution);
            double maxPeak = hiHz + Math.Min(0.2 * hiHz, 0.5 * resolution);
            for (int i = 1; i < end; i++)
            {
                if (re[i] <= re[i - 1] || re[i] < re[i + 1]) continue;
                // 对数功率谱三点抛物线插值，避免将音符量化到 FFT 格点。
                double a = Math.Log(Math.Max(re[i - 1], 1e-25));
                double b = Math.Log(re[i]);
                double d = Math.Log(Math.Max(re[i + 1], 1e-25));
                double offset = 0.5 * (a - d) / (a - 2 * b + d);
                double hz = (i + offset) * sr / n;
                double power = Math.Exp(b - 0.25 * (a - d) * offset);
                if (hz < minPeak) continue;
                peaks.Add(new Peak { Hz = hz, Power = power });
                if (hz <= maxPeak && power > pmax) pmax = power;
            }
            // 最强峰也只能解释极少窗内能量时，拒绝给噪音硬配一个音高。
            if (pmax <= 0 || pmax < 0.007 * len * windowEnergy) return frame;
            double strength = 0;
            foreach (var peak in peaks)
                strength += Unit((peak.Power / pmax - 0.015) / 0.020);
            frame.Complexity = Unit((strength - 7) / 3.0);
            frame.Peaks = new List<Candidate>();
            foreach (var peak in peaks)
            {
                if (peak.Hz > maxPeak) break;
                if (peak.Power < 0.01585 * pmax) continue;
                var c = new Candidate {
                    Hz = Math.Min(hiHz, Math.Max(loHz, peak.Hz)),
                    H1 = peak.Power / pmax,
                    H2 = Harmonic(peaks, peak.Hz * 2, resolution) / pmax,
                    H3 = Harmonic(peaks, peak.Hz * 3, resolution) / pmax,
                    H4 = Harmonic(peaks, peak.Hz * 4, resolution) / pmax
                };
                frame.Peaks.Add(c);
                if (c.Hz >= 300) frame.UpperPower = Math.Max(frame.UpperPower, c.H1);
            }
            // 稀疏编曲也会同时出现很低的贝斯与独立的主奏。排除强峰自身的泛音。
            if (frame.Peaks[0].Hz < 150 && frame.Peaks[0].H1 > 0.25)
            {
                foreach (var c in frame.Peaks)
                {
                    if (c.Hz < 300 || c.Hz < 4 * frame.Peaks[0].Hz) continue;
                    bool overtone = false;
                    foreach (var root in frame.Peaks)
                    {
                        if (root.Hz >= c.Hz) break;
                        if (root.H1 < 0.25) continue;
                        double multiple = Math.Round(c.Hz / root.Hz);
                        if (Math.Abs(root.Hz * multiple - c.Hz) < Math.Max(resolution, 0.03 * c.Hz))
                        { overtone = true; break; }
                    }
                    if (!overtone) frame.Complexity = Math.Max(frame.Complexity, Unit(c.H1 / 0.10));
                }
            }
            return frame;
        }
    }
}
