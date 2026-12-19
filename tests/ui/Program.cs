using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using BingChart;
using BingChart.UI;

// 直接使用游戏布局和事件处理代码。只将 Unity 的绘制调用换成 Windows GDI+。
sealed class View : Canvas, IDisposable
{
    readonly Bitmap image;
    readonly Image ice;
    Graphics g;
    GraphicsState clip;
    public bool Render;
    public int Width,Height;
    public readonly HashSet<string> Clipped=new();
    static Color Rgb(int rgb)=>Color.FromArgb(255,(rgb>>16)&255,(rgb>>8)&255,rgb&255);
    public View(int w,int h,string mod)
    {
        Width=w;Height=h;
        ice=Image.FromFile(Path.Combine(mod,"ui","ice.png"));
        image=new Bitmap(w+24,h+24);
        g=Graphics.FromImage(image);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Rgb(0x0B1928));
        g.TranslateTransform(12,12);
    }
    public void Save(string path)=>image.Save(path,ImageFormat.Png);
    public void Dispose(){g.Dispose();image.Dispose();ice.Dispose();}
    public override void Ice(float x,float y,float size)
    {
        if(Render) g.DrawImage(ice,x,y,size,size);
    }
    public override void Box(float x,float y,float w,float h,int rgb,float radius=0)
    {
        if(!Render || w<=0 || h<=0) return;
        using var fill=new SolidBrush(Rgb(rgb));
        float d=Math.Min(Math.Min(w,h),radius*2);
        if(d<1) {g.FillRectangle(fill,x,y,w,h);return;}
        using var shape=new GraphicsPath();
        shape.AddArc(x,y,d,d,180,90);shape.AddArc(x+w-d,y,d,d,270,90);
        shape.AddArc(x+w-d,y+h-d,d,d,0,90);shape.AddArc(x,y+h-d,d,d,90,90);
        shape.CloseFigure();g.FillPath(fill,shape);
    }
    public override void Line(float x,float y,float x2,float y2,int rgb,float width=2)
    {
        if(!Render)return;
        using var pen=new Pen(Rgb(rgb),width){ StartCap=LineCap.Round,EndCap=LineCap.Round };
        g.DrawLine(pen,x,y,x2,y2);
    }
    public override void Text(float x,float y,float w,float h,string text,int size,int color,Align align=Align.Left,bool bold=false)
    {
        if(!Render || string.IsNullOrEmpty(text)) return;
        using var format=new StringFormat(StringFormat.GenericTypographic){Alignment=(StringAlignment)(int)align,LineAlignment=StringAlignment.Center,
            FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter};
        using var fill=new SolidBrush(Rgb(color));
        for(int i=size;i>=Math.Min(13,size);i--)
        {
            using var font=new Font(Loc.Lang==2?"Malgun Gothic":"Microsoft YaHei UI",i,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
            float needed=g.MeasureString(text,font,int.MaxValue,format).Width;
            if(needed>w && i>13)continue;
            if(needed>w+1) Clipped.Add(text);
            g.DrawString(text,font,fill,new RectangleF(x,y,w,h),format);break;
        }
    }
    public override void Clip(float x,float y,float w,float h)
    {
        if(!Render)return;
        clip=g.Save();g.SetClip(new RectangleF(x,y,w,h));
    }
    public override void EndClip(){if(Render)g.Restore(clip);}
}

