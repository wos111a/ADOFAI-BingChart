using System;
using System.Text;
using System.Globalization;

namespace BingChart
{
    public class Config
    {
        public bool Enabled = true;
        public bool Snow = true;
        // 只对需要重新生成纯冰轨的设置做快照。音量、语言等实时选项不影响此状态。
        public Config Snapshot() => (Config)MemberwiseClone();
        public bool SameTrack(Config b)
        {
            return b != null && ClusterMode == b.ClusterMode && PressPitch == b.PressPitch && PitchRelative == b.PitchRelative && ConcertPitch == b.ConcertPitch && ReferenceTuning == b.ReferenceTuning
                && PitchCompress == b.PitchCompress && PitchMaxSemitone == b.PitchMaxSemitone
                && PitchLowHz == b.PitchLowHz && PitchHighHz == b.PitchHighHz && OpeningPercent == b.OpeningPercent
                && IceFile == b.IceFile && IceLengthMs == b.IceLengthMs && DensityCompensation == b.DensityCompensation
                && ExtraOffsetMs == b.ExtraOffsetMs && ChartOnlyFallback == b.ChartOnlyFallback
                && TailSeconds == b.TailSeconds && OnsetSensitivity == b.OnsetSensitivity
                && PressSemitone2 == b.PressSemitone2 && PressSemitone3 == b.PressSemitone3
                && PressSemitone4 == b.PressSemitone4 && MultiTapGapMs == b.MultiTapGapMs
                && MultiTapMaxCluster == b.MultiTapMaxCluster && MultiTapUseAudio == b.MultiTapUseAudio;
        }
        public float Volume = 0.85f;
        // ★ 混合方式：true=叠加（原曲保留+冰音），false=替换（只有冰音）。默认叠加
        public bool MixOverlay = true;
        public float OriginalVolume = 0.60f;      // ★默认 60%（用户定的）
        public float IceVolume = 1.50f;           // ★默认 150%（用户定的）
        // 专业设置
        public float IceLengthMs = 120f;          // 冰音裁到多长（0=不裁）
        public float DensityCompensation = 0.5f;  // 密集段落降音量强度
        public float ExtraOffsetMs = 0f;          // 对齐微调（转换时用，改了要重新转换）
        public float PlaybackOffsetMs = 0f;       // 播放微调（边听边调，不用重新转换）
        // 音高（相对开头基准音）
        public bool PitchRelative = true;
        public bool ConcertPitch = true;
        public bool ReferenceTuning = false;
        public float PitchCompress = 9.0f;       // ★默认 9（用户试听后觉得 9 更像原曲旋律）
        public float PitchMaxSemitone = 12.0f;   // ★必须和压缩配套：压缩 9 配上限 7 会夹住 15.9% 的音
        public float PitchLowHz = 55f;            // ★55：pyin 常给出 62Hz 基频，卡 70 够不着
        public float PitchHighHz = 1400f;
        public float OpeningPercent = 8f;         // 用开头百分之几当基准
        public string IceFile = "冰.wav";
        /// <summary>★音色效果（变声）下标，见 IceSynth.EffectNames。0 = 原声。</summary>
        public int IceEffect = 0;
        /// <summary>★1:1 复刻：不用冰音样本，直接把原曲那一小段当冰音（不变调）。</summary>
        public bool IceFromOriginal = false;
        public string HotkeyMain = "LeftControl";
        public string HotkeySub = "Tab";
        public int LangIndex = 0;                 // 0中文 1English 2한국어

        public bool AutoSwitch = true;           // 转完自动切冰谱
        // ★首次操作提示已按用户要求删除（连那个永久关闭的勾选框一起），所以这里不再有对应开关。

        public int ClusterMode;
        public bool PressPitch;
        public float PressSemitone2 = 2f;
        public float PressSemitone3 = 3f;
        public float PressSemitone4 = 4f;
        public bool UseConstantSegmentPitch = true;
        public float ConstantAudioWeight = 0.90f;
        public float ConstantMaxShift = 2f;

