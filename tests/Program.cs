// 冰谱转换核心 —— 离线测试台
// 直接跑真实关卡，逐项断言：解析 / 时间轴 / 标定 / 合成真的有声音 / OGG 可解码
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BingChart;

partial class Program
{
    static string GameDir = Environment.GetEnvironmentVariable("BINGCHART_GAME") ?? @"D:\SteamLibrary\steamapps\common\A Dance of Fire and Ice";
    static string IceWav = "";
    static int pass = 0, fail = 0;
    static List<string> failures = new List<string>();

    static void Chk(bool cond, string label, string extra = "")
    {
        if (cond) { pass++; Console.WriteLine($"    ✓ {label} {extra}"); }
        else { fail++; failures.Add(label + " " + extra); Console.WriteLine($"    ✗ {label} {extra}"); }
    }

    /// <summary>归一化互相关系数（只取前 60 秒，够用且快）。</summary>
    static double Corr(float[] a, float[] b)
    {
        if (a == null || b == null) return 0;
        int n = Math.Min(Math.Min(a.Length, b.Length), 44100 * 60);
        if (n < 1000) return 0;
        double ma = 0, mb = 0;
        for (int i = 0; i < n; i++) { ma += a[i]; mb += b[i]; }
        ma /= n; mb /= n;
        double num = 0, da = 0, db = 0;
        for (int i = 0; i < n; i++)
        {
            double x = a[i] - ma, y = b[i] - mb;
            num += x * y; da += x * x; db += y * y;
        }
        if (da <= 1e-12 || db <= 1e-12) return 0;
        return num / Math.Sqrt(da * db);
    }

    static double Rms(float[] a, int from, int to)
    {
        if (a == null) return 0;
        from = Math.Max(0, from); to = Math.Min(a.Length, to);
        if (to <= from) return 0;
        double s = 0;
        for (int i = from; i < to; i++) s += (double)a[i] * a[i];
        return Math.Sqrt(s / (to - from));
    }

    /// <summary>Hz → 音名（A4=440，最接近的半音）。</summary>
    static string NoteName(double hz)
    {
        if (hz <= 0) return "?";
        int semi = (int)Math.Round(69 + 12.0 * Math.Log(hz / 440.0, 2.0));
        string[] names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        int oct = semi / 12 - 1;
        return names[((semi % 12) + 12) % 12] + oct;
    }

    /// <summary>
    /// 合成一首"音高完全已知"的歌（供音高真值基准 / 策略对比用）。
    /// dirty=true 时加鼓（每半块砖一个噪声脉冲）；bassW>0 时再加贝斯。
    /// 可选真实失败模式（全部真值仍已知）：
    ///   partner>1 或 <1：加一个和弦伙伴音（频率 = f0×partner），
    ///     用来制造**子谐波幽灵**（三度/四度/五度关系的共同周期）；
    ///   h1Scale<1：旋律基频按比例减弱（弱基频旋律，H1 −12dB 用 0.25）；
    ///   bassRatio≠0.5：贝斯不在低八度而在别处（0.25 = 低两个八度）。
    /// 随机种子固定，保证可复现。
    /// </summary>
    static float[] SynthSong(double[] f0s, double gap, bool dirty, int sr, out double[] times,
                             double bassW = 0.8, double partner = 0.0, double partnerW = 0.7,
                             double h1Scale = 1.0, double bassRatio = 0.5)
    {
        var rnd = new Random(dirty ? 1234 : 0);
        double t0 = 0.30;
        int total = (int)((t0 + f0s.Length * gap + 0.6) * sr);
        var buf = new float[total];
        for (int k = 0; k < f0s.Length; k++)
        {
            int i0 = (int)((t0 + k * gap) * sr);
            int noteLen = (int)(0.045 * sr);              // 旋律音 45ms
            for (int i = 0; i < noteLen && i0 + i < total; i++)
            {
                double tt = (double)i / sr;
                double env = Math.Exp(-tt / 0.015) * Math.Min(1.0, tt / 0.004);
                double s = h1Scale * Math.Sin(2 * Math.PI * f0s[k] * tt)
                         + 0.6 * Math.Sin(2 * Math.PI * f0s[k] * 2 * tt)
                         + 0.4 * Math.Sin(2 * Math.PI * f0s[k] * 3 * tt);
                if (partner > 0.001 || partner < -0.001)   // 和弦伙伴音（制造子谐波幽灵）
                    s += partnerW * Math.Sin(2 * Math.PI * f0s[k] * partner * tt);
                buf[i0 + i] += (float)(s / (h1Scale + 1.2) * env);
            }
            if (dirty && bassW > 0.001)                    // 贝斯：低八度（或别的位置）、更长
            {
                int bl = (int)(0.090 * sr);
                for (int i = 0; i < bl && i0 + i < total; i++)
                {
                    double tt = (double)i / sr;
                    double env = Math.Exp(-tt / 0.020) * Math.Min(1.0, tt / 0.004);
                    double s = Math.Sin(2 * Math.PI * f0s[k] * bassRatio * tt)
                             + 0.5 * Math.Sin(2 * Math.PI * f0s[k] * bassRatio * 2 * tt);
                    buf[i0 + i] += (float)(s / 1.8 * env * bassW);
                }
            }
        }
        if (dirty)                                        // 鼓：每半块砖一个噪声脉冲
            for (int i = 0; i < f0s.Length * 2; i++)
            {
                int i0 = (int)((t0 + i * gap / 2.0) * sr);
                int nl = (int)(0.030 * sr);
                if (i0 + nl >= total) break;
                for (int i2 = 0; i2 < nl; i2++)
                {
                    double e = Math.Exp(-i2 / (0.006 * sr));
                    buf[i0 + i2] += (float)(0.5 * e * (rnd.NextDouble() * 2 - 1));
                }
            }
        times = new double[f0s.Length];
        for (int k = 0; k < f0s.Length; k++) times[k] = t0 + k * gap;
        return buf;
    }

    /// <summary>合成矩阵的三档音域（低/中/高）。</summary>
    static double[][] SynthRanges()
    {
        return new[]
        {
            new[]{ 55.0, 82.5, 110.0, 73.3, 55.0, 98.0, 82.5, 65.4, 110.0, 73.3 },
            new[]{ 110.0, 220.0, 165.0, 330.0, 110.0, 440.0, 220.0, 165.0, 330.0, 110.0 },
            new[]{ 330.0, 660.0, 440.0, 880.0, 330.0, 554.0, 440.0, 660.0, 880.0, 330.0 },
        };
    }

    // v2mat 模式入口：只跑 v2 音准修复矩阵（合成真值，不依赖冰.wav / 谱面 / ffmpeg）。
    // 矩阵本体与主流程共用：主流程在区域5.86 里调同一个 RunV2Matrix。
    static void RunV2Matrix(int sr)
    {
        CheckPitchCases(sr);
        Console.WriteLine("\n【区域5.9】v2 音准修复矩阵（真值已知，旧路径同场对照）");
                var ranges2 = new[]{
                    new { Name = "低 55~110Hz",  F = new[]{ 55.0, 82.5, 110.0, 73.3, 55.0, 98.0, 82.5, 65.4, 110.0, 73.3 } },
                    new { Name = "中 110~220Hz", F = new[]{ 110.0, 220.0, 165.0, 330.0, 110.0, 440.0, 220.0, 165.0, 330.0, 110.0 } },
                    new { Name = "高 330~880Hz", F = new[]{ 330.0, 660.0, 440.0, 880.0, 330.0, 554.0, 440.0, 660.0, 880.0, 330.0 } },
                };
                var gaps2 = new[]{ 0.250, 0.125, 0.060, 0.040 };

                // 逐砖测一组信号，返回 [错音数, 总音数, 中位误差音分]
                // est="new" → MelodyTrack；est="old" → 旧路径 Dsp.PitchAt
                // 探针窗长按音符间距自适应（同 IceChart）：下一砖 +10ms，上限=帧长 93ms
                int[] Measure(float[] buf, double[] f0s2, double[] times2, string est)
                {
                    int bad = 0;
                    var errs = new List<double>();
                    var track = est == "new" ? MelodyTrack.Track(buf, sr, times2, 4096, 55, 1400) : null;
                    for (int k = 0; k < f0s2.Length; k++)
                    {
                        double got = track != null ? track[k]
                            : Dsp.PitchAt(buf, sr, times2[k], 4096, 55, 1400);
                        if (got <= 0) { errs.Add(1200); bad++; continue; }
                        double e = Math.Abs(12.0 * Math.Log(got / f0s2[k], 2.0)) * 100.0;
                        errs.Add(e);
                        if (e > 100.0) bad++;                 // >1 半音算错
                    }
                    errs.Sort();
                    return new[] { bad, f0s2.Length, errs.Count > 0 ? (int)errs[errs.Count / 2] : 1200 };
                }

                // ---- 用例 A：标准 24 组矩阵，MelodyTrack 必须全绿 ----
                int aCleanBad = 0, aDirtyBadNew = 0, aDirtyBadOld = 0, aDirtyTot = 0;
                double aWorstCleanNew = 0, aWorstDirtyNew = 0, aWorstDirtyOld = 0;
                var aDirtyDetail = new List<string>();
                foreach (var rg in ranges2)
                    foreach (double gap in gaps2)
                        foreach (bool dirty in new[] { false, true })
                        {
                            double[] times;
                            var buf = SynthSong(rg.F, gap, dirty, sr, out times);
                            var r = Measure(buf, rg.F, times, "new");
                            if (!dirty)
                            {
                                if (r[0] > 0 || r[2] > 50) aCleanBad++;
                                if (r[2] > aWorstCleanNew) aWorstCleanNew = r[2];
                            }
                            else
                            {
                                aDirtyBadNew += r[0]; aDirtyTot += r[1];
                                if (r[2] > aWorstDirtyNew) aWorstDirtyNew = r[2];
                                var ro = Measure(buf, rg.F, times, "old");
                                aDirtyBadOld += ro[0];
                                if (ro[2] > aWorstDirtyOld) aWorstDirtyOld = ro[2];
                                if (r[0] > 0)
                                    aDirtyDetail.Add(rg.Name + "/" + (int)(gap * 1000) + "ms 错" + r[0]);
                            }
                        }
                Chk(aCleanBad == 0, "v2·干净旋律 12 组全对（MelodyTrack 不许破坏估计器本体）",
                    aCleanBad == 0 ? "全过；最差中位 " + aWorstCleanNew.ToString("F0") + " 音分"
                                  : aCleanBad + " 组不合格");
                Chk(100.0 * aDirtyBadNew / Math.Max(1, aDirtyTot) <= 10.0,
                    "v2·鼓+贝斯 12 组错音 ≤10%（旧路径同场对照，见 12 号文档：100% 锁低八度）",
                    string.Format("新路径 {0}/{1} 错（最差中位 {2:F0} 音分）；旧路径 {3}/{1} 错（最差中位 {4:F0} 音分）{5}",
                        aDirtyBadNew, aDirtyTot, aWorstDirtyNew, aDirtyBadOld, aWorstDirtyOld,
                        aDirtyDetail.Count > 0 ? "；不合格：" + string.Join("；", aDirtyDetail.ToArray()) : ""));

                // ---- 用例 B：和弦子谐波幽灵（三度/四度/五度，伙伴音在旋律上/下方）----
                // 真值 = 旋律 f；幽灵 = 两者频率的最大公约周期。旧路径会锁幽灵（低 12~24 半音）。
                var chords = new[] {
                    new { Name = "三度上(5:4→幽灵f/4)", R = 1.25 },
                    new { Name = "四度上(4:3→幽灵f/3)", R = 4.0 / 3.0 },
                    new { Name = "五度上(3:2→幽灵f/2)", R = 1.5 },
                    new { Name = "五度下(2:3→幽灵f/3)", R = 2.0 / 3.0 },
                    new { Name = "三度下(4:5→幽灵f/5)", R = 0.8 },
                };
                int bBadNew = 0, bBadOld = 0, bTot = 0;
                var bDetail = new List<string>();
                foreach (var ch in chords)
                    foreach (var rg in ranges2)
                    {
                        double[] times;
                        // 鼓开、贝斯关（bassW=0），只留和弦伙伴音 —— 隔离变量
                        var buf = SynthSong(rg.F, 0.125, true, sr, out times, 0.0, ch.R, 0.7);
                        var rn = Measure(buf, rg.F, times, "new");
                        var ro = Measure(buf, rg.F, times, "old");
                        bBadNew += rn[0]; bBadOld += ro[0]; bTot += rn[1];
                        if (rn[0] > 0) bDetail.Add(ch.Name + " " + rg.Name + " 错" + rn[0] + "/" + rn[1]);
                    }
                Chk(100.0 * bBadNew / Math.Max(1, bTot) <= 10.0,
                    "v2·和弦子谐波幽灵 15 组错音 ≤10%（旧路径同场对照）",
                    string.Format("新路径 {0}/{1} 错；旧路径 {2}/{1} 错{3}",
                        bBadNew, bTot, bBadOld,
                        bDetail.Count > 0 ? "；不合格：" + string.Join("；", bDetail.ToArray()) : ""));

                // ---- 用例 D：贝斯比旋律低两个八度（f/4）—— 必须仍测到旋律 ----
                int dBadNew = 0, dBadOld = 0, dTot = 0;
                foreach (var rg in ranges2)
                {
                    double[] times;
                    var buf = SynthSong(rg.F, 0.125, true, sr, out times, 0.8, 0.0, 0.7, 1.0, 0.25);
                    var rn = Measure(buf, rg.F, times, "new");
                    var ro = Measure(buf, rg.F, times, "old");
                    dBadNew += rn[0]; dBadOld += ro[0]; dTot += rn[1];
                }
                Chk(100.0 * dBadNew / Math.Max(1, dTot) <= 10.0,
                    "v2·贝斯低两个八度 3 组错音 ≤10%",
                    string.Format("新路径 {0}/{1} 错；旧路径 {2}/{1} 错", dBadNew, dTot, dBadOld));

                // ---- 用例 E：贝斯权重扫描 —— 找临界点；0.8 及以下必须全对 ----
                int eBad = 0;
                Console.WriteLine("  [诊断] 贝斯权重扫描（中音区/125ms/鼓开，真值=旋律）：");
                foreach (double bw2 in new[] { 0.4, 0.6, 0.8, 1.0, 1.2, 1.6 })
                {
                    double[] times;
                    var buf = SynthSong(ranges2[1].F, 0.125, true, sr, out times, bw2);
                    var rn = Measure(buf, ranges2[1].F, times, "new");
                    var ro = Measure(buf, ranges2[1].F, times, "old");
                    if (bw2 <= 0.801) eBad += rn[0];
                    Console.WriteLine(string.Format("    贝斯 {0,4:F1}×：新路径错 {1,2}/{2}（中位 {3,4} 音分）  旧路径错 {4,2}/{2}（中位 {5,4} 音分）",
                        bw2, rn[0], rn[1], rn[2], ro[0], ro[2]));
                }
                Chk(eBad == 0, "v2·贝斯权重 ≤0.8 时全对（扫描 0.4/0.6/0.8 三档）",
                    eBad == 0 ? "三档全过" : eBad + " 个音符出错");

                // ---- 用例 C：弱基频旋律（H1 −12dB，H2 最强）—— 诊断项，只记录不判错 ----
                // 感知上最强的分音就是音高，选到 H2（高八度）属可接受；
                // 真要逐帧修需要时序/先验信息，属于另一个问题（13 号文档已记录）。
                {
                    double[] times;
                    var buf = SynthSong(ranges2[1].F, 0.125, true, sr, out times, 0.0, 0.0, 0.7, 0.25);
                    var rn = Measure(buf, ranges2[1].F, times, "new");
                    var ro = Measure(buf, ranges2[1].F, times, "old");
                    Console.WriteLine(string.Format(
                        "  [诊断] 弱基频旋律(H1−12dB)中音区+鼓：新路径错 {0}/{1}（选到 H2 即高八度属可接受），旧路径错 {2}/{1}",
                        rn[0], rn[1], ro[0]));
                }
    }

