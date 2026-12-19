using System;
using System.Collections.Generic;

namespace BingChart
{
    public class IceOptions
    {
        public float Volume = 0.85f;         // 总输出音量（最后统一乘一次）

        // ★ 混合方式：默认「叠加」——原曲保留，冰音盖在上面
        //   false = 替换，新文件里只有冰音
        public bool KeepOriginal = true;
        public float OriginalVolume = 1.00f;   // 原曲那一层的音量
        public float IceVolume = 0.60f;        // 冰音那一层的音量（用户定的 60%）

        // ★ 冰音裁短：样本本身 280ms，但大部分是拖尾。相邻音符 70% 会重叠 → 糊成一片。
        //   裁短后上一个响完下一个才来，就能听出一个个点。0 = 不裁。
        public double IceLengthMs = 120;

        /// <summary>用户手动微调：把冰音整体前后挪（秒）。正=冰音更晚。</summary>
        public double ExtraOffsetSec = 0;

        // ★ 密集段落自适应降音量：一秒内音符越多，单个冰音越轻，避免堆成噪声。
        //   0 表示关闭补偿，正值越大压制越强。
        public double DensityCompensation = 0.5;
        public double AttackAlignSec = -1;    // <0 = 自动检测冰音 attack
        public double SearchSec = 0.25;

        public int ClusterMode;        // 0 突出首音，1 合成一声，2 逐砖发声
        public bool PressPitch = true;
        public double PressSemitone2 = 2.0;
        public double PressSemitone3 = 3.0;
        public double PressSemitone4 = 4.0;

        // ★ 音高规则（用户指定）：
        //   在小球到砖块那一刻，截取原曲那一小段的音高；以「开头部分」的音高作为基准音，
        //   比基准高就升调、低就降调 —— 这样冰音就跟着旋律的起伏走。
        public bool PitchRelativeToOpening = true;
        public bool ConcertPitch;
        public bool ReferenceTuning = false; // 可选的偏低音域，默认保留玩家原来的连续映射
        public int PitchWindowSamples = 4096;
        public double PitchLowHz = 55;
        public double PitchHighHz = 1400;
        public double PitchLowPassHz = 0;
        public double PitchCompress = 9.0; // 原曲每八度映射的半音数
        public double PitchMaxSemitone = 12.0;
        public double OpeningSeconds = 0.08;      // 用开头百分之几的时长当基准音

        // 旧的「匀速段跟音频」：实测会让音高乱飘，默认关
        public bool UseAudioPitchInConstant = false;
        public double ConstantAudioWeight = 0.90;
        public double ConstantChartWeight = 0.10;
        public double ConstantMaxShift = 2.0;

        // 多押判定（按真实 BPM 分档）
        public bool MultiTapUseAudio = true;
        /// <summary>
        /// ★已经拿到游戏自己标的 tapsNeeded 时置 true：**不要再用毫秒间隔启发式**。
        /// 游戏的判定是权威的；启发式会在很多谱面上大量误判（实测能误标 30% 的音符 → 全都加 +2 半音 → 音高一片乱）。
        /// </summary>
        public bool MultitapFromGame = false;
        /// <summary>
        /// 可选的「多押间隔阈值」（毫秒）。**默认 0 = 不做多押加成。**
        ///
        /// 为什么默认关掉（实测数据）：
        ///   5.7 万个真实砖间隔里，&lt;=40ms 的占 **20%**；
        ///   但其中「几乎不转（neededAngle &lt; 5°，才是真正的同一位置双押）」的只有 **0.34%**；
        ///   其余全是**高 BPM 的密集段落**（need 15~40° @ BPM 320~640 → 15~40ms），
        ///   那是**快速连打**，不是双押砖。
        ///   按 40ms 判会把这 20% 全当成双押、每个加 +2 半音 → **旋律音高被搅乱**（用户听到的"乱"）。
        ///
        /// 而游戏自己标的 `scrFloor.tapsNeeded` 才是权威答案（自制谱里几乎永远是 1），
        /// 所以正常路径直接用游戏的；这个滑条只在退回离线时才会用到。
        /// 想自己试就调到 1~10ms（比较安全）；调到 40 以上会明显听到音高变乱。
        /// </summary>
        public double MultiTapGapMs = 0.0;
        /// <summary>一串连着的近间隔最多算到几押（对应 双押/三押/四押 三个半音设置）。</summary>
        public int MultiTapMaxCluster = 4;

