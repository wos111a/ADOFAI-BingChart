# -*- coding: utf-8 -*-
"""冰谱 Mod 静态自检：每个区域、每个文件逐项核对。
和 tests/ 的运行时测试互补 —— 这里查文件/清单/DLL/文档/部署一致性。"""
import hashlib, json, os, re, sys, zipfile

MOD = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
GAME = os.path.join(os.getenv("BINGCHART_GAME") or r"D:\SteamLibrary\steamapps\common\A Dance of Fire and Ice", "Mods", "冰谱Mod")
ok = fail = 0
bad = []

def chk(cond, label, extra=""):
    global ok, fail
    if cond:
        ok += 1
        print(f"    [OK] {label} {extra}")
    else:
        fail += 1
        bad.append(label + " " + extra)
        print(f"    [NG] {label} {extra}")

def md5(p):
    return hashlib.md5(open(p, "rb").read()).hexdigest()

print("=== 静态自检 ===")

# ---- 区域 A：文件齐备 ----
print("【A】文件齐备")
must = ["Info.json", "BingChart.dll", "README.md", "安装说明.md", "CHANGELOG.md",
        "audio/冰.wav", "src/BingChart.csproj", "src/BingChartMod.cs", "src/Overlay.cs",
        "src/core/Json.cs", "src/core/Wav.cs", "src/core/Chart.cs", "src/core/Dsp.cs",
        "src/core/MelodyTrack.cs", "src/core/Config.cs", "src/core/LevelFiles.cs",
        "src/core/ChartReport.cs", "src/core/IceChartBuilder.cs", "src/core/IceSynth.cs",
        "src/core/PitchMapper.cs", "tests/PitchTests.cs", "src/LevelWatch.cs", "src/core/LeadVoice.cs", "src/core/ChartSession.cs",
        "src/core/IceChart.cs", "src/core/GameTimeline.cs", "src/core/Loc.cs",
        "src/core/MusicClockAlign.cs",
        "tests/BingChart.Tests.csproj", "tests/Program.cs", "tests/deploy.sh", ".gitignore"]
must += ["tests/editor/"+f for f in ["Editor.Tests.csproj", "Program.cs", "StandIns.cs"]]
must += ["tests/library/Library.Tests.csproj", "tests/library/Program.cs", "src/core/StrikeGroups.cs","src/core/PulseRuns.cs","tests/synth_ice.py"]
ui_files = ["Canvas.cs","Controls.cs","Pages.cs","TuningDemo.cs","GameState.cs","UnityCanvas.cs"]
must += ["src/ui/"+file for file in ui_files]+["tests/ui/Studio.Tests.csproj","tests/ui/Program.cs","tests/verify.ps1","tests/deploy.ps1"]
for f in must:
    p = os.path.join(MOD, f.replace("/", os.sep))
    chk(os.path.exists(p) and os.path.getsize(p) > 0, f, f"{os.path.getsize(p) if os.path.exists(p) else 0}B")


# ---- 区域 B：Info.json ----
print("【B】Info.json 清单")
info = json.load(open(os.path.join(MOD, "Info.json"), encoding="utf-8-sig"))
chk(info.get("Id") == "BingChart", "Id = BingChart", info.get("Id"))
chk(info.get("Author") == "By wos111(机人)", "Author = By wos111(机人)", info.get("Author"))
chk(info.get("Version") == "1.1", "Version = 1.1", info.get("Version"))
chk(info.get("AssemblyName") == "BingChart.dll", "AssemblyName 与 DLL 名一致", info.get("AssemblyName"))
chk(info.get("EntryMethod") == "BingChart.ModMain.Load", "EntryMethod 正确", info.get("EntryMethod"))
chk("ADOFAI-BingChart" in (info.get("Repository") or ""), "Repository 指向新仓库", info.get("Repository"))
chk("ADOFAI-BingChart" in (info.get("HomePage") or ""), "HomePage 指向新仓库", info.get("HomePage"))

# ---- 区域 C：DLL 内容 ----
print("【C】BingChart.dll")
raw = open(os.path.join(MOD, "BingChart.dll"), "rb").read()
def has(s): return s.encode("utf-16-le") in raw or s.encode("utf-8") in raw
for s in ["BingChart", "ModMain", "Overlay", "ChartReader", "IceChartBuilder", "IceSynth",
          "PitchMapper", "Config", "LevelFiles", "ChartReport", "Dsp", "MelodyTrack", "Fft", "Wav", "Json", "MusicClockAlign", "GetOpenFileNameW"]:
    if s == "GetOpenFileNameW":
        continue
    chk(has(s), "DLL 含类型/符号 " + s)
for s in ["按 ", "开始转换", "冰谱 Mod 怎么用", "知道了", "冰谱播放中",
          "levelPath", "levelData", "scrConductor", "ice.wav", "BingChart_Hook",
          "ComboDown", "IsModifier", "songposition_minusi", "ice_only.wav"]:
    chk(has(s), "DLL 含字符串 " + s)