    static int Main(string[] argv)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var modDir = argv.Length > 0 ? argv[0] : Directory.GetCurrentDirectory();
        IceWav = Path.Combine(modDir, "audio", "冰.wav");
        // 与游戏内共用定位逻辑，避免测试台能转而游戏里找不到解码器。
        string ffmpeg = Ffmpeg.FindExe(GameDir);
        string outRoot = Path.Combine(Path.GetTempPath(), "BingChartTest");

        Console.WriteLine("=== 冰谱转换核心 · 离线测试台 ===");
        Console.WriteLine($"冰音: {IceWav}  存在={File.Exists(IceWav)}");
        Console.WriteLine($"ffmpeg: {ffmpeg}  存在={File.Exists(ffmpeg)}");
        // ---------- 诊断模式：strat（合成真值矩阵上对比挑候选策略） ----------
        // ★「音准版本」的选型实验：同一批候选，不同挑法，在**真值已知**的矩阵上比。
        //   同时扫贝斯强度 —— 因为要确认合成基准的贝斯强度符不符合真实音乐。
        if (argv.Length > 1 && argv[1] == "strat")
        {
            int srate = 44100;
            var gaps = new[] { 0.250, 0.125, 0.060, 0.040 };
            var rgs = SynthRanges();
            var cands = new Dsp.PitchCand[16];

            Console.WriteLine("\n=== 挑候选策略 × 贝斯强度（合成真值矩阵，每组先验按组单独算）===");
            Console.WriteLine("贝斯强度 | 策略      | 干净12组 错音 | 脏12组 错音 | 锁低八度 | 窜高>2八度");
            foreach (double bw in new[] { 0.0, 0.4, 0.8 })
            {
                foreach (string sname in new[] { "S0 首个<0.15", "S1 全局最小", "S4 两遍先验" })
                {
                    int cleanBad = 0, dirtyBad = 0, octLock = 0, highJump = 0;
                    foreach (var rg in rgs)
                        foreach (double gap in gaps)
                            foreach (bool dirty in new[] { false, true })
                            {
                                double[] times;
                                var buf = SynthSong(rg, gap, dirty && bw > 0, srate, out times);
                                // 贝斯强度缩放：dirty 时把贝斯那部分按 bw/0.8 缩放（重新合成更干净）
                                if (dirty && Math.Abs(bw - 0.8) > 1e-9)
                                {
                                    // 用 bw 重新合成（SynthSong 内部写死 0.8，这里直接按比例近似）
                                    buf = SynthSong(rg, gap, false, srate, out times);
                                    var rnd2 = new Random(1234);
                                    for (int k = 0; k < rg.Length; k++)
                                    {
                                        int i0 = (int)(times[k] * srate);
                                        int bl = (int)(0.090 * srate);
                                        for (int i = 0; i < bl && i0 + i < buf.Length; i++)
                                        {
                                            double tt = (double)i / srate;
                                            double env = Math.Exp(-tt / 0.020) * Math.Min(1.0, tt / 0.004);
                                            double sg = Math.Sin(2 * Math.PI * rg[k] / 2 * tt)
                                                      + 0.5 * Math.Sin(2 * Math.PI * rg[k] * tt);
                                            buf[i0 + i] += (float)(sg / 1.8 * env * bw);
                                        }
                                    }
                                    for (int i = 0; i < rg.Length * 2; i++)
                                    {
                                        int i0 = (int)((times[0] + i * gap / 2.0) * srate);
                                        int nl = (int)(0.030 * srate);
                                        if (i0 + nl >= buf.Length) break;
                                        for (int i2 = 0; i2 < nl; i2++)
                                        {
                                            double e = Math.Exp(-i2 / (0.006 * srate));
                                            buf[i0 + i2] += (float)(0.5 * e * (rnd2.NextDouble() * 2 - 1));
                                        }
                                    }
                                }

                                // S4 先验：本组内先跑一遍 S1 取中位
                                double prior = 0;
                                if (sname.StartsWith("S4"))
                                {
                                    var all = new List<double>();
                                    for (int k = 0; k < rg.Length; k++)
                                    {
                                        int nc = Dsp.Candidates(buf, srate, times[k], 4096, 55, 1400, 16, cands);
                                        if (nc > 0) all.Add(cands[0].Hz);
                                    }
                                    all.Sort();
                                    prior = all.Count > 0 ? all[all.Count / 2] : 0;
                                }
                                double loP = prior / 1.498307, hiP = prior * 1.498307;   // ±7 半音

                                foreach (double fWant in rg)
                                {
                                    int k = Array.IndexOf(rg, fWant);
                                    int nc = Dsp.Candidates(buf, srate, times[k], 4096, 55, 1400, 16, cands);
                                    double got = 0;
                                    if (nc > 0)
                                    {
                                        if (sname.StartsWith("S0")) got = Dsp.PitchAt(buf, srate, times[k], 4096, 55, 1400);
                                        else if (sname.StartsWith("S1")) got = cands[0].Hz;
                                        else
                                        {
                                            double best = 0, bc = double.MaxValue;
                                            for (int i = 0; i < nc; i++)
                                                if (cands[i].Hz >= loP && cands[i].Hz <= hiP && cands[i].Conf < bc)
                                                { bc = cands[i].Conf; best = cands[i].Hz; }
                                            got = best > 0 ? best : cands[0].Hz;
                                        }
                                    }
                                    if (got <= 0) { if (dirty) dirtyBad++; else cleanBad++; continue; }
                                    double semi = 12.0 * Math.Log(got / fWant, 2.0);
                                    double e = Math.Abs(semi) * 100.0;
                                    if (e > 100.0) { if (dirty) dirtyBad++; else cleanBad++; }
                                    if (dirty && Math.Abs(Math.Abs(semi) - 12.0) < 1.5) octLock++;
                                    if (dirty && Math.Abs(semi) > 24.0) highJump++;
                                }
                            }
                    Console.WriteLine($"  {bw,4:F1}   | {sname,-10}| {cleanBad,5}/120 | {dirtyBad,5}/120 | {octLock,5} | {highJump,4}");
                }
            }
            Console.WriteLine("\n锁低八度=测到真值1/2；窜高=误差>2八度。先验按「组」算（一首歌一个旋律范围）");
            return 0;
        }

        // ================= v2dbg：v2 矩阵逐音符转储（调试用） =================
        // 对指定用例逐音符打印：真值 / 新路径 / 旧路径 / 候选(Hz@d') / 每个候选的 H1~H4 与 comb。
        // 用法：v2dbg [clean|dirty|chord|bass2] [rangeIdx 0-2] [gapIdx 0-3]
        if (argv.Length > 1 && argv[1] == "v2dbg")
        {
            int srate = 44100;
            var dbgRanges = new[]{
                new { Name = "低 55~110Hz",  F = new[]{ 55.0, 82.5, 110.0, 73.3, 55.0, 98.0, 82.5, 65.4, 110.0, 73.3 } },
                new { Name = "中 110~220Hz", F = new[]{ 110.0, 220.0, 165.0, 330.0, 110.0, 440.0, 220.0, 165.0, 330.0, 110.0 } },
                new { Name = "高 330~880Hz", F = new[]{ 330.0, 660.0, 440.0, 880.0, 330.0, 554.0, 440.0, 660.0, 880.0, 330.0 } },
            };
            var dbgGaps = new[] { 0.250, 0.125, 0.060, 0.040 };
            string mode = argv.Length > 2 ? argv[2] : "clean";
            int ri = argv.Length > 3 ? int.Parse(argv[3]) : 1;
            int gi = argv.Length > 4 ? int.Parse(argv[4]) : 1;
            var rg = dbgRanges[ri];
            double gap = dbgGaps[gi];

            double[] times;
            float[] buf;
            string caseName = mode;
            if (mode == "clean") buf = SynthSong(rg.F, gap, false, srate, out times);
            else if (mode == "dirty") buf = SynthSong(rg.F, gap, true, srate, out times, 0.8);
            else if (mode == "chord") buf = SynthSong(rg.F, gap, true, srate, out times, 0.0, 1.5, 0.7);
            else buf = SynthSong(rg.F, gap, true, srate, out times, 0.8, 0.0, 0.7, 1.0, 0.25);

            Console.WriteLine($"\n=== v2dbg {caseName} | {rg.Name} | gap {gap * 1000:F0}ms ===");
            Console.WriteLine("砖  真值Hz   新路径Hz  (半音)   旧路径Hz  (半音) | 候选 Hz / 得分 / H1~H4 相对功率");
            // 探针窗长自适应（同 IceChart / Measure）：下一砖 +10ms，上限=帧长 93ms
            var trace = new List<MelodyTrack.Candidate>[times.Length];
            var track = MelodyTrack.Track(buf, srate, times, 4096, 55, 1400, trace);
            for (int k = 0; k < rg.F.Length; k++)
            {
                double t = times[k];
                double gotNew = track[k];
                double gotOld = Dsp.PitchAt(buf, srate, t, 4096, 55, 1400);
                string sb = DescribeCandidates(trace[k]);
                string sn = gotNew > 0 ? (12.0 * Math.Log(gotNew / rg.F[k], 2.0)).ToString("F1") : "-";
                string so = gotOld > 0 ? (12.0 * Math.Log(gotOld / rg.F[k], 2.0)).ToString("F1") : "-";
                Console.WriteLine($"{k,2}  {rg.F[k],7:F1}  {gotNew,8:F1} {sn,6}  {gotOld,8:F1} {so,6} | {sb}");
            }
            return 0;
        }

        // ================= realstrat：真实关卡上 S0/S1 的全曲分布 =================
        // 判据（实验前定死，防止事后找解释）：
        //   分布在中位数附近成簇、只有零星 ±12  → 先验窗口可行（走 S4 两遍路线）
        //   一半以上落在 -12（=1/2 频率）      → 先验会被贝斯带偏，此路不通，
        //                                             必须回到候选判别层面（谐波结构/能量比）
        // 注意：S1 = cands[0] = 全局 d′ 最小；S0 = YIN 原逻辑（首个 <0.15 的局部最小）。
        if (argv.Length > 1 && argv[1] == "realstrat")
        {
            var charts3 = new List<(string name, string path, string dir)>();
            string backup3 = Path.Combine(GameDir, "Mods", "LevelLibrary", "backup");
            foreach (var d in Directory.GetDirectories(backup3))
                foreach (var f in Directory.GetFiles(d))
                    if (f.EndsWith(".adofai", StringComparison.OrdinalIgnoreCase))
                        charts3.Add((Path.GetFileName(f), f, d));
            var withAudio3 = new List<(string name, string path, string dir, string ogg)>();
            foreach (var c in charts3)
            {
                string o = Directory.GetFiles(c.dir, "*.ogg").FirstOrDefault();
                if (o != null) withAudio3.Add((c.name, c.path, c.dir, o));
            }
            Console.WriteLine($"\n=== realstrat：真实关卡 S0 vs S1 全曲分布（{withAudio3.Count} 关）===");
            var cands = new Dsp.PitchCand[16];
            foreach (var c in withAudio3)
            {
                var pc = ChartReader.Load(c.path);
                if (pc == null || pc.Notes.Count < 30) continue;
                var wv = Ffmpeg.ToWav(ffmpeg, c.ogg, Path.Combine(Path.GetTempPath(), "rs.wav"));
                if (!wv.Ok) { Console.WriteLine($"[skip] {c.name}: {wv.Error}"); continue; }
                int rate = Wav.ReadPcm(File.ReadAllBytes(Path.Combine(Path.GetTempPath(), "rs.wav")),
                                       out float[] pcm, out int ch, out int frames);
                if (rate <= 0 || pcm == null) { Console.WriteLine($"[skip] {c.name}: 解码失败"); continue; }
                var onsets = Dsp.Onsets(pcm, rate, 512, 1024, 0.040, 1.0);
                var ntArr = new double[pc.Notes.Count];
                for (int i = 0; i < ntArr.Length; i++) ntArr[i] = pc.Notes[i].Time;
                double calib = Dsp.CalibrateOffset(ntArr, onsets, 0.25);

                var f0s = new List<double>();      // S0：YIN 原逻辑
                var f1s = new List<double>();      // S1：全局 d′ 最小
                var f2s = new List<double>();
                var track = MelodyTrack.Track(pcm, rate, ntArr.Select(t => t + calib).ToArray(), 4096, 55, 1400);
                int step = Math.Max(1, pc.Notes.Count / 150);   // 抽样 ~150 块
                for (int i = 0; i < pc.Notes.Count; i += step)
                {
                    double t = pc.Notes[i].Time + calib;
                    if (t < 0 || t >= frames / (double)rate) continue;
                    double s0 = Dsp.PitchAt(pcm, rate, t, 4096, 55, 1400);
                    int nc = Dsp.Candidates(pcm, rate, t, 4096, 55, 1400, 16, cands);
                    double v2 = track[i];
                    if (s0 > 0) f0s.Add(s0);
                    if (nc > 0) f1s.Add(cands[0].Hz);
                    if (v2 > 0) f2s.Add(v2);
                }
                if (f0s.Count < 10 || f1s.Count < 10 || f2s.Count < 10) { Console.WriteLine($"[skip] {c.name}: 有效点太少"); continue; }

                Action<List<double>, string> stat = (fs, tag) =>
                {
                    var sorted = new List<double>(fs); sorted.Sort();
                    double med = sorted[sorted.Count / 2];
                    var hist = new int[73];    // -36..+36 半音
                    foreach (double f in fs)
                    {
                        int semi = (int)Math.Round(12.0 * Math.Log(f / med, 2.0));
                        if (semi >= -36 && semi <= 36) hist[semi + 36]++;
                    }
                    int near = 0, m12 = 0, p12 = 0, far = 0;
                    for (int s = -36; s <= 36; s++)
                    {
                        int n = hist[s + 36];
                        if (n == 0) continue;
                        if (Math.Abs(s) <= 1) near += n;
                        else if (s == -12) m12 += n;
                        else if (s == 12) p12 += n;
                        else far += n;
                    }
                    var top = new List<(int s, int n)>();
                    for (int s = -36; s <= 36; s++) if (hist[s + 36] > 0) top.Add((s, hist[s + 36]));
                    top.Sort((a, b) => b.n.CompareTo(a.n));
                    var tops = string.Join(" ", top.Take(5).Select(x => $"{x.s:+#;-#;0}×{x.n}"));
                    Console.WriteLine($"  {tag} 中位 {med,7:F1}Hz  ±1内:{near,3}/{fs.Count}  -12:{m12,3}  +12:{p12,3}  散:{far,3}  top5[{tops}]");
                };
                Console.WriteLine($"\n## {c.name}  砖 {pc.Notes.Count}  抽样 {f0s.Count}  标定 {calib * 1000:F0}ms  [{Path.GetFileName(c.dir)}]");
                stat(f0s, "S0");
                stat(f1s, "S1");
                stat(f2s, "V2");
                { // V2 原始 Hz 分布：把「检测层」和「映射层」分开看（13 号文档：不要拿
                  // 夹后的半音分布判断检测对错，refHz/压缩/限幅会把它洗掉）。
                    var sv = new List<double>(f2s); sv.Sort();
                    Func<double, double> q = f => sv[Math.Min(sv.Count - 1, (int)(sv.Count * f))];
                    Console.WriteLine($"    V2 原始Hz: P5 {q(0.05),5:F0} P25 {q(0.25),5:F0} 中位 {q(0.5),5:F0} P75 {q(0.75),5:F0} P95 {q(0.95),5:F0} max {sv[sv.Count - 1],5:F0}");
                    // 簇心（Hz）：相对中位 ≥+19 半音（≈2.5 倍频，一次像样的锁高）的成簇值
                    var hi = sv.FindAll(f => 12.0 * Math.Log(f / q(0.5), 2.0) >= 19.0);
                    if (hi.Count >= 3)
                    {
                        var cs = new List<double>();
                        foreach (double f in hi)
                        {
                            bool merged = false;
                            for (int k = 0; k < cs.Count; k++)
                                if (Math.Abs(12.0 * Math.Log(f / cs[k], 2.0)) < 1.0)
                                { cs[k] = 0.5 * (cs[k] + f); merged = true; break; }
                            if (!merged) cs.Add(f);
                        }
                        cs.Sort((a, b) => b.CompareTo(a));
                        Console.WriteLine($"    V2 锁高簇(≥+19半音, {hi.Count}个): " +
                            string.Join("  ", cs.Select(x => $"{x:F0}Hz")));
                    }
                }
            }
            Console.WriteLine("\n判据：成簇=先验可行；一半以上在 -12=先验会被贝斯带偏，需改走候选判别");
            return 0;
        }

