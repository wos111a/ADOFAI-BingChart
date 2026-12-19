using System;

namespace BingChart.UI
{
    internal partial class Studio
    {
        void Mixer()
        {
            Card(201);
            Title("播放模式",15);
            if (Button(x+134,y+18,78,34,"重置")) action="重置混音";
            int mode=Segments(x+w-304,y+15,282,40,Modes,c.MixOverlay?0:1);
            if((mode==0)!=c.MixOverlay) { c.MixOverlay=mode==0; Edited=true; }
            RuleAt(69);
            Slide("冰谱音量",80,ref c.IceVolume,0,1.5f,.01f,"%",percent:true);
            Slide("原曲音量",135,ref c.OriginalVolume,0,1.5f,.01f,"%",c.MixOverlay,percent:true);
            Advance(201);

            Card(115);
            g.Ice(x+18,y+14,41);
            g.Text(x+69,y+12,w-380,43,c.IceFile,18,Ink,Align.Left,true);
            if(Button(x+w-246,y+14,112,39,"切换音色")) action="切换音色";
            if(Button(x+w-124,y+14,102,39,"试听",Blue)) action="试听";
            g.Text(x+22,y+64,w-224,37,T(s.Ready?"单独播放已转换的冰音":"转换完成后可以单独检查冰音"),15,Muted);
            if(Button(x+w-182,y+63,160,38,s.Previewing?"停止试播":"试播冰音层",Sky,s.Ready))
                action="试播冰音层";
            Advance(115);

            Card(101);
            Slide("播放微调",9,ref c.PlaybackOffsetMs,-500,500,1," ms",signed:true);
            g.Text(x+22,y+58,w-128,30,T("立即生效。正数让冰音更晚，负数让冰音更早。"),15,Teal);
            if(Button(x+w-96,y+56,74,33,"归零")) { c.PlaybackOffsetMs=0; Edited=true; }
            Advance(101);
        }

        void Pitch()
        {
            Card(118);
            int current=!c.PitchRelative?3:c.ReferenceTuning?2:c.ConcertPitch?0:1;
            int mode=Segments(x+19,y+16,w-213,43,Tunings,current);
            if(mode!=current)
            {
                c.PitchRelative=mode!=3;
                c.ReferenceTuning=mode==2;
                c.ConcertPitch=mode==0;
                Edited=true;
            }
            if(Button(x+w-182,y+16,160,43,"试听五音",Blue)) action="试听五音";
            Hint(mode==0?"按实际音高跟奏主旋律。升降幅度、限幅和开头取样仅用于相对调音。":
                mode==1?"跟随原曲旋律。升降幅度决定一个八度映射成多少半音。":
                mode==2?"基准降低 3 个半音，大跳收窄，按 0.5 半音取整。":"忽略旋律，只按落砖节奏和多押加成发声。",74);
            Advance(118);
            Card(306);
            Title("旋律参数"); Reset("重置音高");
            bool active=c.PitchRelative && mode!=0;
            Slide("升降幅度",52,ref c.PitchCompress,0,12,.5f," 半音",active);
            Slide("最多升降",101,ref c.PitchMaxSemitone,1,12,.5f," 半音",active);
            Slide("开头取样比例",150,ref c.OpeningPercent,2,30,1,"%",active);
            Slide("基频下限",199,ref c.PitchLowHz,40,Math.Min(400,c.PitchHighHz-1),1," Hz",c.PitchRelative);
            Slide("基频上限",248,ref c.PitchHighHz,Math.Max(400,c.PitchLowHz+1),3000,1," Hz",c.PitchRelative);
            Advance(306);
        }

        static readonly string[] GroupModes = { "突出首音", "合成一声", "逐砖发声" };