chk(b"0Harmony" not in raw, "不依赖 Harmony")
chk(b"comdlg32" not in raw, "不含旧的文件选择框 P/Invoke（新设计已去掉）")

# ---- 区域 D：文档 ----
print("【D】文档")
rd = open(os.path.join(MOD, "README.md"), encoding="utf-8").read()
ins = open(os.path.join(MOD, "安装说明.md"), encoding="utf-8").read()
cl = open(os.path.join(MOD, "CHANGELOG.md"), encoding="utf-8").read()
for name, doc in (("README", rd), ("安装说明", ins), ("CHANGELOG", cl)):
    chk("By wos111(机人)" in doc, f"{name} 标注作者")
    chk("1.1" in doc, f"{name} 标注版本 1.1")
    chk("🧊" in doc, f"{name} 含 🧊 emoji")
for k in ["Ctrl", "Tab", "angleData", "pathData", "entryTime", "tapsNeeded", "ice_only.wav", "Player.log",
          "多押间隔阈值", "试播冰音层", "播放微调", "升降幅度", "YIN", "PITCH=", "693813779"]:
    chk(k in rd, f"README 提到 {k}")
chk("替换播放的 AudioClip" not in rd and "直接替换" not in rd,
    "README 不再宣传「替换游戏 AudioClip」这种已经废掉的方案")
chk("entryTime" in cl and "tapsNeeded" in cl, "CHANGELOG 记录了「时间轴读游戏自带时刻表」")
chk("倒流" in cl or "278" in cl, "CHANGELOG 记录了中旋时刻倒流这个 bug")

# ---- 区域 E：核心算法关键行还在 ----
print("【E】核心算法关键实现")
ch = open(os.path.join(MOD, "src", "core", "Chart.cs"), encoding="utf-8").read()
chk("case '!': return 999" in ch, "pathData 三角块 ! = 999")
chk("startAngle" in ch and "180.0 + ang" in ch, "startAngle 初值 180 且按 180+angle 更新")
chk("need / 180.0 * 60000.0 / Math.Max(1e-9, bpm[i])" in ch, "ms = neededAngle/180*60000/bpm（带除零保护）")
chk("if (setBpm[i] < 0) cur = cur * (-setBpm[i]);" in ch, "Multiplier 乘当前 bpm")
chk('a.Get("floor")?.IntOr(-1)' in ch, "floor 用 Get().IntOr() 取值（不是对象本身）")
ds = open(os.path.join(MOD, "src", "core", "Dsp.cs"), encoding="utf-8").read()
chk("CalibrateOffset" in ds and "Tol = 0.025" in ds, "偏移标定最大化 25ms 命中率")
chk("DetectAttack" in ds, "冰音 attack 自动检测")
# ★v1.0.3 最终版：基频检测 = YIN（见下面那段说明）。
#   历史：未归一化自相关 → 归一化自相关 → YIN。前两版都被真实关卡证伪。
# ★★ v1.0.3 第二次大改：估计器换成 YIN。
#   用 librosa.pyin 当参照量化：旧实现（归一化自相关+频谱选峰）真实关卡中位误差 700 音分，
#   YIN 只有 6.3 音分。别再退回自相关那一套。
chk("YIN" in ds and "dp[tau] = run > 1e-12 ? d * tau / run : 1.0" in ds,
    "PitchAt 用 YIN（差值函数 + 累积均值归一化）")
chk("cum[W - tau] + (total - cum[tau]) - 2.0 * fre[tau]" in ds,
    "差值函数两个能量项写对（写错所有纯正弦会偏高 7~15%）")
# ★YIN step6（邻帧平滑）：参考实现 sphinxbase yin.c 里的一步，一开始漏了
# ★YIN step6（邻帧平滑）：**不要接进来**。合成基准实测会把干净旋律抹平
#   （110~220Hz：不做 8.7 音分 0/10 错；做了 892 音分 8/10 错）。
chk("PitchNearLag" in ds and "PitchDetail" in ds, "Dsp 里保留了逐帧分析接口")
chk("cum[n2] * (total - cum[lag])" not in ds, "旧的归一化自相关写法已删")
chk("public static void Inverse" in ds, "Fft 有逆变换（自相关走维纳-辛钦，否则 O(W·win) 太慢）")
chk("best < 0.30 * zero" not in ds, "旧的未归一化自相关写法已删干净")
def core(name):
    with open(os.path.join(MOD, "src", "core", name + ".cs"), encoding="utf-8") as stream:
        return stream.read()

