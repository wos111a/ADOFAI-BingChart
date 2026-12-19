using System;
using System.Linq;
using System.IO;
using BingChart;

partial class Program
{
    static string DescribeCandidates(System.Collections.Generic.List<MelodyTrack.Candidate> trace)
    {
        if (trace == null) return " 无候选";
        return string.Join("", trace.Take(8).Select(c =>
            $" [{c.Hz:F1}Hz s{c.Score:F3} h{c.H1:F2}/{c.H2:F2}/{c.H3:F2}/{c.H4:F2}]"));
    }

    // 用正向过零间隔测实际输出，不调用待测的估计器。还要检验音长，避免只改了变调方向。
    static void CheckResampling(int sr)
    {
        var source = Enumerable.Range(0, sr / 5)
            .Select(i => (float)(0.6 * Math.Sin(2 * Math.PI * 440 * i / sr))).ToArray();
        foreach (int semi in new[] { -12, -7, -2, 0, 3, 7, 12 })
        {
            var chart = new IceChart { SampleRate = sr, DurationSec = 1 };
            chart.Notes.Add(new IceNote { Semitone = semi, PressCount = 1 });
            var pcm = IceSynth.Render(chart, source, null,
                new IceOptions { KeepOriginal = false, IceLengthMs = 0 }, out _);
            var edges = Enumerable.Range(1, pcm.Length - 1)
                .Where(i => pcm[i - 1] <= 0 && pcm[i] > 0).Select(i => i - pcm[i] / (double)(pcm[i] - pcm[i-1])).ToArray();
            double actual = edges.Length < 2 ? 0 : (edges.Length - 1) * sr / (edges.Last() - edges.First());
            double expected = 440 * Math.Pow(2, semi / 12.0);
            int length = Array.FindLastIndex(pcm, x => x != 0) + 1;
            Chk(Math.Abs(actual / expected - 1) < 0.001 && Math.Abs(length - source.Length * 440 / expected) <= 2,
                $"重采样 {semi:+0;-0;0} 半音", $"目标 {expected:F2}Hz 实测 {actual:F2}Hz 长度 {1000.0 * length / sr:F1}ms");
        }
    }

    static void CheckEditorSession()
    {
        var a = new object();
        var b = new object();
        var session = new ChartSession();
        const SessionChange same = SessionChange.None;
        const SessionChange replace = SessionChange.ReplaceChart;
        Chk(session.Observe(a,"A","music.ogg",false,false,false) == same &&
            session.Observe(a,"A","music.ogg",false,false,false) == same &&
            session.Observe(a,"A","music.ogg",false,true,false) == same && session.Running,
            "编辑器中提前转换 A，开始试玩仍有效");
        Chk(session.Observe(a,"A","music.ogg",false,false,true) == same && session.Paused && !session.Running &&
            session.Observe(a,"A","music.ogg",false,true,false) == same && session.Running,
            "编辑器暂停和继续不丢失当前轨");
        Chk(session.Observe(a,"A","music.ogg",false,false,false) == SessionChange.StopPlay && !session.Running &&
            session.Observe(a,"A","music.ogg",false,false,false) == same,
            "编辑器退出试玩只发一次停止信号，保留当前谱的绑定");
        Chk(session.Observe(b,"A","music.ogg",false,true,false) == replace &&
            session.Observe(b,"B","music.ogg",false,true,false) == replace &&
            session.Observe(b,"B","other.ogg",false,true,false) == replace,
            "编辑器不换场景，换谱面对象、路径或音频任一变更都卸载 A");
        session.Reset();
        session.Observe(a,null,"music.ogg",false,true,false);
        Chk(session.Observe(b,null,"music.ogg",false,true,false) == replace &&
            session.Observe(b,null,"music.ogg",true,true,false) == replace && !session.Running &&
            session.Observe(null,null,null,true,null,false) == same,
            "编辑器无保存路径同名 A→B 和载入空档，旧冰音全部失效");
        session.Observe(b,"B","music.ogg",false,null,false);
        Chk(session.Observe(b,"B","music.ogg",false,null,false) == same &&
            session.Observe(null,null,null,false,null,false) == replace, "普通游戏无编辑器状态时保留，关闭谱面时卸载");
    }

