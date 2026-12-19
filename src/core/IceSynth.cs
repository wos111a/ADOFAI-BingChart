using System;

namespace BingChart
{
    public static class IceSynth
    {
        // ==================== 音色效果（变声） ====================
        //
        // 参考开源变声器常见的 DSP 效果集（环形调制=机器人、变调=男女声、
        // 带通=电话、位深压缩=8-bit、延迟=回声/大厅、滤波=明亮/闷）。
        // 实现上分两类：
        //   · **变调类**（女声/男声/花栗鼠/怪兽）→ 只改一个额外的音高比例，
        //     在逐音符重采样时乘进去，所以能跟旋律音高叠在一起
        //   · **音色类**（机器人/电话/8-bit/回声/大厅/明亮/闷）→ 直接把冰音样本变形
        public static readonly string[] EffectNames = {
            "原声", "机器人", "女声", "男声", "花栗鼠", "怪兽",
            "电话", "8-bit", "回声", "大厅", "明亮", "闷（水下）"
        };

        /// <summary>
        /// ★音色效果 / 1:1 复刻 的**总开关**。
        ///
        /// 用户反馈「1:1 没用」，并要求「冰音退回前面 3 次的版本（不要变音，但变音设置保留）」。
        /// 所以现在：**音频通路上完全不套效果、也不用 1:1 取样**，
        /// 但配置项和设置界面都还在（改回 true 就能重新启用，不用改别的地方）。
        /// </summary>
        public const bool FxEnabled = false;
        // 纯冰轨始终按推子顶端的电平生成，游戏里只调一次增益，静音后也可以即时恢复。
        public const float LiveGain = 1.5f;
        public static float LiveVolume(float volume) { return Math.Max(0, Math.Min(1, volume / LiveGain)); }

        internal static double PitchRatio(double semitone)
        {
            return Math.Max(0.25, Math.Min(4.0, Math.Pow(2.0, semitone / 12.0)));
        }

        /// <summary>变调类效果的额外音高比例（1.0 = 不加）。</summary>
        public static double EffectPitchRatio(int fx)
        {
            switch (fx)
            {
                case 2: return Math.Pow(2.0, 5.0 / 12.0);      // 女声 +5 半音
                case 3: return Math.Pow(2.0, -6.0 / 12.0);     // 男声 -6
                case 4: return Math.Pow(2.0, 11.0 / 12.0);     // 花栗鼠 +11
                case 5: return Math.Pow(2.0, -11.0 / 12.0);    // 怪兽 -11
                default: return 1.0;
            }
        }

        /// <summary>一阶低通（两级串联）。</summary>
        static void LowPass(float[] x, int sr, double fc)
        {
            double a = 1.0 - Math.Exp(-2.0 * Math.PI * fc / sr);
            if (a <= 0 || a >= 1) a = 0.5;
            double z1 = 0, z2 = 0;
            for (int i = 0; i < x.Length; i++)
            {
                z1 += a * (x[i] - z1);
                z2 += a * (z1 - z2);
                x[i] = (float)z2;
            }
        }

        /// <summary>一阶高通。</summary>
        static void HighPass(float[] x, int sr, double fc)
        {
            double a = 1.0 - Math.Exp(-2.0 * Math.PI * fc / sr);
            if (a <= 0 || a >= 1) a = 0.5;
            double z = 0, prev = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double cur = x[i];
                z = a * (z + cur - prev);
                prev = cur;
                x[i] = (float)z;
            }
        }

        /// <summary>带通 = 高通 + 低通。</summary>
        static void BandPass(float[] x, int sr, double lo, double hi)
        {
            HighPass(x, sr, lo);
            LowPass(x, sr, hi);
        }

        /// <summary>加一个延迟副本（回声 / 大厅的基础）。</summary>
        static void AddEcho(float[] x, int sr, double delayMs, double gain)
        {
            int d = (int)(delayMs * sr / 1000.0);
            if (d <= 0 || d >= x.Length) return;
            for (int i = x.Length - 1; i >= d; i--) x[i] += x[i - d] * (float)gain;
        }