mt = core("MelodyTrack")
ic = "\n".join(core(name) for name in ("IceChart", "IceChartBuilder", "ChartReport", "IceSynth", "PitchMapper"))
chk("Fft.Forward" in mt and "windowEnergy" in mt, "频谱峰分析和弱信号过滤")
chk("Math.Min(c.H3, h1)" in mt and "SelectPath" in mt, "泛音限权和旋律路径选择")
chk("gap + 0.010" in mt and "Math.Max(0.020" in mt, "按相邻砖间隔调节分析窗")
chk("PickLag" in ds and "corr > -0.5 && corr < 0.5" in ds, "YIN 对照算法的插值范围")
chk("PitchMapper.Apply" in ic and "MelodyTrack.Track" in ic, "转换路径使用旋律跟踪器")
chk("PITCHSTAGES=" in ic and "ReferenceTuning" in ic, "诊断报告包含分阶段音程")
chk("sourceIndex = i * ratio" in ic and "PitchRatio(note.Semitone)" in ic and "chart.IceSampleRate / sr" in ic,
    "升降调和采样率换算共用一个重采样步长")
chk("IceSynth.LiveGain" in ic and "IceSynth.RenderLayer" in ic, "游戏轨保留音量余量")
chk("SongFilename" in ch and "LevelFiles" in core("LevelFiles"), "谱面音轨声明与选曲模块")
# ★★ 音高真值矩阵：24 组（3 音域 × 4 砖间距 × 干净/鼓+贝斯）。
#   为什么必须守住：单点通过说明不了任何事。之前拿着一份「和 pyin 吻合到 6 音分」
#   的报告以为搞定了，实际每个音测的都是上一块砖的音高（pyin 也是居中窗，两边一起错）。
#   **只有音高真值完全已知的合成信号骗不了人。**
pt = open(os.path.join(MOD, "tests", "Program.cs"), encoding="utf-8").read()
chk("音高真值矩阵跑满 24 组" in pt,
    "音高真值矩阵存在（3 音域 × 4 间距 × 干净/鼓+贝斯，不是只有一档）")
chk("12 组干净旋律全部 0 错" in pt,
    "★守住「窗从砖块时刻起」这个修复：干净旋律必须全对，不许回退")
chk("锁到低八度" in pt and "octLock" in pt,
    "★「有贝斯时锁到低八度」这个已知缺陷被量化了（改动行为必须重新评估）")
chk("PitchWindowSamples = 4096" in ic and "PitchLowHz = 55" in ic,
    "默认窗 4096 / 下限 55Hz（2048 放不下低音、70Hz 够不着 62Hz 的基频）")
chk("!useAudio && !opt.ChartOnlyFallback" in ic, "显式关闭无音频备用方案时拒绝缺失音频")
chk("ice.ogg" in ic, "导出 ice.ogg")
chk("reject" in ic.lower() or "拒绝" in ic or "Error" in ic, "不合格时拒绝产出")
chk("FixOctaveErrors" not in ic, "没有留「事后八度纠错」那种钝刀兜底")
chk("PitchInfo" in ic and "PITCH=" in ic, "报告里有音高诊断（半音范围 / 触顶比例）")
chk("PITCHJUMPS" in ic and "PitchJumps" in ic,
    "报告里有「整段偏高」定位（报砖块号，方便找「有一段全高音」）")
chk("PitchLowPassHz = 0" in ic,
    "测基频前的低通默认关（实测低通反而让跳变从 34 处增到 41 处，还会跳到量程边界）")
# ★压缩和上限是配套的：压缩 9 配上限 7 会把 15.9% 的音夹在上下限上（用户实测报告）
chk("PitchCompress = 9.0" in ic and "PitchMaxSemitone = 12.0" in ic,
    "音高默认 压缩 9 + 上限 12（配套）")
chk("TileIndex + 1" in ic, "PITCHJUMPS 报「第几块砖」（用户说时间对照不上）")
md = open(os.path.join(MOD, "src", "BingChartMod.cs"), encoding="utf-8").read()
md += core("Config")
with open(os.path.join(MOD,"src","LevelWatch.cs"),encoding="utf-8") as stream:
    md += stream.read()
chk('WatchLevel();' in md and md.index('DetectLevel();') < md.index('PollConversion();')
    and 'UnloadTrack();' in md and '"pausedInPlayMode"' in md and 'SessionChange.ReplaceChart' in md,
    "先检查编辑器当前谱与试玩状态，再处理转换")
chk('ReferenceEquals(data, levelData)' in core('ChartSession') and 'SessionChange.StopPlay' in core('ChartSession'),
    "区分换谱与结束试玩")
chk('LeadVoice.Track' in core('PitchMapper') and 'LeadVoice.SamplePitch' in core('IceChartBuilder') and
    'concertPitch' in core('Config') and 'Power(mono,side' in core('LeadVoice'), "立体声原调跟奏已接入实际转换")