        public bool MultiTapUseAudio = true;
        /// <summary>★多押主判据：相邻两砖间隔小于这个毫秒数就算"几乎同时按两下"。默认关闭。</summary>
        public float MultiTapGapMs = 0f;     // 0 = 不做多押加成（默认，见 IceOptions 里的说明）
        public int MultiTapMaxCluster = 4;      // 最多算到几押

        public bool ChartOnlyFallback = true;    // 无音频时只按轨道转
        public float TailSeconds = 2f;
        public float OnsetSensitivity = 1f;

        public IceOptions ToOptions()
        {
            return new IceOptions
            {
                Volume = this.Volume,
                ClusterMode = this.ClusterMode,
                PressPitch = this.PressPitch,
                PressSemitone2 = this.PressSemitone2,
                PressSemitone3 = this.PressSemitone3,
                PressSemitone4 = this.PressSemitone4,
                UseAudioPitchInConstant = this.UseConstantSegmentPitch,
                ConstantAudioWeight = this.ConstantAudioWeight,
                ConstantMaxShift = this.ConstantMaxShift,
                DurationTailSec = this.TailSeconds,
                ChartOnlyFallback = this.ChartOnlyFallback,
                MultiTapUseAudio = this.MultiTapUseAudio,
                MultiTapGapMs = this.MultiTapGapMs,
                MultiTapMaxCluster = this.MultiTapMaxCluster,
                OnsetSensitivity = this.OnsetSensitivity,
                KeepOriginal = this.MixOverlay,
                OriginalVolume = this.OriginalVolume,
                IceVolume = this.IceVolume,
                IceLengthMs = this.IceLengthMs,
                IceEffect = this.IceEffect,
                IceFromOriginal = this.IceFromOriginal,
                DensityCompensation = this.DensityCompensation,
                ExtraOffsetSec = this.ExtraOffsetMs / 1000.0,
                PitchRelativeToOpening = this.PitchRelative,
                ConcertPitch = this.ConcertPitch && this.PitchRelative && !this.ReferenceTuning,
                ReferenceTuning = this.ReferenceTuning,
                PitchCompress = this.PitchCompress,
                PitchMaxSemitone = this.PitchMaxSemitone,
                PitchLowHz = this.PitchLowHz,
                PitchHighHz = this.PitchHighHz,
                OpeningSeconds = this.OpeningPercent / 100.0,
            };
        }

