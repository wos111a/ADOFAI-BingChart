using System;

namespace BingChart.UI
{
    // 用逻辑像素描述整页。Unity 与离线布局测试共享绘制指令、命中测试与滚动状态。
    internal enum Align { Left, Center, Right }
    internal enum Gesture { Paint, Down, Drag, Up, Wheel, Cancel }
    internal struct Pointer
    {
        public Gesture Type;
        public float X, Y, Wheel;
        public bool Inside(float x, float y, float w, float h)
            => X >= x && Y >= y && X < x + w && Y < y + h;
    }

    internal abstract class Canvas
    {
        public abstract void Box(float x, float y, float w, float h, int rgb, float radius = 0);
        public abstract void Text(float x, float y, float w, float h, string text, int size, int color,
                                  Align align = Align.Left, bool bold = false);
        public abstract void Line(float x, float y, float x2, float y2, int rgb, float width = 2);
        public abstract void Clip(float x, float y, float w, float h);
        public abstract void EndClip();
        public abstract void Ice(float x, float y, float size);
    }

    internal sealed class Status
    {
        public string Title = "", Audio = "", File = "", Message = "", Version = "", Hotkey = "";
        public string Step = "", Drift = "", Alignment = "", Pitch = "", Source = "";
        public bool Loaded, Playing, Ready, Busy, NeedAttach, Previewing, Changed, HasError;
        public int Notes, Capture;
        public float Progress;
        public float[] Density;
    }

    internal partial class Studio
    {
        const int Paper = 0xEEF3F9, White = 0xFFFFFF, Ink = 0x102539, Muted = 0x536C82,
            Quiet = 0x8193A7, Rule = 0xDBE5EE, Blue = 0x215CE3, Sky = 0xE9F0FF,
            Navy = 0x102338, Navy2 = 0x1D3850, Fog = 0xAAC1D6, Mint = 0x63F2DB,
            Teal = 0x087667, Orange = 0xAE500F, Red = 0xBC3349;
        static readonly string[] Tabs = { "混音台", "旋律调音", "节奏与同步", "转换与按键", "诊断与维护" };
        static readonly string[] Languages = { "中", "EN", "KR" };
        static readonly string[] Modes = { "原曲 + 冰音", "只听冰音" };
        static readonly string[] Tunings = { "原调跟奏", "连续调音", "冰镇调音", "固定音高" };

        Canvas g;
        Pointer p;
        Config c;
        Status s;
        float x, y, w, clipY, clipEnd;
        bool clipping;
        int page;
        readonly float[] offsets = new float[5], lengths = new float[5];
        string drag, confirm, action;
        float grab;
        public bool Edited { get; private set; }
        public bool Moving => drag != null;
        public int Page => page;
        public float Scroll => offsets[page];
        public string Confirmation => confirm;

        static string T(string text) => Loc.T(text);
        static float Limit(float n, float min, float max) => Math.Max(min, Math.Min(n, max));
        bool Hover(float a, float b, float width, float height)
            => (!clipping || (p.Y >= clipY && p.Y < clipEnd)) && p.Inside(a,b,width,height);
        bool Click(float a, float b, float width, float height)
        {
            if (p.Type != Gesture.Down || !Hover(a,b,width,height)) return false;
            p.Type = Gesture.Cancel;
            return true;
        }

        public void Close()
        {
            drag = null;
            confirm = null;
        }