    static void CheckConcert(int sr)
    {
        var cfg = Config.Read("{\"pitchRel\":true}",out _);
        var opt = cfg.ToOptions();
        Chk(opt.ConcertPitch && Math.Abs(PitchMapper.MapPitch(880,440,opt,out _) - 12) < .001 &&
            Math.Abs(PitchMapper.MapPitch(220,440,opt,out _) + 12) < .001,
            "旧配置默认原调跟奏，每八度为 12 半音");
        cfg.ConcertPitch = false;
        Chk(!Config.Read(cfg.Serialize(1),out _).ToOptions().ConcertPitch,
            "手动选择连续调音后保存并重启仍生效");
        double[] tones = { 587.33,659.26,740,830.61,987.77,740,659.26,587.33 };
        var times = Enumerable.Range(0,tones.Length).Select(i => .20 + .24*i).ToArray();
        var mid = new float[sr*3];
        var side = new float[mid.Length];
        for (int k=0; k<tones.Length; k++)
            for (int j=0;j<sr*.18;j++)
            {
                int idx = (int)(times[k]*sr)+j;
                mid[idx]=(float)(.45*Math.Sin(2*Math.PI*185*j/sr));
                side[idx]=(float)(.40*Math.Sin(2*Math.PI*tones[k]*j/sr));
            }
        var result = LeadVoice.Track(mid,side,sr,times,opt);
        Chk(result.Zip(tones,(a,b)=>Math.Abs(a-b)).Max()<1, "立体声保留混成单声道后会抵消的旋律");
        Chk(LeadVoice.Track(mid,side,sr,new[]{-.3, 2.7, 4.0},opt).All(v=>v==0) &&
            LeadVoice.SamplePitch(new float[sr],sr)==0,"原调跟奏遇到空白和越界不给出假音高");
        var harmonic = Enumerable.Range(0,sr/8).Select(i => (float)(.5*Math.Sin(2*Math.PI*.38*i))).ToArray();
        var notes = new IceChart { SampleRate=sr, IceSampleRate=sr, DurationSec=.3 };
        notes.Notes.Add(new IceNote { Semitone=12,PressCount=1 });
        var filtered = IceSynth.Render(notes,harmonic,null,opt,out _);
        Chk(filtered.Skip(100).Take(sr/24).Max(x=>Math.Abs(x))<.001,
            "原调升八度时滤除会折叠到可听频段的高频分音");
    }

