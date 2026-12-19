// DSP：起始点检测、基频估计、时间轴偏移标定、冰音 attack 检测
// 纯 C#，零依赖，不依赖 Unity，可在游戏外单测。
using System;
using System.Collections.Generic;

namespace BingChart
{
    // ---------------- 迭代式基 2 FFT ----------------
    internal static class Fft
    {
        public static void Forward(float[] re, float[] im)
        {
            int n = re.Length;
            // 位反转置换
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    float t = re[i]; re[i] = re[j]; re[j] = t;
                    t = im[i]; im[i] = im[j]; im[j] = t;
                }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2.0 * Math.PI / len;
                float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    float cr = 1f, ci = 0f;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = i + k + len / 2;
                        float xr = re[b] * cr - im[b] * ci;
                        float xi = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - xr; im[b] = im[a] - xi;
                        re[a] += xr;        im[a] += xi;
                        float nr = cr * wr - ci * wi;
                        ci = cr * wi + ci * wr;
                        cr = nr;
                    }
                }
            }
        }

        /// <summary>逆变换（共轭 → 正变换 → 共轭 → 除以 n）。用于自相关（维纳-辛钦）。</summary>
        public static void Inverse(float[] re, float[] im)
        {
            int n = re.Length;
            for (int i = 0; i < n; i++) im[i] = -im[i];
            Forward(re, im);
            float s = 1f / n;
            for (int i = 0; i < n; i++) { re[i] *= s; im[i] = -im[i] * s; }
        }
    }

    public static class Dsp
    {
        public const int Rate = 44100;

        // ---------------- 起始点检测（谱通量 + 自适应阈值） ----------------
        /// <summary>返回每个检测到的起始点（秒）。已按最小间隔去重。</summary>
        public static double[] Onsets(float[] y, int sr, int hop, int win, double minGapSec, double sens = 1.0)
        {
            if (y == null || y.Length < win * 2 || hop <= 0) return new double[0];
            int pad = win;
            int total = y.Length + pad * 2;
            int nfr = (total - win) / hop;
            if (nfr < 8) return new double[0];

            int bins = win / 2 + 1;
            var flux = new float[Math.Max(0, nfr - 1)];
            var re = new float[win];
            var im = new float[win];
            var prev = new float[bins];
            var cur = new float[bins];
            var hann = new float[win];
            for (int i = 0; i < win; i++)
                hann[i] = (float)(0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (win - 1)));

            for (int f = 0; f < nfr; f++)
            {
                int start = f * hop;
                for (int i = 0; i < win; i++)
                {
                    int idx = start + i - pad;
                    float s = (idx >= 0 && idx < y.Length) ? y[idx] : 0f;
                    re[i] = s * hann[i];
                    im[i] = 0f;
                }
                Fft.Forward(re, im);
                double sum = 0;
                for (int b = 0; b < bins; b++)
                {
                    float mag = (float)Math.Sqrt(re[b] * re[b] + im[b] * im[b]);
                    float lv = (float)Math.Log(1.0 + mag * 100.0);
                    cur[b] = lv;
                    if (f > 0)
                    {
                        float d = lv - prev[b];
                        if (d > 0) sum += d;
                    }
                }
                if (f > 0) flux[f - 1] = (float)sum;
                var t = prev; prev = cur; cur = t;
            }

            // 自适应阈值：过去 32 帧的均值 + 1.1 倍标准差（滑动累计和，O(n)）
            int n = flux.Length;
            if (n < 4) return new double[0];
            var c1 = new double[n + 1];
            var c2 = new double[n + 1];
            for (int i = 0; i < n; i++) { c1[i + 1] = c1[i] + flux[i]; c2[i + 1] = c2[i] + flux[i] * flux[i]; }
            double mean = c1[n] / n;
            if (mean < 1e-9) mean = 1e-9;

            var res = new System.Collections.Generic.List<double>();
            int minGap = Math.Max(1, (int)(minGapSec * sr / hop));
            int last = -1000000;
            for (int i = 1; i < n - 1; i++)
            {
                int lo = Math.Max(0, i - 32);
                int cnt = i - lo;
                double m = (c1[i] - c1[lo]) / cnt;
                double v = (c2[i] - c2[lo]) / cnt - m * m;
                if (v < 0) v = 0;
                double thr = m + 1.1 * Math.Sqrt(v);
                double floorThr = mean * (0.55 / Math.Max(0.2, sens));
                if (thr < floorThr) thr = floorThr;
                if (flux[i] > thr && flux[i] >= flux[i - 1] && flux[i] >= flux[i + 1] && i - last >= minGap)
                {
                    // flux[i] 记录第 i+1 帧，减掉前置补零后才是原曲时刻。
                    int center = (i + 1) * hop - pad + win / 2;
                    if (center >= y.Length) break;
                    res.Add(Math.Max(0, center) / (double)sr);
                    last = i;
                }
            }
            return res.ToArray();
        }

        // ---------------- 低通（测基频前压掉高频） ----------------
        /// <summary>
        /// 二阶低通（两级一阶串联）。
        ///
        /// 为什么需要：PitchAt 找的是「那一刻最强的周期」。原曲里**鼓、镲、主音的高频能量
        /// 常常比贝斯基频还强**，于是某一小段会被整段测成高八度甚至两个八度
        /// （实测有 +25~29 半音的向上跳，用户听到的就是「有一段全是高音」）。
        /// 低通掉高频之后，剩下的周期就是低音那条旋律线。
        /// </summary>
        public static float[] LowPass(float[] x, int sr, double fc)
        {
            if (x == null) return null;
            var y = new float[x.Length];
            double a = 1.0 - Math.Exp(-2.0 * Math.PI * fc / sr);
            if (a <= 0 || a >= 1) a = 0.5;
            double z1 = 0, z2 = 0;
            for (int i = 0; i < x.Length; i++)
            {
                z1 += a * (x[i] - z1);
                z2 += a * (z1 - z2);
                y[i] = (float)z2;
            }
            return y;
        }

        // ---------------- 基频估计：YIN（累积均值归一化差值） ----------------
        //
        // 参考实现：sphinxbase 的 yin.c（也是 librosa.pyin 的祖先）。
        // 完整流程 = step3 差值函数 + 累积均值归一化 → step4 阈值搜索 → step6 邻帧平滑。
        // ★step6 一开始漏了，它是「同一段里某些音整体跳八度」的解法。

        /// <summary>
        /// 取出基频估计用的那一帧（去均值），含同一套边界钳制与能量门控。
        /// 取不出（太安静/越界）返回 null，start=0。
        ///
        /// ★ FrameDp 和 MelodyTrack 共用它：两边必须看到**同一段信号**，
        ///   否则「周期候选」和「谐波能量」会对不上，判别就失去意义。
        /// </summary>
        internal static double[] FrameSeg(float[] y, int sr, double t, int win, out int start)
        {
            start = 0;
            // 窗要**从砖块时刻开始**（只提前 10ms），**不能居中** —— 理由见下。
            int lead = Math.Min(win / 4, sr / 100);
            int c = (int)(t * sr) - lead;
            if (c < 0) c = 0;
            if (c + win > y.Length) c = Math.Max(0, y.Length - win - 1);
            if (c + win > y.Length) return null;

            var seg = new double[win];
            double mean = 0;
            for (int i = 0; i < win; i++) mean += y[c + i];
            mean /= win;
            double energy = 0;
            for (int i = 0; i < win; i++) { seg[i] = y[c + i] - mean; energy += seg[i] * seg[i]; }
            if (Math.Sqrt(energy / win) < 0.004 || energy < 1e-12) return null;
            start = c;
            return seg;
        }

        static double[] FrameDp(float[] y, int sr, double t, int win, out int W)
        {
            W = win / 2;
            // 取帧逻辑在 FrameSeg（两边共用）。「窗从砖块时刻起、不居中」的理由：
            // 以前居中（往前看 46ms）在密集段是致命的 —— 前一块砖更响（包络在衰减），
            // 它的音会盖过当前这块 → 每个音测到的其实是上一块砖的音高。
            // 合成密集旋律实测（音高已知）：居中窗 12/12 全错；从砖块时刻起 0/12 错。
            int start;
            var seg = FrameSeg(y, sr, t, win, out start);
            if (seg == null) return null;

            // 自相关（FFT，维纳-辛钦），τ < W 时无回绕
            int nfft = 1;
            while (nfft < 2 * W) nfft <<= 1;
            var fre = new float[nfft];
            var fim = new float[nfft];
            for (int i = 0; i < W; i++) fre[i] = (float)seg[i];
            Fft.Forward(fre, fim);
            for (int i = 0; i < nfft; i++)
            {
                double p = (double)fre[i] * fre[i] + (double)fim[i] * fim[i];
                fre[i] = (float)p;
                fim[i] = 0f;
            }
            Fft.Inverse(fre, fim);

            var cum = new double[W + 1];
            for (int i = 0; i < W; i++) cum[i + 1] = cum[i] + seg[i] * seg[i];
            double total = cum[W];

            var dp = new double[W];
            dp[0] = 1.0;
            double run = 0;
            for (int tau = 1; tau < W; tau++)
            {
                // d(τ) = Σ_{j<W-τ} x[j]²  +  Σ_{j≥τ} x[j]²  -  2·AC(τ)
                //      = cum[W-τ]        +  (total-cum[τ]) -  2·AC(τ)
                // ★★ 这两个能量项很容易写错（写成两个「尾巴」相加就是错的）——
                //    写错之后所有纯正弦都会偏高 7~15%（实测 110→118、220→248、440→507）。
                double d = cum[W - tau] + (total - cum[tau]) - 2.0 * fre[tau];
                if (d < 0) d = 0;
                run += d;
                dp[tau] = run > 1e-12 ? d * tau / run : 1.0;
            }
            return dp;
        }

        /// <summary>在 [loLag, hiLag) 里按 step4 挑周期，返回**周期（采样点，含插值）**。</summary>
        static double PickLag(double[] dp, int W, int loLag, int hiLag, double thresh,
                              out double conf, out int bestLag)
        {
            conf = 1.0;
            bestLag = 0;
            if (dp == null || hiLag - loLag < 3) return 0;
            int best = -1;
            for (int tau = loLag; tau < hiLag; tau++)
            {
                if (dp[tau] < thresh)
                {
                    while (tau + 1 < hiLag && dp[tau + 1] < dp[tau]) tau++;   // 下到局部最小
                    best = tau;
                    break;
                }
            }
            if (best < 0)                          // 没有低于阈值的 → 取量程内全局最小
            {
                double bv = double.MaxValue;
                for (int tau = loLag; tau < hiLag; tau++)
                    if (dp[tau] < bv) { bv = dp[tau]; best = tau; }
            }
            if (best < 0) return 0;
            bestLag = best;
            conf = dp[best];
            double lagF = best;
            if (best > 0 && best < W - 1)          // 抛物线插值（低音区 lag 差 1 就是几十音分）
            {
                double v0 = dp[best - 1], v1 = dp[best], v2 = dp[best + 1];
                double d2 = v0 - 2 * v1 + v2;
                if (Math.Abs(d2) > 1e-12)
                {
                    double corr = 0.5 * (v0 - v2) / d2;
                    if (corr > -0.5 && corr < 0.5) lagF = best + corr;
                }
            }
            return lagF;
        }

        /// <summary>估计基频（Hz），并给出周期、以及该周期的 d'(τ)（越小越自信）。不可靠返回 0。</summary>
        public static double PitchDetail(float[] y, int sr, double t, int win,
                                         double loHz, double hiHz,
                                         out double conf, out int bestLag)
        {
            conf = 1.0;
            bestLag = 0;
            if (y == null || win < 128) return 0;
            int W;
            var dp = FrameDp(y, sr, t, win, out W);
            if (dp == null) return 0;
            int loLag = Math.Max(2, (int)(sr / Math.Max(1.0, hiHz)));
            int hiLag = Math.Min(W - 2, (int)(sr / Math.Max(1.0, loHz)));
            if (hiLag - loLag < 4) return 0;
            double lag = PickLag(dp, W, loLag, hiLag, 0.15, out conf, out bestLag);
            return lag > 0 ? sr / lag : 0;
        }

        /// <summary>一个候选周期：频率 + 该周期的 d'(τ)（越小越自信）+ 整数 lag。</summary>
        public struct PitchCand
        {
            public double Hz;
            public double Conf;   // d'(τ)，YIN 的"不自信度"
            public int Lag;
        }

        /// <summary>
        /// 列出 [loHz, hiHz] 内 d'(τ) 的**所有局部最小**，按 Conf 升序（越自信越靠前）。
        /// 返回个数；结果写进 outp（容量至少 maxN）。
        ///
        /// ★为什么要这个接口：`PickLag` 只返回"第一个低于阈值的"，看不到它**跳过**了谁。
        ///   多音源混音里旋律周期 P 处的 d' 常被贝斯抬到 0.15 以上（P 处旋律对齐、贝斯反相
        ///   ⇒ d(P) ≈ 4·E_bass），于是 PickLag 直接落到 2P（低八度）。
        ///   要看懂这件事、以及验证"放宽阈值/先验收窄"有没有效，必须能列出候选。
        ///   这也是「音准版本」挑候选的基础，不是给测试临时加的。
        /// </summary>
        public static int Candidates(float[] y, int sr, double t, int win,
                                     double loHz, double hiHz, int maxN,
                                     PitchCand[] outp)
        {
            if (outp == null || maxN <= 0) return 0;
            int W;
            var dp = FrameDp(y, sr, t, win, out W);
            if (dp == null) return 0;
            int loLag = Math.Max(2, (int)(sr / Math.Max(1.0, hiHz)));
            int hiLag = Math.Min(W - 2, (int)(sr / Math.Max(1.0, loHz)));
            if (hiLag - loLag < 4) return 0;

            // 局部最小：dp[tau] <= 左右邻居（平台取最左，避免重复计入）
            // ★★ 边界要留余量：紧贴 hiLag 边界的 lag 对应「刚够得着 loHz」的长周期，
            //   那里参与运算的采样少、d' 容易虚假变小（实测 55.1Hz 这种边界值会被
            //   PickLag 的全局最小分支选出来，而它并不是真音高）。
            //   所以两头各让 1，和 PickLag 的实际可用区保持一致。
            int from = loLag + 1, to = hiLag - 1;
            var lags = new List<int>();
            for (int tau = from; tau < to; tau++)
            {
                if (dp[tau] < dp[tau - 1] && dp[tau] <= dp[tau + 1])
                    lags.Add(tau);
            }
            // 按 d' 升序（选前 maxN 个）；**同一半音内只留 d' 最小的那个**
            // ★为什么去重：抛物插值会让一个真实最小摊出 55.3/55.4/55.6 三个候选，
            //   把 maxN 个名额全浪费在同一条线上，真正的旋律候选被挤出列表 ——
            //   实测（合成矩阵高音区/40ms）880Hz 旋律因此整组输给 440Hz 贝斯。
            lags.Sort((a, b) => dp[a].CompareTo(dp[b]));
            var picked = new List<int>();
            foreach (int tau in lags)
            {
                double hz = sr / (double)tau;
                bool dup = false;
                foreach (int p in picked)
                    if (Math.Abs(Math.Log(hz / (sr / (double)p), 2.0)) < 1.0 / 12.0)
                    { dup = true; break; }
                if (!dup) picked.Add(tau);
                if (picked.Count >= maxN) break;
            }
            int n = picked.Count;
            for (int i = 0; i < n; i++)
            {
                int tau = picked[i];
                double lagF = tau;
                if (tau > 0 && tau < W - 1)      // 抛物线插值（和 PickLag 同一套）
                {
                    double v0 = dp[tau - 1], v1 = dp[tau], v2 = dp[tau + 1];
                    double d2 = v0 - 2 * v1 + v2;
                    if (Math.Abs(d2) > 1e-12)
                    {
                        double corr = 0.5 * (v0 - v2) / d2;
                        if (corr > -0.5 && corr < 0.5) lagF = tau + corr;
                    }
                }
                outp[i].Lag = tau;
                outp[i].Conf = dp[tau];
                outp[i].Hz = sr / lagF;
            }
            return n;
        }

        /// <summary>
        /// ★YIN step6：在给定的周期附近**重新找一次周期**（范围按比例，比如 ±20%）。
        /// 参考实现 sphinxbase yin.c：邻帧里最自信的那一帧的周期，如果当前帧跟它差得远，
        /// 就在它附近重找 —— 这是**在信号上重新测量**，不是硬折八度，所以不会压平合法的八度跳。
        /// </summary>
        public static double PitchNearLag(float[] y, int sr, double t, int win,
                                          double lagCenter, double range,
                                          double loHz, double hiHz)
        {
            if (y == null || win < 128 || lagCenter <= 0) return 0;
            int W;
            var dp = FrameDp(y, sr, t, win, out W);
            if (dp == null) return 0;
            int loLim = Math.Max(2, (int)(sr / Math.Max(1.0, hiHz)));
            int hiLim = Math.Min(W - 2, (int)(sr / Math.Max(1.0, loHz)));
            int lo = Math.Max(loLim, (int)(lagCenter * (1.0 - range)));
            int hi = Math.Min(hiLim, (int)(lagCenter * (1.0 + range)) + 1);
            if (hi - lo < 2) return 0;
            double conf;
            int bl;
            double lag = PickLag(dp, W, lo, hi, 0.15, out conf, out bl);
            return lag > 0 ? sr / lag : 0;
        }

        /// <summary>估计 t 时刻的基频（Hz）。不可靠时返回 0。</summary>
        public static double PitchAt(float[] y, int sr, double t, int win,
                                     double loHz = 55, double hiHz = 1400)
        {
            double conf;
            int bl;
            return PitchDetail(y, sr, t, win, loHz, hiHz, out conf, out bl);
        }

        public static double HzToSemitone(double hz)
        {
            if (hz <= 1) return 0;
            return 12.0 * Math.Log(hz / 440.0, 2.0) + 9.0;   // A4=440 → +9 半音
        }

        // ---------------- 时间轴偏移标定 ----------------
        /// <summary>
        /// 用全曲标定一个全局偏移（秒），把谱面时间轴对齐到音频起始点。
        /// 评分直接用「有多少音符落在起始点 ±25ms 内」的比例 —— 这就是我们的质量指标本身，
        /// 比中位误差稳得多（少数关卡起始点检测会误检，中位误差会被带偏，最大化命中率不会）。
        /// 实测：能把逐砖中位误差从 ~36ms 压到 ~7ms。
        /// </summary>
        public static double CalibrateOffset(double[] noteTimes, double[] onsets, double searchSec)
        {
            if (noteTimes == null || onsets == null || noteTimes.Length == 0 || onsets.Length < 8)
                return 0;
            const double Tol = 0.025;

            int step = Math.Max(1, (int)(Rate * 0.001));       // 1ms 精度
            int steps = (int)(searchSec * Rate / step);
            // 均匀取样最多 600 个音符，够稳又便宜
            int stride = Math.Max(1, noteTimes.Length / 600);
            var sample = new List<double>(700);
            for (int i = 0; i < noteTimes.Length; i += stride) sample.Add(noteTimes[i]);
            if (sample.Count < 8) return 0;

            double bestRatio = -1, bestOff = 0, bestError = double.PositiveInfinity;
            for (int s = -steps; s <= steps; s++)
            {
                double off = (double)s * step / Rate;
                int hit = 0;
                double error = 0;
                for (int k = 0; k < sample.Count; k++)
                {
                    double t = sample[k] + off;
                    int j = NearestOnset(onsets, t);
                    if (j < 0) continue;
                    double residual = Math.Abs(t - onsets[j]);
                    if (residual <= Tol) { hit++; error += residual; }
                }
                double ratio = (double)hit / sample.Count;
                // 25ms 容差内往往有一整段偏移命中数相同。先最小化实际误差，
                // 再优先取靠近零的解，避免每次都选在容差边缘。
                if (ratio > bestRatio || (ratio == bestRatio &&
                    (error < bestError - 1e-9 ||
                     (Math.Abs(error - bestError) <= 1e-9 && Math.Abs(off) < Math.Abs(bestOff)))))
                {
                    bestError = error;
                    bestRatio = ratio;
                    bestOff = off;
                }
            }
            return bestRatio > 0 ? bestOff : 0;
        }

        /// <summary>
        /// ★求两个「时间点集合」之间的整体偏移：找一个 Δ，让 a 里的点尽量落在 b 里的点附近
        /// （判定：|a[i] - (b[j] + Δ)| &lt;= tol）。返回被命中的 a 点占比最高的那个 Δ。
        ///
        /// 用在「离线算的时间轴」对照「游戏自带的 entryTime 时刻表」：
        /// 两边的砖数可能差几个（起始砖、终点砖、中旋的处理不同），
        /// 所以**不能按下标一一配对**，必须用这种「集合对集合」的方法求偏移，才不会被错位带偏。
        ///
        /// 做法：对每个 a[i]，只把落在 a[i]±searchSec 之内的 b[j] 拿出来，
        /// 把差值丢进 1ms 的直方图；最后取直方图峰值附近的平均值。
        /// 复杂度 O(N × 窗口内点数)，几百个点是毫秒级。
        /// </summary>
        public static double EstimateSetShift(double[] a, double[] b, double searchSec, double tol = 0.012)
        {
            if (a == null || b == null || a.Length < 4 || b.Length < 4) return 0;
            int bins = (int)(searchSec * 2000);            // 0.5ms 一格
            if (bins < 8) bins = 8;
            var hist = new int[bins * 2 + 1];
            double binSec = searchSec / bins;

            int stride = Math.Max(1, a.Length / 800);
            int used = 0;
            for (int i = 0; i < a.Length; i += stride)
            {
                used++;
                // 二分找 b 里 [a[i]-searchSec, a[i]+searchSec] 的区间
                int lo = LowerBound(b, a[i] - searchSec);
                for (int j = lo; j < b.Length && b[j] <= a[i] + searchSec; j++)
                {
                    int k = (int)Math.Round((a[i] - b[j]) / binSec) + bins;
                    if (k >= 0 && k < hist.Length) hist[k]++;
                }
            }
            if (used < 4) return 0;

            int peak = 0;
            for (int k = 1; k < hist.Length; k++) if (hist[k] > hist[peak]) peak = k;
            // 峰值 ±2 格做重心，精度更高
            double num = 0, den = 0;
            for (int k = Math.Max(0, peak - 2); k <= Math.Min(hist.Length - 1, peak + 2); k++)
            { num += hist[k] * k; den += hist[k]; }
            if (den <= 0) return 0;
            double center = num / den;
            return (center - bins) * binSec;
        }

        /// <summary>这个 Δ 下，a 有多少比例的点能在 tol 内找到 b 的对应点（0~1）。</summary>
        public static double SetShiftMatchRate(double[] a, double[] b, double shift, double tol = 0.020)
        {
            if (a == null || b == null || a.Length == 0 || b.Length == 0) return 0;
            int hit = 0, used = 0;
            int stride = Math.Max(1, a.Length / 800);
            for (int i = 0; i < a.Length; i += stride)
            {
                used++;
                double t = a[i] - shift;
                int j = LowerBound(b, t - tol);
                if (j < b.Length && Math.Abs(b[j] - t) <= tol) hit++;
                else if (j > 0 && Math.Abs(b[j - 1] - t) <= tol) hit++;
            }
            return used == 0 ? 0 : (double)hit / used;
        }

        static int LowerBound(double[] arr, double v)
        {
            int lo = 0, hi = arr.Length;
            while (lo < hi) { int m = (lo + hi) / 2; if (arr[m] < v) lo = m + 1; else hi = m; }
            return lo;
        }

        private static int NearestOnset(double[] onsets, double t)
        {            int lo = 0, hi = onsets.Length - 1;
            if (t <= onsets[0]) return Math.Abs(t - onsets[0]) < 0.25 ? 0 : -1;
            if (t >= onsets[hi]) return Math.Abs(t - onsets[hi]) < 0.25 ? hi : -1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (onsets[mid] < t) lo = mid; else hi = mid;
            }
            return (t - onsets[lo] <= onsets[hi] - t) ? lo : hi;
        }

        // ---------------- 冰音 attack 检测 ----------------
        /// <summary>
        /// 找冰音开头「先低再高」的上升起点（秒）。
        /// 实测样本：0ms 起振、5ms 开始明显上升、10ms 达峰 —— 返回的就是这个上升起点。
        /// 合成时把采样起点放在砖块时刻之前这么久，听感上「冰」正好落在砖上。
        /// </summary>
        public static double DetectAttack(float[] pcm, int sr)
        {
            if (pcm == null || pcm.Length < sr / 100) return 0.006;
            int win = Math.Max(1, (int)(sr * 0.002));       // 2ms 窗
            int n = Math.Min(pcm.Length / win, 60);        // 只看前 120ms
            if (n < 4) return 0.006;

            var rms = new double[n];
            double peak = 0;
            for (int i = 0; i < n; i++)
            {
                double s = 0;
                for (int k = 0; k < win; k++) { double v = pcm[i * win + k]; s += v * v; }
                rms[i] = Math.Sqrt(s / win);
                if (rms[i] > peak) peak = rms[i];
            }
            if (peak < 1e-6) return 0.006;
            for (int i = 0; i < n; i++) rms[i] /= peak;

            // 从第一个超过 15% 峰值的点往回找起点（下界必须夹到 0，之前会算出 -1）
            int start = 0;
            for (int i = 1; i < n; i++)
            {
                if (rms[i] > 0.15)
                {
                    while (start < i - 1 && rms[start + 1] > rms[start] * 1.05) start++;
                    break;
                }
            }
            if (start < 0) start = 0;
            double sec = start * 0.002;
            if (sec < 0.001) sec = 0.001;
            if (sec > 0.05) sec = 0.05;
            return sec;
        }

        // ---------------- 冰音包络（用于“少一点/多一点点”的音量塑形） ----------------
        /// <summary>算出冰音的归一化包络，用于按 pressCount 微调音量，避免多押时糊成一团。</summary>
        public static float[] Envelope(float[] pcm, int sr, int points)
        {
            var env = new float[points];
            if (pcm == null || pcm.Length == 0 || points <= 0) return env;
            int per = Math.Max(1, pcm.Length / points);
            for (int i = 0; i < points; i++)
            {
                int s = i * per, e = Math.Min(pcm.Length, s + per);
                double acc = 0; int c = 0;
                for (int k = s; k < e; k++) { acc += (double)pcm[k] * pcm[k]; c++; }
                env[i] = c > 0 ? (float)Math.Sqrt(acc / c) : 0f;
            }
            return env;
        }
    }
}