with open(os.path.join(MOD,"src","ui","GameState.cs"), encoding="utf-8") as stream:
    md += stream.read()
chk("job.Discard = true" in md and "PollConversion()" in md and "ReleaseOutput(job.Directory)" in md,
    "退出关卡时丢弃未完成的转换")
chk("job.Directory" in md and "Guid.NewGuid()" in md, "不同转换使用独立临时目录")
chk("IceSynth.LiveVolume(cfg.IceVolume)" in md and "RestoreOriginalVolume();" in md, "运行时音量和原曲恢复")
chk("LevelFiles.Chart" in md and "LevelFiles.Song" in md, "游戏和离线测试共用文件选择逻辑")
chk("PitchLowHz = 55f" in md and "PitchHighHz = 1400f" in md,
    "Config 里的音高范围默认值和 IceOptions 一致")
chk("PitchCompress = 9.0f" in md and "PitchMaxSemitone = 12.0f" in md,
    "Config 里的音高默认值和 IceOptions 一致（两边都要改）")
# ★「原曲音量」以前只写进导出的 ice.wav，游戏内播的是 ice_only + 游戏音乐 → 拖了没反应
chk("gameSongVolume * cfg.OriginalVolume" in md,
    "原曲音量真正作用到游戏音乐上（以前拖了没效果）")
# ★iceVolume / originalVolume 以前根本不在配置读写列表里 → 不保存、重进回默认
chk('"iceVolume"' in md and '"originalVolume"' in md,
    "iceVolume / originalVolume 会存盘（以前不在配置里）")
chk("IsModifier" in md and "Input.GetKey(main)" in md, "组合键用修饰键按住语义")
chk("PreviewSource" in md, "试听用独立 AudioSource（不打断冰谱）")
chk("gameSongVolume" in md, "退出时恢复原曲原音量")
ov = open(os.path.join(MOD, "src", "Overlay.cs"), encoding="utf-8").read()
for file in ui_files:
    with open(os.path.join(MOD,"src","ui",file),encoding="utf-8") as stream:
        ov += stream.read()
chk("ModMain.SaveConfig();" in ov and "!panel.Moving" in ov, "拖动完成时保存设置")
# ★音色效果（变声）+ 1:1 复刻
chk("EffectNames" in ic and "ApplyEffect" in ic and "EffectPitchRatio" in ic,
    "有音色效果引擎（环形调制/变调/带通/位深/延迟/滤波）")
chk("IceEffect" in ic and "IceFromOriginal" in ic, "效果与 1:1 复刻在 IceOptions 里")
chk("IceEffect" in md and '"iceEffect"' in md and '"iceFromOriginal"' in md,
    "效果 / 1:1 复刻会存盘")
chk("IceFromOriginal" not in ov and "IceEffect" not in ov, "设置页隐藏已停用的处理器")
chk("IceEffect = opt.IceEffect" in ic or "FxEnabled" in ic,
    "效果会带到「纯冰音层」上（试听和实际一致）")
# ★用户要求「冰音退回不变音的版本（不要变音，但变音设置保留）」
chk("FxEnabled = false" in ic and "FxEnabled && opt.IceFromOriginal" in ic,
    "变声 / 1:1 在音频通路上是关的（设置保留，改回 true 就能启用）")
# ★用户踩过：开了「1:1 复刻」之后变声全部失效（1:1 走原曲、不碰冰音样本）→ 1:1 下也要套效果
chk("IceFromOriginal" in ic and "seg = ApplyEffect(seg, sr, fx)" in ic,
    "1:1 复刻模式下音色效果同样生效（否则用户开了 1:1 变声就全失效）")
chk("试听五音" in ov and "TuningDemo.Render" in md and "PitchMapper.MapPitch" in ov, "五音试听使用实际调音逻辑")
# ★用户反馈「连续点击试听不会连续播放」：短样本不该做成「再点一下就是停」
chk("试听已停止" not in md, "短样本「试听」不再做成开关式（连点会变成播/停/播/停）")
chk('"iceFromOriginal"' in md and '"iceEffect"' in md, "效果/1:1 状态会写进配置文件")
# ★用户反馈「男声/怪兽/花栗鼠都没效果」：变调类效果只改音高比例、不改波形，
#   试听必须用「改采样率」的办法把音高搬上去，否则试听听不出区别
chk("EffectPitchRatio(fx)" in md and "playRate" in md,
    "试听会把变调类效果的音高比例搬进去（否则男声/怪兽/花栗鼠试听听不出区别）")