        void Rhythm()
        {
            Card(162);
            Title("紧密连击"); Reset("重置多押");
            int mode=Segments(x+18,y+54,w-36,44,GroupModes,c.ClusterMode);
            if (mode!=c.ClusterMode) { c.ClusterMode=mode; Edited=true; }
            Hint(mode==0 ? "突出双押重音，后续敲击更轻更短。雪花段保留每一击。" :
                 mode==1 ? "相邻多押只奏首音。游戏里的落砖和按键保持原样。" :
                 "每一砖都按完整音量发声。密集处可能重叠。",112);
            Advance(162);
            Card(145);
            Title("时间轴"); Reset("重置同步");
            Slide("转换偏移",48,ref c.ExtraOffsetMs,-3000,3000,1," ms",signed:true);
            Hint("重转后生效。想边听边调，请用混音台的播放微调。",101);
            Advance(145);
            Card(425);
            Title("多押与加成");
            Toggle("按押数额外升调",48,ref c.PressPitch);
            Slide("双押",97,ref c.PressSemitone2,0,8,.5f," 半音",c.PressPitch);
            Slide("三押",144,ref c.PressSemitone3,0,8,.5f," 半音",c.PressPitch);
            Slide("四押及以上",191,ref c.PressSemitone4,0,8,.5f," 半音",c.PressPitch);
            RuleAt(242);
            Hint("优先使用游戏押数。下面的间隔和验证只用于离线判定。",247);
            Slide("多押间隔阈值",278,ref c.MultiTapGapMs,0,120,1," ms",true,"关（推荐）");
            float count=c.MultiTapMaxCluster;
            Slide("最多算到几押",324,ref count,2,4,1," 押");
            c.MultiTapMaxCluster=(int)count;
            Toggle("用原曲重音验证多押",370,ref c.MultiTapUseAudio);
            Advance(425);
        }

        void Behavior()
        {
            Card(178);
            Title("设置快捷键"); Reset("重置按键");
            g.Text(x+22,y+52,w-350,43,s.Capture==0?s.Hotkey:T("按键录入中"),17,Blue,Align.Left,true);
            if(Button(x+w-337,y+52,97,40,"改主键")) action="改主键";
            if(Button(x+w-232,y+52,97,40,"改副键")) action="改副键";
            if(Button(x+w-127,y+52,105,40,"仅主键")) action="仅主键";
            Hint(s.Capture==0?"快捷键打开设置。Esc 中断保留冰音，切谱自动卸载。":"现在按一个键…（Esc 取消）",97,s.Capture==0?Muted:Orange);
            Toggle("转换完成后自动切到冰谱",128,ref c.AutoSwitch);
            Advance(178);
            Card(146);
            Title("冰音听感"); Reset("重置听感");
            Slide("冰音长度",47,ref c.IceLengthMs,0,280,1," ms",true,"不裁剪");
            Slide("密集段落压制强度",92,ref c.DensityCompensation,0,1,.01f,"%",percent:true);
            Advance(146);
            Card(196);
            Title("转换参数"); Reset("重置转换");
            Toggle("无音频时按轨道转换",48,ref c.ChartOnlyFallback);
            Slide("结尾额外保留",96,ref c.TailSeconds,0,6,.1f," 秒");
            Slide("起始点检测灵敏度",142,ref c.OnsetSensitivity,.3f,2.5f,.05f,"×");
            Advance(196);
        }

        void Datum(float top,string name,string value)
        {
            g.Text(x+22,y+top,137,31,T(name),15,Muted);
            g.Text(x+167,y+top,w-189,31,string.IsNullOrEmpty(value)?"—":value,15,Ink,Align.Right);
        }
        void Diagnostics()
        {
            Card(258);
            Title("转换诊断");
            if(Button(x+w-165,y+12,143,36,"复制诊断")) action="复制诊断";
            Datum(54,"谱面文件",s.File);
            Datum(86,"原曲文件",s.Audio);
            Datum(118,"时间轴来源",s.Source);
            Datum(150,"基准音与覆盖率",s.Pitch);
            Datum(182,"对齐原曲",s.Alignment);
            Datum(214,"播放偏差",s.Drift);
            Advance(258);
            Card(205);
            Title("维护"); Reset("重置界面");
            Toggle("设置页背景飘雪",49,ref c.Snow);
            float btn=(w-56)/3;
            if(Button(x+20,y+100,btn,39,"打开产物目录")) action="打开产物目录";
            if(Button(x+28+btn,y+100,btn,39,"清除转换缓存",Sky,s.Ready&&!s.Busy)) confirm="清除转换缓存";
            if(Button(x+36+btn*2,y+100,btn,39,"复制群号")) action="复制群号";
            if(Button(x+w-187,y+151,167,39,"全部恢复默认",Red)) confirm="全部恢复默认";
            g.Text(x+22,y+152,w-228,37,"Bing Chart   /   "+s.Version+"     By wos111",14,Muted);
            Advance(205);
        }
    }
}