    static void CheckGeneralRules(int sr)
    {
        int cases=0,bad=0;
        var fallback=new ParsedChart{BaseBpm=126,OffsetMs=120,HasSongOffset=true,CountdownTicks=5};
        for(int i=0;i<80;i++)fallback.Notes.Add(new Note{Time=.12+.21*i});
        var displaced=fallback.Notes.Select(n=>n.Time-.22).ToArray();
        var audioClock=new IceChart();
        var take=IceChartBuilder.Align(fallback,audioClock,new Config().ToOptions(),displaced);
        Chk(Math.Abs(take)<.032 && audioClock.CalibOffsetSec==0 && GameTimelineKit.UseChartClock(fallback)
            && Math.Abs(fallback.Notes[0].Time-5*60d/126)<1e-8 && !GameTimelineKit.UseChartClock(fallback),
            "缺少游戏时刻表时，重复鼓点不挪动落点，倒计时也只应用一次");
        string file=Path.GetTempFileName();
        try
        {
            foreach (int bpm in new[]{97,148,220})
            foreach (int ticks in new[]{2,4,8})
            foreach (int offset in new[]{-140,0,840,2111})
            foreach (var start in new[]{('R',0d),('U',-.5),('L',1d),('D',.5),('J',-1d/6)})
            {
                File.WriteAllText(file,"{\"settings\":{\"bpm\":"+bpm+",\"offset\":"+offset+
                    ",\"countdownTicks\":"+ticks+"},\"pathData\":\""+new string(start.Item1,24)+"\"}");
                var c=ChartReader.Load(file);
                double beat=60d/bpm;
                var times=Enumerable.Range(0,24).Select(i=>(ticks+start.Item2+i)*beat).ToArray();
                var gt=new GameFloorData{Time=times,Seq=Enumerable.Range(1,24).ToArray(),
                    Mid=new bool[24],Land=Enumerable.Repeat(true,24).ToArray(),Speed=new float[24],Taps=new int[24]};
                double first=c.Notes[0].Time;
                var error=GameTimelineKit.Apply(c,gt,out double shift,out _);
                if(error!=null || Math.Abs(shift-(offset*.001-beat*ticks))>1e-6 ||
                    Math.Abs(first-times[0]-shift)>1e-6 || !c.Notes.Select(n=>n.Time).SequenceEqual(times)) bad++;
                cases++;
            }
        }
        finally { File.Delete(file); }
        Chk(bad==0,"不同起步方向、倒计时、速度与正负偏移，落砖时刻保持不变",$"错误 {bad}/{cases}");
        var clock=new MusicClockAlign{AudioOrigin=.840-4*60d/148};
        double[] play={4.332,4.348,4.369,4.38,4.401,4.412,4.428,4.449};
        double[] judge={5.124,5.14,5.151,5.172,5.194,5.204,5.22,5.231};
        for(int i=0;i<play.Length;i++)clock.Update(play[i],judge[i],judge[i]);
        Chk(clock.Ready && Math.Abs(clock.Offset)<.014, "播放头原点校正后不引入半拍偏差");
        clock.Reset();
        for(int j=0;j<80;j++)clock.Update(j*.016+.20,j*.016-clock.AudioOrigin,j*.016);
        Chk(!clock.Ready && clock.Apply(2)==2,"异常的 200 ms 残差不会带偏落点");

        foreach(double step in new[]{.048,.064,.087,.110})
        {
            var t=Enumerable.Range(0,60).Select(i=>.1+i*step).ToArray();
            var chart=new ParsedChart();
            foreach(double at in t)chart.Notes.Add(new Note{Time=at,Bpm=300,PressCount=1});
            bool straight=PulseRuns.Detect(chart,t).All(x=>!x);
            for(int i=9;i<51;i+=2)chart.Notes[i].Bpm=450;
            var mask=PulseRuns.Detect(chart,t);
            bool separated=PulseRuns.Detect(chart,t.Select((at,i)=>at+(i%2)*step*.2).ToArray()).All(x=>!x);
            var pcm=new float[(int)((t.Last()+.2)*sr)];
            var target=new double[t.Length];
            for(int i=0;i<t.Length;i++)
            {
                target[i]=i%4==1?880:440;
                for(int j=0;j<step*sr-1;j++)
                    pcm[(int)(t[i]*sr)+j]=(float)((i%4==0?.8:.27)*Math.Sin(2*Math.PI*target[i]*j/sr));
            }
            var output=new IceChart{SampleRate=sr,InstrumentHz=440};
            PitchMapper.Apply(output,chart,new Config().ToOptions(),pcm,null,0,0);
            Chk(straight && separated && output.PulseRuns==1 && output.PulseNotes==43 &&
                !mask[7] && mask[8] && mask[50] && !mask[51] &&
                output.Notes.Select(n=>n.Time).SequenceEqual(t) &&
                output.Notes.Zip(target,(n,h)=>Math.Abs(n.AudioHz/h-1)).Max()<.025 &&
                output.Notes[16].PulseGain>output.Notes[17].PulseGain,
                $"间隔 {step*1000:F0}ms 雪花保留整段击数、独奏八度与强弱拍，排除直线与不均匀变速");
        }
        cases=bad=0;
        foreach(double note in new[]{440,587.33,783.99,987.77})
        foreach(double gap in new[]{.020,.032,.040})
        foreach(double semi in new[]{-2d,0,1,2,5})
        {
            double[] times={.06,.24,.24+gap,.43,.61};
            var pcm=new float[sr];
            for(int j=0;j<pcm.Length;j++)
            {
                double x=j/(double)sr;
                double late=x>=.306 && x<.425 ? semi : 0;
                pcm[j]=(float)(.5*Math.Sin(2*Math.PI*note*Math.Pow(2,late/12)*x));
            }
            double[] h=LeadVoice.Track(pcm,null,sr,times,new Config().ToOptions(),null,StrikeGroups.Detect(times));
            double expected=semi==1 || semi==2 ? semi : 0;
            if(Math.Abs(12*Math.Log(h[1]/note,2)-expected)>.35 || h[1]!=h[2] ||
                Math.Abs(h[3]/note-1)>.02) bad++;
            cases++;
        }
        Chk(bad==0,"双押后窗随实测上行音级提亮，排除同音、下行与远处高音",$"错误 {bad}/{cases}");

        var same=new ParsedChart();
        var sound=new float[5*sr];
        for(int i=0;i<48;i++)
        {
            double at=.2+i*.091;
            same.Notes.Add(new Note{Time=at,Bpm=i%2==0?380:570});
            for(int j=0;j<sr*.085;j++)
                sound[(int)(sr*at)+j]=(float)(.45*Math.Sin(2*Math.PI*(370+i%5*74)*j/sr));
        }
        IceChart Analyze(string name,int delay)
        {
            same.Song=same.Artist=same.FilePath=name;
            var o=new Config{ExtraOffsetMs=delay}.ToOptions();
            var r=new IceChart{SampleRate=sr,InstrumentHz=440,CalibOffsetSec=o.ExtraOffsetSec};
            PitchMapper.Apply(r,same,o,sound,null,0,0);
            return r;
        }
        var left=Analyze("gamma",0);
        var right=Analyze(Guid.NewGuid().ToString(),135);
        Chk(left.PulseRuns>0 && left.Notes.Zip(right.Notes,(a,b)=>a.AudioHz==b.AudioHz &&
             a.PulseGain==b.PulseGain && Math.Abs(b.Time-a.Time-.135)<1e-5).All(ok=>ok),
             "替换歌名、作者和路径不影响音高与重音，手动延迟仅移动输出");
    }