# 🧊 这个 emoji 在游戏字体里没有字形，会显示成方框；所以改用预渲染的 PNG 冰块图（Icons.Cube / CubeBig）
chk("Icons.Cube" in ov, "覆盖层用图形冰块图标（不是会显示成方框的 emoji）")
ic2 = open(os.path.join(MOD, "src", "Icons.cs"), encoding="utf-8").read()
chk("ice.png" in ic2 and "LoadPng" in ic2, "Icons 从 ui/ice.png 读预渲染冰块图")
chk("lang_ko" in ic2, "韩文「한」也用预渲染图（Malgun Gothic 字体游戏里没有）")
chk("Esc 中断保留冰音，切谱自动卸载" in ov and "放弃保存" not in ov, "设置页说明中断保留与切谱卸载")
chk("正在转换冰谱" in ov, "有关键操作提示（转换中会显示进度卡片）")
chk("确认" in ov and "Dialog" in ov, "清除缓存及恢复默认需要确认")

# ---- 区域 G：播放层（绝不替换游戏 AudioClip + 锁游戏时钟） ----
# 字段名全部来自游戏 Assembly-CSharp.dll 的元数据实测，不是猜的：
#   scrConductor(实例属性) songposition_minusi / (实例字段) _songposition_minusi
#   scrConductor(实例字段) song / song2 / song3
#   scrConductor(静态字段) _instance / (静态属性) instance / (实例字段) hasSongStarted
#   注意：scrConductor 上**没有** songposition 这个成员 —— 写它就是错的。
print("【G】播放层（锁游戏时钟）")
chk('"songposition_minusi"' in md, "读 songposition_minusi（元数据实测存在）")
chk('"_songposition_minusi"' in md, "含 _songposition_minusi 兜底")
chk(not re.search(r'HasSongStarted\(\)', md),
    "没有拿 hasSongStarted 当播放门槛（编辑器里它不一定是真 → 会全程不出声）")
chk('"_instance"' in md, "读静态字段 _instance")
chk('"instance"' in md, "含静态属性 instance 兜底")
chk(not re.search(r'["\']songposition["\']', md),
    "没有误用不存在的成员 songposition（scrConductor 上确实没有它）")
chk('"song"' in md and '"song2"' in md and '"song3"' in md, "song/song2/song3 三路兜底取游戏音频源")
chk("SyncPlayback" in md, "每帧同步函数存在")
chk("GameSongPos" in md, "播放头读取函数存在")
chk("PlaybackOffsetMs" in md, "播放微调项存在（不用重新转换）")
chk("PlaybackOffsetMs" in ov, "播放微调项在设置界面可见")
chk("lastDriftMs" in md and "偏差" in ov, "偏差实时显示到卡片")
chk("ice_only.wav" in md, "播放用的是「纯冰音层」ice_only.wav")
chk("ice_only.wav" in ic, "IceChart 会导出 ice_only.wav")
chk('IceSource.Stop(); UnityEngine.Object.Destroy' in md or "StopPlayback" in md, "退出时销毁自己的音源")
chk("Time.unscaledTime" in md, "用 unscaledTime 判游戏是否在走（暂停时停冰音）")
chk("Mathf.Clamp" in md, "塞播放位置前先夹到合法范围")

# ---- 区域 G2：这一轮修的 4 个具体问题（防回归） ----
print("【G2】本轮修的问题")
# 1) 单位不能在第一帧锁死（上一版就是这样导致全程没声）
chk("songPos <= 0.3" not in md and "refSec" not in md,
    "单位判断不再用「第一帧锁死」的老写法")
chk("只用范围判" in md or "范围判" in md, "播放头单位只用范围判定（不拿会被 70ms 偏移带偏的比对）")
chk("posUnit = 2" in md and "posUnit = 1" in md, "单位两条独立判据都还在")
# 2) 音频层可单独试播（把「音频没声」和「同步没声」分开）
chk("PreviewSolo" in md, "有「试播冰音层」按钮（不接游戏时钟）")
chk("试播冰音层" in ov, "「试播冰音层」在设置界面可见")
# 3) AudioClip.Create 的长度必须是「每声道采样数」
chk(re.search(r'AudioClip\.Create\([^)]*,\s*frames\s*,', md) is not None,
    "AudioClip.Create 用 frames（不是 data.Length）")
chk("AudioClip.Create(\"bingchart_ice\", frames" in md
    or re.search(r'bingchart_ice",\s*frames', md) is not None, "冰音层用 frames 建 clip")
# 4) 首次操作提示已整块删除（含那个永久关闭的勾选框）
chk("DrawFirstHint" not in ov and "UiHintOpen" not in ov and "UiHintOpen" not in md,
    "首次操作提示已删除（连永久关闭的勾选框一起）")
chk("HintNeverAgain" not in ov and "HintNeverAgain" not in md and "hintAcknowledged" not in md,
    "首次提示的运行时状态已全部清掉")
