// 冰谱 Mod —— UMM / Unity 集成层
//
// 职责：
//   1. 侦测当前关卡（scnGame.levelPath / levelData），关卡编辑器也支持
//   2. 快捷键（默认 左Ctrl+Tab）= 打开设置。仅点击面板按钮才开始转换
//   3. 转换在后台线程跑，产物写 %temp%\BingChart\<关卡名>\（ice.wav / ice.ogg / report.txt）
//   4. 转换完成后按混音设置播放冰谱，跟随游戏播放头同步
//   5. 退出关卡 -> 还原原曲 + 删除该关卡的临时产物
//   6. UMM 面板只留「设置」图形按钮 + 语言；点开是游戏内全屏设置页
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityModManagerNet;

namespace BingChart
{
    public static partial class ModMain
    {
        public const string Version = "1.1";
        /// <summary>反馈 / 交流 QQ 群号。
        /// ★用户要求：**只显示/复制群号，不要跳转网页**（所以这里不再存 URL）。</summary>
        public const string QqGroupNumber = "693813779";
        /// <summary>把群号复制到剪贴板（Unity 自带 systemCopyBuffer）。</summary>
        public static void CopyQqGroup()
        {
            try
            {
                GUIUtility.systemCopyBuffer = QqGroupNumber;
                Overlay.Toast("已复制群号 " + QqGroupNumber);
                if (Entry != null) Entry.Logger.Log("[BingChart] 已复制 QQ 群号 " + QqGroupNumber);
            }
            catch (Exception e) { LastError = "复制群号失败: " + e.Message; }
        }
        public static Config cfg = new Config();
        public static UnityModManager.ModEntry Entry;
        public static string ModPath;

        public static int FirstRun = 0;             // 0 -> 1，之后永远是 1
        // ★首次提示相关的运行时状态（永久关闭 / 本次已看过 / 是否打开）随提示一起删掉了。

        public static string CurrentSongKey = "";
        public static string CurrentLevelDir = "";
        public static string CurrentChartPath = "";
        public static string CurrentAudioPath = "";
        public static string CurrentSongTitle = "";
        public static string ConvertDir = "";

        public static bool SongConverted = false;
        public static volatile bool Converting = false;
        public static string ConvertProgress = "";
        public static volatile float ConvertProgress01 = 0f;
        public static string LastReport = "";
        static string _lastError = "";
        public static string LastError
        {
            get { return _lastError; }
            set { _lastError = value ?? ""; if (_lastError.Length > 0) errorDismissed = false; }
        }
        static bool errorDismissed;
        public static int CurrentNoteCount;
        public static string ConvertStep = "";
        // 打开谱子时不再弹「已识别谱面」卡片（用户要求，只在转换中/出错时显示）。

        /// <summary>0=不显示 2=转换中 3=出错。出错优先，其次是转换中。
        /// ★用户要求：打开谱子时那个「已识别谱面」提示不要了 —— 卡片只在转换中/出错时出现。</summary>
        public static int CardMode
        {
            get
            {
                if (LastError.Length > 0 && !errorDismissed) return 3;
                if (Converting) return 2;
                return 0;
            }
        }

        public static void DismissError() { errorDismissed = true; }
        // 后台任务只写自己的结果。主线程在关卡侦测后接收，已离开的关卡不能挂到新歌上。
        sealed class Conversion
        {
            public string Directory;
            public double AudioOrigin;
            public Config Settings;
            public string Pitch = "", Source = "";
            public volatile string Step = "1/4 解析谱面…";
            public volatile float Progress = 0.05f;
            public volatile bool Done;
            public volatile bool Discard;
            public string Error = "", Report = "", Elapsed = "";
        }
        static Conversion activeConversion;
        static double convertedOrigin;
        static bool pendingManualAttach;
        static Component levelComponent;
        static int sceneHandle;

        public static bool UiSettingsOpen = false;
        public static int CaptureMode = 0;
        public static string UiAction = "";
        public static int LangIndex { get { return cfg.LangIndex; } set { cfg.LangIndex = value; SaveConfig(); } }

        public static AudioSource PlaySource;
        public static AudioSource GameSong;
        public static AudioSource PreviewSource;
        public static AudioSource SoloPreviewSource;   // 试播「纯冰音层」用（不接游戏时钟）
        public static AudioClip SoloPreviewClip;
        public static AudioClip IceClip;
        public static AudioClip PreviewClip;
        static float lastPos = -1f;
        public static int restarts;
        public static int syncJumps;
        public static long Heartbeat;
        // ★把冰音对齐到「原曲自己的播放头」的自校准器（引擎无关，见 core/MusicClockAlign.cs）。
        //   实测 songposition_minusi 恒定比原曲 AudioSource.time 早 ~65ms，
        //   跟着前者走会让每一颗冰音都晚 ~65ms —— 就是用户说的「踩音不准」。
        static readonly MusicClockAlign musicAlign = new MusicClockAlign();

        // ================= 入口 =================
        public static bool Load(UnityModManager.ModEntry mod)
        {
            Entry = mod;
            ModPath = mod.Path;
            LoadConfig();

            var go = new GameObject("BingChart_Hook");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Hook>();

            mod.OnGUI = OnGUI;
            mod.OnSaveGUI = OnSaveGUI;

            if (FirstRun == 0)
            {
                FirstRun = 1;
                SaveConfig();
            }

            mod.Logger.Log("[BingChart] v" + Version + " loaded. ice=" + cfg.IceFile
                + " hotkey=" + HotkeyText() + " firstRun=" + FirstRun);
            return true;
        }

        class Hook : MonoBehaviour
        {
            private void Update()
            {
                Heartbeat++;
                FlushLogs();
                DetectLevel();
                PollConversion();
                HandleActions();
                HandleHotkey();
                BlockEditorKeys(UiSettingsOpen);
                HandleCapture();
                SyncPlayback();
            }
            private void OnGUI() { Overlay.Draw(); }
        }

        // ================= 关卡侦测 =================
        static string lastScene = "";

        static void DetectLevel()
        {
            Scene scene;
            try { scene = SceneManager.GetActiveScene(); } catch { return; }
            if (scene.handle != sceneHandle || scene.name != lastScene)
            {
                sceneHandle = scene.handle;
                lastScene = scene.name;
                editorBlocked = false;
                LeaveLevel();
                if (Entry != null)
                    Entry.Logger.Log("[BingChart] 场景切换 -> " + lastScene
                        + (InLevelScene() ? "（可转换场景）" : "（非游玩场景，暂不绑定）"));
            }

            if (!InLevelScene()) return;
            if (CurrentSongKey.Length == 0) BindLevel();
            WatchLevel();
        }

        public static bool InLevelScene()
        {
            // 游戏实际场景清单（从 globalgamemanagers 读出来的）：
            //   scnSplash / scnLevelSelect / scnCLS / scnCalibration / scnGame / scnEditor / scnMinesweeper / scnLoading
            // 注意：**没有 scnLevel**，真正的游玩场景是 scnGame。
            return lastScene == "scnGame" || lastScene == "scnEditor";
        }

        // ================= 定位关卡 =================
        static float nextBindTry;

        static void BindLevel()
        {
            if (Time.unscaledTime < nextBindTry) return;   // 最多每 0.5 秒试一次
            nextBindTry = Time.unscaledTime + 0.5f;

            var info = LocateLevel();
            if (info == null) return;

            CurrentLevelDir = info.dir;
            CurrentChartPath = info.chart;
            CurrentAudioPath = "";
            CurrentSongTitle = info.title;
            CurrentSongKey = MakeKey(info.chart, info.title);
            if (CurrentSongKey.Length == 0) CurrentSongKey = "level";

            CurrentNoteCount = 0;
            try
            {
                var pc = ChartReader.Load(info.chart);
                if (pc == null) LastError = "谱面解析失败（格式不支持）：" + Path.GetFileName(info.chart);
                else
                {
                    CurrentNoteCount = pc.Notes.Count;
                    density = GetDensity(pc);
                    CurrentAudioPath = LevelFiles.Song(info.chart, pc.SongFilename, info.audio) ?? "";
                }
            }
            catch (Exception e) { LastError = "谱面读取出错: " + e.Message; }

            Entry.Logger.Log("[BingChart] 绑定关卡成功: " + CurrentSongTitle
                + " | 谱面=" + Path.GetFileName(info.chart)
                + " | 音频=" + (string.IsNullOrEmpty(CurrentAudioPath) ? "无" : Path.GetFileName(CurrentAudioPath))
                + " | 音符=" + CurrentNoteCount
                + " | 目录=" + info.dir + " | 方式=" + info.how);
        }

        class LevelInfo
        {
            public string dir, chart, audio, title, how;
        }

        static bool loggedLocateFail;