        public static Config Read(string text, out int firstRun)
        {
            var j = Json.Parse(text);
            if (j == null || j.K != JVal.Kind.Obj) throw new FormatException("config.json");
            var cfg = new Config();
            cfg.MixOverlay = Bool(j.Get("mixOverlay"), cfg.MixOverlay);
            cfg.Snow = Bool(j.Get("snow"), cfg.Snow);
            cfg.Enabled = Bool(j.Get("enabled"), cfg.Enabled);
            cfg.Volume = (float)(j.Get("volume")?.NumOr(cfg.Volume) ?? cfg.Volume);
            cfg.IceVolume = (float)(j.Get("iceVolume")?.NumOr(cfg.IceVolume) ?? cfg.IceVolume);
            cfg.OriginalVolume = (float)(j.Get("originalVolume")?.NumOr(cfg.OriginalVolume) ?? cfg.OriginalVolume);
            cfg.IceFile = (j.Get("iceFile")?.StrOr(cfg.IceFile) ?? cfg.IceFile);
            cfg.IceEffect = (int)(j.Get("iceEffect")?.NumOr(cfg.IceEffect) ?? cfg.IceEffect);
            cfg.IceFromOriginal = Bool(j.Get("iceFromOriginal"), cfg.IceFromOriginal);
            cfg.IceLengthMs = (float)(j.Get("iceLenMs")?.NumOr(cfg.IceLengthMs) ?? cfg.IceLengthMs);
            cfg.DensityCompensation = (float)(j.Get("densityComp")?.NumOr(cfg.DensityCompensation) ?? cfg.DensityCompensation);
            cfg.ExtraOffsetMs = (float)(j.Get("offsetMs")?.NumOr(cfg.ExtraOffsetMs) ?? cfg.ExtraOffsetMs);
            cfg.PlaybackOffsetMs = (float)(j.Get("playOffsetMs")?.NumOr(cfg.PlaybackOffsetMs) ?? cfg.PlaybackOffsetMs);
            cfg.ConcertPitch = Bool(j.Get("concertPitch"), true);
            cfg.ReferenceTuning = Bool(j.Get("referenceTuning"), cfg.ReferenceTuning);
            cfg.PitchRelative = Bool(j.Get("pitchRel"), cfg.PitchRelative);
            cfg.PitchCompress = (float)(j.Get("pitchComp")?.NumOr(cfg.PitchCompress) ?? cfg.PitchCompress);
            cfg.PitchMaxSemitone = (float)(j.Get("pitchMax")?.NumOr(cfg.PitchMaxSemitone) ?? cfg.PitchMaxSemitone);
            cfg.PitchLowHz = (float)(j.Get("pitchLo")?.NumOr(cfg.PitchLowHz) ?? cfg.PitchLowHz);
            cfg.PitchHighHz = (float)(j.Get("pitchHi")?.NumOr(cfg.PitchHighHz) ?? cfg.PitchHighHz);
            cfg.OpeningPercent = (float)(j.Get("pitchOpenPct")?.NumOr(cfg.OpeningPercent) ?? cfg.OpeningPercent);
            cfg.HotkeyMain = (j.Get("hotkeyMain")?.StrOr(cfg.HotkeyMain) ?? cfg.HotkeyMain);
            cfg.HotkeySub = (j.Get("hotkeySub")?.StrOr(cfg.HotkeySub) ?? cfg.HotkeySub);
            cfg.LangIndex = (int)(j.Get("lang")?.NumOr(cfg.LangIndex) ?? cfg.LangIndex);
            cfg.AutoSwitch = Bool(j.Get("autoSwitch"), cfg.AutoSwitch);
            cfg.PressSemitone2 = (float)(j.Get("press2")?.NumOr(cfg.PressSemitone2) ?? cfg.PressSemitone2);
            cfg.PressSemitone3 = (float)(j.Get("press3")?.NumOr(cfg.PressSemitone3) ?? cfg.PressSemitone3);
            cfg.PressSemitone4 = (float)(j.Get("press4")?.NumOr(cfg.PressSemitone4) ?? cfg.PressSemitone4);
            cfg.UseConstantSegmentPitch = Bool(j.Get("constantPitch"), cfg.UseConstantSegmentPitch);
            cfg.ConstantAudioWeight = (float)(j.Get("constantAudioW")?.NumOr(cfg.ConstantAudioWeight) ?? cfg.ConstantAudioWeight);
            cfg.ConstantMaxShift = (float)(j.Get("constantMaxShift")?.NumOr(cfg.ConstantMaxShift) ?? cfg.ConstantMaxShift);
            cfg.ClusterMode = Math.Max(0,Math.Min(2,j.Get("clusterMode")?.IntOr(0) ?? 0));
            // 旧版手调过多押加成或主动启用间隔判定时延续原选择。
            cfg.PressPitch = Bool(j.Get("pressPitch"), cfg.PressSemitone2!=2 || cfg.PressSemitone3!=3 ||
                cfg.PressSemitone4!=4 || (j.Get("mtGapMs")?.NumOr(0) ?? 0)>0);
            cfg.MultiTapUseAudio = Bool(j.Get("mtAudio"), cfg.MultiTapUseAudio);
            cfg.MultiTapGapMs = (float)(j.Get("mtGapMs")?.NumOr(cfg.MultiTapGapMs) ?? cfg.MultiTapGapMs);
            cfg.MultiTapMaxCluster = (int)(j.Get("mtMaxCluster")?.NumOr(cfg.MultiTapMaxCluster) ?? cfg.MultiTapMaxCluster);
            cfg.ChartOnlyFallback = Bool(j.Get("chartOnly"), cfg.ChartOnlyFallback);
            cfg.TailSeconds = (float)(j.Get("tail")?.NumOr(cfg.TailSeconds) ?? cfg.TailSeconds);
            cfg.OnsetSensitivity = (float)(j.Get("onsetSens")?.NumOr(cfg.OnsetSensitivity) ?? cfg.OnsetSensitivity);
            firstRun = (int)(j.Get("firstRun")?.NumOr(0) ?? 0);
            cfg.Volume = Math.Max(0, Math.Min(1, cfg.Volume));
            if (cfg.LangIndex < 0 || cfg.LangIndex > 2) cfg.LangIndex = 0;
            return cfg;
        }