        public string Draw(Canvas canvas, Config config, Status state, Pointer pointer, float width, float height)
        {
            g = canvas; c = config; s = state; p = pointer;
            action = null; Edited = false;
            if (p.Type == Gesture.Up || p.Type == Gesture.Cancel || p.Type == Gesture.Down) drag = null;
            if (confirm != null && p.Type != Gesture.Paint)
            {
                if (p.Type == Gesture.Cancel) confirm = null;
                else Dialog(width, height);
                return action;
            }
            if (p.Type == Gesture.Cancel) { Close(); return "关闭设置"; }

            bool compact = width < 934 || height < 570;
            float rail = compact ? 0 : 208;
            float top = compact ? 121 : 84;
            g.Box(0,0,width,height,Paper,18);
            if (compact) CompactNav(width);
            else Sidebar(height);
            Header(rail,width,compact);

            float margin = compact ? 18 : 32;
            float mainX = rail + margin;
            float mainW = width - mainX - margin;
            float bannerH = compact ? 86 : 108;
            Banner(mainX,top,mainW,bannerH);
            clipY = top + bannerH + (compact ? 12 : 18);
            clipEnd = height - (compact ? 12 : 22);
            float visible = clipEnd-clipY;
            float maxScroll = Math.Max(0, lengths[page] - visible);
            float scroll = offsets[page];
            if (p.Type == Gesture.Wheel && p.X >= rail && drag == null) scroll += p.Wheel * 29;
            if (maxScroll > 0)
            {
                float thumb = Math.Max(32, visible * visible / lengths[page]);
                float offset = (visible-thumb) * Limit(scroll / maxScroll, 0, 1);
                if (Click(width-margin+1,clipY,margin-1,visible))
                {
                    drag = "scroll";
                    grab = p.Y >= clipY+offset && p.Y <= clipY+offset+thumb ? p.Y-clipY-offset : thumb/2;
                }
                if (drag == "scroll" && (p.Type == Gesture.Drag || p.Type == Gesture.Cancel))
                    scroll = (p.Y - clipY - grab) * maxScroll / (visible - thumb);
                g.Box(width-margin/2-2,clipY+offset,4,thumb,drag == "scroll" ? Blue : 0xB4C7D9,2);
            }
            scroll = Limit(scroll,0,maxScroll);
            g.Clip(mainX,clipY,mainW,visible);
            clipping = true;
            x = mainX; w = mainW; y = clipY-scroll;
            switch(page)
            {
                case 0: Mixer(); break;
                case 1: Pitch(); break;
                case 2: Rhythm(); break;
                case 3: Behavior(); break;
                case 4: Diagnostics(); break;
            }
            lengths[page] = y + scroll - clipY;
            offsets[page] = Limit(scroll,0,Math.Max(0,lengths[page]-visible));
            g.EndClip();
            clipping = false;
            if (confirm != null) Dialog(width,height);
            return action;
        }

        void Dialog(float width,float height)
        {
            float a = width/2-216, b = height/2-94;
            g.Box(a-4,b-4,440,196,Navy,18);
            g.Box(a,b,432,188,White,14);
            g.Text(a+24,b+15,384,41,T(confirm),22,Ink,Align.Left,true);
            g.Text(a+24,b+59,384,37,T(confirm == "全部恢复默认" ? "保留界面语言，恢复其余所有参数。" : "停止冰音播放并移除本次转换文件。"),15,Muted);
            if (Button(a+24,b+120,180,44,"取消")) confirm = null;
            if (Button(a+220,b+120,188,44,"确认",Red)) { action = confirm; confirm = null; }
        }

        // 图标用线段组合。避免系统字体缺少音符、箭头等符号。
        void Icon(int id,float a,float b,int col)
        {
            void L(float u,float v,float i,float j) => g.Line(a+u,b+v,a+i,b+j,col);
            if (id==0)
            {
                for(int i=0;i<3;i++)
                {
                    float dx=3+i*7,dy=i==1?6:14;
                    L(dx,2,dx,18); g.Box(a+dx-2.6f,b+dy-2.6f,5.2f,5.2f,col,2.6f);
                }
            }
            else if (id==1) { L(6,15,6,5); L(6,5,18,2); L(18,2,18,13); g.Box(a,b+13,7,6,col,3); g.Box(a+12,b+11,7,6,col,3); }
            else if (id==2) { L(0,11,4,11); L(4,11,8,2); L(8,2,12,18); L(12,18,16,8); L(16,8,19,8); }
            else if (id==3) { L(2,6,18,6); L(14,2,18,6); L(18,14,2,14); L(2,14,6,18); }
            else if (id==4) { L(2,2,2,18); L(2,18,19,18); L(7,10,7,14); L(12,4,12,14); L(17,7,17,14); }
            else { L(3,3,17,17); L(3,17,17,3); }
        }

        void Sidebar(float height)
        {
            g.Box(0,0,208,height,Navy,17);
            g.Box(170,0,38,height,Navy);
            g.Ice(23,24,49);
            g.Text(85,19,115,36,T("冰谱"),24,White,Align.Left,true);
            g.Text(86,53,110,20,Loc.Lang==1?"ADOFAI":"BING CHART",12,Mint,Align.Left,true);
            g.Box(20,99,168,1,0x294158);
            for(int i=0;i<Tabs.Length;i++)
            {
                float b=123+i*57;
                bool on=page==i;
                if(on || Hover(14,b,180,48)) g.Box(14,b,180,48,on ? 0x20485A : Navy2,10);
                if(on) g.Box(14,b+12,3,24,Mint,2);
                Icon(i,30,b+14,on ? Mint : Fog);
                g.Text(65,b,122,48,T(Tabs[i]),17,on ? Mint : 0xD7E4F2,Align.Left,on);
                if(Click(14,b,180,48)) Select(i);
            }
            float bottom=height-135;
            g.Box(20,bottom,168,1,0x294158);
            g.Text(22,bottom+12,112,40,T("启用冰谱"),16,White);
            Switch(142,bottom+21,ref c.Enabled,true);
            g.Text(22,bottom+60,164,25,T("设置快捷键"),14,Fog);
            g.Text(22,bottom+86,164,27,s.Hotkey,16,White,Align.Left,true);
            if(Click(20,bottom+56,168,60)) Select(3);
        }