        // scnEditor 的 levelData 和 customLevel 与 scnGame 的字段布局不同。
        static LevelInfo LocateLevel()
        {
            string how = "", dir = null, title = "", songFile = null;

            try
            {
                Component c = lastScene == "scnEditor"
                    ? GetStaticMember(FindType("scnEditor"), "instance") as Component : null;
                if (c == null) c = FindAnyOf(lastScene);
                if (c == null || ToBool(GetInstanceMember(c, "isLoading"))) return null;
                levelComponent = c;
                dir = CurrentPath(c);
                var data = ChartData(c);
                if (lastScene == "scnEditor" && data == null) return null;
                if (data != null)
                {
                    title = ChartReader.StripTags(GetInstanceMember(data, "song") as string ?? "");
                    songFile = GetInstanceMember(data, "songFilename") as string;
                }
                if (Directory.Exists(dir) || File.Exists(dir)) how = "组件 levelPath";
                else dir = null;
                if (lastScene == "scnEditor" && dir == null && string.IsNullOrWhiteSpace(songFile)) return null;
            }
            catch (Exception e) { Entry.Logger.Error("反射关卡出错: " + e.Message); }

            // 音频名兜底：优先用谱面自带的 songFilename，其次用正在播的 clip 名
            if (dir == null)
            {
                string key = !string.IsNullOrEmpty(songFile) ? Path.GetFileName(songFile) : PlayingClipName();
                if (!string.IsNullOrEmpty(key))
                {
                    string found = SearchLevelFolderByAudio(key);
                    if (found != null) { dir = found; how = "按音频名搜索(" + key + ")"; }
                }
            }

            if (dir == null)
            {
                if (!loggedLocateFail)
                {
                    loggedLocateFail = true;
                    Entry.Logger.Log("[BingChart] 暂未定位到关卡（场景=" + lastScene
                        + "）。如果你已经打开了谱面，请把这行之后的场景结构发给开发者：\n" + DumpScene());
                }
                return null;
            }
            loggedLocateFail = false;

            string chart;
            try { chart = LevelFiles.Chart(dir); }
            catch (Exception e) { LastError = e.Message; return null; }
            if (chart == null) return null;
            dir = Path.GetDirectoryName(chart);
            string audio = songFile;
            if (string.IsNullOrEmpty(title)) title = Path.GetFileName(dir);
            return new LevelInfo { dir = dir, chart = chart, audio = audio, title = title, how = how };
        }

        /// <summary>调实例方法拿返回值（用于 get_levelData()）。</summary>
        static object CallObject(object target, string method)
        {
            if (target == null) return null;
            try
            {
                var mi = target.GetType().GetMethod(method,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                return mi == null ? null : mi.Invoke(target, null);
            }
            catch { return null; }
        }

        // ---- 音频名兜底搜索 ----
        static string PlayingClipName()
        {
            try
            {
                var src = FindGameSong();
                if (src == null || src.clip == null) return null;
                string n = src.clip.name;
                return string.IsNullOrEmpty(n) ? null : n;
            }
            catch { return null; }
        }

        static string[] LevelRoots()
        {
            var list = new List<string>();
            try
            {
                foreach (string drive in new[] { "C", "D", "E", "F", "G" })
                {
                    for (int lib = 0; lib < 4; lib++)
                    {
                        string p = lib == 0
                            ? drive + ":\\SteamLibrary\\steamapps\\workshop\\content\\977950"
                            : drive + ":\\SteamLibrary" + lib + "\\steamapps\\workshop\\content\\977950";
                        if (Directory.Exists(p)) list.Add(p);
                    }
                    string pf = drive + ":\\Program Files (x86)\\Steam\\steamapps\\workshop\\content\\977950";
                    if (Directory.Exists(pf)) list.Add(pf);
                }
                string gd = GuessGameDir();
                if (gd != null)
                {
                    list.Add(Path.Combine(gd, "CustomLevels"));
                    list.Add(Path.Combine(gd, "Mods", "LevelLibrary", "backup"));
                }
            }
            catch { }
            return list.ToArray();
        }

        static string SearchLevelFolderByAudio(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            string want = Path.GetFileNameWithoutExtension(fileName);
            foreach (string root in LevelRoots())
            {
                try
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (string d in Directory.GetDirectories(root))
                        if (ContainsAudio(d, want)) return d;
                }
                catch { }
            }
            return null;
        }