    static void CheckClockOrigins()
    {
        foreach (var origin in new[] {-1.246, -.829, .070, 1.512})
        {
            var chart=new ParsedChart{Angles=new double[32],OffsetMs=(1.6+origin)*1000};
            var gt=new GameFloorData{Time=new double[33],Seq=new int[33],Mid=new bool[33],Land=new bool[33],
                Speed=new float[33],Taps=new int[33]};
            for(int i=0; i<32; i++)
            {
                var time=1.6+i*.114;
                chart.Notes.Add(new Note{Time=time+origin+(i>4?.57:0)});
                gt.Time[i+1]=time;gt.Seq[i+1]=i+1;gt.Land[i+1]=true;
            }
            var error=GameTimelineKit.Apply(chart,gt,out double shift,out _);
            var onsets=chart.Notes.Select(n=>n.Time+origin-.008).ToArray();
            var result=new IceChart();
            var measured=IceChartBuilder.Align(chart,result,new IceOptions{SkipAudioCalibration=true,PitchShiftFromOnsets=true},onsets);
            var al=new MusicClockAlign{AudioOrigin=origin};
            for(int i=0;i<100;i++)al.Update(1.6+origin+i*.016,1.6+i*.016,i*.016);
            Chk(error==null && Math.Abs(shift-origin)<.0001 && Math.Abs(measured-origin+.008)<.002 &&
                al.Ready && Math.Abs(al.Apply(1.6)-1.6)<.001 && result.CalibOffsetSec==0,
                $"首砖原点 {origin:F3}s 不被整拍错位的时间轴带偏，播放只计算残差");
        }
    }

