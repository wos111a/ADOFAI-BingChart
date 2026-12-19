using System;
using System.IO;
using UnityEngine;
using UnityModManagerNet;

namespace BingChart
{
    public static partial class ModMain
    {
        static void Check(bool passed,string test)
        {
            if (!passed) throw new InvalidOperationException(test);
            Console.WriteLine("OK  "+test);
        }

        static void Frame()
        {
            Time.unscaledTime+=.2f;
            DetectLevel();
            PollConversion();
            HandleActions();
            HandleHotkey();
            BlockEditorKeys(UiSettingsOpen);
            SyncPlayback();
        }

        sealed class Panel : UI.Canvas
        {
            public override void Box(float x,float y,float w,float h,int rgb,float radius) {}
            public override void Line(float x,float y,float x2,float y2,int rgb,float width) {}
            public override void Text(float x,float y,float w,float h,string text,int size,int color,UI.Align align,bool bold) {}
            public override void Clip(float x,float y,float w,float h) {}
            public override void EndClip() {}
            public override void Ice(float x,float y,float size) {}
        }

        static void Main()
        {
            var root=Directory.CreateTempSubdirectory("BingEditorTest-");
            try
            {
                Entry=new UnityModManager.ModEntry();
                ModPath=root.FullName;
                void OpenSettings()
                {
                    UiSettingsOpen=false;
                    bool hadPopup=scnEditor.instance.showingPopup;
                    Input.Shortcut=true;
                    Frame();
                    Input.Shortcut=false;
                    Check(UiSettingsOpen && activeConversion==null && !Converting && LastError=="",
                        "Ctrl+Tab 只打开设置，不启动转换");
                    Check(scnEditor.instance.showingPopup,"设置打开期间屏蔽编辑器快捷键");
                    UiSettingsOpen=false;
                    BlockEditorKeys(false);
                    Check(scnEditor.instance.showingPopup==hadPopup,"设置关闭时恢复原有弹窗状态");
                }
                var ed=scnEditor.instance;
                var song=scrConductor.instance.song;
                cfg.OriginalVolume=.25f;
                string Open(string title)
                {
                    string dir=root.CreateSubdirectory(title).FullName;
                    string chart=Path.Combine(dir,"main.adofai");
                    if (!File.Exists(chart))
                    {
                        File.WriteAllText(chart,"{\"settings\":{\"song\":\""+title+"\",\"songFilename\":\"music.wav\"},\"pathData\":\"RRRR\"}");
                        Wav.Write(Path.Combine(dir,"music.wav"),new float[44100],44100);
                    }
                    ed.customLevel.levelPath=chart;
                    ed.customLevel.levelData=new ChartData {song=title, songFilename="music.wav"};
                    return chart;
                }
                Conversion Rendered()
                {
                    string output=root.CreateSubdirectory(Guid.NewGuid().ToString("N")).FullName;
                    Wav.Write(Path.Combine(output,"ice_only.wav"),new float[44100],44100);
                    return new Conversion { Directory=output, Settings=cfg.Snapshot(), Done=true };
                }

                string a=Open("A");
                var original=File.ReadAllText(a);
                OpenSettings();
                Frame();
                Check(CurrentChartPath==a && !SongConverted,"进入 A 时无冰音");
                activeConversion=Rendered();
                Frame();
                var source=IceSource;
                var clip=IceSoloClip;
                string export=ConvertDir;
                Check(SongConverted && source!=null && !source.isPlaying && song.volume==.8f,"A 转换完成，编辑状态不抢播");
                ed.playMode=true;
                Frame();
                Check(source.isPlaying && song.volume==.2f,"开始试玩 A 时叠加冰音并调低原曲");
                ed.pausedInPlayMode=true; ed.playMode=false;
                Frame();
                Check(SongConverted && !source.isPlaying && song.volume==.8f,"普通暂停保留 A，恢复原曲音量");
                ed.pausedInPlayMode=false; ed.playMode=true;
                Frame();
                Check(source.isPlaying && song.volume==.2f,"继续试玩仍能听到 A");
                PreviewSolo();
                var preview=SoloPreviewSource;
                Check(preview!=null && preview.isPlaying,"已启动 A 的纯冰试听");
                var pending=activeConversion=Rendered();
                UiAction="加载冰音";
                string b=Open("B");
                Frame();
                Check(pending.Discard && activeConversion==null && !Directory.Exists(pending.Directory),
                      "换谱和 A 重转完成发生在同一帧，旧结果被丢弃");
                Check(!source.isPlaying && source.gameObject.destroyed && clip.destroyed && !preview.isPlaying
                    && IceSource==null && !SongConverted && !Directory.Exists(export) && song.volume==.8f,
                    "切到 B 后 A 的音源、试听、缓存和混音均已清除");
                Frame();
                Check(CurrentChartPath==b && !SongConverted && IceSource==null && song.volume==.8f,
                    "同名音频 B 未转换直接玩，原曲保持正常");
                ed.pausedInPlayMode=true;
                Frame();
                var state=ReadStatus();
                var click=new UI.Pointer {Type=UI.Gesture.Down, X=940, Y=130, Wheel=0};
                string action=new UI.Studio().Draw(new Panel(),cfg,state,click,1060,700);
                Check(!state.Ready && !state.NeedAttach && !state.Previewing && state.Title=="B" &&
                      action=="开始转换","B 设置页只显示当前谱的转换入口");
                ed.pausedInPlayMode=false;
                Open("A"); Frame(); Frame();
                activeConversion=Rendered(); Frame();
                Check(SongConverted && IceSource.isPlaying,"回到 A 可重新转换");
                source=IceSource;
                export=ConvertDir;
                clip=IceSoloClip;
                musicAlign.AudioOrigin=-.78162;
                ed.playMode=false; Frame();
                Check(!source.isPlaying && song.volume==.8f && SongConverted && Directory.Exists(export)
                    && IceSoloClip==clip && !clip.destroyed,"Esc 中断恢复音量，保留同谱转换缓存和音源");
                ed.playMode=true; Frame();
                Check(source==IceSource && source.isPlaying && song.volume==.2f && musicAlign.AudioOrigin==-.78162,
                    "原谱重试复用同一音源，保留取样原点");
                OpenSettings();
                ed.showingPopup=true;
                OpenSettings();
                ed.showingPopup=false;
                click.X=790;
                UiAction=new UI.Studio().Draw(new Panel(),cfg,ReadStatus(),click,1060,700);
                Check(UiAction=="卸载冰音","游玩中也可点击卸载");
                Frame();
                Check(!SongConverted && IceSource==null && song.volume==.8f && File.ReadAllText(a)==original &&
                    clip.destroyed && !Directory.Exists(export),"手动卸载立即还原且原谱不变");
                cfg.AutoSwitch=false;
                activeConversion=Rendered(); Frame();
                Check(pendingManualAttach && IceSource==null,"关闭自动切换时可等待手动加载");
                ed.playMode=false;
                OpenSettings();
                Check(pendingManualAttach && IceSource==null,"快捷键不会挂载待加载的冰音");
                UiAction="卸载冰音"; Frame();
                Check(!SongConverted && !pendingManualAttach && IceSource==null,"可卸载尚未手动加载的冰音");
                activeConversion=Rendered(); Frame();
                var running=activeConversion=new Conversion();
                ed.isLoading=true; Frame();
                running.Done=true; ed.isLoading=false; Open("B"); Frame();
                Check(running.Discard && !SongConverted && !pendingManualAttach && IceSource==null,
                    "载入 B 时取消 A 的待加载冰音和后台转换");
            }
            finally { root.Delete(true); }
        }
    }
}