        static bool ContainsAudio(string dir, string wantNoExt)
        {
            try
            {
                foreach (string pat in new[] { "*.ogg", "*.wav", "*.mp3" })
                    foreach (string f in Directory.GetFiles(dir, pat))
                        if (string.Equals(Path.GetFileNameWithoutExtension(f), wantNoExt,
                                          StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            return false;
        }

        // ---- 场景结构转储（定位不了关卡时写进日志，方便排查）----
        static string DumpScene()
        {
            var sb = new StringBuilder();
            try
            {
                Component c = FindAnyOf("scnGame", "scnEditor");
                sb.Append("  scnGame/scnEditor: ").Append(c == null ? "未找到" : "找到 (" + c.gameObject.name + ")").Append('\n');
                Component cd = FindAnyOf("scrConductor");
                sb.Append("  scrConductor: ").Append(cd == null ? "未找到" : "找到").Append('\n');
                var roots = SceneManager.GetActiveScene().GetRootGameObjects();
                sb.Append("  根对象 ").Append(roots.Length).Append(" 个：\n");
                for (int i = 0; i < roots.Length && i < 40; i++)
                {
                    sb.Append("   - ").Append(roots[i].name).Append("  [");
                    var comps = roots[i].GetComponents<Component>();
                    for (int k = 0; k < comps.Length && k < 14; k++)
                    {
                        if (comps[k] == null) continue;
                        sb.Append(comps[k].GetType().Name);
                        if (k < comps.Length - 1) sb.Append(", ");
                    }
                    sb.Append("]\n");
                }
            }
            catch (Exception e) { sb.Append("  转储失败: ").Append(e.Message); }
            return sb.ToString();
        }

        // ---- 反射小工具 ----
        static Component FindAnyOf(params string[] typeNames)
        {
            try
            {
                var roots = SceneManager.GetActiveScene().GetRootGameObjects();
                for (int i = 0; i < roots.Length; i++)
                {
                    var f = ScanGo(roots[i], typeNames, 0);
                    if (f != null) return f;
                }
            }
            catch { }
            return null;
        }

        static Component ScanGo(GameObject go, string[] names, int depth)
        {
            var comps = go.GetComponents<Component>();
            for (int i = 0; i < comps.Length; i++)
            {
                if (comps[i] == null) continue;
                string tn = comps[i].GetType().Name;
                for (int k = 0; k < names.Length; k++)
                    if (tn == names[k]) return comps[i];
            }
            if (depth >= 4) return null;
            var tr = go.transform;
            for (int i = 0; i < tr.childCount; i++)
            {
                var f = ScanGo(tr.GetChild(i).gameObject, names, depth + 1);
                if (f != null) return f;
            }
            return null;
        }

        static object GetFieldObject(object o, string field)
        {
            try
            {
                var fi = o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                return fi == null ? null : fi.GetValue(o);
            }
            catch { return null; }
        }

        static void ReleaseOutput(string dir)
        {
            // 仅清理此次转换在临时目录下写出的文件。
            if (string.IsNullOrEmpty(dir)) return;
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (string file in new[] { "ice_only.wav", "ice.wav", "ice.ogg", "report.txt" })
                    File.Delete(Path.Combine(dir, file));
                Directory.Delete(dir, false);
            }
            catch (Exception e) { QueueLog("[BingChart] 清理临时文件失败 " + e.Message); }
        }

        static void LeaveLevel()
        {
            UnloadTrack();
            session.Reset();
            editorHasPlayState = false;
            density = null;
            levelComponent = null;
            CurrentNoteCount = 0;
            CurrentSongKey = ""; CurrentLevelDir = ""; CurrentChartPath = "";
            CurrentAudioPath = ""; CurrentSongTitle = "";
            nextBindTry = 0f;
            loggedLocateFail = false;
        }

        // ================= 快捷键 =================
        static bool IsModifier(KeyCode k)
        {
            return k == KeyCode.LeftControl || k == KeyCode.RightControl
                || k == KeyCode.LeftShift || k == KeyCode.RightShift
                || k == KeyCode.LeftAlt || k == KeyCode.RightAlt
                || k == KeyCode.LeftCommand || k == KeyCode.RightCommand;
        }

        /// <summary>
        /// 快捷键是否按下。
        /// ★支持「单键」：副键留空（None）就只看主键 —— 用户要求「可以一个键也可以组合键」。
        /// </summary>
        static bool ComboDown(KeyCode main, KeyCode sub)
        {
            if (main == KeyCode.None) return false;
            if (sub == KeyCode.None) return Input.GetKeyDown(main);      // 单键
            if (Input.GetKeyDown(main) && Input.GetKeyDown(sub)) return true;
            if (IsModifier(main) && Input.GetKey(main) && Input.GetKeyDown(sub)) return true;
            if (IsModifier(sub) && Input.GetKey(sub) && Input.GetKeyDown(main)) return true;
            return false;
        }

        /// <summary>
        /// 弹窗/说明显示时，屏蔽编辑器按键 —— 否则在关卡编辑器里按 adws 会改轨道。
        /// 只处理 scnEditor：正式游玩（scnGame）不受影响。做法是让编辑器进入"正在弹窗"状态，
        /// 它自己的输入逻辑就会跳过。
        /// </summary>
        static bool editorBlocked, editorWasBlocked;
        static void BlockEditorKeys(bool block)
        {
            if (block == editorBlocked || lastScene!="scnEditor") return;
            try
            {
                Component ed = GetStaticMember(FindType("scnEditor"), "instance") as Component;
                if (ed == null) ed = FindAnyOf("scnEditor");
                if (ed == null) return;
                var fi = ed.GetType().GetField("showingPopup",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fi != null && fi.FieldType == typeof(bool))
                {
                    if (block) editorWasBlocked = (bool)fi.GetValue(ed);
                    fi.SetValue(ed, block || editorWasBlocked);
                    editorBlocked = block;
                    Entry.Logger.Log("[BingChart] 编辑器弹窗状态 -> " + block);
                    return;
                }
                // 退一步：用弹窗遮罩物体
                var fi2 = ed.GetType().GetField("popupBlocker",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fi2 != null)
                {
                    var go = fi2.GetValue(ed) as GameObject;
                    if (go != null)
                    {
                        if (block) editorWasBlocked = go.activeSelf;
                        go.SetActive(block || editorWasBlocked);
                        editorBlocked = block;
                    }
                }
            }
            catch { }
        }

        static void HandleHotkey()
        {
            if (UiSettingsOpen || CaptureMode != 0) return;
            if (ComboDown(ParseKey(cfg.HotkeyMain), ParseKey(cfg.HotkeySub)))
                UiSettingsOpen = true;
        }

        // 面板可以随时打开，开始转换和挂载需要先暂停。
        static bool GameIsPlaying()
        {
            if (editorHasPlayState) return session.Running;
            try
            {
                Type t = FindType("scrController");
                if (t == null) return false;
                object inst = GetStaticMember(t, "_instance");
                if (inst == null) inst = GetStaticMember(t, "instance");
                if (inst == null) return false;
                bool started = ToBool(GetInstanceMember(FindConductor(), "hasSongStarted"));
                bool paused = ToBool(GetInstanceMember(inst, "paused"));
                return started && !paused;
            }
            catch { return false; }
        }

        static bool ToBool(object v)
        {
            if (v == null) return false;
            try { return Convert.ToBoolean(v); } catch { return false; }
        }

        /// <summary>
        /// 等玩家按一个键来改快捷键。
        ///
        /// ★★ 这里必须用 Input 轮询，**不能读 Event.current**：
        ///   本函数是从 Hook.Update() 调的，而 `Event.current` 只在 OnGUI 里有效 ——
        ///   在 Update 里它是 null，于是「不管按什么键都绑不上」（用户反馈「换不了快捷键」）。
        /// </summary>
        static void HandleCapture()
        {
            if (CaptureMode == 0) return;
            if (Input.GetKeyDown(KeyCode.Escape)) { CaptureMode = 0; Overlay.CaptureCanceled(); return; }
            foreach (KeyCode kc in Enum.GetValues(typeof(KeyCode)))
            {
                if (kc == KeyCode.None || kc == KeyCode.Escape) continue;
                if (kc >= KeyCode.Mouse0 && kc <= KeyCode.Mouse6) continue;   // 鼠标键不当快捷键
                if (!Input.GetKeyDown(kc)) continue;

                // ★用户要求「一个键也可以」：改副键时按下的键和主键相同 → 单键（副键留空）。
                if (CaptureMode == 1)
                {
                    cfg.HotkeyMain = kc.ToString();
                    if (cfg.HotkeySub == cfg.HotkeyMain) cfg.HotkeySub = "None";
                }
                else
                {
                    if (kc.ToString() == cfg.HotkeyMain) cfg.HotkeySub = "None";   // 单键
                    else cfg.HotkeySub = kc.ToString();
                }
                CaptureMode = 0;
                SaveConfig();
                Overlay.Toast("快捷键 → " + HotkeyText());
                return;
            }
        }

        static void HandleActions()
        {
            if (string.IsNullOrEmpty(UiAction)) return;
            string a = UiAction; UiAction = "";
            switch (a)
            {
                case "切换音色": CycleIce(); break;
                case "开始转换": if (!GameIsPlaying()) StartConvert(); break;
                case "取消转换": CancelConversion(); break;
                case "卸载冰音":
                    if (SongConverted && !Converting)
                    {
                        UnloadTrack();
                        Overlay.Toast("冰音已卸载，已恢复原曲");
                    }
                    break;
                case "加载冰音": if (SongConverted && !GameIsPlaying() && cfg.Enabled) AttachIce(); break;
                case "试听五音": PreviewIce(true); break;
                case "复制诊断": GUIUtility.systemCopyBuffer = DiagText(); Overlay.Toast("已复制诊断"); break;
                case "切换语言": ApplyLanguage(); break;
                case "取消改键": CaptureMode = 0; break;
                case "仅主键": CaptureMode = 0; cfg.HotkeySub = "None"; break;
                case "重置混音": ResetSection("mix"); break;
                case "重置按键": ResetSection("keys"); break;
                case "试听冰音": case "试听": PreviewIce(); break;
                case "试听（当前效果）": PreviewIce(); break;
                case "重置音色效果": cfg.IceEffect = 0; cfg.IceFromOriginal = false; SaveConfig();
                    Overlay.Toast("音色效果已重置（原声 / 不用 1:1）"); break;
                case "试播冰音层": PreviewSolo(); break;
                case "复制群号": CopyQqGroup(); break;
                case "全部恢复默认": ResetAll(); break;
                case "重置基础": ResetSection("basic"); break;
                case "重置音高": ResetSection("pitch"); break;
                case "重置多押": ResetSection("multi"); break;
                case "重置听感": ResetSection("sound"); break;
                case "重置同步": ResetSection("sync"); break;
                case "重置转换": ResetSection("convert"); break;
                case "重置界面": ResetSection("ui"); break;
                case "改主键": CaptureMode = 1; break;
                case "改副键": CaptureMode = 2; break;
                case "清除转换缓存": ClearTemp(); break;
                case "打开产物目录": OpenTempDir(); break;
            }
            SaveConfig();
        }

        // ================= 转换 =================
        //
        // ★★ 时间轴的来源在 v1.0.0 这一版彻底换了：
        //   以前是我自己离线解析 .adofai 再按公式算每块砖的时刻；
        //   现在**直接读游戏自己算好的时刻表**（scrLevelMaker.listFloors 里每个 scrFloor 的 entryTime），
        //   并且用游戏自己的时钟（scrConductor.songposition_minusi）驱动播放。
        //   两者配对使用 → 冰音落点在**构造上**就和砖块严丝合缝，不再依赖我的算法有多准。

        /// <summary>从游戏里读出来的逐砖时刻表。字段名全部来自 Assembly-CSharp.dll 元数据实测。</summary>
        // 数据结构与「转换逻辑」都在 core/GameTimeline.cs 里（引擎无关，可离线单测），
        // 这里只负责用反射把游戏里的数读出来。

        static double AsDouble(object v)
        {
            if (v == null) return 0;
            try { return Convert.ToDouble(v); } catch { return 0; }
        }

        static bool AsBool(object v) { return v is bool && (bool)v; }

        /// <summary>
        /// 读游戏的逐砖时刻表：scrLevelMaker(listFloors) → 每块 scrFloor 的 entryTime / tapsNeeded / midSpin …
        /// 必须**在主线程**调用（Unity API）。
        /// </summary>
        static GameFloorData ReadGameTimeline()
        {
            var gt = new GameFloorData();
            try
            {
                Type t = FindType("scrLevelMaker");
                if (t == null) { gt.Note = "找不到 scrLevelMaker"; QueueLog("[BingChart] 读时刻表失败: " + gt.Note); return null; }
                object lm = GetStaticMember(t, "_instance");
                if (lm == null) lm = GetStaticMember(t, "instance");
                if (lm == null) { gt.Note = "scrLevelMaker 实例为空"; QueueLog("[BingChart] 读时刻表失败: " + gt.Note); return null; }

                var lf = t.GetField("listFloors", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (lf == null) { gt.Note = "找不到 listFloors"; QueueLog("[BingChart] 读时刻表失败: " + gt.Note); return null; }
                var list = lf.GetValue(lm) as System.Collections.IList;
                if (list == null || list.Count == 0) { gt.Note = "listFloors 为空"; QueueLog("[BingChart] 读时刻表失败: " + gt.Note); return null; }

                int n = list.Count;
                gt.Time = new double[n]; gt.Taps = new int[n]; gt.Mid = new bool[n];
                gt.Land = new bool[n]; gt.Seq = new int[n]; gt.Speed = new float[n];
                int got = 0;
                for (int i = 0; i < n; i++)
                {
                    object f = list[i];
                    if (f == null) continue;
                    gt.Time[i] = AsDouble(GetInstanceMember(f, "entryTime"));
                    gt.Taps[i] = (int)Math.Round(AsDouble(GetInstanceMember(f, "tapsNeeded")));
                    gt.Mid[i] = AsBool(GetInstanceMember(f, "midSpin"));
                    gt.Land[i] = AsBool(GetInstanceMember(f, "isLandable"));
                    gt.Seq[i] = (int)Math.Round(AsDouble(GetInstanceMember(f, "seqID")));
                    gt.Speed[i] = (float)AsDouble(GetInstanceMember(f, "speed"));
                    got++;
                }
                if (got == 0) { gt.Note = "listFloors 里读不出字段"; QueueLog("[BingChart] 读时刻表失败: " + gt.Note); return null; }
                int taps2 = 0;
                for (int i = 0; i < n; i++) if (gt.Taps[i] >= 2) taps2++;
                gt.Note = "游戏 scrFloor 时刻表(" + n + " 块，其中 tapsNeeded>=2 的有 " + taps2 + " 块)";
                return gt;
            }
            catch (Exception e)
            {
                gt.Note = "读时刻表出错: " + e.GetType().Name + " " + e.Message;
                QueueLog("[BingChart] " + gt.Note);
                return null;
            }
        }


        public static void StartConvert()
        {
            if (Converting) return;
            if (string.IsNullOrEmpty(CurrentChartPath)) { LastError = "当前关卡没有可用谱面"; return; }
            if (!cfg.Enabled) { LastError = "冰谱功能已关闭（基础设置里可打开）"; return; }

            string chart = CurrentChartPath, audio = CurrentAudioPath;
            string outDir = Path.Combine(Path.GetTempPath(), "BingChart", SafeName(CurrentSongKey) + "_" + Guid.NewGuid().ToString("N"));
            string ice = Path.Combine(ModPath, "audio", cfg.IceFile);
            string ffmpeg = Ffmpeg.FindExe(GuessGameDir());
            if (ffmpeg == null)  // 只按轨道转换也需要编码 OGG
            { LastError = "找不到 ffmpeg.exe，请检查游戏目录、TUFPlay 或 PATH"; return; }
            if (!File.Exists(ice)) { LastError = "找不到冰音: " + ice; return; }

            var opt = cfg.ToOptions();
            var job = new Conversion { Directory = outDir, Settings = cfg.Snapshot() };
            activeConversion = job;
            opt.Canceled = () => job.Discard;
            opt.Progress = (step, p) => { job.Step = step; job.Progress = p; };
            Converting = true;
            ConvertStep = "1/4 解析谱面…";
            ConvertProgress = "解析谱面…";
            ConvertProgress01 = 0.05f;
            LastError = "";
            errorDismissed = false;
            var sw = Stopwatch.StartNew();
            QueueLog("[BingChart] 开始转换 谱面=" + chart + " 音频=" + (string.IsNullOrEmpty(audio) ? "无" : audio)
                + " 冰音=" + ice + " ffmpeg=" + (ffmpeg ?? "无") + " → " + outDir);

            // ★★ 先在**主线程**把游戏自己的逐砖时刻表读出来（Unity API 不能在后台线程调）
            var gameTimeline = ReadGameTimeline();
            QueueLog("[BingChart] 游戏时刻表: " + (gameTimeline == null ? "读取失败" : gameTimeline.Note)
                + (gameTimeline != null && gameTimeline.Time != null
                   ? ("  首块 seq=" + gameTimeline.Seq[0] + " t=" + gameTimeline.Time[0].ToString("0.000")
                      + "  末块 t=" + gameTimeline.Time[gameTimeline.Time.Length - 1].ToString("0.000"))
                   : ""));

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var pc = ChartReader.Load(chart);
                    if (pc == null) { job.Error = "谱面解析失败（格式不支持）"; return; }

                    // ★ 时间轴：优先用游戏自己算好的逐砖时刻（entryTime）
                    double shift = 0; string tlDetail = "";
                    string tlFail = GameTimelineKit.Apply(pc, gameTimeline, out shift, out tlDetail);
                    if (tlFail == null)
                    {
                        opt.TimelineLabel = "★游戏自带 scrFloor.entryTime";
                        opt.PitchTimeShiftSec = shift;
                        opt.SkipAudioCalibration = true;   // 时刻已经是绝对的，别再按音频重标定
                        opt.MultitapFromGame = true;       // 押数也用游戏的 tapsNeeded，别再跑毫秒启发式
                        opt.PitchShiftFromOnsets = true;   // 测音高的取样偏移直接拿音频起始点现标，不依赖离线时间轴
                        QueueLog("[BingChart] 时间轴=游戏自带 entryTime ✓  音高取样偏移="
                            + (shift * 1000).ToString("+0;-0;0") + "ms  " + tlDetail);
                        job.Step = "2/4 已取到游戏自带时刻表…";
                    }
                    else
                    {
                        opt.TimelineLabel = "离线解析（游戏时刻表不可用：" + tlFail + "）";
                        bool anchored = GameTimelineKit.UseChartClock(pc);
                        opt.PitchTimeShiftSec = pc.GameAudioOrigin ?? 0;
                        opt.SkipAudioCalibration = anchored;
                        opt.MultitapFromGame = false;
                        opt.PitchShiftFromOnsets = anchored;
                        QueueLog("[BingChart] ⚠ 时间轴退回离线解析。原因：" + tlFail);
                    }

                    if (job.Discard) return;
                    var result = IceChartBuilder.Build(pc, audio, ice, ffmpeg, outDir, opt);
                    if (!result.Ok) job.Error = result.Error;
                    else
                    {
                        job.Report = result.Chart.Report;
                        job.AudioOrigin = result.Chart.AudioOrigin;
                        job.Source = tlFail == null ? "游戏时刻表" : "离线解析";
                        int count = result.Chart.Notes.FindAll(n => n.AudioHz > 0).Count;
                        if (result.Chart.RefHz > 0)
                            job.Pitch = result.Chart.RefHz.ToString("0.0") + " Hz   /   "
                                + (count * 100.0 / result.Chart.Notes.Count).ToString("0.0") + "%";
                    }
                }
                catch (Exception e) { job.Error = e.GetType().Name + ": " + e.Message; }
                finally
                {
                    job.Elapsed = sw.Elapsed.TotalSeconds.ToString("0.0") + "s";
                    job.Done = true;
                    if (job.Discard) ReleaseOutput(outDir);
                }
            });
        }