chk('"hintNever"' not in md and '"showHint"' not in md, "配置里不再读写提示相关字段")
chk("我已知晓" not in ov and "重新打开首次提示" not in ov, "提示窗和它的设置项都不在了")
chk("UiSettingsOpen" in md, "设置页本身保留")
# 5) 转换要有日志（上一版整个转换流程一条日志都没有，没法诊断）
chk("QueueLog" in md and "开始转换" in md and "转换完成" in md, "转换开始/完成都会写日志")
chk("FlushLogs" in md, "后台线程的日志由主线程转发")
# 6) QQ 群：★只复制群号，不跳网页（用户要求）
chk("QqGroupNumber" in md and "693813779" in md, "QQ 群号已内置（693813779）")
chk("systemCopyBuffer" in md and "复制群号" in ov, "「复制群号」按钮走剪贴板")
chk("QqGroupUrl" not in md, "旧的「跳转网页加群」已删除")

print("【G3】新版设置页")
for name in ("混音台","旋律调音","节奏与同步","转换与按键","诊断与维护"):
    chk(name in ov, "设置页 "+name)
for sec in ("mix","keys","pitch","multi","sound","sync","convert","ui"):
    chk(('ResetSection("%s")' % sec) in md, "重置分区 "+sec)
for name in ("开始转换","加载冰音","取消转换","切换音色","试听","试听五音","试播冰音层","复制诊断",
             "仅主键","改主键","改副键","全部恢复默认","清除转换缓存","复制群号","打开产物目录"):
    chk(name in ov and ('case "'+name+'"') in md,"面板与游戏动作 "+name)
chk("CompactNav" in ov and "Sidebar" in ov, "紧凑和侧栏布局")
chk("EventType.ScrollWheel" in ov and "scroll += p.Wheel" in ov, "滚轮方向")
chk("EventType.MouseUp" in ov and "drag=label" in ov, "拖动始终跟随最初选择的参数")
chk("StopAllPreviews()" in ov, "关设置页停止试听")
chk("style.CalcSize" in ov and "TextClipping.Clip" in ov, "实测宽度后裁剪长标题")
chk("GUI.BeginGroup" in ov and "GUI.EndGroup" in ov, "滚动裁剪区域成对出现")
chk("Config Snapshot()" in md and "SameTrack(lastTrack)" in md, "纯冰轨参数有变化时显示重转提示")
# 改键：HandleCapture 从 Update() 调，Event.current 在那一层是 null → 必须用 Input 轮询
chk("Input.GetKeyDown(kc)" in md and "foreach (KeyCode kc in Enum.GetValues" in md,
    "改键用 Input 轮询（从 Update 里读 Event.current 是绑不上的）")
chk("Event.current.type != EventType.KeyDown" not in md,
    "没有残留「从 Update 里读 Event.current」的改键写法")
chk('cfg.HotkeySub = "None"' in md and "Input.GetKeyDown(main)" in md,
    "快捷键支持「单键」（副键留空就只看主键）")
chk("GameIsPlaying" in md and 'GetInstanceMember(inst, "paused")' in md,
    "正在玩的时候禁用开始转换（scrController.paused + hasSongStarted）")
# 打开谱子时的「已识别谱面」提示已按用户要求删除
chk('mode == 1' not in ov and "已识别谱面" not in ov, "打开谱子不再弹「已识别谱面」卡片")

# ---- 区域 G4：多押改成按毫秒 ----
print("【G4】多押按毫秒")
chk("MultiTapGapMs" in ic, "IceChart 用毫秒间隔阈值")
chk("MultiTapGapMs" in md, "Config 有 MultiTapGapMs")
chk("MultiTapBpmLow" not in ic and "MultiTapAngleLow" not in ic,
    "旧的「BPM 分档 + 角度阈值」已从引擎里删掉")
chk("MultiTapBpmLow" not in md and "MultiTapBpmHigh" not in md,
    "旧的四个角度/BPM 旋钮已从配置里删掉")
chk('"mtGapMs"' in md, "配置读写用 mtGapMs")
chk("mtBpmLow" not in md and "mtAngleLow" not in md, "旧的配置键已不再读写")
chk("多押间隔阈值" in ov, "设置页有「多押间隔阈值」一个滑条")
chk("MultiTapMaxCluster" in ic and "MultiTapMaxCluster" in md, "簇上限可配（最多算到几押）")
chk("PressesConfirmByAudio" in ic, "多押仍可选「结合音频验证」")

# ---- 区域 G5：这一轮的两个★关键 bug 修复 ----
print("【G5】两个关键 bug 的修复不能回退")
chk("pos < lastGamePos - 0.25" in md,
    "播放头回退时重置基准（否则点开始游戏后 lastGamePos 卡在大值 → 永久静音）")
chk("lastGamePos = pos;" in md and "lastGameAdvanceAt = now;" in md, "回退分支里确实重置了这两个")
chk("!GameSong.isPlaying" in md and "GameSong.time <= 0.001f" in md,
    "游戏音乐没真正开始播之前不出冰音（否则编辑器里静止也会自己播）")