        public bool ChartOnlyFallback = true;
        public double OnsetSensitivity = 1.0;
        /// <summary>★音色效果（变声）。下标见 IceSynth.EffectNames，0 = 原声。</summary>
        public int IceEffect = 0;
        /// <summary>★1:1 复刻：不用冰音样本，直接把**原曲那一小段**当冰音（不再变调）。</summary>
        public bool IceFromOriginal = false;
        public double OnsetHop = 512;
        public double OnsetWin = 1024;
        public double OnsetMinGap = 0.040;
        public int OggQuality = 4;
        public double DurationTailSec = 2.0;
        /// <summary>原曲播放头与游戏时刻表之间的起点差，单位为秒。</summary>
        public double PitchTimeShiftSec = 0.0;
        /// <summary>时间轴来源标签（写进报告）。</summary>
        public string TimelineLabel = "离线解析 .adofai";
        /// <summary>
        /// ★用了游戏自带的逐砖时刻表时置 true：**不要再做「按音频重标定」**。
        /// 因为那些时刻已经是游戏算好的绝对时刻，再按音频起始点去挪一遍反而会把它挪歪
        /// （音频起始点 ≠ 砖块时刻，这是之前反复踩的坑）。
        /// </summary>
        public bool SkipAudioCalibration = false;
        /// <summary>
        /// ★时间轴来自游戏时刻表时置 true：**测音高的取样偏移直接拿音频起始点现标**
        /// （用游戏那套精确的相对时刻去和原曲的起始点对齐，只有一个未知数 —— 常数偏移）。
        /// 这样音高取样也不依赖离线时间轴，整条链路彻底独立。
        /// </summary>
        public bool PitchShiftFromOnsets = false;

        /// <summary>进度上报：参数是「这一步在干嘛」和 0~1 的总进度。mod 用它画实时卡片。</summary>
        public Action<string, float> Progress;
        public Func<bool> Canceled;
    }

    public class IceNote
    {
        public double Time;
        public double Semitone;
        public int PressCount;
        public int GroupSize, GroupIndex;
        public float PulseGain;
        public bool ConstantSegment;
        public bool FromAudio;
        public double AudioHz;
        public double NeededAngle;
        public double Bpm;
    }

    public class IceChart
    {
        public string SongKey = "";
        public string SongTitle = "";
        public int SampleRate = 44100;
        public int IceSampleRate = Dsp.Rate;
        public double DurationSec;
        public List<IceNote> Notes = new List<IceNote>();
        public double CalibOffsetSec;
        /// <summary>时间轴是从哪来的（写进报告，方便一眼看出有没有用上游戏自带的时刻表）。</summary>
        public string TimelineSource = "离线解析 .adofai";
        public double SampleShift;
        public double AudioOrigin;
        public double InstrumentHz;
        public double RefHz;          // 基准音（开头部分的中位音高）
        /// <summary>音高诊断（写进报告，用来判断「音的高低」准不准）。</summary>
        public string PitchInfo = "";
        public string PitchStages = "";
        /// <summary>最可疑的几处「向上跳」（多半是八度/谐波误检），带时间戳，方便定位到曲子哪一段。</summary>
        public string PitchJumps = "";
        public int OnsetCount;
        public int MatchedNotes;
        public int ConstantNotes, PulseRuns, PulseNotes;
        public int MultiNotes;
        public int CloseGroups, CloseFollowers, RaisedGroups, BassOctaves;
        public int MaxPress;
        public bool UsedAudio;
        public string Report = "";
    }

    public class BuildResult
    {
        public bool Ok;
        public string Error;
        public IceChart Chart;
    }
}