    static void CheckGroups(int sr)
    {
        var cfg=Config.Read("{\"clusterMode\":1,\"pressPitch\":true}", out _);
        Chk(cfg.ClusterMode==1 && cfg.PressPitch && !new Config().PressPitch &&
            Config.Read("{\"press2\":4}",out _).PressPitch && !cfg.SameTrack(new Config()),
            "多押设置区分默认和手调升调");
        var times=new[]{0,.20,.2284,.46,.478,.496,.70,.717,.733,.748,.95};
        var g=StrikeGroups.Detect(times);
        Chk(g.SequenceEqual(new[]{0,2,-1,3,-1,-2,4,-1,-2,-3,0}),"成组双押、三押、四押识别");
        Chk(new[]{.010,.019,.0284,.04,.052,.07}.All(gap=>StrikeGroups.Detect(
            Enumerable.Range(0,64).Select(i=>i*gap).ToArray()).All(x=>x==0)),"等间隔长连打全部保留");
        var pulse=new float[sr/10];pulse[0]=.5f;
        var input=new ParsedChart();
        foreach(double t in times)input.Notes.Add(new Note{Time=t,PressCount=1});
        input.Notes[1].PressCount=2;
        foreach (int mode in new[] {0,1,2})
        {
            var opt=new Config{ClusterMode=mode,DensityCompensation=0}.ToOptions();
            var output=new IceChart{SampleRate=sr,IceSampleRate=sr,DurationSec=1};
            PitchMapper.Apply(output,input,opt,null,null,0,0);
            var y=IceSynth.RenderLayer(output,pulse,null,opt);
            int hits=y.Count(x=>Math.Abs(x)>.0001);
            Chk(output.CloseGroups==3 && output.CloseFollowers==6 && output.Notes.Count==times.Length &&
                hits==(mode==1?5:11) && output.Notes.All(n=>n.Semitone==0) &&
                output.Notes.Select(n=>n.Time).SequenceEqual(times) &&
                (mode!=0 || y[(int)(.2284*sr)]<.4*y[(int)(.46*sr)]),
                $"紧密连击模式 {mode} 不改落点、默认不额外升调，实际起音 {hits} 个");
        }
    }

    static void CheckFullRange(int sr)
    {
        var opt=new Config().ToOptions();
        double[] notes={440,554.37,659.25,493.88,587.33,698.46,783.99,523.25,587.33,440,659.25,493.88};
        Chk(PitchMapper.BassOctaves(new[]{98d,110d,123d,147d},459)==1 &&
            PitchMapper.BassOctaves(new[]{120d,130d,185d},459)==0,
            "超出音色下限的低音旋律整段移调，可达的低音保持原调");
        int wrong=0,total=0;
        foreach(var gap in new[]{.074,.11,.17,.28})
        foreach(var bass in new[]{71.0,89.0,115.0})
        foreach(var gain in new[]{.12,.18,.3})
        {
            double[] times=Enumerable.Range(0,notes.Length).Select(j=>.1+j*gap).ToArray();
            var mono=new float[sr*4];
            for(int i=0;i<times.Length;i++)
            for(int j=0;j<sr*gap-1;j++)
            {
                double x=2*Math.PI*j/sr;
                mono[(int)(times[i]*sr)+j]=(float)(.6*Math.Sin(bass*x+i*.2)+gain*Math.Sin(notes[i]*x));
            }
            var got=LeadVoice.Track(mono,null,sr,times,opt);
            wrong+=got.Zip(notes,(x,y)=>Math.Abs(x-y)>y*.03).Count(b=>b);total+=notes.Length;
        }
        Chk(wrong==0,"重低音下 36 组弱主音测试",$"误差超过半音约一半 {wrong}/{total}");
        foreach(var notesLow in new[]{
            new[]{73.42,82.41,87.31,98.0,110,123.47,130.81,146.83},
            new[]{880d,110,880,110,880,110,880,110}})
        {
            var pcm=new float[2*sr];
            var t=Enumerable.Range(0,8).Select(i=>.05+i*.2).ToArray();
            for(int i=0;i<t.Length;i++)
                for(int j=0;j<sr*.15;j++)
                    pcm[(int)(t[i]*sr)+j]=(float)(.5*Math.Sin(2*Math.PI*notesLow[i]*j/sr));
            var got=LeadVoice.Track(pcm,null,sr,t,opt);
            Chk(got.Zip(notesLow,(x,y)=>Math.Abs(x-y)).Max()<1.0,"低音独奏或真实跨八度不被抬高",string.Join(",",got.Select(x=>x.ToString("F1"))));
        }
    }