chk("AudioClip.Create(\"bingchart_ice\", frames" in md, "冰音 clip 用 frames 建（不是交错数组长度）")

# ---- 区域 H：★核心架构 —— 时间轴改用游戏自带的逐砖时刻表 ----
print("【H】时间轴 = 游戏自带时刻表")
gt = open(os.path.join(MOD, "src", "core", "GameTimeline.cs"), encoding="utf-8").read()
for k in ["listFloors", "entryTime", "tapsNeeded", "midSpin", "isLandable", "seqID", "scrLevelMaker"]:
    chk(k in md, "反射读 scrFloor." + k)
chk("GameTimelineKit.Apply" in md, "转换时调用 GameTimelineKit.Apply 接管时间轴")
chk("scrLevelMaker" in md and '"listFloors"' in md, "读 listFloors 用的是元数据实测的名字")
chk("MultitapFromGame = true" in md, "拿到游戏数据时启用「押数用 tapsNeeded」")
chk("SkipAudioCalibration = true" in md, "拿到游戏数据时不再做音频重标定（会把正确的时刻挪歪）")
chk("PitchShiftFromOnsets = true" in md, "测音高的取样偏移单独现标（不依赖离线时间轴）")
chk("★游戏自带 scrFloor.entryTime" in md, "报告里标注了时间轴来源")
chk("pitchShift" in gt and "EstimateSetShift" in gt, "用集合互相关求「游戏→原曲」偏移")
chk('"游戏 " + keep.Count' in gt or "keep.Count" in gt, "报告里写下游戏砖数 vs 离线音符数")
chk("单位=" in gt, "单位（秒/毫秒）自动判定并写进报告")
# 单位不能拿「和离线的吻合率」当门槛（那样我算错就会把正确数据否掉）
chk("r > 100.0" in gt and "跨度" in gt, "单位判定只看「跨度比」，不拿吻合率当门槛")

# ---- 区域 H2：★中旋砖的时间轴 bug 不能回退 ----
print("【H2】中旋砖时间轴（曾经导致时刻倒流）")
chk("时间倒流" in ch,
    "Chart.cs 里留了「时刻倒流」这个坑的说明")
chk("if (ang == Triangle) continue;" in ch, "第一遍跳过中旋（不推进累加器）")
chk("timeMs[i] = (timeMs[p] + timeMs[q]) * 0.5;" in ch, "第二遍把中旋放在前后两块落砖的中点")
chk("double.IsNaN(timeMs[p])" in ch, "找前后落砖时会跳过其它中旋")
chk("needArr" in ch, "neededAngle 单独存下来（报告要用）")

# ---- 区域 H3：多押加成默认必须关闭 ----
print("【H3】多押加成默认关闭")
chk("MultiTapGapMs = 0" in ic and "MultiTapGapMs = 0f" in md,
    "默认 0 = 不做多押加成（40ms 会把 20% 的密集音符误判成双押）")
chk("if (gap <= 0.0) return;" in ic, "gap<=0 时直接跳过聚类")
chk("0.34%" in ic or "几乎不转" in ic, "IceChart 里写清了「40ms 会误判」的实测依据")
chk("MultitapFromGame" in ic, "游戏押数优先")
chk("关（推荐）" in ov, "设置页读数显示「关（推荐）」")

hotkey=md.split("static void HandleHotkey()",1)[1].split("static bool GameIsPlaying()",1)[0]
chk("UiSettingsOpen = true" in hotkey and "StartConvert(" not in hotkey and "AttachIce(" not in hotkey,
    "快捷键只开设置")
chk('"卸载冰音"' in ov and 'case "卸载冰音":' in md and "EndPlaytest();" in md, "手动卸载和中断试玩分开处理")
chk("PulseRuns.Detect" in core("PitchMapper") and "note.PulseGain" in core("IceSynth"),
    "雪花节拍识别和强弱音已接入合成")
# ---- 区域 H3.5：游戏判定时钟加上扣除谱面原点差后的小幅残差 ----
# 实测 Player.log（同一帧并排打印，全曲稳定）：
#   songposition_minusi 恒定比原曲 AudioSource.time 早 ~65ms（= calibration_i）。
#   冰音落点是按 entryTime（歌曲时间轴）合成的 → 跟着判定时钟走会整首晚 ~65ms（「踩音不准」）。
#   冰音层和原曲都是 AudioSource：只要 .time 相等，出声就对齐。
print("【H3.5】冰音对齐原曲播放头")
mca = open(os.path.join(MOD, "src", "core", "MusicClockAlign.cs"), encoding="utf-8").read()
chk("class MusicClockAlign" in mca, "对齐器 MusicClockAlign 存在")
chk("musicPos - AudioOrigin - clockPos" in mca and "musicAlign.AudioOrigin = convertedOrigin" in md,
    "先扣除时间原点差，再测原曲与判定时钟的残差")