        // ================= v2seq：逐砖 V2 序列 —— 看双峰是「分段」还是「逐砖跳变」 =================
        // 目的：realstrat 发现 V2 原始 Hz 分布在多数歌上是双峰（P25 在贝斯区、P95 在
        // 500~1000Hz）。必须分清这是「不同段落锁不同线」（可接受/甚至是乐曲结构）
        // 还是「相邻砖在低/高之间反复跳」（用户听到的『音很诡异』的直接来源）。
        // 判据（先定死）：把每砖的 V2 频率按全曲中位分成 L(≤中位/1.5) / M / H(≥中位×2)，
        // 数 L↔H 直接跳变与最长连续段。
        if (argv.Length > 1 && argv[1] == "v2seq")
        {
            var charts5 = new List<(string name, string path, string dir)>();
            string backup5 = Path.Combine(GameDir, "Mods", "LevelLibrary", "backup");
            foreach (var d in Directory.GetDirectories(backup5))
                foreach (var f in Directory.GetFiles(d))
                    if (f.EndsWith(".adofai", StringComparison.OrdinalIgnoreCase))
                        charts5.Add((Path.GetFileName(f), f, d));
            string want3 = argv.Length > 2 ? argv[2] : "";
            int dFrom = argv.Length > 3 ? int.Parse(argv[3]) : -1;
            int dTo = argv.Length > 4 ? int.Parse(argv[4]) : -1;
            Console.WriteLine($"\n=== v2seq：逐砖 V2 序列（{want3}）===");
            foreach (var c in charts5)
            {
                if (want3.Length > 0 && !c.dir.Contains(want3)) continue;
                var pc = ChartReader.Load(c.path);
                if (pc == null || pc.Notes.Count < 30) continue;
                string o = LevelFiles.Song(c.path, pc.SongFilename);
                if (o == null) continue;
                var wv = Ffmpeg.ToWav(ffmpeg, o, Path.Combine(Path.GetTempPath(), "sq.wav"));
                if (!wv.Ok) continue;
                int rate = Wav.ReadPcm(File.ReadAllBytes(Path.Combine(Path.GetTempPath(), "sq.wav")),
                                       out float[] pcm, out int ch, out int frames);
                if (rate <= 0 || pcm == null) continue;
                var onsets = Dsp.Onsets(pcm, rate, 512, 1024, 0.040, 1.0);
                var ntArr = new double[pc.Notes.Count];
                for (int i = 0; i < ntArr.Length; i++) ntArr[i] = pc.Notes[i].Time;
                double calib = Dsp.CalibrateOffset(ntArr, onsets, 0.25);

                var times = ntArr.Select(t => t + calib).ToArray();
                var trace = dFrom >= 0 ? new List<MelodyTrack.Candidate>[times.Length] : null;
                var track = MelodyTrack.Track(pcm, rate, times, 4096, 55, 1400, trace);
                // ---- 详细转储：指定砖号区间时，逐砖打印候选表 ----
                if (dFrom >= 0)
                {
                    for (int i = dFrom; i <= dTo && i < pc.Notes.Count; i++)
                    {
                        double t = pc.Notes[i].Time + calib;
                        if (t < 0 || t >= frames / (double)rate) continue;
                        double cw = MelodyTrack.Window(times, i, rate, 4096);
                        double v2 = track[i];
                        Console.WriteLine($"  砖{i} t={t:F3}s 窗{cw * 1000:F0}ms → {v2:F1}Hz |" +
                                          DescribeCandidates(trace[i]));
                    }
                    continue;   // 详细模式只转储，不跑序列统计
                }

                var seq = new List<double>();
                var tidx = new List<int>();
                var cws = new List<double>();   // 每砖实际用的探针窗长（秒）
                for (int i = 0; i < pc.Notes.Count; i++)
                {
                    double t = pc.Notes[i].Time + calib;
                    if (t < 0 || t >= frames / (double)rate) continue;
                    double cw = MelodyTrack.Window(times, i, rate, 4096);
                    double v2 = track[i];
                    // 和 IceChart 一样：量程外的当测不到
                    if (v2 >= 55 && v2 <= 1400) { seq.Add(v2); tidx.Add(i); cws.Add(cw); }
                }
                if (seq.Count < 20) continue;
                var sv = new List<double>(seq); sv.Sort();
                double med = sv[sv.Count / 2];
                // 分类 + 跳变统计
                var cls = new char[seq.Count];
                int lh = 0, lm = 0, mh = 0, low = 0, mid = 0, high = 0, unk = 0;
                int bestRun = 1, run = 0; char runC = ' ';
                for (int k = 0; k < seq.Count; k++)
                {
                    double r = seq[k] / med;
                    cls[k] = r < 0.667 ? 'L' : (r > 2.0 ? 'H' : 'M');
                    if (cls[k] == 'L') low++; else if (cls[k] == 'H') high++; else if (cls[k] == 'M') mid++; else unk++;
                    if (k > 0 && cls[k] != cls[k - 1])
                    {
                        string pr = "" + cls[k - 1] + cls[k];
                        if (pr == "LH" || pr == "HL") lh++;
                        else if (pr == "LM" || pr == "ML") lm++;
                        else mh++;
                    }
                    if (k > 0 && cls[k] == cls[k - 1]) { run++; if (run > bestRun) { bestRun = run; runC = cls[k]; } }
                    else run = 1;
                }
                Console.WriteLine($"\n## {c.name} [{Path.GetFileName(c.dir)}] 砖{pc.Notes.Count} 有效{seq.Count} 中位{med:F0}Hz");
                Console.WriteLine($"   分布 L={low} M={mid} H={high} | 跳变: L↔H {lh}  L↔M {lm}  M↔H {mh} | 最长同簇连续 {bestRun}({runC})");
                int pairs = 0, leaps = 0, flips = 0;
                for (int k = 1; k < seq.Count; k++)
                {
                    if (tidx[k] != tidx[k - 1] + 1) continue;
                    pairs++;
                    double jump = 12 * Math.Log2(seq[k] / seq[k - 1]);
                    if (Math.Abs(jump) < 12) continue;
                    leaps++;
                    if (k >= 2 && tidx[k - 1] == tidx[k - 2] + 1 &&
                        Math.Abs(12 * Math.Log2(seq[k] / seq[k - 2])) <= 2) flips++;
                }
                Console.WriteLine($"   相邻对={pairs} 跨八度={leaps} 单砖跳回={flips}");
                // 探针窗长 vs 分类：若 H 簇普遍窗短、M/L 簇普遍窗长，就是「窗长决定赢家」的结构性偏差
                {
                    double sM = 0, sH = 0, sL = 0; int nM = 0, nH = 0, nL = 0;
                    for (int k = 0; k < seq.Count; k++)
                    {
                        if (cls[k] == 'M') { sM += cws[k]; nM++; }
                        else if (cls[k] == 'H') { sH += cws[k]; nH++; }
                        else if (cls[k] == 'L') { sL += cws[k]; nL++; }
                    }
                    Console.WriteLine($"   探针窗长均值: L {(nL > 0 ? sL / nL * 1000 : 0):F1}ms({nL})  M {(nM > 0 ? sM / nM * 1000 : 0):F1}ms({nM})  H {(nH > 0 ? sH / nH * 1000 : 0):F1}ms({nH})");
                }
                // 逐砖序列（紧凑：200 个一行，附首末砖号）
                var sb3 = new System.Text.StringBuilder();
                for (int k = 0; k < seq.Count; k++)
                {
                    sb3.Append(cls[k]);
                    if ((k + 1) % 120 == 0)
                    {
                        Console.WriteLine($"   [{tidx[k - 119],4}~{tidx[k],4}] {sb3.ToString()}");
                        sb3.Clear();
                    }
                }
                if (sb3.Length > 0)
                    Console.WriteLine($"   [{tidx[seq.Count - sb3.Length],4}~{tidx[seq.Count - 1],4}] {sb3.ToString()}");
            }
            return 0;
        }