class Program
{
    static int checks;
    static void Check(bool value,string label)
    {
        if(!value) throw new Exception(label);
        Console.WriteLine("OK  "+label);
        checks++;
    }
    static void Main(string[] args)
    {
        string mod=args[0],outDir=args[1];
        Directory.CreateDirectory(outDir);
        var status=new Status{Title="Sinos De Natal",Audio="123.ogg",File="level.adofai",Version="1.1",Hotkey="Ctrl + Tab",
            Loaded=true,Ready=true,Changed=false,Previewing=false,HasError=false,Progress=0,Capture=0,Notes=805,Pitch="663 Hz   /   100%",Source="游戏时刻表",Drift="—",Alignment="—"};
        var cfg=new Config();
        var ice=Wav.ReadFromFile(Path.Combine(mod,"audio","冰.wav"),out int rate);
        var demo=TuningDemo.Render(ice,rate,1,cfg);
        var saved=cfg.Snapshot();
        cfg.IceVolume=.62f;cfg.PlaybackOffsetMs=2;cfg.Snow=false;
        Check(saved.SameTrack(cfg),"音量、播放微调和界面选项不要求重转");
        cfg.ReferenceTuning=true;
        Check(!saved.SameTrack(cfg) && !TuningDemo.Render(ice,rate,1,cfg).SequenceEqual(demo),"五音试听实际使用当前调音参数");
        Check(!Config.Read(cfg.Serialize(1),out _).Snow,"界面偏好持久化");
        cfg=new Config();
        if(args.Length>2)
        {
            var level=ChartReader.Load(args[2]);
            status.Title=ChartReader.StripTags(level.Song);
            if(string.IsNullOrWhiteSpace(status.Title)) status.Title=new DirectoryInfo(Path.GetDirectoryName(args[2])).Name;
            status.Audio=level.SongFilename;
            status.File=Path.GetFileName(args[2]);
            status.Notes=level.Notes.Count;
            status.Pitch=$"{LeadVoice.SamplePitch(ice,rate):F0} Hz   /   100%";
            status.Density=new float[38];
            foreach(var n in level.Notes) status.Density[Math.Clamp((int)(38*n.Time/level.Notes.Last().Time),0,37)]++;
            float peak=status.Density.Max();
            for(int i=0;i<38;i++)status.Density[i]=MathF.Sqrt(status.Density[i]/peak);
        }
        foreach(bool compact in new[]{false,true})
        {
            int w=compact?693:1060,h=compact?504:700;
            using var view=new View(w,h,mod);
            var panel=new Studio();
            string Send(Gesture type,float x=-1,float y=-1,float wheel=0) => panel.Draw(view,cfg,status,new Pointer{Type=type,X=x,Y=y,Wheel=wheel},w,h);
            string Click(float x,float y)=>Send(Gesture.Down,x,y);
            void Tab(int i)=>Click(compact?20+(w-36)*(i+.5f)/5:70,compact?82:140+57*i);
            void Save(string name)
            {
                Send(Gesture.Paint);
                view.Render=true;Send(Gesture.Paint);view.Render=false;
                view.Save(Path.Combine(outDir,name+".png"));
            }
            int top=compact?219:210;
            float left=compact?18:240,content=compact?657:788;
            Send(Gesture.Paint);
            Check(Click(w-120,compact?162:130)=="开始转换","暂停下点击重转");
            Check(Click(w-(compact?235:265),compact?162:130)=="卸载冰音","转换后可直接卸载冰音");
            status.Ready=false;
            Check(Click(w-(compact?235:265),compact?162:130)==null,"未转换时隐藏卸载入口");
            status.Ready=true;
            status.Playing=true;Check(Click(w-120,compact?162:130)==null,"游玩中禁用转换");status.Playing=false;
            status.Busy=true;Check(Click(w-120,compact?162:130)=="取消转换","可取消未完成的任务");status.Busy=false;
            status.NeedAttach=true;Check(Click(w-120,compact?162:130)=="加载冰音","手动挂载");status.NeedAttach=false;
            Click(left+content-90,top+34);Check(!cfg.MixOverlay,"切到纯冰");
            float prev=cfg.OriginalVolume;
            Click(left+content-35,top+155);Check(prev==cfg.OriginalVolume,"纯冰模式禁调原曲");
            Click(left+content-210,top+34);Check(cfg.MixOverlay,"切回叠加");
            Click(left+260,top+100);Send(Gesture.Drag,left+content,top+153);
            Check(panel.Moving && cfg.IceVolume==1.5f && cfg.OriginalVolume==prev,"拖动越过另一行不串值");
            Send(Gesture.Up);Check(!panel.Moving,"松手释放拖动");
            Click(left+content-159,top+100);Check(Math.Abs(cfg.IceVolume-1.49)<.001,"音量按 1% 微调");
            cfg.IceVolume=1.5f;
            Check(Click(left+163,top+35)=="重置混音","小窗口保留混音重置");
            Send(Gesture.Wheel,380,300,60);
            Check(Click(left+content-55,top+215+35-panel.Scroll)=="试听","滚动后的试听");
            Check(Click(left+content-55,top+215+82-panel.Scroll)=="试播冰音层","滚动后的纯冰试播");
            Send(Gesture.Wheel,380,300,-60);
            Tab(1);Send(Gesture.Paint);Click(left+19+(content-213)*.62f,top+35);
            Check(cfg.PitchRelative&&cfg.ReferenceTuning,"选冰镇调音");
            Check(Click(left+content-64,top+35)=="试听五音","五音试听");
            Click(left+38,top+35);
            Check(cfg.ToOptions().ConcertPitch,"选择原调跟奏");
            Tab(2);Send(Gesture.Paint);
            Click(left+content*.50f,top+75);
            Check(cfg.ClusterMode==1 && Config.Read(cfg.Serialize(1),out _).ToOptions().ClusterMode==1,"合成一声保存并传递");
            Click(left+content*.82f,top+75);Check(cfg.ClusterMode==2,"逐砖发声");
            Click(left+content*.18f,top+75);Check(cfg.ClusterMode==0,"突出首音");
            Send(Gesture.Wheel,380,300,12);
            Check(panel.Scroll>0,"向下滚动");
            Send(Gesture.Wheel,380,300,-12);Check(panel.Scroll==0,"向上滚动");
            Tab(3);Check(Click(left+content-270,top+66)=="改主键","绑定快捷键");
            Tab(4);Send(Gesture.Paint);Send(Gesture.Wheel,380,300,50);
            float resetY=top+272+168-panel.Scroll;
            Check(Click(left+content-110,resetY)==null && panel.Confirmation!=null,"重置前确认");
            Send(Gesture.Cancel);Check(panel.Confirmation==null,"Esc 取消重置");
            Click(left+content-110,resetY);
            Check(Click(w/2+90,h/2+44)=="全部恢复默认","确认后才发出重置");
            Check(Send(Gesture.Cancel)=="关闭设置","Esc 关闭设置");
            for(int lang=0;lang<3;lang++)
            {
                Loc.Lang=cfg.LangIndex=lang;
                for(int i=0;i<5;i++)
                {
                    Tab(i);Send(Gesture.Wheel,380,300,-90);
                    Check(panel.Page==i,"导航 "+lang+" / "+i);
                    cfg.ReferenceTuning=false;
                    Save((compact?"compact":"wide")+"-"+lang+"-"+i);
                }
            }
            Check(view.Clipped.Count==0,"所有三语标签完整显示 "+string.Join(" / ",view.Clipped));
            Loc.Lang=cfg.LangIndex=0;cfg.ReferenceTuning=false;
        }
        Console.WriteLine($"通过 {checks} 项");
    }
}