        static void PollConversion()
        {
            var job = activeConversion;
            if (job == null) return;
            if (!job.Done)
            {
                ConvertStep = job.Step;
                ConvertProgress01 = job.Progress;
                return;
            }
            activeConversion = null;
            Converting = false;
            LastError = job.Error;
            if (LastError.Length != 0)
            {
                ReleaseOutput(job.Directory);
                QueueLog("[BingChart] 转换失败：" + LastError);
                return;
            }
            ReleaseOutput(ConvertDir);
            ConvertDir = job.Directory;
            convertedOrigin = job.AudioOrigin;
            LastReport = job.Report;
            lastTrack = job.Settings;
            lastPitch = job.Pitch;
            lastSource = job.Source;
            SongConverted = true;
            ConvertProgress01 = 1f;
            ConvertStep = "转换完成";
            ConvertProgress = "完成，用时 " + job.Elapsed;
            QueueLog("[BingChart] 转换完成 用时 " + job.Elapsed + " ｜" + LastReport);
            RunPendingAttach();
        }

        // 后台线程不直接调 UMM 的 Logger（怕不是线程安全的），先存下来由主线程发出去
        static readonly object logLock = new object();
        static readonly List<string> pendingLogs = new List<string>();

        static void QueueLog(string s)
        {
            lock (logLock) { if (pendingLogs.Count < 64) pendingLogs.Add(s); }
        }

        static void FlushLogs()
        {
            string[] arr = null;
            lock (logLock)
            {
                if (pendingLogs.Count == 0) return;
                arr = pendingLogs.ToArray();
                pendingLogs.Clear();
            }
            if (Entry == null) return;
            foreach (string s in arr) Entry.Logger.Log(s);
        }

        internal static void RunPendingAttach()
        {
            if (!SongConverted) return;
            pendingManualAttach = !cfg.AutoSwitch;
            if (pendingManualAttach)
            {
                Overlay.Toast("冰谱已就绪，请点击加载冰音");
                return;
            }
            AttachIce();
        }