        /// <summary>把音色效果作用到冰音样本上（在按音高重采样之前调用）。</summary>
        public static float[] ApplyEffect(float[] src, int sr, int fx)
        {
            if (src == null || src.Length == 0 || fx <= 0 || fx >= EffectNames.Length) return src;
            int n = src.Length;
            var y = new float[n];
            Array.Copy(src, y, n);
            switch (fx)
            {
                case 1:   // 机器人：环形调制（乘一个低频正弦，产生金属味边带）
                    for (int i = 0; i < n; i++)
                        y[i] = (float)(src[i] * Math.Sin(2.0 * Math.PI * 45.0 * i / sr));
                    break;
                case 6:   // 电话：300~3000Hz 带通 + 轻失真
                    BandPass(y, sr, 400, 3000);
                    for (int i = 0; i < n; i++) y[i] = (float)(Math.Tanh(y[i] * 3.0) * 0.7);
                    break;
                case 7:   // 8-bit：位深压到 ~4bit + 采样保持降到 8kHz
                {
                    double step = 2.0 / 16.0;
                    int hold = Math.Max(1, sr / 8000);
                    float last = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (i % hold == 0)
                            last = (float)(Math.Round(src[i] / step) * step);
                        y[i] = last;
                    }
                    break;
                }
                case 8:   // 回声：一个 90ms 副本
                    AddEcho(y, sr, 90, 0.35);
                    break;
                case 9:   // 大厅：两个副本 + 轻微低通
                    AddEcho(y, sr, 60, 0.30);
                    AddEcho(y, sr, 130, 0.22);
                    LowPass(y, sr, 5000);
                    break;
                case 10:  // 明亮：削掉低频 + 提一点高频
                    HighPass(y, sr, 400);
                    for (int i = 0; i < n; i++) y[i] = (float)Math.Tanh(y[i] * 1.6);
                    break;
                case 11:  // 闷（水下）
                    LowPass(y, sr, 600);
                    break;
                default:
                    break;    // 变调类（2~5）不改波形，只改音高比例
            }
            // 统一峰值：不同效果的能量损耗差很多（带通、位深压缩会掉一大截），
            // 归一化到同一个峰值，换效果时音量才不会忽大忽小。
            double pk = 0;
            for (int i = 0; i < n; i++) pk = Math.Max(pk, Math.Abs(y[i]));
            if (pk > 1e-6)
            {
                float g = (float)(0.90 / pk);
                for (int i = 0; i < n; i++) y[i] *= g;
            }
            return y;
        }

        /// <summary>
        /// 混音。默认「叠加」：先把原曲整条铺底，再按每个音符的音高把冰音叠上去。
        /// KeepOriginal=false 时只铺冰音（替换模式）。
        /// </summary>
        public static float[] Render(IceChart chart, float[] ice, float[] original, IceOptions opt, out double peak)
        {
            var buf = RenderLayer(chart, ice, original, opt);
            MixOriginal(buf, original, opt);
            peak = Normalize(buf);
            return buf;
        }

        internal static void MixOriginal(float[] buf, float[] original, IceOptions opt)
        {
            if (opt == null || !opt.KeepOriginal || original == null) return;
            int count = Math.Min(buf.Length, original.Length);
            for (int i = 0; i < count; i++) buf[i] += original[i] * opt.OriginalVolume;
        }

        // 只渲染一次未限幅的冰音轨，供游戏和离线混音共用。
        internal static float[] RenderLayer(IceChart chart, float[] ice, float[] original, IceOptions opt, float? gain = null)
        {
            int sr = chart.SampleRate;
            int n = (int)(chart.DurationSec * sr) + sr;
            var buf = new float[n];
            if (ice == null || ice.Length == 0) return buf;
            float volume = gain ?? (opt != null ? opt.IceVolume : 0.6f);

            // ★音色效果（变声）：先把样本变形，后面按音高重采样的流程不变。
            //   ★★ 用户要求「冰音退回不变音的版本」→ 由 IceSynth.FxEnabled 统一关掉。
            int fx = (opt != null && FxEnabled) ? opt.IceEffect : 0;
            if (fx > 0) ice = ApplyEffect(ice, chart.IceSampleRate, fx);
            double fxRatio = EffectPitchRatio(fx);

            // 裁短后的样本长度（0 = 用整条）
            int sampleLen = (int)(opt != null ? opt.IceLengthMs : 120);
            int iceLen = (opt != null && opt.IceLengthMs <= 0) || sampleLen <= 0
                ? ice.Length
                : Math.Min(ice.Length, (int)(sampleLen / 1000.0 * chart.IceSampleRate));
            if (iceLen < 64) iceLen = Math.Min(ice.Length, 64);
            // 淡出，避免裁断处爆音
            int fade = Math.Min((int)(chart.IceSampleRate * 0.012), iceLen / 4);
            var iceTrim = new float[iceLen];
            for (int i = 0; i < iceLen; i++)
            {
                float g = 1f;
                if (fade > 0 && i >= iceLen - fade) g = (iceLen - i) / (float)fade;
                iceTrim[i] = ice[i] * g;
            }

            // 局部密度 -> 增益（用前后 0.35 秒内的音符数衡量）
            var bank = new FilteredSample(iceTrim);
            for (int ni = 0; ni < chart.Notes.Count; ni++)
            {
                IceNote note = chart.Notes[ni];
                bool grouped = opt!=null && opt.ClusterMode!=2 && note.GroupSize>1;
                bool follower = grouped && note.GroupIndex>0;
                if (follower && opt.ClusterMode==1) continue;
                int near = 0;
                for (int k = Math.Max(0, ni - 40); k < Math.Min(chart.Notes.Count, ni + 41); k++)
                    if (Math.Abs(chart.Notes[k].Time - note.Time) < 0.35 &&
                        (opt==null || opt.ClusterMode==2 || chart.Notes[k].GroupIndex==0)) near++;
                float densityGain = 1f;
                if (opt != null && opt.DensityCompensation > 0 && near > 2)
                {
                    // 密到每秒 4 个以上开始压；用幂曲线平滑过渡
                    double dens = near / 0.7;
                    densityGain = (float)Math.Pow(Math.Max(0.15, Math.Min(1.0, 3.0 / Math.Max(3.0, dens))),
                                                  opt.DensityCompensation);
                }
                double ratio = PitchRatio(note.Semitone) * fxRatio * chart.IceSampleRate / sr;

                int outLen = (int)(iceTrim.Length / ratio);
                if (outLen < 8) continue;
                int pos = (int)(note.Time * sr);
                if (pos < 0) pos = 0;
                if (pos >= n) continue;
                float amp = volume * densityGain / (float)Math.Sqrt(Math.Max(1, note.PressCount));

                if (grouped && !follower) amp *= 1.22f;
                if (note.PulseGain>0) amp *= note.PulseGain;
                if (follower)
                {
                    double gap = note.Time-chart.Notes[ni-1].Time;
                    // 极短间隔下相同波形叠加会产生梳状滤波。靠得越近，后音越轻。
                    amp *= (float)(.28 * Math.Min(1,Math.Max(0,gap)/.018) / Math.Sqrt(note.GroupIndex));
                }

                // ★1:1 复刻：不用冰音样本，直接把**原曲那一小段**当冰音（不变调）。
                //   取样位置要用「游戏时刻 + 测音高用的那个偏移」，才是原曲里的正确位置。
                //   ★音色效果在这里**同样要生效** —— 用户就是在这里踩的坑：
                //     开了 1:1 之后变声全部失效（因为 1:1 走的是原曲、根本不碰冰音样本）。
                if (opt != null && FxEnabled && opt.IceFromOriginal && original != null && original.Length > 0)
                {
                    int os0 = (int)((note.Time + opt.PitchTimeShiftSec) * sr);
                    int len = iceTrim.Length;
                    float[] seg = null;
                    if (fx > 0)
                    {
                        seg = new float[len];
                        for (int i = 0; i < len; i++)
                        {
                            int s = os0 + i;
                            if (s >= 0 && s < original.Length) seg[i] = original[s];
                        }
                        seg = ApplyEffect(seg, sr, fx);
                    }
                    for (int i = 0; i < len; i++)
                    {
                        int d = pos + i, s = os0 + i;
                        if (d >= n) break;
                        float g = (fade > 0 && i >= len - fade) ? (len - i) / (float)fade : 1f;
                        float v;
                        if (seg != null) v = seg[i];
                        else v = (s >= 0 && s < original.Length) ? original[s] : 0f;
                        buf[d] += v * g * amp;
                    }
                    continue;
                }

                // 每个输出采样前进 ratio 个源采样。升降调共用同一个步长和插值，
                // 与 outLen = 源长度 / ratio 互为逆运算。降八度时步长应为 0.5。
                int count = Math.Min(outLen, n - pos);
                // 跟奏时样本降调不再拖长。下一颗紧邻的冰音保留短暂重叠与独立起音。
                int fadeOut = 0;
                if (opt != null && opt.ConcertPitch && opt.IceLengthMs > 0)
                {
                    int maxLength = (int)(sr * opt.IceLengthMs * .001);
                    int nextIndex = ni + (grouped ? note.GroupSize-note.GroupIndex : 1);
                    if (nextIndex < chart.Notes.Count)
                    {
                        double next = chart.Notes[nextIndex].Time - note.Time;
                        double gate=note.PulseGain>0 && next>0
                            ? Math.Max(.024,next*Math.Min(.98,.82+.52*(note.PulseGain-1)))
                            : Math.Max(.046,next+.012);
                        maxLength = Math.Min(maxLength, (int)(sr*gate));
                    }
                    count = Math.Min(count,maxLength);
                    fadeOut = Math.Min((int)(sr*.016),count/3);
                }
                if (follower)
                {
                    count=Math.Min(count,(int)(sr*.026));
                    fadeOut=Math.Min(count/2,(int)(sr*.011));
                }
                var source = opt != null && opt.ConcertPitch ? bank.ForRate(ratio) : iceTrim;
                for (int i = 0; i < count; i++)
                {
                    double sourceIndex = i * ratio;
                    int left = (int)sourceIndex;
                    float a = source[left];
                    float b = left + 1 < source.Length ? source[left + 1] : 0f;
                    float envelope = i < count-fadeOut ? 1f : (float)(count-i)/fadeOut;
                    buf[pos + i] += (a + (b - a) * (float)(sourceIndex - left)) * amp * envelope;
                }
            }

            return buf;
        }

        // 升调时先去掉超过输出奈奎斯特频率的分音，防止高音带出不和谐的折叠频率。
        // 对称滤波保持起音位置。相近的步长共享滤波结果，缓存只在本次合成中存在。
        sealed class FilteredSample
        {
            readonly float[] raw;
            readonly System.Collections.Generic.Dictionary<int, float[]> cache =
                new System.Collections.Generic.Dictionary<int, float[]>();
            internal FilteredSample(float[] samples) { raw = samples; }

            internal float[] ForRate(double ratio)
            {
                if (ratio <= 1 || raw.Length > 220500) return raw;
                int key = (int)Math.Ceiling(ratio * 8);
                if (cache.TryGetValue(key, out var samples)) return samples;
                double fc = .405 * 8 / key;
                const int half = 20;
                double sum = 0;
                var kernel = new double[half + 1];
                for (int j = 0; j <= half; j++)
                {
                    double theta = Math.PI * j;
                    double window = .42 + .5 * Math.Cos(theta / half) + .08 * Math.Cos(2 * theta / half);
                    kernel[j] = j == 0 ? 2 * fc : window * Math.Sin(2 * fc * theta) / theta;
                    sum += kernel[j] * (j == 0 ? 1 : 2);
                }
                samples = new float[raw.Length];
                for (int i = 0; i < samples.Length; i++)
                {
                    double value = kernel[0] * raw[i];
                    for (int j = 1; j <= half; j++)
                    {
                        if (i >= j) value += kernel[j] * raw[i-j];
                        if (i + j < raw.Length) value += kernel[j] * raw[i+j];
                    }
                    samples[i] = (float)(value / sum);
                }
                cache.Add(key, samples);
                return samples;
            }
        }

        internal static double Normalize(float[] samples)
        {
            double peak = 0;
            foreach (float sample in samples) peak = Math.Max(peak, Math.Abs(sample));
            if (peak <= 0.99) return peak;
            float gain = (float)(0.99 / peak);
            for (int i = 0; i < samples.Length; i++) samples[i] *= gain;
            return 0.99;
        }
    }
}