    static void CheckPitchCases(int sr)
    {
        var config = Config.Read("{\"pitchComp\":8.5,\"firstRun\":1,}", out int firstRun);
        config.MixOverlay = false;
        config.ReferenceTuning = true;
        var saved = config.Serialize(firstRun);
        using (var parsed = System.Text.Json.JsonDocument.Parse(saved))
        {
            var loaded = Config.Read(saved, out int count);
            var copied = loaded.ToOptions();
            Chk(count == 1 && copied.PitchCompress == 8.5 && !copied.KeepOriginal && copied.ReferenceTuning,
                "旧配置尾逗号兼容，混合模式和冰镇调音写回标准 JSON");
        }
        string fixture = Path.Combine(Path.GetTempPath(), "bing-level-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        try
        {
            string main = Path.Combine(fixture, "level.adofai");
            string sub = Path.Combine(fixture, "sub.adofai");
            string song = Path.Combine(fixture, "曲子.wav");
            string preview = Path.Combine(fixture, "00_preview.ogg");
            string data = "{\"settings\":{\"songFilename\":\"曲子.wav\"},\"pathData\":\"RRRR\"}";
            foreach (var f in new[] { "backup.adofai", sub, main, preview, song })
                File.WriteAllText(Path.Combine(fixture, f), data);
            Chk(LevelFiles.Chart(fixture) == main && LevelFiles.Chart(sub) == sub, "优先当前谱面文件，目录内优先正式谱");
            Chk(LevelFiles.Song(main, ChartReader.Load(main).SongFilename) == song &&
                LevelFiles.Song(main, "曲子.wav", "00_preview.ogg") == preview &&
                LevelFiles.Song(main, "unknown.ogg") == null, "多音轨按游戏与谱面声明选取，避免误用预览");
        }
        finally { Directory.Delete(fixture, true); }
        CheckEditorSession();
        CheckConcert(sr);
        CheckFullRange(sr);
        CheckGroups(sr);
        CheckClockOrigins();
        CheckGeneralRules(sr);
        CheckResampling(sr);
        var options = new IceOptions();
        double Map(double hz) => PitchMapper.MapPitch(hz, 440, options, out _);
        Chk(Map(220) == -9 && Map(440) == 0 && Map(880) == 9 && Map(1760) == 12,
            "连续映射保留升降方向及限幅");
        options.ReferenceTuning = true;
        var mapped = Enumerable.Range(-36, 73).Select(i => Map(440 * Math.Pow(2, i / 12.0))).ToArray();
        Chk(Map(440) == -3 && mapped.All(v => v >= -10 && v <= 4 && v * 2 == Math.Round(v * 2))
            && mapped.SequenceEqual(mapped.OrderBy(v => v)), "冰镇调音单调、中心及步长");
        options.PitchMaxSemitone = 2;
        Chk(Map(110) == -2 && Map(1760) == 2, "冰镇调音遵守用户升降上限");
        var edge = Enumerable.Range(0, sr).Select(i =>
            (float)(0.7 * Math.Sin(2 * Math.PI * 50 * i / sr) + 0.11 * Math.Sin(2 * Math.PI * 138 * i / sr))).ToArray();
        double low = MelodyTrack.At(edge, sr, 0.1, 4096, 55, 1400, out _, 0.04);
        Chk(low >= 55 && low <= 58, "短窗低频贴近下限时不能跳到弱分音", $"{low:F1} Hz");
        Chk(MelodyTrack.At(edge, sr, 1.1, 4096, 55, 1400) == 0 &&
            MelodyTrack.At(edge, sr, -0.1, 4096, 55, 1400) == 0 &&
            MelodyTrack.At(new float[sr], sr, 0.5, 4096, 55, 1400) == 0, "静音及曲外砖不借用首尾音符");
        var chart = new ParsedChart();
        for (int i = 0; i < 12; i++) chart.Notes.Add(new Note { Time = 0.5 + i * 0.4 });
        var onsets = chart.Notes.Select(n => n.Time + 0.06).ToArray();
        var clicks = new float[sr * 6];
        foreach (double t in onsets) clicks[(int)(t * sr)] = 1;
        var found = Dsp.Onsets(clicks, sr, 512, 1024, 0.04);
        Chk(found.Length == onsets.Length && found.Zip(onsets, (a,b) => Math.Abs(a-b)).Max() < 0.012,
            "脉冲起音时刻误差低于一个 hop", $"检出 {found.Length}/{onsets.Length}");
        var game = new IceChart { CalibOffsetSec = 0.02 };
        options = new IceOptions { ExtraOffsetSec = 0.02, SkipAudioCalibration = true, PitchShiftFromOnsets = true };
        double shift = IceChartBuilder.Align(chart, game, options, onsets);
        Chk(Math.Abs(shift - 0.06) < 0.005 && game.CalibOffsetSec == 0.02 && options.PitchTimeShiftSec == 0,
            "游戏时刻独立于测音校准，手动偏移只计一次且不改输入配置", $"{shift:F4}s");
        // 每个音独立起振。真值由旋律声部给出，伴奏相位、力度和音程随砖变化。
        double[] melody = { 293.66, 329.63, 349.23, 392, 440, 392, 349.23, 329.63 };
        foreach (string mode in new[] { "奇次谐波与鼓", "弱音借谐波", "双声部", "四音叠加", "真实八度跳" })
        {
            const int count = 48;
            const double gap = 0.125;
            var samples = new float[sr * 7];
            var truth = new double[count];
            var noise = new Random(183);
            for (int k = 0; k < count; k++)
            {
                double f = mode == "真实八度跳" ? 220 * (1 << (k % 3)) : melody[k % melody.Length];
                truth[k] = f;
                int offset = (int)((0.2 + k * gap) * sr);
                for (int i = 0; i < sr * 0.10; i++)
                {
                    double t = (double)i / sr;
                    double x = 2 * Math.PI * t;
                    double tone = Math.Sin(x * f) + 0.40 * Math.Sin(x * 3 * f) + 0.05 * Math.Sin(x * 4 * f);
                    if (mode == "奇次谐波与鼓")
                        tone += 0.8 * Math.Exp(-t / 0.012) * (noise.NextDouble() * 2 - 1);
                    if (mode == "弱音借谐波")
                    {
                        // 弱音及其二次分音靠近一个强音的 1/3 和 2/3。强音不是它的三次谐波。
                        double weak = f / (2.88 + 0.04 * (k % 7));
                        tone += (k < count / 2 ? 0.063 : 0.21) * Math.Sin(x * weak) + 0.33 * Math.Sin(x * 2 * weak);
                    }
                    if (mode == "双声部")
                    {
                        double bass = 65.41 * Math.Pow(2, (k / 4 % 3) / 12.0);
                        tone += (0.72 + 0.19 * (k % 5)) * Math.Sin(x * bass + k);
                    }
                    if (mode == "四音叠加")
                        tone += 0.59 * Math.Sin(x * 0.75 * f + k) + 0.57 * Math.Sin(x * 0.63 * f)
                              + 0.54 * Math.Sin(x * 0.5 * f - k);
                    samples[offset + i] = (float)(tone * 0.25 * Math.Min(1, t / 0.003) * Math.Exp(-t / 0.08));
                }
            }
            var times = Enumerable.Range(0, count).Select(k => 0.2 + k * gap).ToArray();
            var track = MelodyTrack.Track(samples, sr, times, 4096, 55, 1400);
            int misses = 0, jumps = 0;
            double prev = 0;
            for (int k = 0; k < count; k++)
            {
                double hz = track[k];
                if (!(hz > 0 && Math.Abs(12 * Math.Log2(hz / truth[k])) <= 1)) misses++;
                if (k > 0 && hz > 0 && prev > 0 && Math.Abs(12 * Math.Log2(hz / prev)) > 9) jumps++;
                prev = hz;
            }
            Chk(misses == 0 && (mode == "真实八度跳" ? jumps == count - 1 : jumps == 0),
                mode, $"错音 {misses}/{count} 大跳 {jumps}/{count - 1}");
        }
    }

    // 走完整编码链路，用过零点测实际输出。48kHz 样本应正确变换到游戏的 44.1kHz。
    static void CheckExport(string ffmpeg, string root)
    {
        string dir = Path.Combine(root, "pitch_export");
        Directory.CreateDirectory(dir);
        string sample = Path.Combine(dir, "tone.wav");
        Wav.Write(sample, Enumerable.Range(0, 9600)
            .Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * 440 * i / 48000))).ToArray(), 48000);
        var chart = new ParsedChart { Song = "PitchTest" };
        double[] notes = { 440, 440, 440, 220, 880, 220, 880, 440, 440, 440, 220, 880 };
        var source = new float[7 * Dsp.Rate];
        for (int i = 0; i < notes.Length; i++)
        {
            double t = 0.30 + i * 0.5;
            chart.Notes.Add(new Note { Time = t, TileIndex = i });
            for (int j = 0; j < Dsp.Rate / 4; j++)
                source[(int)(t * Dsp.Rate) + j] = (float)(0.5 * Math.Sin(2 * Math.PI * notes[i] * j / Dsp.Rate));
        }
        string audio = Path.Combine(dir, "audio.wav");
        Wav.Write(audio, source, Dsp.Rate);
        var opt = new IceOptions { ConcertPitch = true, SkipAudioCalibration = true, PitchCompress = 12, OpeningSeconds = 0.2,
            KeepOriginal = false, IceLengthMs = 0, AttackAlignSec = 0 };
        var canceled = IceChartBuilder.Build(chart, audio, sample, ffmpeg, dir,
            new IceOptions { Canceled = () => true });
        Chk(!canceled.Ok && canceled.Error == "已取消转换", "取消任务时不启动音频处理");
        var r = IceChartBuilder.Build(chart, audio, sample, ffmpeg, dir, opt);
        Chk(r.Ok, "已知旋律由合成器实际导出", r.Error);
        if (!r.Ok) return;
        var live = Wav.ReadFromFile(Path.Combine(dir, "ice_only.wav"));
        var offline = Wav.ReadFromFile(Path.Combine(dir, "ice.wav"));
        Chk(IceSynth.LiveVolume(0) == 0 && IceSynth.LiveVolume(1.5f) == 1 &&
            live.Zip(offline, (a, b) => Math.Abs(a * IceSynth.LiveVolume(opt.IceVolume) - b)).Max() < 0.0001,
            "非限幅时游戏和导出增益一致，冰音音量只乘一次");
        string decoded = Path.Combine(dir, "decoded.wav");
        var ogg = Ffmpeg.ToWav(ffmpeg, Path.Combine(dir, "ice.ogg"), decoded);
        Chk(ogg.Ok, "回读已知旋律 OGG", ogg.Error);
        if (!ogg.Ok) return;
        foreach (string file in new[] { Path.Combine(dir, "ice_only.wav"), decoded })
        {
            var pcm = Wav.ReadFromFile(file);
            double worst = 0;
            for (int k = 0; k < notes.Length; k++)
            {
                int start = (int)((chart.Notes[k].Time + 0.01) * Dsp.Rate);
                var edges = Enumerable.Range(start, (int)(0.075 * Dsp.Rate))
                    .Where(i => pcm[i - 1] <= 0 && pcm[i] > 0).Select(i => i - pcm[i] / (double)(pcm[i] - pcm[i-1])).ToArray();
                double measured = edges.Length < 2 ? 0 : (edges.Length - 1) * Dsp.Rate / (edges.Last() - edges.First());
                worst = Math.Max(worst, Math.Abs(1200 * Math.Log2(measured / notes[k])));
            }
            Chk(worst < 10, "48kHz 冰音导出到 44.1kHz " + Path.GetFileName(file), $"最差 {worst:F2} 音分");
        }
    }
}