        // ================= 播放 =================
        //
        // ★ 关键设计：**绝不替换游戏自己的 AudioClip**。
        //   之前用 AudioClip.Create(stream:false) + SetData 造了一个 150 秒 ≈26MB 的内存音频去替换，
        //   游戏用 PlayScheduled(dspTime) 采样级同步，那一刻数据还没上传到音频线程 →
        //   实际起播晚一个不固定的量 → 听感就是"忽前忽后、±3 秒都有"。
        //
        //   现在改成：游戏音乐完全不动；我们另开一路音源播「纯冰音层」，
        //   并且**每帧把我们的播放位置同步到游戏自己的播放进度**（scrConductor 的播放头）。
        //   游戏判定砖块用的就是这个进度，所以冰音天然和砖块同一个时间基准。
        static AudioSource IceSource;
        static AudioClip IceSoloClip;
        public static int songPosMiss;          // 读不到播放进度的次数（诊断用）
        public static string songPosHow = "未尝试";
        public static float lastDriftMs;        // 最近一次测到的偏差（毫秒）
        static int diagFrames;                  // 进关卡后打了多少帧诊断日志
        static double lastGamePos = -1;         // 上一帧的游戏播放进度
        static float lastGameAdvanceAt;         // 游戏播放进度最后一次变化的时刻
        static float lastDriftLog;              // 上次写同步日志的时刻
        static float lastClockDiag;             // 上次写「三个时钟对照」的时刻
        static float gameSongVolume = 1f;       // 挂载时记住的游戏音乐音量
        static int posUnit;                     // 播放头单位：0=未知 1=秒 2=毫秒

        static void AttachIce()
        {
            StopPlayback();
            string use = Path.Combine(ConvertDir, "ice_only.wav");
            if (!File.Exists(use)) { LastError = "找不到转换产物"; return; }
            try
            {
                float[] data; int rate, ch, frames;
                rate = Wav.ReadPcm(File.ReadAllBytes(use), out data, out ch, out frames);
                if (rate <= 0 || frames <= 0) { LastError = "冰音文件读不出来"; return; }
                // ★ lengthSamples 是「每声道」的采样数。Wav.ReadPcm 返回的是交错数组（frames*ch），
                //   直接拿 data.Length 当长度会按声道数放大（立体声就长一倍，后半段变静音）。
                IceSoloClip = AudioClip.Create("bingchart_ice", frames, ch, rate, false);
                if (!IceSoloClip.SetData(data, 0)) throw new IOException("无法写入冰音");
                pendingManualAttach = false;

                var go = new GameObject("BingChart_Ice");
                IceSource = go.AddComponent<AudioSource>();
                IceSource.playOnAwake = false;
                IceSource.loop = false;
                IceSource.spatialBlend = 0f;
                IceSource.volume = IceSynth.LiveVolume(cfg.IceVolume);
                IceSource.ignoreListenerPause = true;
                IceSource.clip = IceSoloClip;
                musicAlign.AudioOrigin = convertedOrigin;

                if (!editorHasPlayState || session.Running) UpdateOriginalVolume();
                lastGamePos = -1;
                lastGameAdvanceAt = Time.unscaledTime;
                musicAlign.Reset();          // 重新对表：偏移要按这一局现测
                Overlay.Toast(cfg.MixOverlay ? "冰音已就绪（叠加在原曲上）" : "冰音已就绪（原曲已静音）");
                Entry.Logger.Log("[BingChart] 冰音层已挂载: " + Path.GetFileName(use)
                    + " 时长 " + IceSoloClip.length.ToString("0.0") + "s  叠加=" + cfg.MixOverlay
                    + "  播放头来源=" + songPosHow);
            }
            catch (Exception e) { StopPlayback(); LastError = "挂载冰音失败: " + e.Message; }
        }

        static void EndPlaytest()
        {
            if (IceSource != null) IceSource.Stop();
            RestoreOriginalVolume();
            StopAllPreviews();
            lastPos = -1f;
            lastGamePos = -1;
            lastGameAdvanceAt = Time.unscaledTime;
            lastDriftMs = 0;
            diagFrames = 0;
            posUnit = 0;
            musicAlign.Reset();
        }

        static void StopPlayback()
        {
            EndPlaytest();
            if (IceSource != null)
            {
                UnityEngine.Object.Destroy(IceSource.gameObject);
                IceSource = null;
            }
            ReleaseClip(ref IceSoloClip);
            musicAlign.AudioOrigin = 0;
        }

        static void ReleaseClip(ref AudioClip clip)
        {
            if (clip != null) UnityEngine.Object.Destroy(clip);
            clip = null;
        }

        static void RestoreOriginalVolume()
        {
            if (GameSong != null) GameSong.volume = gameSongVolume;
            GameSong = null;
        }

        static void UpdateOriginalVolume()
        {
            if (GameSong != null && GameSong.clip == null) RestoreOriginalVolume();
            if (GameSong == null)
            {
                GameSong = FindGameSong();
                if (GameSong == null) return;
                gameSongVolume = GameSong.volume;
            }
            float want = cfg.MixOverlay ? Mathf.Clamp01(gameSongVolume * cfg.OriginalVolume) : 0f;
            if (Mathf.Abs(GameSong.volume - want) > 0.001f) GameSong.volume = want;
        }

        static void SyncPlayback()
        {
            if (SoloPreviewSource != null) SoloPreviewSource.volume = IceSynth.LiveVolume(cfg.IceVolume);
            if (IceSource == null || IceSoloClip == null) return;
            if (!cfg.Enabled || (editorHasPlayState && !session.Running))
            {
                if (IceSource.isPlaying) IceSource.Pause();
                RestoreOriginalVolume();
                return;
            }
            UpdateOriginalVolume();

            double raw;
            double clock = GameSongPos(out raw);        // 判定时钟 songposition_minusi（秒）
            float now = Time.unscaledTime;
            double songTime = (GameSong != null) ? GameSong.time : -1.0;

            // 对齐器在比较两个播放头之前先扣掉谱面时间原点差。
            musicAlign.Update(songTime, clock, now);
            double pos = musicAlign.Apply(clock);

            // ---- 诊断：进关卡后头 300 帧每帧打一条，之后每秒一条 ----
            //   ★ 之前就是「默默什么都不做」，外面完全看不见哪里断了。现在每一帧都有数可查。
            diagFrames++;
            if (diagFrames < 300 || now - lastDriftLog > 1f)
            {
                var sb = new StringBuilder();
                sb.Append("[BingChart] 播放头 ").Append(songPosHow)
                  .Append(" 原始=").Append(raw.ToString("0.###"))
                  .Append(" 选用=").Append(pos.ToString("0.###")).Append("s")
                  .Append(" song.time=").Append(songTime.ToString("0.###"))
                  .Append(" 对齐=").Append(musicAlign.Ready
                          ? (musicAlign.Offset * 1000.0).ToString("+0;-0;0") + "ms"
                          : "未测到")
                  .Append(" 冰音=").Append(IceSource.time.ToString("0.###"))
                  .Append(" 在播=").Append(IceSource.isPlaying)
                  .Append(" 重定位=").Append(syncJumps);
                if (now - lastClockDiag > 1f)
                {
                    lastClockDiag = now;
                    sb.Append(" ｜").Append(ClockDiag());
                }
                lastDriftLog = now;
                if (Entry != null) Entry.Logger.Log(sb.ToString());
            }

            pos -= cfg.PlaybackOffsetMs / 1000.0;
            if (pos < 0) { if (IceSource.isPlaying) IceSource.Pause(); return; }
            IceSource.volume = IceSynth.LiveVolume(cfg.IceVolume);

            // ---- 游戏音乐还没真正开始播 → 冰音也别出声 ----
            //   用户反馈：「转换完就自己开始播了」。那是因为编辑器静止时那个时钟也在慢慢走
            //   （它很可能是拿全局 dspTime 算出来的），所以必须等音乐真的动了才放。
            //   判据用 song.time（音频源自己的播放头），没找到音频源就放行（fail-open，宁可出声也别哑）。
            // 暂停在歌曲中间时 time 仍大于零，不能靠判定时钟停滞半秒后才静音。
            if (GameSong != null && GameSong.clip != null && (!GameSong.isPlaying || GameSong.time <= 0.001f))
            {
                if (IceSource.isPlaying) IceSource.Pause();
                return;
            }

            // ---- 判「游戏在不在走」----
            //   ★ 不再用 hasSongStarted 硬拦 —— 编辑器里那个字段不一定为真，
            //     上一版就是这样把冰音全程按住了（用户看到"转换成功但一点声都没有"）。
            //
            //   ★★ 关键修复：播放头回退时必须**重置基准**。
            //     用户反馈：转换完冰音开始播了，一点「开始游戏」就再也不出声。
            //     原因是编辑器静止时游戏时钟在慢慢走，lastGamePos 已经涨到很大；
            //     真正开局时时钟归零，`pos > lastGamePos` 就**永远**不成立 →
            //     advancing 永远 false → 冰音被永久按住。
            //     现在只要发现回退（>=0.25s）就把基准重置回去，并当作"重开一局"。
            if (pos < lastGamePos - 0.25)
            {
                restarts++;
                musicAlign.Reset();      // 重开一局：偏移要重新现测（上一局的校准值不能带过来）
                pos = clock - cfg.PlaybackOffsetMs / 1000.0;
                lastGamePos = pos;
                lastGameAdvanceAt = now;
                if (IceSource.isPlaying) { IceSource.Stop(); }   // 回退时分位全错，直接停掉等重新对表
                lastPos = (float)pos;
                return;
            }
            if (pos > lastGamePos + 1e-6) { lastGamePos = pos; lastGameAdvanceAt = now; }
            bool advancing = (now - lastGameAdvanceAt) < 0.5f;

            if (!advancing)
            {
                if (IceSource.isPlaying) IceSource.Pause();
                return;
            }
            if (pos >= IceSoloClip.length - 0.03)
            {
                if (IceSource.isPlaying) IceSource.Stop();
                return;
            }

            if (!IceSource.isPlaying)
            {
                IceSource.time = (float)Mathf.Clamp((float)pos, 0f, IceSoloClip.length - 0.01f);
                IceSource.Play();
                lastPos = (float)pos;
                return;
            }

            // 偏差超过 25ms 就掰回去（游戏判定砖块的精度就是这个量级）
            float drift = (float)pos - IceSource.time;
            lastDriftMs = drift * 1000f;
            if (Mathf.Abs(drift) > 0.025f)
            {
                IceSource.time = (float)Mathf.Clamp((float)pos, 0f, IceSoloClip.length - 0.01f);
                syncJumps++;
            }
            lastPos = (float)pos;
        }