        static bool Bool(JVal value, bool fallback)
        {
            return value != null && value.K == JVal.Kind.Bool ? value.B : fallback;
        }

        public string Serialize(int firstRun)
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            B(sb, "enabled", this.Enabled);
            B(sb, "snow", this.Snow);
            B(sb, "mixOverlay", this.MixOverlay);
            N(sb, "volume", this.Volume);
            N(sb, "iceVolume", this.IceVolume);
            N(sb, "originalVolume", this.OriginalVolume);
            S(sb, "iceFile", this.IceFile);
            N(sb, "iceEffect", this.IceEffect);
            B(sb, "iceFromOriginal", this.IceFromOriginal);
            N(sb, "iceLenMs", this.IceLengthMs);
            N(sb, "densityComp", this.DensityCompensation);
            N(sb, "offsetMs", this.ExtraOffsetMs);
            N(sb, "playOffsetMs", this.PlaybackOffsetMs);
            B(sb, "pitchRel", this.PitchRelative);
            B(sb, "concertPitch", this.ConcertPitch);
            B(sb, "referenceTuning", this.ReferenceTuning);
            N(sb, "pitchComp", this.PitchCompress);
            N(sb, "pitchMax", this.PitchMaxSemitone);
            N(sb, "pitchLo", this.PitchLowHz);
            N(sb, "pitchHi", this.PitchHighHz);
            N(sb, "pitchOpenPct", this.OpeningPercent);
            S(sb, "hotkeyMain", this.HotkeyMain);
            S(sb, "hotkeySub", this.HotkeySub);
            N(sb, "lang", this.LangIndex);
            B(sb, "autoSwitch", this.AutoSwitch);
            N(sb, "press2", this.PressSemitone2);
            N(sb, "press3", this.PressSemitone3);
            N(sb, "press4", this.PressSemitone4);
            B(sb, "constantPitch", this.UseConstantSegmentPitch);
            N(sb, "constantAudioW", this.ConstantAudioWeight);
            N(sb, "constantMaxShift", this.ConstantMaxShift);
            B(sb, "mtAudio", this.MultiTapUseAudio);
            N(sb, "clusterMode", this.ClusterMode);
            B(sb, "pressPitch", this.PressPitch);
            N(sb, "mtGapMs", this.MultiTapGapMs);
            N(sb, "mtMaxCluster", this.MultiTapMaxCluster);
            B(sb, "chartOnly", this.ChartOnlyFallback);
            N(sb, "tail", this.TailSeconds);
            N(sb, "onsetSens", this.OnsetSensitivity);
            sb.Append("  \"firstRun\": ").Append(firstRun).Append("\n}");
            return sb.ToString();
        }

        static void B(StringBuilder sb, string k, bool v) { sb.Append("  \"").Append(k).Append("\": ").Append(v ? "true" : "false").Append(",\n"); }
        static void N(StringBuilder sb, string k, float v) { sb.Append("  \"").Append(k).Append("\": ").Append(v.ToString("0.###", CultureInfo.InvariantCulture)).Append(",\n"); }
        static void N(StringBuilder sb, string k, int v) { sb.Append("  \"").Append(k).Append("\": ").Append(v).Append(",\n"); }
        static void S(StringBuilder sb, string k, string v)
        { sb.Append("  \"").Append(k).Append("\": \"").Append((v ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"")).Append("\",\n"); }

    }
}