        void Select(int next)
        {
            if (next != page && s.Capture != 0) action = "取消改键";
            page=next; drag=null;
        }
        void CompactNav(float width)
        {
            g.Ice(17,12,36);
            g.Text(61,9,115,40,T("冰谱"),20,Ink,Align.Left,true);
            g.Text(175,10,95,42,T("启用冰谱"),14,Muted,Align.Right);
            Switch(280,19,ref c.Enabled,false);
            float step=(width-36)/5;
            for(int i=0;i<Tabs.Length;i++)
            {
                float a=18+i*step;
                if (i==page) g.Box(a,64,step-4,42,Navy,10);
                g.Text(a+2,64,step-8,42,T(Tabs[i]),16,i==page?White:Muted,Align.Center,true);
                if(Click(a,64,step-4,42)) Select(i);
            }
        }
        void Header(float rail,float width,bool compact)
        {
            float b=compact?11:23;
            if(!compact)
            {
                g.Text(rail+32,17,width-rail-350,48,T(Tabs[page]),26,Ink,Align.Left,true);
                g.Text(width-383,b,134,36,"BING  /  v"+s.Version,13,Muted,Align.Right,true);
            }
            int index=Segments(width-230,b,146,36,Languages,c.LangIndex);
            if(index!=c.LangIndex) { c.LangIndex=index; action="切换语言"; Edited=true; }
            float dx=width-62;
            if(Hover(dx,b,38,36)) g.Box(dx,b,38,36,0xFFE4E7,9);
            Icon(5,dx+9,b+8,Hover(dx,b,38,36)?Red:Muted);
            if(Click(dx,b,38,36)) { Close(); action="关闭设置"; }
        }

        void Banner(float a,float b,float width,float height)
        {
            g.Box(a,b,width,height,0x16364C,15);
            float pad=height>90?23:17, bw=width<690?130:153;
            float right=a+width-pad-bw;
            bool unload=s.Ready && !s.Busy;
            float unloadWidth=width<690?108:121;
            float controls=right-(unload?unloadWidth+10:0);
            float region=controls-a-2*pad;
            float wave=region<405?0:Math.Min(208,region*.34f);
            float title=region-wave;
            string label=s.Busy?T("正在转换冰谱…"):s.Loaded?s.Title:T("等待打开谱面");
            g.Text(a+pad,b+height/2-35,title,39,label,22,White,Align.Left,true);
            int color=s.HasError?0xFFBDAC:s.Changed?0xFFCC84:Mint;
            string line=s.HasError?s.Message:s.Busy?s.Step:!s.Loaded?T("进关卡后暂停即可转换"):s.Changed?T("参数已更改，请重新转换"):
                s.Notes+T(" 个音符")+"    /    "+(s.Audio.Length==0?T("仅轨道"):s.Audio);
            g.Box(a+pad,b+height/2+17,7,7,color,4);
            g.Text(a+pad+16,b+height/2+5,title-16,31,line,15,s.HasError||s.Changed?color:0xC1D9E6);
            if(wave>0)
            {
                int n=(int)((wave-14)/5);
                for(int i=0;i<n;i++)
                {
                    float strength=s.Density!=null&&s.Density.Length>0
                        ?s.Density[i*s.Density.Length/n]:(float)(.23+.14*Math.Sin(i*.68)+.09*Math.Cos(i*.27));
                    float h=5+Math.Min(1,strength)*53;
                    g.Box(controls-wave+i*5,b+(height-h)/2,3,h,s.Busy && i>=n*s.Progress?0x36637A:0x48CBCA,2);
                }
            }
            if(unload && Button(controls,b+(height-44)/2,unloadWidth,44,"卸载冰音",Sky))
                action="卸载冰音";
            bool ready=c.Enabled && s.Loaded && !s.Playing;
            string key=s.Busy?"取消转换":!c.Enabled?"已停用":s.Playing?"请先暂停":s.NeedAttach?"加载冰音":s.Ready?"重新转换":"开始转换";
            if(Button(right,b+(height-44)/2,bw,44,key,Mint,ready||s.Busy))
                action=s.Busy?"取消转换":s.NeedAttach?"加载冰音":"开始转换";
            if(s.Busy) g.Box(a+pad,b+height-8,(width-2*pad)*s.Progress,3,Mint,2);
        }
    }
}