        /// <summary>
        /// 读游戏自己的播放进度（秒）—— 这就是游戏判定砖块用的那个时钟，
        /// 也是 `scrFloor.entryTime` 所在的那个时间基准，所以冰音的落点必须用它。
        ///
        /// 成员名是从游戏 Assembly-CSharp.dll 元数据实测出来的真名：
        ///   scrConductor（实例属性）songposition_minusi   ← 首选
        ///   scrConductor（实例字段）_songposition_minusi   ← 备选（属性背后的字段）
        ///   scrConductor（实例属性）songposition_minusv   ← 再备选
        /// 注意：scrConductor 上**没有** songposition 这个成员，别再退回它。
        ///
        /// ★单位判断只用「范围」，不跟 song.time 比大小。
        ///   因为实测两者差 ~70ms（关卡 offset + 校准），拿它们互比会被这个偏移带偏，
        ///   在刚开播、两个候选都没拉开距离时判错单位 → 整个位置全错。
        ///   范围判定：真实的秒值一定落在曲子长度附近；真实毫秒值只有 ÷1000 才落进去。
        /// </summary>
        static double GameSongPos(out double raw)
        {
            raw = 0;
            try
            {
                object inst = FindConductor();
                if (inst == null) { songPosHow = "无 scrConductor 实例"; songPosMiss++; return -1; }

                string how = "songposition_minusi";
                object v = GetInstanceMember(inst, "songposition_minusi");
                if (v == null)
                {
                    how = "_songposition_minusi";
                    v = GetInstanceMember(inst, "_songposition_minusi");
                }
                if (v == null)
                {
                    how = "songposition_minusv";
                    v = GetInstanceMember(inst, "songposition_minusv");
                }
                if (v == null)
                {
                    if (GameSong != null) { songPosHow = "兜底 song.time"; raw = GameSong.time; return raw - musicAlign.AudioOrigin; }
                    songPosHow = "读不到播放头"; songPosMiss++;
                    return -1;
                }

                raw = Convert.ToDouble(v);

                // 单位：只用范围判（IceSoloClip 时长 + 60s 容差）
                double lim = (IceSoloClip != null ? IceSoloClip.length : 600.0) + 60.0;
                double a = Math.Abs(raw);
                if (a <= lim) posUnit = 1;                    // 直接落在曲长范围内 → 秒
                else if (a / 1000.0 <= lim) posUnit = 2;       // 除以 1000 才落进来 → 毫秒
                else if (posUnit == 0) posUnit = 1;            // 两个都不像 → 先按秒，别乱除

                songPosHow = how + (posUnit == 2 ? "(ms)" : "(s)");
                return posUnit == 2 ? raw / 1000.0 : raw;
            }
            catch (Exception e) { songPosHow = "读取出错 " + e.GetType().Name; songPosMiss++; return -1; }
        }

        /// <summary>拿 scrConductor 的单例（静态字段 _instance → 静态属性 instance）。</summary>
        static object FindConductor()
        {
            Type t = FindType("scrConductor");
            if (t == null) return null;
            object inst = GetStaticMember(t, "_instance");
            if (inst == null) inst = GetStaticMember(t, "instance");
            return inst;
        }

        /// <summary>
        /// 把游戏这一帧的三个时钟一起打出来，用来量「固定差多少」：
        ///   minusi = 判定用的时钟（冰音跟的就是它）
        ///   minusv = 视觉用的时钟（画面上砖块落点的时钟）
        ///   song.time = 音频源自己的播放头
        /// 三者之间的差就是「校准偏移」，通常几十毫秒。
        /// </summary>
        static string ClockDiag()
        {
            try
            {
                object inst = FindConductor();
                if (inst == null) return "时钟: 无实例";
                string mi = Num(GetInstanceMember(inst, "songposition_minusi"));
                string mv = Num(GetInstanceMember(inst, "songposition_minusv"));
                string st = (GameSong != null) ? GameSong.time.ToString("0.000") : "无";
                return "minusi=" + mi + " minusv=" + mv + " song.time=" + st;
            }
            catch { return "时钟: 读取异常"; }
        }

        static string Num(object v)
        {
            if (v == null) return "无";
            try { return Convert.ToDouble(v).ToString("0.000"); }
            catch { return "非数字"; }
        }

        // 注：scrConductor 上确实有 hasSongStarted 字段（元数据实测），但**不能拿它当播放门槛** ——
        // 在关卡编辑器里这个字段不一定为真，用它拦会导致冰音全程不出声。
        // 现在只按「播放头有没有在推进」判断游戏在不在走。

        static object GetStaticMember(Type t, string name)
        {
            if (t == null) return null;
            try
            {
                var fi = t.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (fi != null) return fi.GetValue(null);
                var pi = t.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (pi != null && pi.CanRead) return pi.GetValue(null, null);
            }
            catch { }
            return null;
        }

        static object GetInstanceMember(object inst, string name)
        {
            try
            {
                var ty = inst.GetType();
                var pi = ty.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (pi != null && pi.CanRead && pi.GetIndexParameters().Length == 0)
                    return pi.GetValue(inst, null);
                var mi = ty.GetMethod("get_" + name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (mi != null && mi.GetParameters().Length == 0)
                    return mi.Invoke(inst, null);
                var fi = ty.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fi != null) return fi.GetValue(inst);
            }
            catch { }
            return null;
        }

        static AudioSource FindGameSong()
        {
            try
            {
                object inst = FindConductor();
                if (inst == null) return null;
                var ty = inst.GetType();
                // 元数据实测：scrConductor 上有 song / song2 / song3 三个 AudioSource 字段，
                // 常规游玩用的是 song；歌曲开始前 song.clip 可能还没设，所以按顺序取第一个带 clip 的。
                AudioSource first = null;
                foreach (string name in new[] { "song", "song2", "song3" })
                {
                    var fi = ty.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (fi == null) continue;
                    var src = fi.GetValue(inst) as AudioSource;
                    if (src == null) continue;
                    if (first == null) first = src;
                    if (src.clip != null) return src;
                }
                return first;
            }
            catch { return null; }
        }

        // ================= 试听 / 音色 =================
        /// <summary>
        /// 把两个「试听」音源都停掉并销毁。
        ///
        /// ★为什么必须有这个：`SoloPreviewSource` 建的时候用了 DontDestroyOnLoad，
        ///   但以前**没有任何地方停它** —— 点一次「试播冰音层」就会一直放，
        ///   退出关卡也还在响（用户反馈：「在谱子页面点开设置突然就开始播放只有冰的音乐，
        ///   退出谱子声音还在」）。现在离开关卡 / 关掉设置页都会走这里。
        /// </summary>
        public static void StopAllPreviews()
        {
            try { if (PreviewSource != null) { PreviewSource.Stop(); UnityEngine.Object.Destroy(PreviewSource.gameObject); } }
            catch { }
            PreviewSource = null;
            ReleaseClip(ref PreviewClip);
            try { if (SoloPreviewSource != null) { SoloPreviewSource.Stop(); UnityEngine.Object.Destroy(SoloPreviewSource.gameObject); } }
            catch { }
            SoloPreviewSource = null;
            ReleaseClip(ref SoloPreviewClip);
        }