        // ================= spec：全曲平均功率谱，直接看能量峰在哪 =================
        // 目的：判定估计器锁定的低中位数（58~96Hz）到底是旋律还是贝斯。
        //   平均谱的谐波序列会说话：若 65/98Hz 处有完整谐波序列且无更强高频基频
        //   → 主导线就是贝斯；若在 200~600Hz 有独立基频+谐波 → 旋律在那。
        if (argv.Length > 1 && argv[1] == "spec")
        {
            var charts4 = new List<(string name, string path, string dir)>();
            string backup4 = Path.Combine(GameDir, "Mods", "LevelLibrary", "backup");
            foreach (var d in Directory.GetDirectories(backup4))
                foreach (var f in Directory.GetFiles(d))
                    if (f.EndsWith(".adofai", StringComparison.OrdinalIgnoreCase))
                        charts4.Add((Path.GetFileName(f), f, d));
            var withAudio4 = new List<(string name, string path, string dir, string ogg)>();
            foreach (var c in charts4)
            {
                string o = Directory.GetFiles(c.dir, "*.ogg").FirstOrDefault();
                if (o != null) withAudio4.Add((c.name, c.path, c.dir, o));
            }
            string want2 = argv.Length > 2 ? argv[2] : "";
            Console.WriteLine($"\n=== spec：全曲平均功率谱（{withAudio4.Count} 关）===");
            foreach (var c in withAudio4)
            {
                if (want2.Length > 0 && !c.name.Contains(want2)) continue;
                var pc = ChartReader.Load(c.path);
                if (pc == null || pc.Notes.Count < 30) continue;
                var wv = Ffmpeg.ToWav(ffmpeg, c.ogg, Path.Combine(Path.GetTempPath(), "sp.wav"));
                if (!wv.Ok) { Console.WriteLine($"[skip] {c.name}: {wv.Error}"); continue; }
                int rate = Wav.ReadPcm(File.ReadAllBytes(Path.Combine(Path.GetTempPath(), "sp.wav")),
                                       out float[] pcm, out int ch, out int frames);
                if (rate <= 0 || pcm == null) { Console.WriteLine($"[skip] {c.name}: 解码失败"); continue; }

                // ---- 平均功率谱（8192 窗，不重叠，Hann）----
                int win = 8192;
                int nfr = pcm.Length / win;
                if (nfr < 4) { Console.WriteLine($"[skip] {c.name}: 太短"); continue; }
                var avg = new double[win / 2 + 1];
                var re = new float[win]; var im = new float[win];
                var hann = new float[win];
                for (int i = 0; i < win; i++) hann[i] = (float)(0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (win - 1)));
                for (int f = 0; f < nfr; f++)
                {
                    int st = f * win;
                    for (int i = 0; i < win; i++) { re[i] = pcm[st + i] * hann[i]; im[i] = 0f; }
                    Fft.Forward(re, im);
                    for (int b = 0; b < avg.Length; b++) avg[b] += re[b] * re[b] + im[b] * im[b];
                }
                for (int b = 0; b < avg.Length; b++) avg[b] /= nfr;

                // ---- 半音栅格能量：55Hz(A1) 起，每半音一格，到 ~1175Hz(D6) ----
                int nsemi = 54;
                var grid = new double[nsemi];
                var gcnt = new int[nsemi];
                double binHz = rate / (double)win;
                for (int b = 1; b < avg.Length; b++)
                {
                    double hz = b * binHz;
                    if (hz < 40 || hz > 2000) continue;
                    int s = (int)Math.Round(12.0 * Math.Log(hz / 55.0, 2.0));
                    if (s < 0 || s >= nsemi) continue;
                    grid[s] += avg[b]; gcnt[s]++;
                }
                double gmax = 0; foreach (double v in grid) gmax = Math.Max(gmax, v);
                if (gmax <= 0) { Console.WriteLine($"[skip] {c.name}: 静音"); continue; }

                Console.WriteLine($"\n########## {c.name}  音频 {frames / (double)rate:F1}s ##########");
                Console.WriteLine("半音栅格能量（55Hz=A1 起，* = 局部峰，dB 相对最强格）:");
                var sb2 = new System.Text.StringBuilder();
                for (int s = 0; s < nsemi; s++)
                {
                    double fc = 55.0 * Math.Pow(2.0, s / 12.0);
                    double db = 10.0 * Math.Log10(grid[s] / gmax + 1e-12);
                    bool peak = s > 0 && s < nsemi - 1 && grid[s] >= grid[s - 1] && grid[s] >= grid[s + 1]
                                && grid[s] > gmax * 0.01;
                    sb2.Append($"{(peak ? "*" : " ")}{NoteName(fc),-4}{db,6:F1}");
                    if ((s + 1) % 6 == 0) { Console.WriteLine(sb2.ToString()); sb2.Clear(); }
                }
                if (sb2.Length > 0) Console.WriteLine(sb2.ToString());

                // ---- top 12 能量峰（半音栅格局部极大，按能量排序）----
                var peaks = new List<(int s, double v)>();
                for (int s = 1; s < nsemi - 1; s++)
                    if (grid[s] >= grid[s - 1] && grid[s] > grid[s + 1] && grid[s] > gmax * 0.02)
                        peaks.Add((s, grid[s]));
                peaks.Sort((a, b) => b.v.CompareTo(a.v));
                Console.WriteLine("top 峰: " + string.Join("  ",
                    peaks.Take(12).Select(p => $"{NoteName(55.0 * Math.Pow(2.0, p.s / 12.0))}({55.0 * Math.Pow(2.0, p.s / 12.0):F0}Hz)={10.0 * Math.Log10(p.v / gmax + 1e-12):F1}dB")));

                // ---- 对照：估计器锁定值的中位数 ----
                var onsets = Dsp.Onsets(pcm, rate, 512, 1024, 0.040, 1.0);
                var ntArr = new double[pc.Notes.Count];
                for (int i = 0; i < ntArr.Length; i++) ntArr[i] = pc.Notes[i].Time;
                double calib = Dsp.CalibrateOffset(ntArr, onsets, 0.25);
                var f0s2 = new List<double>(); var f1s2 = new List<double>();
                var cands2 = new Dsp.PitchCand[16];
                int step2 = Math.Max(1, pc.Notes.Count / 150);
                for (int i = 0; i < pc.Notes.Count; i += step2)
                {
                    double t = pc.Notes[i].Time + calib;
                    if (t < 0 || t >= frames / (double)rate) continue;
                    double s0 = Dsp.PitchAt(pcm, rate, t, 4096, 55, 1400);
                    int nc = Dsp.Candidates(pcm, rate, t, 4096, 55, 1400, 16, cands2);
                    if (s0 > 0) f0s2.Add(s0);
                    if (nc > 0) f1s2.Add(cands2[0].Hz);
                }
                if (f0s2.Count > 0)
                {
                    var s0s = new List<double>(f0s2); s0s.Sort();
                    var s1s = new List<double>(f1s2); s1s.Sort();
                    Console.WriteLine($"估计器中位: S0={s0s[s0s.Count / 2]:F1}Hz({NoteName(s0s[s0s.Count / 2])})  "
                                    + $"S1={s1s[s1s.Count / 2]:F1}Hz({NoteName(s1s[s1s.Count / 2])})");
                }
            }
            return 0;
        }

        if (argv.Length > 1 && argv[1] == "pitchdump")
        {
            var charts2 = new List<(string name, string path, string dir)>();
            string backup2 = Path.Combine(GameDir, "Mods", "LevelLibrary", "backup");
            foreach (var d in Directory.GetDirectories(backup2))
                foreach (var f in Directory.GetFiles(d))
                    if (f.EndsWith(".adofai", StringComparison.OrdinalIgnoreCase))
                        charts2.Add((Path.GetFileName(f), f, d));
            // 只取有关卡音频的
            var withAudio = new List<(string name, string path, string dir, string ogg)>();
            foreach (var c in charts2)
            {
                string o = Directory.GetFiles(c.dir, "*.ogg").FirstOrDefault();
                if (o != null) withAudio.Add((c.name, c.path, c.dir, o));
            }
            Console.WriteLine($"\n=== pitchdump：{withAudio.Count} 个带音频的关卡 ===");
            string want = argv.Length > 2 ? argv[2] : "";      // 关卡名过滤（可选）
            int dumped = 0;
            foreach (var c in withAudio)
            {
                if (want.Length > 0 && !c.name.Contains(want)) continue;
                if (dumped++ >= 3) break;                       // 默认只 dump 前 3 个，够看规律
                var pc = ChartReader.Load(c.path);
                if (pc == null || pc.Notes.Count < 20) { Console.WriteLine($"[skip] {c.name}"); continue; }
                var wv = Ffmpeg.ToWav(ffmpeg, c.ogg, Path.Combine(Path.GetTempPath(), "pd.wav"));
                if (!wv.Ok) { Console.WriteLine($"[skip] {c.name}: {wv.Error}"); continue; }
                int rate = Wav.ReadPcm(File.ReadAllBytes(Path.Combine(Path.GetTempPath(), "pd.wav")),
                                       out float[] pcm, out int ch, out int frames);
                if (rate <= 0 || pcm == null) { Console.WriteLine($"[skip] {c.name}: 解码失败"); continue; }
                var onsets = Dsp.Onsets(pcm, rate, 512, 1024, 0.040, 1.0);
                var ntArr = new double[pc.Notes.Count];
                for (int i = 0; i < ntArr.Length; i++) ntArr[i] = pc.Notes[i].Time;
                double calib = Dsp.CalibrateOffset(ntArr, onsets, 0.25);

                Console.WriteLine($"\n########## {c.name}  音符 {pc.Notes.Count}  音频 {frames / (double)rate:F1}s  "
                    + $"起始点 {onsets.Length}  标定 {calib * 1000:F1}ms ##########");
                Console.WriteLine("砖号    时刻(s)   YIN(Hz)  d'   | 候选(按d'升序): Hz@d' ...");
                var cands = new Dsp.PitchCand[12];
                int step = Math.Max(1, pc.Notes.Count / 40);     // 抽样 ~40 块
                double sumSemi = 0; int nSemi = 0, oct = 0;
                for (int i = 0; i < pc.Notes.Count; i += step)
                {
                    double t = pc.Notes[i].Time + calib;
                    if (t < 0 || t >= frames / (double)rate) continue;
                    double f0 = Dsp.PitchAt(pcm, rate, t, 4096, 55, 1400);
                    int nc = Dsp.Candidates(pcm, rate, t, 4096, 55, 1400, 8, cands);
                    var sb = new System.Text.StringBuilder();
                    for (int k = 0; k < nc; k++)
                        sb.Append($"{cands[k].Hz,7:F1}@{cands[k].Conf:F3} ");
                    Console.WriteLine($"{pc.Notes[i].TileIndex + 1,5}  {t,9:F3}  {f0,8:F1} {(f0 > 0 ? "  " : " -")} | {sb}");
                    if (f0 > 0) { sumSemi += Math.Log(f0, 2); nSemi++; }
                    // 统计：最终结果是不是最低候选（= 锁到低音线）
                    if (nc >= 2 && cands[nc - 1].Hz > 0 && Math.Abs(f0 - cands[nc - 1].Hz) < 1.0) oct++;
                }
                Console.WriteLine($"-- 抽样 {nSemi} 块；YIN 结果 = 最低候选（锁到低音线）的比例 {oct}/{nSemi}");
            }
            return 0;
        }
        // ---------- v2mat 模式：只跑 v2 音准修复矩阵（无需音频，迭代用） ----------
        if (argv.Length > 1 && argv[1] == "v2mat")
        {
            RunV2Matrix(44100);
            Console.WriteLine("\n=== 汇总 ===");
            Console.WriteLine($"通过 {pass} 项，失败 {fail} 项");
            foreach (var f in failures) Console.WriteLine("  失败: " + f);
            return fail == 0 ? 0 : 1;
        }
        if (!File.Exists(ffmpeg)) { Console.WriteLine("ffmpeg 不存在，测试无法进行"); return 2; }

        CheckExport(ffmpeg, outRoot);

        // ---------- 区域 1：冰音样本本身 ----------
        Console.WriteLine("\n【区域1】冰音样本");
        Chk(Wav.Probe(IceWav, out int ir, out double isec), "冰音 WAV 可读", $"{ir}Hz {isec:F3}s");
        var ice = Wav.ReadFromFile(IceWav);
        Chk(ice != null && ice.Length > 1000, "冰音采样解出", $"{ice?.Length} 个采样");
        double icePk = 0;
        foreach (float v in ice) icePk = Math.Max(icePk, Math.Abs(v));
        Chk(icePk > 0.05, "冰音不是静音", $"峰值 {icePk:F3}");
        double attack = Dsp.DetectAttack(ice, ir);
        Chk(attack > 0.0005 && attack < 0.05, "attack 自动检测在合理范围", $"{attack * 1000:F1}ms");

        // ---------- 区域 2：谱面解析 ----------
        Console.WriteLine("\n【区域2】谱面解析（本地关卡库）");
        var charts = new List<(string name, string path, string dir)>();
        string backup = Path.Combine(GameDir, "Mods", "LevelLibrary", "backup");
        foreach (var d in Directory.GetDirectories(backup))
            foreach (var f in Directory.GetFiles(d))
                if (f.EndsWith(".adofai", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".adofa", StringComparison.OrdinalIgnoreCase))
                    charts.Add((Path.GetFileName(f), f, d));
        int parsed = 0, withNotes = 0;
        foreach (var c in charts)
        {
            try
            {
                var pc = ChartReader.Load(c.path);
                if (pc != null) { parsed++; if (pc.Notes.Count > 0) withNotes++; }
            }
            catch { }
        }
        Console.WriteLine($"    谱面总数 {charts.Count}");
        Chk(parsed >= charts.Count * 0.9, "谱面解析成功率 ≥90%", $"{parsed}/{charts.Count} = {parsed * 100.0 / charts.Count:F1}%");
        Chk(withNotes > 0, "有能算出音符的谱面", $"{withNotes} 个");

        // ---------- dump 模式：对比逐音符数据 ----------
        if (argv.Length > 2 && argv[2] == "dump")
        {
            foreach (var c in charts)
            {
                var pc0 = ChartReader.Load(c.path);
                if (pc0 == null || pc0.Notes.Count < 20) continue;
                Console.WriteLine($"关卡: {c.name}  音符 {pc0.Notes.Count}  砖数 {pc0.TileCount}  ActionCount {pc0.ActionCount}  baseBpm {pc0.BaseBpm}  offset {pc0.OffsetMs}ms");
                Console.WriteLine("idx  angle    bpm      time(s)   need");
                for (int i = 0; i < Math.Min(20, pc0.Notes.Count); i++)
                {
                    var nn = pc0.Notes[i];
                    Console.WriteLine("  tile=" + nn.TileIndex + " angle=" + pc0.Angles[nn.TileIndex] + " bpm=" + nn.Bpm.ToString("F3") + " time=" + nn.Time.ToString("F4") + " need=" + nn.NeededAngle.ToString("F1"));
                }
                Console.WriteLine("末音符时间 " + pc0.Notes[pc0.Notes.Count - 1].Time.ToString("F2") + "s");
                // 按 BPM 分组统计每段耗时，便于和 Python 对账
                var groups = new Dictionary<double, double>();
                for (int i = 1; i < pc0.Notes.Count; i++)
                {
                    double seg = (pc0.Notes[i].Time - pc0.Notes[i - 1].Time) * 1000.0;
                    double key = Math.Round(pc0.Notes[i].Bpm, 2);
                    if (!groups.ContainsKey(key)) groups[key] = 0;
                    groups[key] += seg;
                }
                Console.WriteLine("Bpm 分布(耗时ms):");
                foreach (var kv in groups.OrderByDescending(x => x.Value).Take(10))
                    Console.WriteLine("   bpm=" + kv.Key.ToString("F2") + "  " + kv.Value.ToString("F0") + "ms");
                int sp = 0, hp = 0, pa = 0, tw = 0;
                var rr = Json.Parse(File.ReadAllText(c.path));
                foreach (JVal a in rr.Get("actions").ArrOrEmpty())
                {
                    string et = a.Get("eventType").StrOr("");
                    if (et == "SetSpeed") sp++;
                    else if (et == "Hold") hp++;
                    else if (et == "Pause") pa++;
                    else if (et == "Twirl") tw++;
                }
                Console.WriteLine("事件: SetSpeed " + sp + " / Hold " + hp + " / Pause " + pa + " / Twirl " + tw);
                Console.WriteLine("C# 解析结果: TwirlCount=" + pc0.TwirlCount + " SetSpeedCount=" + pc0.SetSpeedCount
                    + " TriangleCount=" + pc0.TriangleCount);
                Console.Write("前 20 块方向: ");
                for (int i = 0; i < Math.Min(20, pc0.Clockwise.Length); i++)
                    Console.Write(pc0.Clockwise[i] ? "T" : "F");
                Console.WriteLine();
                Console.Write("前 20 块 BPM : ");
                for (int i = 0; i < Math.Min(20, pc0.BpmAt.Length); i++)
                    Console.Write(pc0.BpmAt[i].ToString("F0") + " ");
                Console.WriteLine();
                Console.WriteLine("前 6 条 action 的 floor 解析情况:");
                int sh2 = 0;
                foreach (JVal a in rr.Get("actions").ArrOrEmpty())
                {
                    JVal fv = a.Get("floor");
                    Console.WriteLine("   eventType=" + a.Get("eventType").StrOr("?")
                        + " floorKind=" + (fv == null ? "NULL对象" : fv.K.ToString())
                        + " floorStr=" + (fv == null ? "-" : fv.StrOr("-"))
                        + " floorNum=" + (fv == null ? "-" : fv.NumOr(-999).ToString())
                        + " IntOr=" + a.IntOr(-1));
                    if (++sh2 >= 6) break;
                }
                return 0;
            }
            return 0;
        }

        // ---------- 区域 3：时间轴 + 合成（真实关卡端到端） ----------
        Console.WriteLine("\n【区域3】端到端转换（真实关卡）");
        var opt = new Config().ToOptions();
        int limit = argv.Length > 1 ? int.Parse(argv[1]) : 9999;
        int e2e = 0, e2eOk = 0;
        string firstOk = null;
        var alignHits = new List<double>();
        foreach (var c in charts)
        {
            if (e2e >= limit) break;
            string outDir = Path.Combine(outRoot, Path.GetFileName(c.dir), Path.GetFileNameWithoutExtension(c.name));
            try
            {
                var pc = ChartReader.Load(c.path);
                if (pc == null || pc.Notes.Count < 20) continue;
                string ogg = LevelFiles.Song(c.path, pc.SongFilename);
                if (ogg == null) continue;
                e2e++;
                var r = IceChartBuilder.Build(pc, ogg, IceWav, ffmpeg, outDir, opt);
                if (!r.Ok) { Console.WriteLine($"    · {Path.GetFileName(c.name),-30} 跳过: {r.Error}"); continue; }
                e2eOk++;
                if (firstOk == null) firstOk = outDir;
                if (!File.Exists(Path.Combine(outDir, "ice_only.wav")) ||
                    !File.ReadAllText(Path.Combine(outDir, "report.txt")).Contains("PITCHSTAGES="))
                    Chk(false, "产物不完整", c.path);
                // 对齐质量：至少 30% 的音符要有音频起始点支撑（实测标定后中位误差 ~7ms）
                double hit = r.Chart.Notes.Count > 0 ? (double)r.Chart.MatchedNotes / r.Chart.Notes.Count : 0;
                if (r.Chart.MatchedNotes > 0 && hit < 0.30)
                    Console.WriteLine($"    ! {Path.GetFileName(c.name),-30} 对齐命中率仅 {hit * 100:F1}%，请复核");
                alignHits.Add(hit);
                if (limit <= 8)
                    Console.WriteLine($"    · {Path.GetFileName(c.name),-26} 音符{r.Chart.Notes.Count,5} 起始点{r.Chart.OnsetCount,5} "
                        + $"偏移{r.Chart.CalibOffsetSec * 1000,7:F1}ms 命中{r.Chart.MatchedNotes,5} 匀速段{r.Chart.ConstantNotes,4} | {r.Chart.Report}");
                if (r.Chart.Notes.Count > 0 && r.Chart.DurationSec < 5.0)
                    Console.WriteLine($"    ! {Path.GetFileName(c.name),-30} 产物时长异常短 {r.Chart.DurationSec:F2}s");
            }
            catch (Exception e)
            {
                Chk(false, "转换异常", c.path + " " + e.Message);
            }
        }
        Console.WriteLine($"    端到端跑了 {e2e} 个关卡，成功 {e2eOk} 个");
        Chk(e2eOk > 0, "至少成功转换 1 个真实关卡", $"{e2eOk} 个");
        if (alignHits.Count > 0)
        {
            double avg = alignHits.Average();
            Chk(avg >= 0.30, "平均对齐命中率 ≥30%（音符有音频起始点支撑）", $"平均 {avg * 100:F1}%  最低 {alignHits.Min() * 100:F1}%");
            Chk(alignHits.Count(x => x >= 0.30) >= alignHits.Count * 0.8, "≥80% 的关卡对齐命中率 ≥30%",
                $"{alignHits.Count(x => x >= 0.30)}/{alignHits.Count} 个达标");
        }

        Chk(e2eOk == e2e, "所有已解析且有音频的测试谱面转换成功", $"{e2eOk}/{e2e}");
        if (firstOk != null)
        {
            Console.WriteLine($"\n【区域4】产物深度检查: {firstOk}");
            string oggPath = Path.Combine(firstOk, "ice.ogg");
            string wavPath = Path.Combine(firstOk, "ice.wav");
            Chk(File.Exists(oggPath), "ice.ogg 生成");
            Chk(new FileInfo(oggPath).Length > 20000, "ice.ogg 体积合理", $"{new FileInfo(oggPath).Length} bytes");

            // 关键：解码回来确认真的有声音（这正是上一版翻车的地方）
            var tmp = Path.Combine(firstOk, "verify.wav");
            var vr = Ffmpeg.ToWav(ffmpeg, oggPath, tmp);
            Chk(vr.Ok, "ice.ogg 可被解码回 WAV", vr.Error);
            float[] back = Wav.ReadFromFile(tmp);
            Chk(back != null && back.Length > 10000, "回解采样数正常", $"{back?.Length}");
            // 音头对齐 / 音符前静音 必须在「替换模式」下检查：
            // 叠加模式里原曲一直在响，本来就不是静音，用叠加产物做这两个断言没有意义。
            {
                string lv4 = null, lg4 = null;
                foreach (var c4 in charts)
                {
                    string o4 = Directory.GetFiles(c4.dir, "*.ogg").FirstOrDefault();
                    if (o4 != null) { lv4 = c4.path; lg4 = o4; break; }
                }
                if (lv4 != null)
                {
                    string soloDir = Path.Combine(outRoot, "solo_for_timing");
                    var rr = IceChartBuilder.Build(ChartReader.Load(lv4), lg4, IceWav, ffmpeg, soloDir,
                        new IceOptions { KeepOriginal = false, IceVolume = 0.85f });
                    Chk(rr.Ok, "【替换模式】单独转换成功", rr.Ok ? rr.Chart.Report : rr.Error);
                    if (rr.Ok)
                    {
                        var soloWav = Wav.ReadFromFile(Path.Combine(soloDir, "ice.wav"));
                        double spk = 0;
                        if (soloWav != null) foreach (float v in soloWav) spk = Math.Max(spk, Math.Abs(v));
                        Chk(spk > 0.05, "【替换模式】产物不是静音", $"峰值 {spk:F3}");

                        string rp2 = Path.Combine(soloDir, "report.txt");
                        double n0 = 0, cal = 0, atk = 0.001;
                        if (File.Exists(rp2))
                            foreach (string ln in File.ReadAllLines(rp2, Encoding.UTF8))
                            {
                                if (!ln.StartsWith("KEY=")) continue;
                                foreach (string one in ln.Substring(4).Split(';'))
                                {
                                    if (one.StartsWith("note0=")) n0 = double.Parse(one.Substring(6), CultureInfo.InvariantCulture);
                                    else if (one.StartsWith("calib=")) cal = double.Parse(one.Substring(6), CultureInfo.InvariantCulture);
                                    else if (one.StartsWith("attack=")) atk = double.Parse(one.Substring(7), CultureInfo.InvariantCulture);
                                }
                            }
                        Chk(Math.Abs(n0 - ChartReader.Load(lv4).Notes[0].Time) < 1e-5, "报告里第一砖的时间与谱面一致");
                        int sr4 = 44100;
                        double exp = n0 + cal;
                        int c4i = (int)(exp * sr4);
                        double on = -1;
                        for (int i = Math.Max(0, c4i - sr4 / 12); i < Math.Min(soloWav.Length, c4i + sr4 / 12); i++)
                            if (Math.Abs(soloWav[i]) > 0.02) { on = i / (double)sr4; break; }
                        Chk(on > 0, "【替换模式】第一个音符处有冰音起振", on < 0 ? "没找到" : $"{on * 1000:F0}ms");
                        double pre = 0;
                        int pe = (int)((exp - atk - 0.004) * sr4);
                        for (int i = Math.Max(0, pe - sr4 / 20); i < pe; i++) pre = Math.Max(pre, Math.Abs(soloWav[i]));
                        Chk(pre < 0.02, "【替换模式】音符之前是静音（不会提前误触发）", $"峰值 {pre:F4}");
                    }
                }
            }
        }


        // ---------- 区域 5：音高映射规则 ----------
        Console.WriteLine("\n【区域5】音高映射规则");
        Chk(IceChartBuilder.SemitoneForPress(1, opt) == 0, "单押 = 基准音");
        Chk(IceChartBuilder.SemitoneForPress(2, opt) == 2, "双押 = +2 半音");
        Chk(IceChartBuilder.SemitoneForPress(3, opt) == 3, "三押 = +3 半音");
        Chk(IceChartBuilder.SemitoneForPress(4, opt) == 4, "四押以上 = +4 半音");
        Chk(opt.PressSemitone4 <= 4.0, "音高差不超过大三度（不刺耳）");

        // 渲染器：非零输入必须产出非零输出
        {
            var fake = new IceChart { SampleRate = 44100, DurationSec = 1.0 };
            fake.Notes.Add(new IceNote { Time = 0.1, Semitone = 0, PressCount = 1 });
            var small = ice.Length > 4000 ? new float[4000] : ice;
            Array.Copy(ice, small, small.Length);
            var rendered = IceSynth.Render(fake, small, null, new IceOptions { KeepOriginal = false, IceVolume = 0.85f }, out double p2);
            double p2max = 0;
            foreach (float v in rendered) p2max = Math.Max(p2max, Math.Abs(v));
            Chk(p2max > 0.05, "渲染器：非零样本 -> 非零输出", $"峰值 {p2max:F3}");
            // 音色可能从零交叉或淡入开始。核对首个有效样本的精确索引。
            int start=(int)(.1*fake.SampleRate);
            int firstSample=Array.FindIndex(small,x=>x!=0);
            int firstOutput=Array.FindIndex(rendered,x=>x!=0);
            Chk(firstSample>=0 && firstOutput==start+firstSample, "渲染器：首个有效采样按音符位置精确平移");
            Chk(Array.FindIndex(rendered,0,start,x=>x!=0)<0, "渲染器：音符之前全段静音");
        }

        // 升调 / 降调都要能出声
        foreach (int semi in new[] { -4, 0, 4 })
        {
            var fake = new IceChart { SampleRate = 44100, DurationSec = 0.8 };
            fake.Notes.Add(new IceNote { Time = 0.05, Semitone = semi, PressCount = 1 });
            var r2 = IceSynth.Render(fake, ice, null, new IceOptions { KeepOriginal = false, IceVolume = 0.85f }, out double p3);
            double m = 0;
            foreach (float v in r2) m = Math.Max(m, Math.Abs(v));
            Chk(m > 0.05, $"渲染器：{semi:+#;-#;0} 半音出声", $"峰值 {m:F3}");
        }

        // ---------- 区域 5.5：多押判定（按毫秒） ----------
        // 权威依据：官方 wiki「Multipress = 2 keys at the same time」、
        //           Steam 指南「同时击打两格相邻轨道」、
        //           萌娘百科/bilibili wiki「双押砖块不能 在关卡编辑器复现，为 RJ-X 独有」
        // ⇒ 自制谱里没有双押砖，只能靠「相邻两砖挨得极近」判定，所以主判据是**毫秒间隔**。
        Console.WriteLine("\n【区域5.5】多押判定（按毫秒）");
        {
            ParsedChart Make(double[] times)
            {
                var pc = new ParsedChart { BaseBpm = 180 };
                for (int i = 0; i < times.Length; i++)
                    pc.Notes.Add(new Note { Index = i, TileIndex = i, Time = times[i], Bpm = 180, NeededAngle = 180 });
                return pc;
            }
            var noAudio = new IceOptions { MultiTapGapMs = 40, MultiTapUseAudio = false };

            var pc1 = Make(new[] { 1.000, 1.015, 2.000, 2.200 });
            IceChartBuilder.ComputePressCounts(pc1, null, noAudio);
            Chk(pc1.Notes[0].PressCount == 2, "间隔 15ms -> 双押", "PressCount=" + pc1.Notes[0].PressCount);
            Chk(pc1.Notes[2].PressCount == 1, "间隔 200ms -> 单押", "PressCount=" + pc1.Notes[2].PressCount);

            var pc2 = Make(new[] { 1.000, 1.015, 1.030, 2.000 });
            IceChartBuilder.ComputePressCounts(pc2, null, noAudio);
            Chk(pc2.Notes[0].PressCount == 3 && pc2.Notes[1].PressCount == 3 && pc2.Notes[2].PressCount == 3,
                "三砖每段 15ms -> 三押");

            var pc3 = Make(new[] { 1.000, 1.030 });
            IceChartBuilder.ComputePressCounts(pc3, null, new IceOptions { MultiTapGapMs = 40, MultiTapUseAudio = false });
            Chk(pc3.Notes[0].PressCount == 2, "30ms 间隔 + 阈值 40ms -> 双押");
            var pc4 = Make(new[] { 1.000, 1.030 });
            IceChartBuilder.ComputePressCounts(pc4, null, new IceOptions { MultiTapGapMs = 20, MultiTapUseAudio = false });
            Chk(pc4.Notes[0].PressCount == 1, "30ms 间隔 + 阈值 20ms -> 单押（阈值真的按毫秒走）");

            var pc5 = Make(new[] { 1.000, 1.005, 1.010, 1.015, 1.020, 2.0 });
            IceChartBuilder.ComputePressCounts(pc5, null,
                new IceOptions { MultiTapGapMs = 40, MultiTapMaxCluster = 4, MultiTapUseAudio = false });
            Chk(pc5.Notes[0].PressCount == 4, "五砖连锁截到 4 押", "PressCount=" + pc5.Notes[0].PressCount);
            Chk(pc5.Notes[4].PressCount == 1, "被截掉的那个回到单押");

            var pc6 = Make(new[] { 1.000, 5.000 });
            pc6.Notes[0].Multitap = 3;
            IceChartBuilder.ComputePressCounts(pc6, null, noAudio);
            Chk(pc6.Notes[0].PressCount == 3, "谱面显式 Multitap=3 -> 三押");

            // 真实谱面统计：多押占比应该落在合理区间（实测 <40ms 占 2.78%）
            int totalNotes = 0, multiNotes = 0;
            var gaps = new List<double>();
            foreach (var cc in charts)
            {
                var p = ChartReader.Load(cc.path);
                if (p == null || p.Notes.Count < 2) continue;
                for (int k = 1; k < p.Notes.Count; k++)
                    gaps.Add(p.Notes[k].Time - p.Notes[k - 1].Time);
                IceChartBuilder.ComputePressCounts(p, null, noAudio);
                foreach (var nt in p.Notes) { totalNotes++; if (nt.PressCount >= 2) multiNotes++; }
            }
            gaps.Sort();
            double ratio = totalNotes > 0 ? 100.0 * multiNotes / totalNotes : 0;
            int nUnder40 = 0; foreach (double g in gaps) if (g <= 0.040) nUnder40++;
            Console.WriteLine("    → 相邻音间隔: 共 " + gaps.Count + " 个；"
                + "最小 " + (gaps[0] * 1000).ToString("0.0") + "ms，"
                + "1‰ " + (gaps[gaps.Count / 1000] * 1000).ToString("0.0") + "ms，"
                + "1% " + (gaps[gaps.Count / 100] * 1000).ToString("0.0") + "ms，"
                + "中位 " + (gaps[gaps.Count / 2] * 1000).ToString("0.0") + "ms；"
                + "≤40ms 的占 " + (100.0 * nUnder40 / Math.Max(1, gaps.Count)).ToString("0.00") + "%");
            int nNonPos = 0; foreach (double g in gaps) if (g <= 1e-6) nNonPos++;
            Console.WriteLine("    → 间隔 <=0（时刻重复或倒流）的有 " + nNonPos + " 个");
            Chk(nNonPos == 0, "★离线时间轴严格递增（不能有时刻倒流/重复）", nNonPos + " 处");
            int nTiny = 0; foreach (double g in gaps) if (g > 0 && g <= 0.004) nTiny++;
            // 真实谱面包含 0.01° 转角，不能据全库占比判定解析错误。
            // 按每个小间隔所在砖的角度、BPM 和中旋位置核对理论时间。
            int unexplained = 0;
            foreach (var cc in charts)
            {
                var notes = ChartReader.Load(cc.path)?.Notes;
                if (notes == null) continue;
                for (int i = 1; i < notes.Count; i++)
                {
                    double gap = notes[i].Time - notes[i - 1].Time;
                    if (gap > 0.004) continue;
                    int next = i;
                    while (next < notes.Count && notes[next].IsMidspin) next++;
                    int prev = i - 1;
                    while (prev >= 0 && notes[prev].IsMidspin) prev--;
                    if (prev < 0 || next >= notes.Count) { unexplained++; continue; }
                    double arc = notes[next].NeededAngle / (3 * notes[next].Bpm);
                    if (Math.Abs(arc / (next - prev) - gap) > 1e-6) unexplained++;
                }
            }
            Chk(unexplained == 0, "逐个核对 ≤4ms 间隔的角度、BPM 和中旋",
                $"共 {nTiny} 个，无法解释 {unexplained} 个");

            // 把最小的那些间隔揪出来看看长什么样（是哪种砖、need 多少、BPM 多少）
            {
                var worst = new List<(double g, double need, double bpm, bool mid, string lv)>();
                foreach (var cc in charts)
                {
                    var p = ChartReader.Load(cc.path);
                    if (p == null || p.Notes.Count < 2) continue;
                    for (int k = 1; k < p.Notes.Count; k++)
                    {
                        double g = p.Notes[k].Time - p.Notes[k - 1].Time;
                        if (g <= 0.040) worst.Add((g, p.Notes[k].NeededAngle, p.Notes[k].Bpm,
                                                   p.Notes[k].IsMidspin, cc.name));
                    }
                }
                worst.Sort((x, y) => x.g.CompareTo(y.g));
                Console.WriteLine("    → 最小的 12 个间隔（间隔ms, need角度, BPM, 中旋, 谱面）:");
                for (int k = 0; k < Math.Min(12, worst.Count); k++)
                    Console.WriteLine("       " + (worst[k].g * 1000).ToString("0.00") + "ms  need="
                        + worst[k].need.ToString("0.####") + "°  bpm=" + worst[k].bpm.ToString("0.#")
                        + "  中旋=" + worst[k].mid + "  " + worst[k].lv);
                // 中旋占比
                int midCnt = 0, nonMid = 0;
                foreach (var w in worst) { if (w.mid) midCnt++; else nonMid++; }
                Console.WriteLine("    → 这些 <=40ms 的间隔里：中旋 " + midCnt + " 个，非中旋 " + nonMid + " 个");
                int needTiny = 0;
                foreach (var w in worst) if (!w.mid && w.need > 0 && w.need < 5.0) needTiny++;
                Console.WriteLine("    → 其中 need<5°（几乎不转）的非中旋有 " + needTiny + " 个");
            }
            // ★ 40ms 阈值会把大量「高 BPM 密集段落」误判成双押 —— 这正是要默认关掉它的原因
            Chk(ratio > 5.0, "40ms 阈值会大量误判（所以默认必须关掉多押加成）",
                $"{ratio:F2}%（{multiNotes}/{totalNotes}）");

            // ★默认（MultiTapGapMs = 0，不做多押加成）下：
            //   双押只允许来自「谱面自己标的 Multitap」，一个都不许来自毫秒启发式。
            //   （之前 40ms 阈值判出 20% 双押 → 全部 +2 半音 → 旋律音高被搅乱，这就是"乱"的根因）
            int t0 = 0, m0 = 0, mHeur = 0;
            var offOpt = new IceOptions { MultiTapGapMs = 0, MultiTapUseAudio = false };
            foreach (var cc in charts)
            {
                var p = ChartReader.Load(cc.path);
                if (p == null || p.Notes.Count == 0) continue;
                IceChartBuilder.ComputePressCounts(p, null, offOpt);
                foreach (var nt in p.Notes)
                {
                    t0++;
                    if (nt.PressCount >= 2)
                    {
                        m0++;
                        if (nt.Multitap < 2) mHeur++;   // 谱面没标，却还被判成双押 → 启发式在乱加
                    }
                }
            }
            double r0 = t0 > 0 ? 100.0 * m0 / t0 : 0;
            Chk(r0 < 2.0, "★默认关闭多押加成时，双押占比极低（音高才不会被搅乱）",
                $"{r0:F2}%（{m0}/{t0}）");
            Chk(mHeur == 0, "★默认关闭时，双押全部来自谱面显式标记，毫秒启发式一个都没加",
                $"启发式误加 {mHeur} 个");
        }

        // ---------- 区域 5.7：时间集合互相关 + 游戏时刻表接管 ----------
        Console.WriteLine("\n【区域5.7】时间集合互相关（用来对齐「游戏时刻表」和「离线时间轴」）");
        {
            // 造一条「离线」时间轴
            var a = new List<double>();
            double t0 = 2.0;
            for (int i = 0; i < 120; i++) { t0 += 0.20 + (i % 5 == 0 ? 0.15 : 0.0); a.Add(t0); }

            // 「游戏」时刻表 = 离线 - 0.3s，而且故意多 3 个、少 2 个（模拟起始砖/终点砖/中旋处理不同）
            var b = new List<double>();
            for (int i = 0; i < a.Count; i++)
            {
                if (i == 10 || i == 40) continue;
                b.Add(a[i] - 0.300);
            }
            b.Add(0.5); b.Add(1.2); b.Add(999.0);
            b.Sort();

            double sh = Dsp.EstimateSetShift(a.ToArray(), b.ToArray(), 1.5);
            Chk(Math.Abs(sh - 0.300) < 0.006, "整体偏移求出 ≈ +300ms", (sh * 1000).ToString("0.0") + "ms");
            double rt = Dsp.SetShiftMatchRate(a.ToArray(), b.ToArray(), sh, 0.030);
            Chk(rt > 0.95, "吻合率 > 95%（多几个少几个不影响）", (rt * 100).ToString("1") + "%");
            double bad = Dsp.SetShiftMatchRate(a.ToArray(), b.ToArray(), sh + 0.5, 0.030);
            Chk(bad < 0.10, "偏移不对时吻合率会掉下来（能区分对错）", (bad * 100).ToString("1") + "%");
        }

        Console.WriteLine("\n【区域5.8】游戏自带时刻表接管时间轴");
        {
            // 造一条「真值」时间轴，再拿它当「游戏算的」
            int N = 200;
            var truth = new double[N];
            double t = 1.5;
            for (int i = 0; i < N; i++) { t += (i % 7 == 0) ? 0.12 : 0.24; truth[i] = t; }

            // 离线那条故意整体差 -0.07s（模拟游戏 offset/校准），并且第 50 块起有 30ms 精度损失
            var pc = new ParsedChart { BaseBpm = 180 };
            for (int i = 0; i < N; i++)
                pc.Notes.Add(new Note
                {
                    Index = i, TileIndex = i,
                    Time = truth[i] + 0.07,          // 离线(ogg 基准)比游戏时钟晚 70ms
                    Bpm = 180, NeededAngle = 180
                });

            // 游戏时刻表：多一个起始砖(seqID=0, 不可落)、中间多一个装饰砖、少一个终点砖
            var gt = new GameFloorData
            {
                Time = new double[N + 2], Taps = new int[N + 2], Mid = new bool[N + 2],
                Land = new bool[N + 2], Seq = new int[N + 2], Speed = new float[N + 2]
            };
            gt.Time[0] = 0.0; gt.Seq[0] = 0; gt.Land[0] = true; gt.Speed[0] = 1f;
            for (int i = 0; i < N; i++)
            {
                int j = i + 1;
                gt.Time[j] = truth[i]; gt.Seq[j] = j; gt.Land[j] = true; gt.Speed[j] = 1f;
                gt.Taps[j] = (i == 3 || i == 99) ? 2 : 1;            // 两块「双押砖」
            }
            gt.Time[N + 1] = truth[N - 1] + 0.24; gt.Seq[N + 1] = N + 1; gt.Land[N + 1] = true; gt.Speed[N + 1] = 1f;

            double ps; string det;
            string fail = GameTimelineKit.Apply(pc, gt, out ps, out det);
            Chk(fail == null, "游戏时刻表接管成功", fail ?? "");
            Chk(pc.Notes.Count == N + 1, "音符数 = 游戏里可落的砖数", pc.Notes.Count + " 个");
            Chk(Math.Abs(pc.Notes[0].Time - truth[0]) < 1e-9, "落点用的是游戏时刻（不是离线那条）",
                pc.Notes[0].Time.ToString("F4"));
            Chk(Math.Abs(ps - 0.07) < 0.015, "求出「游戏→原曲」偏移 ≈ 70ms（测音高要用）",
                (ps * 1000).ToString("0.0") + "ms");
            Chk(pc.Notes[3].Multitap == 2 && pc.Notes[99].Multitap == 2, "tapsNeeded=2 的砖被标成双押",
                pc.Notes[3].Multitap + " / " + pc.Notes[99].Multitap);
            Chk(pc.Notes[2].Multitap == 0, "tapsNeeded=1 的砖不标双押");
            Chk(pc.Notes[0].Time > 0 && pc.Notes[pc.Notes.Count - 1].Time > 0, "时刻为正");

            // 单位的自动判定：把游戏时刻全换成毫秒，应该自动认出来
            var gt2 = new GameFloorData
            {
                Time = new double[gt.Time.Length], Taps = (int[])gt.Taps.Clone(), Mid = (bool[])gt.Mid.Clone(),
                Land = (bool[])gt.Land.Clone(), Seq = (int[])gt.Seq.Clone(), Speed = (float[])gt.Speed.Clone()
            };
            for (int i = 0; i < gt.Time.Length; i++) gt2.Time[i] = gt.Time[i] * 1000.0;
            var pc2 = ChartReader0();
            double ps2; string det2;
            string fail2 = GameTimelineKit.Apply(pc2, gt2, out ps2, out det2);
            Chk(fail2 == null && Math.Abs(pc2.Notes[0].Time - truth[0]) < 1e-6,
                "毫秒版的游戏时刻表被自动认出来（单位不猜）", fail2 ?? "");

            // 游戏时刻表明显不合理时必须拒绝，不能用
            var gtBad = new GameFloorData
            {
                Time = new double[gt.Time.Length], Taps = (int[])gt.Taps.Clone(), Mid = (bool[])gt.Mid.Clone(),
                Land = (bool[])gt.Land.Clone(), Seq = (int[])gt.Seq.Clone(), Speed = (float[])gt.Speed.Clone()
            };
            for (int i = 0; i < gt.Time.Length; i++) gtBad.Time[i] = gt.Time[i] * 10.0;   // 量级差 10 倍
            var pc3 = ChartReader0();
            double ps3; string det3;
            Chk(GameTimelineKit.Apply(pc3, gtBad, out ps3, out det3) != null,
                "量级离谱的游戏时刻表会被拒绝（不会带歪）");

            ParsedChart ChartReader0()
            {
                var p = new ParsedChart { BaseBpm = 180 };
                for (int i = 0; i < N; i++)
                    p.Notes.Add(new Note { Index = i, TileIndex = i, Time = truth[i] + 0.07, Bpm = 180, NeededAngle = 180 });
                return p;
            }
        }

        // ---------- 区域 5.85：冰音对齐到「原曲播放头」（修「踩音不准」） ----------
        // 实测（Player.log，同一帧并排打印，全曲稳定）：
        //     songposition_minusi（判定时钟）  0.023  4.273  9.281  14.284
        //     原曲 AudioSource.time           0.082  4.343  9.351  14.343
        //   → 原曲播放头恒定比判定时钟早 ~65ms（= calibration_i，输出延迟+输入延迟）。
        // 冰音的落点是按 entryTime（歌曲时间轴）合成的，跟着判定时钟走 → 每颗冰音晚 ~65ms。
        // 冰音层和原曲都是 AudioSource：只要 .time 相等，出声就一定对齐。
        // 所以要把这个差现测出来补上去，而且必须挡住三种假值（见下面各条）。
        Console.WriteLine("\n【区域5.85】冰音对齐到原曲播放头");
        {
            // 1) 恒定偏移 + 原曲在推进 → 收敛到真值
            {
                var al = new MusicClockAlign();
                double t = 0;
                for (int i = 0; i < 400; i++)
                {
                    t += 0.016;
                    double clock = i * 0.016;
                    al.Update(clock + 0.065, clock, t);        // 原曲播放头 = 判定时钟 + 65ms
                }
                Chk(al.Ready, "测到偏移");
                Chk(Math.Abs(al.Offset - 0.065) < 0.004, "收敛到 +65ms",
                    (al.Offset * 1000).ToString("0.0") + "ms");
                Chk(Math.Abs(al.Apply(1.000) - 1.065) < 0.004, "Apply 把判定时钟换算成原曲播放头",
                    al.Apply(1.000).ToString("F4"));
            }

            // 2) 起播前原曲冻结（实测冻在 0.07）→ 绝不能采信
            {
                var al = new MusicClockAlign();
                double t = 0;
                for (int i = 0; i < 80; i++) { t += 0.016; al.Update(0.07, -0.4 + i * 0.016, t); }
                Chk(!al.Ready, "原曲冻结时不采信（否则会锁到一个假偏移）",
                    al.Ready ? (al.Offset * 1000).ToString("0") + "ms" : "未测到");
                Chk(Math.Abs(al.Apply(1.0) - 1.0) < 1e-9, "未测到时 Apply 原样返回（退化成老行为）");
            }

            // 3) 关卡刚加载：判定时钟是从游戏启动就在跑的总时钟(实测 35s)，原曲还没加载(0)
            {
                var al = new MusicClockAlign();
                double t = 0;
                for (int i = 0; i < 80; i++) { t += 0.016; al.Update(0.0, 35.0 + i * 0.016, t); }
                Chk(!al.Ready, "原曲还没加载时不采信（挡住那个 35 秒总时钟）");
            }

            // 4) 原曲播放头是量化过的（实测 ~11ms 一格）→ 平滑后仍应接近真值
            {
                var al = new MusicClockAlign();
                double t = 0;
                for (int i = 0; i < 600; i++)
                {
                    t += 0.016;
                    double clock = i * 0.016;
                    double music = Math.Floor((clock + 0.065) / 0.0116) * 0.0116;   // 11.6ms 量化
                    al.Update(music, clock, t);
                }
                Chk(Math.Abs(al.Offset - 0.065) < 0.012, "原曲播放头有量化时也能收敛（平滑起作用）",
                    (al.Offset * 1000).ToString("0.0") + "ms");
            }

            // 5) 原曲暂停/重开（播放头回退并冻住）→ 不能把已经锁定的偏移带歪
            {
                var al = new MusicClockAlign();
                double t = 0;
                for (int i = 0; i < 300; i++) { t += 0.016; al.Update(i * 0.016 + 0.065, i * 0.016, t); }
                double before = al.Offset;
                // 回退 + 冻结：原曲播放头停在 0.07，判定时钟却一路走 → 差值一路变化
                for (int i = 0; i < 60; i++) { t += 0.016; al.Update(0.07, -0.3 + i * 0.016, t); }
                Chk(Math.Abs(al.Offset - before) < 0.002, "原曲回退/冻结期间偏移不被带歪",
                    "锁定 " + (before * 1000).ToString("0.0") + "ms → 冻结后 "
                    + (al.Offset * 1000).ToString("0.0") + "ms");
                al.Reset();
                Chk(!al.Ready && al.Offset == 0.0, "Reset 后回到未测到状态");
            }

            // 6) 量级离谱的差必须拒绝（单位判错 / 读到别的数）
            {
                var al = new MusicClockAlign();
                double t = 0;
                for (int i = 0; i < 80; i++) { t += 0.016; al.Update(i * 0.016 + 5.0, i * 0.016, t); }
                Chk(!al.Ready, "偏移量级离谱（5 秒）时拒绝采信");
            }

            // 7) 接线守卫：离线测不了 Unity，但至少保证 mod 层真的用上了它（防重构时被摘掉）
            string mdsrc = File.ReadAllText(Path.Combine(modDir, "src", "BingChartMod.cs"), Encoding.UTF8);
            Chk(mdsrc.Contains("musicAlign.Update(songTime, clock, now)"),
                "SyncPlayback 每帧拿原曲播放头现测偏移");
            Chk(mdsrc.Contains("double pos = musicAlign.Apply(clock)"),
                "冰音位置 = 判定时钟 + 实测偏移（不再直接跟判定时钟）");
            Chk(mdsrc.Contains("musicAlign.Reset()"), "挂载/退出/重开一局时重置偏移");
        }

        // ---------- 区域 5.86：基频检测（修「音的高低不准」） ----------
        // 症状：踩音准了，但音的高低不对。
        // 根因：Dsp.PitchAt 用**未归一化**的自相关 —— lag 越大参与项越少 → 天然偏向短 lag
        //       → 把 2 倍/4 倍泛音当成基频，音高整块跳高。真实关卡实测：半音分布严重上偏
        //       （P5 -0.3 中位 +1.5 P95 +7.0），而且 5.6% 顶在 ±上限上。
        // 修法：按重叠能量归一化 nac = sum / sqrt(E(i<win-k) * E(i>=k))，真正的周期才拿最高分。
        // 修完实测：中位从 +1.5 回到 0.0，触顶 5.6% → 0.0%。
        Console.WriteLine("\n【区域5.86】基频检测（YIN）");
        {
            int sr = 44100, n = 44100;
            Func<double, double, float[]> gen = (f0, h2) =>
            {
                var a = new float[n];
                for (int i = 0; i < n; i++)
                {
                    double t = (double)i / sr;
                    double v = Math.Sin(2 * Math.PI * f0 * t)
                             + h2 * Math.Sin(2 * Math.PI * 2 * f0 * t)
                             + 0.3 * Math.Sin(2 * Math.PI * 3 * f0 * t);
                    a[i] = (float)(v / (1 + h2 + 0.3));
                }
                return a;
            };
            Func<double, double, double> semiErr =
                (got, want) => Math.Abs(12 * Math.Log(Math.Max(1e-9, got) / want, 2.0));

            foreach (double f0 in new[] { 82.0, 110.0, 165.0, 220.0, 330.0, 440.0 })
            {
                double got = Dsp.PitchAt(gen(f0, 0.0), sr, 0.5, 2048, 70, 1200);
                Chk(semiErr(got, f0) < 0.5, $"纯正弦 {f0:F0}Hz 测准（误差 <0.5 半音）",
                    got.ToString("0.0") + "Hz");
            }
            // ★强二次谐波：最容易把 2f 当成基频
            foreach (double f0 in new[] { 82.0, 110.0, 165.0, 220.0 })
            {
                double got = Dsp.PitchAt(gen(f0, 1.6), sr, 0.5, 2048, 70, 1200);
                Chk(semiErr(got, f0) < 0.5, $"强二次谐波 {f0:F0}Hz 不被高估一个八度",
                    got.ToString("0.0") + "Hz");
            }
            // ★★ 选峰策略：取「频谱上真有能量」的**最低频**候选（低音那条线）。
            //   实测（用户关卡第 22 块砖）：频谱是 108(最强)/657/743，旧策略（取第一个峰=最高频）
            //   把音高报成 708Hz → 冰音突然窜高。新策略取回 ~83Hz，用户的「突然超高音」没了。
            //   注：新策略**刻意偏向低频**。代价是当低频候选落在某个强峰的频谱主瓣里时，
            //   可能落在 95Hz 这种「主瓣内的邻近值」上（差 ~2.5 半音）—— 这是已知的取舍，
            //   换来的是「不再锁到高频成分」。所以这里断言的是**没有窜到高频**，不是精确到 Hz。
            {
                var a = new float[n];
                for (int i = 0; i < n; i++)
                {
                    double t = (double)i / sr;
                    a[i] = (float)(0.8 * Math.Sin(2 * Math.PI * 110 * t)
                                 + 1.0 * Math.Sin(2 * Math.PI * 660 * t)
                                 + 0.6 * Math.Sin(2 * Math.PI * 770 * t));
                }
                double got = Dsp.PitchAt(a, sr, 0.5, 2048, 70, 1200);
                Chk(got > 70 && got < 200,
                    "低频基频 + 强高频成分时不窜到高频（留在低音那条线上）",
                    got.ToString("0.0") + "Hz");
            }
            // 静音 / 太短不能崩
            Chk(Dsp.PitchAt(new float[n], sr, 0.5, 2048, 70, 1200) == 0, "静音返回 0");
            Chk(Dsp.PitchAt(new float[10], sr, 0.5, 2048, 70, 1200) == 0, "样本太短返回 0");

            // ★★★ 分析窗位置 + 估计器准确度的**完整矩阵**（07 §7 待办 4：原来只有 125ms 一档）
            //
            // 为什么必须是「一组」而不是一档：单点通过说明不了任何事。
            //   这个项目上「看起来合理」和「真的对」经常不是一回事 ——
            //   之前拿着一份「和 pyin 吻合到 6 音分」的报告以为搞定了，
            //   实际上每个音测的都是上一块砖的音高（因为 pyin 也是居中窗，两边一起错）。
            //   **只有音高真值完全已知的合成信号骗不了人。**
            //
            // 覆盖：3 音域 × 4 砖间距 × {干净, 鼓+贝斯} = 24 组，逐组记录。
            //   音域 低/中/高  = 基准音在低音区 / 中音区 / 高音区
            //   间距 40/60/125/250ms = 从极密连打到慢速（ADOFAI 里 BPM 640 的段落就是 40ms）
            //   鼓+贝斯 = 噪声脉冲 + 低八度正弦，真实音乐里最会带偏估计器的东西
            //
            // ★★ 跑出来的结论（Python 侧 synth_bench.py 独立复现，数字一致）：
            //
            //   干净旋律    12/12 组全对，中位误差 2.0~26.0 音分，0/10 错     ✓ 估计器本身没问题
            //   鼓+贝斯    12/12 组**全部错**，中位 1193.8 音分 ≈ 正好一个八度   ✗
            //
            //   1193.8 音分 = 恰好一个八度 ⇒ **不是随机噪声，是稳定地选错了线**：
            //   贝斯（f0/2）比旋律能量更强，YIN 就锁到那条低音线上了。
            //   这是「一致的选择」而不是「乱跳」—— 07 §7 待办 2 记的就是这件事。
            //
            //   所以这里**分两档断言**，故意不把这个问题放过去：
            //     · 干净   → 必须 0 错、中位 <0.5 半音（守住估计器本身）
            //     · 鼓+贝斯 → 只断言「八度锁错的比例」，量化它有多普遍；
            //                  修它之前这个数只会**变差不会变好**（07 已证伪两种做法），
            //                  所以阈值卡在当前实测值上，任何回退都会被抓到。
            {
                var ranges = new[]{
                    new { Name = "低 55~110Hz",  F = new[]{ 55.0, 82.5, 110.0, 73.3, 55.0, 98.0, 82.5, 65.4, 110.0, 73.3 } },
                    new { Name = "中 110~220Hz", F = new[]{ 110.0, 220.0, 165.0, 330.0, 110.0, 440.0, 220.0, 165.0, 330.0, 110.0 } },
                    new { Name = "高 330~880Hz", F = new[]{ 330.0, 660.0, 440.0, 880.0, 330.0, 554.0, 440.0, 660.0, 880.0, 330.0 } },
                };
                var gaps = new[]{ 0.250, 0.125, 0.060, 0.040 };
                int groups = 0;
                int cleanBad = 0, cleanGroups = 0;
                int dirtyOctaveLock = 0, dirtyWrong = 0, dirtyTotal = 0;
                double cleanWorstMed = 0, dirtyWorstMed = 0;
                var cleanDetail = new List<string>();

                foreach (var rg in ranges)
                    foreach (double gap in gaps)
                        foreach (bool dirty in new[]{ false, true })
                        {
                            double[] times;
                            var buf = SynthSong(rg.F, gap, dirty, sr, out times);
                            var f0s = rg.F;
                            double t0 = times[0];

                            // 逐砖测：窗从砖块时刻开始
                            var errs = new List<double>();
                            int bad = 0, octLock = 0;
                            for (int k = 0; k < f0s.Length; k++)
                            {
                                double got = Dsp.PitchAt(buf, sr, t0 + k * gap, 4096, 55, 1400);
                                if (got <= 0) { errs.Add(1200); bad++; continue; }
                                double semis = 12.0 * Math.Log(got / f0s[k], 2.0);
                                double e = Math.Abs(semis) * 100.0;
                                errs.Add(e);
                                if (e > 100.0) bad++;                    // >1 半音
                                if (Math.Abs(Math.Abs(semis) - 12.0) < 1.5) octLock++;   // 锁到低八度
                            }
                            errs.Sort();
                            double med = errs[errs.Count / 2];
                            groups++;

                            if (!dirty)
                            {
                                cleanGroups++;
                                if (med > cleanWorstMed) cleanWorstMed = med;
                                // ★干净旋律必须全对 —— 这是「分析窗从砖块时刻起」这条修复的守门
                                if (bad > 0 || med > 50.0)
                                {
                                    cleanBad++;
                                    cleanDetail.Add(rg.Name + "/" + (int)(gap * 1000) + "ms 中位"
                                                    + med.ToString("F0") + "音分 错" + bad);
                                }
                            }
                            else
                            {
                                dirtyTotal += f0s.Length;
                                dirtyWrong += bad;
                                dirtyOctaveLock += octLock;
                                if (med > dirtyWorstMed) dirtyWorstMed = med;
                            }
                        }

                Chk(groups == 24, "音高真值矩阵跑满 24 组（3 音域 × 4 间距 × 干净/鼓+贝斯）",
                    groups + " 组");
                Chk(cleanBad == 0,
                    "★★ 12 组干净旋律全部 0 错（守住「窗从砖块时刻起」这个修复不许回退）",
                    cleanBad == 0 ? "全过；最差中位 " + cleanWorstMed.ToString("F0") + " 音分"
                                  : cleanBad + " 组不合格：" + string.Join("；", cleanDetail.ToArray()));

                // ★★ 量化「有贝斯时锁到低八度」这个已知缺陷（07 §7 待办 2）。
                //   实测 70.8%（85/120 个音符）中位误差 1198 音分 —— 不是零星几个，
                //   是**大面积、一致地**锁到了低音线（测得值全是真值的 1/2 或 1/4）。
                //
                //   这条断言的用途**不是**判"对不对"（现状就是错的，见 12 号文档），
                //   而是**当变化报警**：修它之前这个数只会变好不会变坏
                //   （07 已证伪事后八度纠错和 YIN step6 两种做法，都会更差）。
                //   所以卡一个区间：低于下限 = 有东西真的改进了（要重估并抬高标准）；
                //   高于上限 = 行为回退了（有人加回了跨砖平滑之类）。
                double octPct = 100.0 * dirtyOctaveLock / Math.Max(1, dirtyTotal);
                Chk(octPct >= 50.0 && octPct <= 95.0,
                    "★「有贝斯时锁到低八度」比例被量化（已知缺陷，见 12 号文档 / 07 §7 待办 2）",
                    string.Format("{0:F1}%（{1}/{2} 个音符锁到低八度，中位误差 {3:F0} 音分）"
                                  + "　← 现状基线；>95% 说明行为回退，<50% 说明有改进需重估",
                                  octPct, dirtyOctaveLock, dirtyTotal, dirtyWorstMed));
            }

                RunV2Matrix(sr);

            // 接线守卫：现在是 YIN（累积均值归一化差值）。
            // ★为什么必须守住这条：拿 librosa.pyin 当参照量化过 ——
            //   旧实现（归一化自相关 + 频谱选峰）在真实关卡上**中位误差 700 音分**，
            //   换成 YIN 之后只有 6.3 音分。
            string dsp = File.ReadAllText(Path.Combine(modDir, "src", "core", "Dsp.cs"), Encoding.UTF8);
            Chk(dsp.Contains("YIN") && dsp.Contains("dp[tau] = run > 1e-12 ? d * tau / run : 1.0"),
                "PitchAt 用 YIN（差值函数 + 累积均值归一化）");
            Chk(dsp.Contains("cum[W - tau] + (total - cum[tau]) - 2.0 * fre[tau]"),
                "差值函数的两个能量项写对了（写错会让所有纯正弦偏高 7~15%）");
            // ★YIN step6（邻帧平滑）：**不要接进来**。合成基准实测它会把干净旋律抹平
            //   （110~220Hz：不做 8.7 音分 0/10 错；做了 892 音分 8/10 错）。
            //   它是给语音设计的（f0 连续），我们是逐砖离散音符，跨砖平滑 = 抹平旋律。
            Chk(dsp.Contains("PitchNearLag") && dsp.Contains("PitchDetail"),
                "Dsp 里保留了逐帧分析接口（PitchDetail / PitchNearLag）");
            var mapper = File.ReadAllText(Path.Combine(modDir, "src", "core", "PitchMapper.cs"));
            Chk(mapper.Contains("MelodyTrack.Track") && !mapper.Contains("PitchNearLag"),
                "实际转换走旋律路径，不使用语音周期纠正");
            Chk(!dsp.Contains("cum[n2] * (total - cum[lag])"),
                "旧的「归一化自相关」写法已删（真实关卡中位误差 700 音分）");
            Chk(!dsp.Contains("best < 0.30 * zero"),
                "旧的「未归一化 + 和阈值」写法已经不在（那正是八度误检的来源）");
            Chk(!mapper.Contains("FixOctaveErrors"),
                "没有再往上叠「事后八度纠错」的兜底（根因修好了就不该留钝刀）");
        }

        // ---------- 区域 5.87：音色效果（变声）+ 1:1 复刻 ----------
        // 参考开源变声器常见效果集：环形调制=机器人、变调=男女声、带通=电话、
        // 位深压缩=8-bit、延迟=回声/大厅、滤波=明亮/闷。
        // 要求：每一种都**必须出声**（效果写错成静音是最容易犯的错）。
        Console.WriteLine("\n【区域5.87】音色效果（变声）");
        {
            var fake = new IceChart { SampleRate = 44100, DurationSec = 0.8 };
            fake.Notes.Add(new IceNote { Time = 0.1, Semitone = 0, PressCount = 1 });

            double basePk = 0;
            {
                var b = IceSynth.Render(fake, ice, null,
                    new IceOptions { KeepOriginal = false, IceVolume = 0.85f, IceEffect = 0 }, out double _);
                foreach (float v in b) basePk = Math.Max(basePk, Math.Abs(v));
            }
            Chk(basePk > 0.05, "效果「原声」有声音", "峰值 " + basePk.ToString("F3"));

            // ★用户要求「冰音退回不变音的版本」→ 音频通路上关掉（设置保留）。
            //   所以这里改成**直接测 ApplyEffect 本身**（函数仍然要正确，将来开回来就能用）。
            Chk(!IceSynth.FxEnabled,
                "当前版本：变声/1:1 在音频通路上是关的（用户要求，设置保留）");

            int silent = 0;
            var names = new List<string>();
            for (int fx = 1; fx < IceSynth.EffectNames.Length; fx++)
            {
                var eff = IceSynth.ApplyEffect(ice, 44100, fx);
                double pk = 0;
                foreach (float v in eff) pk = Math.Max(pk, Math.Abs(v));
                if (pk <= 0.02) { silent++; names.Add(IceSynth.EffectNames[fx] + "(" + pk.ToString("F3") + ")"); }
            }
            Chk(silent == 0, "全部 " + (IceSynth.EffectNames.Length - 1) + " 种效果（ApplyEffect 本身）都有声音",
                silent == 0 ? "共 " + IceSynth.EffectNames.Length + " 种" : string.Join(" ", names));

            Chk(Math.Abs(IceSynth.EffectPitchRatio(2) - 1.3348) < 0.01, "「女声」= 升 5 半音",
                IceSynth.EffectPitchRatio(2).ToString("F4"));
            Chk(Math.Abs(IceSynth.EffectPitchRatio(3) - 0.7071) < 0.01, "「男声」= 降 6 半音",
                IceSynth.EffectPitchRatio(3).ToString("F4"));
            Chk(IceSynth.EffectPitchRatio(0) == 1.0 && IceSynth.EffectPitchRatio(1) == 1.0,
                "「原声」「机器人」不改音高（机器人只做环形调制）");

            // ★1:1 复刻当前也被关掉（用户要求「冰音退回不变音的版本」）：
            //   即使 IceFromOriginal=true，输出也必须和不开时**完全一致**（设置保留但通路断开）。
            {
                int sr = 44100;
                var src = new float[sr];
                for (int i = 0; i < sr; i++) src[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 220.0 * i / sr));
                var ch = new IceChart { SampleRate = sr, DurationSec = 1.0 };
                ch.Notes.Add(new IceNote { Time = 0.2, Semitone = 0, PressCount = 1 });
                var on = IceSynth.Render(ch, ice, src,
                    new IceOptions { KeepOriginal = false, IceVolume = 0.85f, IceFromOriginal = true }, out double _);
                var off = IceSynth.Render(ch, ice, src,
                    new IceOptions { KeepOriginal = false, IceVolume = 0.85f, IceFromOriginal = false }, out double _);
                double pk = 0, diff = 0;
                foreach (float v in off) pk = Math.Max(pk, Math.Abs(v));
                for (int i = 0; i < Math.Min(on.Length, off.Length); i++)
                    diff = Math.Max(diff, Math.Abs(on[i] - off[i]));
                Chk(pk > 0.05, "冰音有声音", "峰值 " + pk.ToString("F3"));
                Chk(diff < 1e-6, "1:1 复刻当前被关掉（勾上也和没勾一样，设置保留）",
                    "最大差 " + diff.ToString("E2"));
            }
        }

        // ---------- 区域 5.9：多语言表 ----------
        Console.WriteLine("\n【区域5.9】多语言");
        {
            bool HasHan(string s)
            {
                foreach (char c in s) if (c >= 0x4e00 && c <= 0x9fff) return true;
                return false;
            }
            try
            {
                Loc.Lang = 0;
                Chk(Loc.T("冰谱 设置") == "冰谱 设置", "中文：原样返回");

                // 表里没有的串必须原样返回（优雅降级），不能显示成 key
                Loc.Lang = 1;
                Chk(Loc.T("这个串肯定不在表里xyz") == "这个串肯定不在表里xyz",
                    "表里没有的串原样返回（不会显示成 key）");

                // 抽查关键界面串：英文版不能残留中文
                string[] keys = {
                    "基础设置", "专业设置", "其他设置", "重置", "设置", "语言",
                    "开关与音量", "启用冰谱（关掉后完全不干预）", "冰谱音量", "音色",
                    "试听", "试播冰音层", "设置快捷键", "行为", "反馈 / 交流", "复制群号",
                    "音色效果（变声）", "原声", "机器人", "女声", "男声", "花栗鼠", "怪兽",
                    "电话", "回声", "大厅", "明亮", "闷（水下）",
                    "重置音色效果", "效果", "试听（当前效果）", "试听：", "1:1 复刻：关",
                    "1:1 复刻：开 —— 冰音会被原曲那一段替换（要重新转换才生效）",
                    "★当前版本：**变声和 1:1 复刻都未启用**（设置保留在这里，改回去只要一行）。冰音用的是原始样本。12 种变声：原声 / 机器人 / 女声 / 男声 / 花栗鼠 / 怪兽 / 电话 / 8-bit / 回声 / 大厅 / 明亮 / 闷。",
                    "音高：怎么定冰音的高低", "多押：一块砖要按几下", "多押间隔阈值",
                    "冰音听感", "时间轴与播放微调", "播放微调（立刻生效）", "转换",
                    "界面", "维护", "诊断", "重置", "全部恢复默认",
                    "已识别谱面", "正在转换冰谱…", "冰谱 出错了", "知道了", "我已知晓",
                    "冰谱 Mod 怎么用", "不再提醒（下次不弹这个）",
                };
                Loc.Lang = 1;
                int enOk = 0, enBad = 0;
                foreach (string k in keys)
                {
                    string v = Loc.T(k);
                    if (v != k && !HasHan(v)) enOk++; else enBad++;
                }
                Chk(enBad == 0, "英文：抽查的界面串全部翻译且无残留中文", enOk + "/" + keys.Length);

                Loc.Lang = 2;
                int krOk = 0;
                foreach (string k in keys) if (Loc.T(k) != k) krOk++;
                Chk(krOk >= keys.Length * 8 / 10, "韩文：抽查的界面串大部分已翻译", krOk + "/" + keys.Length);

                // 滑条读数里的单位也要跟着换
                Loc.Lang = 1;
                string ro = Loc.T("±7 半音");
                Chk(!HasHan(ro), "滑条读数里的单位会跟着翻译", ro);
                Loc.Lang = 0;
                Chk(Loc.T("±7 半音") == "±7 半音", "切回中文后单位恢复");
            }
            catch (Exception ex)
            {
                Chk(false, "多语言表能正常加载（重复 key 会在这里炸）", ex.GetType().Name + ": " + ex.Message);
            }
            finally { Loc.Lang = 0; }
        }

        // ---------- 区域 6：拒绝条件（必须结合谱面+音频） ----------
        Console.WriteLine("\n【区域6】拒绝条件");
        {
            var r = IceChartBuilder.Build(null, "x", IceWav, ffmpeg, outRoot, opt);
            Chk(!r.Ok && r.Error.Contains("音符"), "谱面为空 -> 拒绝", r.Error);
        }
        {
            // 音频缺失：默认走「只按轨道转」备用方案
            var pc0 = ChartReader.Load(charts.First(c => File.Exists(c.path)).path);
            var r0 = IceChartBuilder.Build(pc0, Path.Combine(outRoot,"missing-audio.ogg"), IceWav, ffmpeg, outRoot, opt);
            Chk(r0.Ok, "音频不存在 + 允许兜底 -> 按轨道转换成功", r0.Ok ? r0.Chart.Report : r0.Error);
            Chk(r0.Ok && !r0.Chart.UsedAudio, "兜底转换标记为「未使用音频」");
            Chk(r0.Ok && r0.Chart.OnsetCount == 0, "兜底转换不做起始点标定");

            // 关掉备用方案 -> 必须明确拒绝
            var strict = new IceOptions { ChartOnlyFallback = false };
            var r1 = IceChartBuilder.Build(pc0, Path.Combine(outRoot,"missing-audio.ogg"), IceWav, ffmpeg, outRoot, strict);
            Chk(!r1.Ok && r1.Error.Contains("备用方案"), "音频不存在 + 禁用兜底 -> 明确拒绝", r1.Error);
        }

        // ---------- 区域 7：叠加 vs 替换 ----------
        Console.WriteLine("\n\n【区域7】叠加 / 替换 两种混合模式");
        {
            // 找一个「谱面+音频」齐全的关卡
            string lv = null, lg = null;
            foreach (var c in charts)
            {
                string o = Directory.GetFiles(c.dir, "*.ogg").FirstOrDefault();
                if (o != null) { lv = c.path; lg = o; break; }
            }
            if (lv == null) { Chk(false, "找不到可用于混合测试的关卡"); }
            else
            {
                var pc = ChartReader.Load(lv);
                string baseDir = Path.Combine(outRoot, "mix_overlay");
                string repDir = Path.Combine(outRoot, "mix_replace");

                var optOv = new IceOptions { KeepOriginal = true, OriginalVolume = 1f, IceVolume = 0.6f };
                var optRp = new IceOptions { KeepOriginal = false, IceVolume = 0.6f };
                var rOv = IceChartBuilder.Build(pc, lg, IceWav, ffmpeg, baseDir, optOv);
                var rRp = IceChartBuilder.Build(pc, lg, IceWav, ffmpeg, repDir, optRp);
                Chk(rOv.Ok, "叠加模式转换成功", rOv.Ok ? rOv.Chart.Report : rOv.Error);
                Chk(rRp.Ok, "替换模式转换成功", rRp.Ok ? rRp.Chart.Report : rRp.Error);

                if (rOv.Ok && rRp.Ok)
                {
                    // 解回 WAV 做相关性分析：叠加版应当与原曲高度相关，替换版应当几乎不相关
                    string oW = Path.Combine(baseDir, "chk.wav");
                    string rW = Path.Combine(repDir, "chk.wav");
                    string sW = Path.Combine(baseDir, "orig.wav");
                    bool ok1 = Ffmpeg.ToWav(ffmpeg, Path.Combine(baseDir, "ice.ogg"), oW).Ok;
                    bool ok2 = Ffmpeg.ToWav(ffmpeg, Path.Combine(repDir, "ice.ogg"), rW).Ok;
                    bool ok3 = Ffmpeg.ToWav(ffmpeg, lg, sW).Ok;
                    Chk(ok1 && ok2 && ok3, "三份音频都能解回 WAV");

                    var ov = Wav.ReadFromFile(oW);
                    var rp = Wav.ReadFromFile(rW);
                    var og = Wav.ReadFromFile(sW);

                    double cOv = Corr(ov, og), cRp = Corr(rp, og);
                    Console.WriteLine($"    与原曲的相关度: 叠加={cOv:F4}   替换={cRp:F4}");
                    Chk(cOv > 0.60, "叠加版里能听到原曲（相关度显著）", $"corr={cOv:F4}");
                    Chk(cRp < 0.50, "替换版与原曲不相关（原曲确实被拿掉了）", $"corr={cRp:F4}");
                    Chk(cOv - cRp > 0.4, "两种模式差异显著", $"差 {cOv - cRp:F4}");

                    // 冰音层在两种模式里都要有：查第一个音符附近是否比原曲多出能量
                    int sr = 44100;
                    double n0 = pc.Notes[0].Time;
                    int a = (int)((n0 + 0.010) * sr), b = (int)((n0 + 0.090) * sr);
                    double eOv = Rms(ov, a, b), eRp = Rms(rp, a, b), eOg = Rms(og, a, b);
                    Console.WriteLine($"    第一个音符处 RMS: 原曲={eOg:F4}  叠加={eOv:F4}  替换={eRp:F4}");
                    Chk(eOv > eOg, "叠加版在该处比原曲更响（冰音叠上去了）");
                    Chk(eRp > 0.005, "替换版在该处仍有声音（冰音在）");

                    // 叠加版不能削顶失真
                    double pk = 0; foreach (float v in ov) pk = Math.Max(pk, Math.Abs(v));
                    Chk(pk <= 1.001, "叠加版没有超出 0dB（不会削顶失真）", $"峰值 {pk:F4}");
                }
            }
        }

        // ---------- 汇总 ----------
        Console.WriteLine("\n=== 汇总 ===");
        Console.WriteLine($"通过 {pass} 项，失败 {fail} 项");
        foreach (var f in failures) Console.WriteLine("  失败: " + f);
        return fail == 0 ? 0 : 1;
    }
}