chk("GameAudioOrigin" in gt and "GameAudioOrigin" in core("IceChartBuilder"), "首砖锚点用于取样")
chk("StrikeGroups.Detect" in core("PitchMapper") and "GroupIndex" in core("IceSynth"),
    "连击分组接入合成器")
chk("ClusterMode" in ov and "clusterMode" in core("Config") and "pressPitch" in core("Config"),
    "连击模式和多押升调进入配置")
chk("HoldSec" in mca and "lastAdvance" in mca,
    "只在「原曲确实在推进」时采信（起播前 song.time 会冻在某个值上）")
chk("MaxAbsSec" in mca, "偏移量级离谱时拒绝采信")
chk("TrackBandSec" in mca, "已锁定后只接受小幅漂移（挡原曲暂停时的假值）")
chk("double Apply(double clockPos)" in mca and "Ready ? clockPos + Offset : clockPos" in mca,
    "未测到偏移时原样返回（优雅退化成老行为）")
chk("musicAlign.Update(songTime, clock, now)" in md,
    "SyncPlayback 每帧更新时钟残差")
chk("double pos = musicAlign.Apply(clock)" in md, "冰音位置 = 判定时钟 + 实测偏移")
chk(md.count("musicAlign.Reset()") >= 3, "挂载 / 退出 / 重开一局 都会重置偏移",
    "Reset 出现 %d 次" % md.count("musicAlign.Reset()"))
chk("对齐原曲 " in md and "对齐=" in md, "偏移写进日志与诊断区（可现场验证）")
chk("区域5.85" in open(os.path.join(MOD, "tests", "Program.cs"), encoding="utf-8").read(),
    "离线测试台有对应的守卫测试区")
# 这条不能回退：冰音位置**不能**再直接等于判定时钟
chk("double pos = GameSongPos(out raw);" not in md,
    "冰音位置没有再直接拿判定时钟当落点（那正是「踩音不准」的根因）")

# ---- 区域 H4：多语言真的接上了 ----
print("【H4】多语言")
lc = open(os.path.join(MOD, "src", "core", "Loc.cs"), encoding="utf-8").read()
chk("public static string T(string zh)" in lc or "public static string T(" in lc, "Loc.T 存在")
chk("Map" in lc and "Dictionary<string, string[]>" in lc, "有翻译表")
chk("Loc.Lang = cfg.LangIndex" in md, "启动时把语言灌进 Loc")
chk("Loc.Lang = cfg.LangIndex;" in md and "public static void ApplyLanguage" in md,
    "ApplyLanguage 真的会切换语言（以前只是存配置）")
chk("T(text)" in ov, "按钮文字走翻译")
chk("T(label)" in ov, "开关/文本行标签走翻译")
chk("T(unit)" in ov, "滑条读数走翻译（单位也跟着换）")
chk("T(Tabs[i])" in ov, "标签页走翻译")
chk("Loc.T(toastMsg)" in ov, "提示条走翻译")
chk("Loc.T(DiagText" not in ov and "Loc.T(songPosHow)" in md, "诊断区逐段翻译")
chk('ModMain.UiAction=action' in ov, "动作键仍用未翻译原文（切语言不会弄坏按钮）")
chk("LangNames" in lc, "语言名表存在")
chk("Unitize" in lc, "单位/后缀也能跟着换")

# ---- 区域 F：部署一致性 ----
print("【F】游戏目录部署")
for f in ["Info.json", "BingChart.dll", "audio/冰.wav", "README.md", "安装说明.md", "CHANGELOG.md"] + [
        "ui/" + f for f in os.listdir(os.path.join(MOD, "ui")) if f.endswith(".png") or f in ("CREDITS.txt","Apache-2.0.txt")]:
    a = os.path.join(MOD, f.replace("/", os.sep))
    b = os.path.join(GAME, f.replace("/", os.sep))
    chk(os.path.exists(b), "游戏目录有 " + f)
    if os.path.exists(b) and os.path.exists(a):
        chk(md5(a) == md5(b), "MD5 一致 " + f, md5(b)[:12])
chk(not os.path.exists(os.path.join(GAME, "audio", "鸡.wav")), "鸡.wav 未部署到游戏目录（不随包发布）")

chk(not os.path.exists(os.path.join(GAME, "冰音效Mod.zip")), "旧 mod zip 已删除")
gi = json.load(open(os.path.join(GAME, "Info.json"), encoding="utf-8-sig"))
chk(gi.get("Id") == "BingChart" and gi.get("Author") == "By wos111(机人)", "游戏目录清单正确")

print(f"\n=== 静态自检：通过 {ok} 项，失败 {fail} 项 ===")
for b in bad: print("  失败:", b)
sys.exit(0 if fail == 0 else 1)