        public static void PreviewIce(bool melody = false)
        {
            try
            {
                // ★每次点都从头播。
                //   之前做成「再点一下就是停」，结果**连点就变成 播/停/播/停**，
                //   用户反馈「连续点击试听不会连续播放」。短样本不需要停，
                //   长的那层（试播冰音层）才需要。
                float[] data; int rate, ch, frames;
                rate = Wav.ReadPcm(File.ReadAllBytes(Path.Combine(ModPath, "audio", cfg.IceFile)),
                                  out data, out ch, out frames);
                if (rate <= 0 || frames <= 0) { LastError = "冰音读不出来"; return; }

                // ★把当前音色效果套上去：试听听到的就是实际会用的音色
                //   ★★ 用户要求「冰音退回不变音的版本」→ 统一由 IceSynth.FxEnabled 关掉
                int fx = IceSynth.FxEnabled
                       ? Mathf.Clamp(cfg.IceEffect, 0, IceSynth.EffectNames.Length - 1) : 0;
                if (fx > 0) data = IceSynth.ApplyEffect(data, rate, fx);

                if (melody)
                {
                    data = UI.TuningDemo.Render(data, rate, ch, cfg);
                    frames = data.Length; ch = 1; rate = Dsp.Rate;
                }
                if (SoloPreviewSource != null) SoloPreviewSource.Stop();
                if (PreviewSource == null)
                {
                    var go = new GameObject("BingChart_Preview");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    PreviewSource = go.AddComponent<AudioSource>();
                    PreviewSource.playOnAwake = false;
                    PreviewSource.spatialBlend = 0f;
                    PreviewSource.ignoreListenerPause = true;
                }
                // ★变调类效果（女声/男声/花栗鼠/怪兽）**只改音高比例、不改波形**，
                //   所以光靠 ApplyEffect 是听不出区别的（用户反馈「男声/怪兽/花栗鼠都没效果」）。
                //   试听这里用「按比例改采样率」的办法把音高搬上去 —— 采样率高 r 倍就高 r 倍音。
                int playRate = Mathf.Clamp((int)Math.Round(rate * IceSynth.EffectPitchRatio(fx)), 4000, 192000);
                ReleaseClip(ref PreviewClip);
                PreviewClip = AudioClip.Create("bingpreview", frames, ch, playRate, false);
                PreviewClip.SetData(data, 0);
                PreviewSource.clip = PreviewClip;
                PreviewSource.volume = Mathf.Clamp01(cfg.Volume * cfg.IceVolume);
                PreviewSource.Stop();
                PreviewSource.time = 0f;
                PreviewSource.Play();
                Overlay.Toast(melody ? "试听五音" : cfg.IceFile, 1.2f);
            }
            catch (Exception e) { LastError = "试听失败: " + e.Message; }
        }

        /// <summary>
        /// 试播「纯冰音层」（转换产物 ice_only.wav），**完全不接游戏时钟、不用游戏音乐**。
        /// 用途：把「音频这一层本身有没有声音」和「跟游戏时钟同步对不对」分开验证。
        /// 如果这个按钮点了有声音、而进关卡没声音，那问题一定在同步那一段，不在音频。
        /// </summary>
        public static void PreviewSolo()
        {
            try
            {
                // ★再点一下 = 停。以前这里没有停的路子，点了就一直放（用户踩过）。
                if (SoloPreviewSource != null && SoloPreviewSource.isPlaying)
                {
                    SoloPreviewSource.Stop();
                    Overlay.Toast("试播已停止");
                    return;
                }
                if (PreviewSource != null) PreviewSource.Stop();
                string use = Path.Combine(ConvertDir, "ice_only.wav");
                if (!SongConverted || !File.Exists(use)) { LastError = "请先在设置中点击开始转换"; return; }
                float[] data; int rate, ch, frames;
                rate = Wav.ReadPcm(File.ReadAllBytes(use), out data, out ch, out frames);
                if (rate <= 0 || frames <= 0) { LastError = "冰音层读不出来"; return; }

                if (SoloPreviewSource == null)
                {
                    var go = new GameObject("BingChart_SoloPreview");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    SoloPreviewSource = go.AddComponent<AudioSource>();
                    SoloPreviewSource.playOnAwake = false;
                    SoloPreviewSource.spatialBlend = 0f;
                    SoloPreviewSource.ignoreListenerPause = true;
                }
                ReleaseClip(ref SoloPreviewClip);
                SoloPreviewClip = AudioClip.Create("bingchart_solo", frames, ch, rate, false);
                SoloPreviewClip.SetData(data, 0);

                // 顺便算一下这层到底有没有信号（没信号就是转换那一端的问题）
                float peak = 0f; double sq = 0;
                for (int i = 0; i < data.Length; i++) { float a = Math.Abs(data[i]); if (a > peak) peak = a; sq += (double)data[i] * data[i]; }
                double rms = Math.Sqrt(sq / Math.Max(1, data.Length));

                SoloPreviewSource.Stop();
                SoloPreviewSource.clip = SoloPreviewClip;
                SoloPreviewSource.volume = IceSynth.LiveVolume(cfg.IceVolume);
                SoloPreviewSource.time = 0f;
                SoloPreviewSource.Play();

                Overlay.Toast("试播冰音层（不接游戏时钟）：峰值 " + peak.ToString("0.000"));
                Entry.Logger.Log("[BingChart] 试播 ice_only.wav  帧=" + frames + " 声道=" + ch + " 采样率=" + rate
                    + " 峰值=" + peak.ToString("0.0000") + " RMS=" + rms.ToString("0.0000")
                    + " 音量=" + cfg.IceVolume.ToString("0.00"));
                if (peak < 0.0005) LastError = "冰音层几乎是静音（峰值 " + peak.ToString("0.0000") + "）";
            }
            catch (Exception e) { LastError = "试播失败: " + e.Message; }
        }

        public static void CycleIce()
        {
            try
            {
                string dir = Path.Combine(ModPath, "audio");
                var list = new List<string>();
                foreach (string f in Directory.GetFiles(dir, "*.wav")) list.Add(Path.GetFileName(f));
                list.Sort(StringComparer.OrdinalIgnoreCase);
                if (list.Count < 2) { Overlay.Toast("将更多 WAV 放入 audio 目录"); return; }
                int i = list.IndexOf(cfg.IceFile);
                cfg.IceFile = list[(i + 1) % list.Count];
                Overlay.Toast("音色 → " + cfg.IceFile);
            }
            catch { }
        }

        // ================= UI 辅助 =================
        /// <summary>切换界面语言（以前这里只存了个配置，什么都没变 —— 用户反馈"改语言没反应"）。</summary>
        public static void ApplyLanguage()
        {
            Loc.Lang = cfg.LangIndex;
            SaveConfig();
            Overlay.Toast("语言 → " + LangName());
        }

        static string LangName()
        {
            switch (cfg.LangIndex)
            {
                case 1: return "English";
                case 2: return "한국어";
                default: return "简体中文";
            }
        }

        /// <summary>快捷键显示。副键为空时就是单键（用户要求「一个键也可以」）。</summary>
        public static string HotkeyText()
        {
            if (string.IsNullOrEmpty(cfg.HotkeySub) || cfg.HotkeySub == "None") return KeyName(cfg.HotkeyMain);
            return KeyName(cfg.HotkeyMain) + " + " + KeyName(cfg.HotkeySub);
        }

        static string KeyName(string k)
        {
            if (string.IsNullOrEmpty(k) || k == "None") return "—";
            if (Loc.Lang != 0) return k.Replace("LeftControl","L Ctrl").Replace("RightControl","R Ctrl");
            switch (k)
            {
                case "LeftControl": return "左Ctrl";
                case "RightControl": return "右Ctrl";
                case "LeftShift": return "左Shift";
                case "RightShift": return "右Shift";
                case "LeftAlt": return "左Alt";
                case "RightAlt": return "右Alt";
                case "Tab": return "Tab";
                case "Space": return "空格";
                default: return k;
            }
        }

        // ★AcknowledgeHint() / ResetHint() 随首次提示一起删除。

        /// <summary>全部重置成出厂默认（保留语言这种界面偏好）。</summary>
        public static void ResetAll()
        {
            int lang = cfg.LangIndex;
            cfg = new Config();
            cfg.LangIndex = lang;
            SaveConfig();
            Overlay.Toast("已全部恢复默认设置");
            if (Entry != null) Entry.Logger.Log("[BingChart] 全部设置已重置为默认");
        }

        /// <summary>只重置某一组设置成默认值。section 见 Overlay 里各分区的 id。</summary>
        public static void ResetSection(string section)
        {
            var d = new Config();
            switch (section)
            {
                case "mix":
                    cfg.MixOverlay = d.MixOverlay; cfg.IceVolume = d.IceVolume;
                    cfg.OriginalVolume = d.OriginalVolume;
                    break;
                case "keys":
                    cfg.HotkeyMain = d.HotkeyMain; cfg.HotkeySub = d.HotkeySub;
                    cfg.AutoSwitch = d.AutoSwitch; CaptureMode = 0;
                    break;
                case "basic":
                    cfg.Enabled = d.Enabled; cfg.Volume = d.Volume;
                    cfg.MixOverlay = d.MixOverlay; cfg.OriginalVolume = d.OriginalVolume;
                    cfg.IceVolume = d.IceVolume; cfg.IceFile = d.IceFile;
                    cfg.AutoSwitch = d.AutoSwitch;
                    cfg.HotkeyMain = d.HotkeyMain; cfg.HotkeySub = d.HotkeySub;
                    break;
                case "pitch":
                    cfg.ConcertPitch = d.ConcertPitch;
                    cfg.ReferenceTuning = d.ReferenceTuning;
                    cfg.PitchRelative = d.PitchRelative; cfg.PitchCompress = d.PitchCompress;
                    cfg.PitchMaxSemitone = d.PitchMaxSemitone; cfg.PitchLowHz = d.PitchLowHz;
                    cfg.PitchHighHz = d.PitchHighHz; cfg.OpeningPercent = d.OpeningPercent;
                    break;
                case "multi":
                    cfg.ClusterMode = d.ClusterMode; cfg.PressPitch = d.PressPitch;
                    cfg.PressSemitone2 = d.PressSemitone2; cfg.PressSemitone3 = d.PressSemitone3;
                    cfg.PressSemitone4 = d.PressSemitone4; cfg.MultiTapUseAudio = d.MultiTapUseAudio;
                    cfg.MultiTapGapMs = d.MultiTapGapMs; cfg.MultiTapMaxCluster = d.MultiTapMaxCluster;
                    break;
                case "sound":
                    cfg.IceLengthMs = d.IceLengthMs; cfg.DensityCompensation = d.DensityCompensation;
                    break;
                case "sync":
                    cfg.ExtraOffsetMs = d.ExtraOffsetMs; cfg.PlaybackOffsetMs = d.PlaybackOffsetMs;
                    break;
                case "convert":
                    cfg.ChartOnlyFallback = d.ChartOnlyFallback; cfg.TailSeconds = d.TailSeconds;
                    cfg.OnsetSensitivity = d.OnsetSensitivity;
                    break;
                case "ui":
                    cfg.LangIndex = Loc.Lang = d.LangIndex; cfg.Snow = d.Snow;
                    break;
            }
            SaveConfig();
            Overlay.Toast("这一组已恢复默认");
        }

        public static string DiagText()
        {
            // 每一小段都单独过 Loc.T：整串是拼起来的，只有逐段翻译才认得出来
            var sb = new StringBuilder();
            sb.Append(Loc.T("版本 ")).Append(Version).Append(Loc.T("　心跳 ")).Append(Heartbeat).Append('\n');
            sb.Append(Loc.T("场景 ")).Append(lastScene).Append(Loc.T("　关卡 "))
              .Append(Loc.T(string.IsNullOrEmpty(CurrentSongKey) ? "未绑定" : "已绑定")).Append('\n');
            if (!string.IsNullOrEmpty(CurrentSongKey))
            {
                sb.Append(Loc.T("曲名 ")).Append(CurrentSongTitle).Append('\n');
                sb.Append(Loc.T("谱面 ")).Append(Path.GetFileName(CurrentChartPath))
                  .Append(Loc.T("　音频 "))
                  .Append(string.IsNullOrEmpty(CurrentAudioPath) ? Loc.T("无") : Path.GetFileName(CurrentAudioPath)).Append('\n');
                sb.Append(Loc.T("产物 ")).Append(ConvertDir).Append('\n');
            }
            sb.Append(Loc.T("状态 "))
              .Append(Loc.T(Converting ? "转换中" : pendingManualAttach ? "冰谱已就绪，请点击加载冰音" :
                    (IceSource != null && cfg.Enabled ? "冰谱播放中" : "未转换")))
              .Append(Loc.T("失败重进 ")).Append(restarts).Append(Loc.T("　重定位 "))
              .Append(syncJumps).Append('\n');
            sb.Append(Loc.T("播放头 ")).Append(Loc.T(songPosHow))
              .Append(songPosMiss > 0 ? (Loc.T("（读不到 ") + songPosMiss + Loc.T(" 次）")) : Loc.T("（正常）"))
              .Append(Loc.T("　偏差 ")).Append(lastDriftMs.ToString("+0;-0;0")).Append("ms")
              // ★冰音实际对齐的是「原曲播放头」，不是判定时钟（两者实测差 ~65ms）
              .Append(Loc.T("　对齐原曲 "))
              .Append(musicAlign.Ready
                      ? (musicAlign.Offset * 1000.0).ToString("+0;-0;0") + "ms"
                      : Loc.T("未测到"));
            if (!string.IsNullOrEmpty(LastReport)) sb.Append('\n').Append(LastReport);
            if (!string.IsNullOrEmpty(LastError)) sb.Append('\n').Append(Loc.T("错误: ")).Append(Loc.T(LastError));
            return sb.ToString();
        }

        public static void ClearTemp()
        {
            try
            {
                if (Converting) { Overlay.Toast("转换中"); return; }
                UnloadTrack();
                Overlay.Toast("已清除转换缓存");
                Entry.Logger.Log("[BingChart] 清除 %temp%\\BingChart");
            }
            catch (Exception e) { LastError = "清除失败: " + e.Message; }
        }

        public static void OpenTempDir()
        {
            try
            {
                string root = Path.Combine(Path.GetTempPath(), "BingChart");
                Directory.CreateDirectory(root);
                Process.Start("explorer.exe", Directory.Exists(ConvertDir) ? ConvertDir : root);
            }
            catch (Exception e) { LastError = "打不开目录: " + e.Message; }
        }

        /// <summary>用系统默认浏览器打开一个链接（失败也不抛，只写日志）。</summary>
        public static void OpenUrl(string url)
        {
            try
            {
                Application.OpenURL(url);
                Overlay.Toast("已在浏览器打开");
                Entry.Logger.Log("[BingChart] 打开链接 " + url);
            }
            catch (Exception e)
            {
                LastError = "打不开链接: " + e.Message;
                try { Process.Start(url); } catch { }
            }
        }

        public static void OnGUI(UnityModManager.ModEntry mod) => Overlay.Launcher();

        public static void OnSaveGUI(UnityModManager.ModEntry mod) { SaveConfig(); }

        // ================= 反射 / 文件 =================
        static Type FindType(string name)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(name);
                if (t != null) return t;
            }
            return null;
        }

        static string CallString(object target, string method)
        {
            if (target == null) return null;
            try
            {
                var mi = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public);
                return mi == null ? null : mi.Invoke(target, null) as string;
            }
            catch { return null; }
        }

        static string MakeKey(string chartPath, string title)
        {
            string s = !string.IsNullOrEmpty(title) ? title : Path.GetFileNameWithoutExtension(chartPath);
            return SafeName(s);
        }

        public static string SafeName(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c > 127) sb.Append(c);
            string k = sb.ToString().Trim();
            return k.Length > 60 ? k.Substring(0, 60) : k;
        }

        public static string GuessGameDir()
        {
            try
            {
                string p = ModPath;
                for (int i = 0; i < 8 && !string.IsNullOrEmpty(p); i++)
                {
                    p = Path.GetDirectoryName(p);
                    if (p == null) break;
                    if (Directory.Exists(Path.Combine(p, "A Dance of Fire and Ice_Data")) ||
                        Directory.Exists(Path.Combine(p, "Mods")) ||
                        Directory.Exists(Path.Combine(p, "ffmpeg"))) return p;
                }
            }
            catch { }
            return null;
        }

        public static KeyCode ParseKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return KeyCode.None;
            try { return (KeyCode)Enum.Parse(typeof(KeyCode), name); }
            catch { return KeyCode.None; }
        }

        // ================= 配置 =================
        static string ConfigPath { get { return Path.Combine(ModPath, "config.json"); } }
        static string lastJson = null;

        static void LoadConfig()
        {
            try
            {
                if (File.Exists(ConfigPath))
                    cfg = Config.Read(File.ReadAllText(ConfigPath, Encoding.UTF8), out FirstRun);
                Loc.Lang = cfg.LangIndex;
                lastJson = cfg.Serialize(FirstRun);
            }
            catch (Exception ex) { Entry.Logger.Error("读取冰谱配置失败 " + ex.Message); }
        }

        public static void SaveConfig()
        {
            try
            {
                string json = cfg.Serialize(FirstRun);
                if (json == lastJson) return;
                File.WriteAllText(ConfigPath, json, Encoding.UTF8);
                lastJson = json;
            }
            catch (Exception ex) { Entry.Logger.Error("保存冰谱配置失败 " + ex.Message); }
        }
    }
}
