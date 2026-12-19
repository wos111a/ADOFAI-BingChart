using System;
using System.Collections.Generic;

namespace BingChart
{
    // 跟奏：同一时刻比较原始左右声道的总功率与起音前的功率。立体声混成单声道
    // 之后，分散在左右两侧的钢琴与合成器常被居中的贝斯压掉。
    internal static class LeadVoice
    {
        internal struct Peak
        {
            public double Hz, Level, Rise;
        }

        sealed class Frame
        {
            public int First, End;
            public Peak[] Peaks, Upper;
            public double Dominance;
            public double[] Best;
            public int[] From;
        }

        sealed class Spectrum
        {
            const int N = 8192;
            readonly float[] real = new float[N], imag = new float[N];
            readonly double[] before = new double[N/2], current = new double[N/2];
            readonly Dictionary<int,float[]> windows = new Dictionary<int,float[]>();
            readonly List<Peak> peaks = new List<Peak>();
            readonly List<Peak> upper = new List<Peak>();
            readonly double[] focus = new double[N/2];
            public double Dominance { get; private set; }
            public Peak[] Upper { get; private set; } = Array.Empty<Peak>();

            public Spectrum(int rate)
            {
                // 旁路分析降低低频掩蔽。保留原始功率作对照，不在原曲或输出上做均衡。
                for (int i=1;i<focus.Length;i++)
                {
                    double x = i*(double)rate/N/400;
                    focus[i] = 1/(1+Math.Pow(1/x,5));
                }
            }

            void Power(float[] mono, float[] side, int start, int length, double[] power)
            {
                if (!windows.TryGetValue(length, out var window))
                {
                    window = new float[length];
                    for (int i=0;i<length;i++) window[i]=(float)(.5-.5*Math.Cos(2*Math.PI*i/(length-1)));
                    if (windows.Count<96) windows[length]=window;
                }
                Array.Clear(real,0,N); Array.Clear(imag,0,N);
                int lo=Math.Max(0,-start),hi=Math.Min(length,mono.Length-start);
                double m=0,s=0;
                for(int i=lo;i<hi;i++)
                {
                    m+=mono[start+i];
                    if(side!=null) s+=side[start+i];
                }
                m/=Math.Max(1,hi-lo); s/=Math.Max(1,hi-lo);
                for(int i=lo;i<hi;i++)
                {
                    real[i]=(float)((mono[start+i]-m)*window[i]);
                    if(side!=null) imag[i]=(float)((side[start+i]-s)*window[i]);
                }
                // 一次复数 FFT 同时分析中置和侧向信号。正负频率功率求和消除交叉项。
                Fft.Forward(real,imag);
                for(int i=1;i<N/2;i++)
                    power[i]=.5*(real[i]*real[i]+imag[i]*imag[i]+real[N-i]*real[N-i]+imag[N-i]*imag[N-i]);
            }

            public Peak[] Extract(float[] mono,float[] side,int sr,double time,double duration,double loHz,double hiHz)
            {
                Upper = Array.Empty<Peak>();
                if(time<0 || time*sr>=mono.Length) return Array.Empty<Peak>();
                int start=(int)Math.Round(time*sr);
                int length=Math.Min(N/2,(int)Math.Round(duration*sr));
                if(length<256 || mono.Length-start<256) return Array.Empty<Peak>();
                Power(mono,side,start,length,current);
                int low=Math.Max(2,(int)(loHz*N/sr));
                int high=Math.Min(N/2-2,1+(int)(hiHz*N/sr));
                double max=0,energy=0,weightedMax=0,weightedEnergy=0;
                for (int k=1;k<N/2;k++)
                {
                    energy+=current[k];
                    weightedEnergy+=current[k]*focus[k];
                }
                for(int k=low;k<=high;k++)
                {
                    if(current[k]<=current[k-1] || current[k]<current[k+1]) continue;
                    max=Math.Max(max,current[k]);
                    weightedMax=Math.Max(weightedMax,current[k]*focus[k]);
                }
                if(max<1e-7*length*length) return Array.Empty<Peak>();
                Dominance=max*N/(length*energy);
                bool fullOk=Dominance>=.014;
                bool upperOk=weightedMax*N>=.014*length*weightedEnergy && weightedMax>=max*.0009;
                if(!fullOk && !upperOk) return Array.Empty<Peak>();
                Power(mono,side,start-length,length,before);
                peaks.Clear();
                upper.Clear();
                for(int k=low;k<=high;k++)
                {
                    double v=current[k];
                    if(v<max*.00035 || v<=current[k-1] || v<current[k+1]) continue;
                    double a=Math.Log(current[k-1]+1e-20), b=Math.Log(v), d=Math.Log(current[k+1]+1e-20);
                    double hz=(k+.5*(a-d)/(a-2*b+d))*sr/N;
                    if(hz<loHz || hz>hiHz) continue;
                    double rise=v/(v+before[k]);
                    if(fullOk && v>=max*.012) peaks.Add(new Peak{Hz=hz,Level=v/max,Rise=rise});
                    double adjusted=v*focus[k];
                    if(upperOk && adjusted>=weightedMax*.024)
                        upper.Add(new Peak{Hz=hz,Level=adjusted/weightedMax,Rise=rise});
                }
                upper.Sort((a,b)=>b.Level.CompareTo(a.Level));
                Upper=upper.GetRange(0,Math.Min(14,upper.Count)).ToArray();
                peaks.Sort((a,b)=>b.Level.CompareTo(a.Level));
                return peaks.GetRange(0,Math.Min(14,peaks.Count)).ToArray();
            }
        }

        // 音区来自这首曲子。只让真实谱峰参与选择，起音越明显，越容易从延音和伴奏中分离。
        internal static double[] Track(float[] mono,float[] side,int sr,double[] times,IceOptions opt,
                                       bool[] runs=null, int[] groups=null, Action lifted=null)
        {
            var spectrum=new Spectrum(sr);
            var frames=new List<Frame>();
            var register=new List<double>();
            for(int i=0;i<times.Length;)
            {
                if(opt.Canceled!=null && opt.Canceled()) throw new OperationCanceledException();
                int end=i+1;
                // 极近的两次落砖往往共享一个琴音。保留两个敲击，只扩大测音窗。
                while(end<times.Length && times[end]>=times[i] && times[end]-times[i]<.045) end++;
                double gap=end==times.Length?.093:times[end]-times[i];
                var peaks=spectrum.Extract(mono,side,sr,times[i]+.005,Math.Min(.093,Math.Max(.044,gap)),
                                           opt.PitchLowHz,opt.PitchHighHz);
                frames.Add(new Frame{First=i,End=end,Peaks=peaks,Upper=spectrum.Upper,Dominance=spectrum.Dominance});
                double score=0,anchor=0;
                foreach(var p in peaks)
                {
                    double weight=p.Level*Math.Pow(p.Hz,.7);
                    if(weight>score){score=weight;anchor=p.Hz;}
                }
                if(anchor>0)register.Add(anchor);
                i=end;
            }
            var result=new double[times.Length];
            if(register.Count==0) return result;
            register.Sort();
            // 略取中位以上，伴奏很强时仍以主奏所在音区为中心。
            double center=register[(int)(register.Count*.60)];
            // 只在低频主导、同时有独立旋律证据时启用旁路。
            if (center<340)
            {
                var leads=new List<double>();
                int independent=0;
                foreach (var frame in frames)
                {
                    if (frame.Upper.Length==0) continue;
                    double hz=frame.Upper[0].Hz;
                    if(hz<260 || hz<center*1.15)continue;
                    leads.Add(hz);
                    if (frame.Peaks.Length==0) { independent++; continue; }
                    double ratio=hz/frame.Peaks[0].Hz;
                    if (ratio<1.35 || Math.Abs(12*Math.Log(ratio/Math.Round(ratio),2))>.42)
                        independent++;
                }
                if(leads.Count>=register.Count*.34 && independent>=register.Count*.19)
                {
                    leads.Sort();
                    center=leads[(int)(leads.Count*.55)];
                    foreach (var frame in frames)
                        if (frame.Upper.Length>0) frame.Peaks=frame.Upper;
                }
            }
            // 有时只是个别鼓点遮住了主奏，其他乐句仍按完整频谱判断。
            if (center>320)
            {
                foreach (var frame in frames)
                {
                    if(frame.Upper.Length==0 || frame.Peaks.Length==0 || IsSolo(frame))continue;
                    if(frame.Peaks[0].Hz<center*.44 && frame.Upper[0].Hz>center*.54)
                        frame.Peaks=frame.Upper;
                }
            }
            int first=0;
            for(int i=0;i<=frames.Count;i++)
            {
                bool silence=i==frames.Count || frames[i].Peaks.Length==0;
                if(!silence && (i==first || times[frames[i].First]-times[frames[i-1].First]<.65)) continue;
                Solve(frames,first,i,center,times,result);
                first=silence?i+1:i;
            }
            RepairMasked(frames,times,result,center,opt.PitchHighHz);
            // 仅重选雪花区间里的多声部候选，不把额外平滑传播到前后的独奏段。
            if (runs!=null)
            {
                for (int i=0;i<frames.Count;)
                {
                    if (!runs[frames[i].First] || frames[i].Peaks.Length==0) { i++; continue; }
                    int start=i++;
                    while(i<frames.Count && runs[frames[i].First] && frames[i].Peaks.Length>0) i++;
                    if (i-start>=8) Solve(frames,start,i,center,times,result,true);
                }
            }
            if (groups!=null && opt.ClusterMode!=2)
            {
                // 倚音在前、主音稍后。后窗必须在下一组之前结束，且出现明确的新主音。
                // 只取相邻的上行音级，不把远处的倍频或后一个节拍拉到前面。
                for(int i=0;i<groups.Length;i++)
                {
                    int size=groups[i];
                    if (size<2 || i+size>=times.Length || result[i]<=0) continue;
                    double span=times[i+size]-times[i];
                    double delay=Math.Max(.045,times[i+size-1]-times[i]+.022);
                    double window=Math.Min(.078,span-delay-.009);
                    if (window<.045 || times[i+size-1]-times[i]<.012) continue;
                    var later=spectrum.Extract(mono,side,sr,times[i]+delay,window,opt.PitchLowHz,opt.PitchHighHz);
                    if (later.Length==0) continue;
                    var peak=later[0];
                    double step=12*Math.Log(peak.Hz/result[i],2);
                    if (step<.75 || step>2.35 || peak.Rise<.78 || spectrum.Dominance<.06 ||
                        (later.Length>1 && later[1].Level>.65)) continue;
                    for(int j=0;j<size;j++)result[i+j]=peak.Hz;
                    lifted?.Invoke();
                }
            }
            return result;
        }

        // 纯正弦的 Hann 窗峰值功率占比接近 2/3。明确的单旋律允许真实的跨八度跳进。
        static bool IsSolo(Frame f) => f.Peaks.Length==1 && f.Dominance>.58;

        // 鼓点常覆盖一到数颗砖。首选当前窗里也能检测到、与前后声部接近的谱峰。
        // 持续低音、清晰的单音、跨休止符的跳进都不做插补。
        static void RepairMasked(List<Frame> frames,double[] times,double[] result,double center,double ceiling)
        {
            if (center<280) return;
            for(int i=0;i<frames.Count;)
            {
                Frame f=frames[i];
                double hz=result[f.First];
                if (hz<=0 || hz>=center*.53 || IsSolo(f)) { i++;continue; }
                int start=i++;
                while(i<frames.Count && result[frames[i].First]>0 &&
                      result[frames[i].First]<center*.53 && !IsSolo(frames[i])) i++;
                if(start==0 || i>=frames.Count || i-start>3)continue;
                int left=frames[start-1].First, right=frames[i].First;
                if(times[right]-times[left]>.91 || times[right]-times[f.First]>.47)continue;
                double prev=result[left],next=result[right];
                if(prev<center*.56 || next<center*.56)continue;
                for(int k=start;k<i;k++)
                {
                    var frame=frames[k];
                    double cur=result[frame.First];
                    if(cur*1.94>Math.Min(prev,next))continue;
                    double best=double.NegativeInfinity,replacement=0;
                    foreach(var peak in frame.Upper)
                    {
                        if(peak.Hz<center*.52)continue;
                        double step=Math.Abs(12*Math.Log(peak.Hz/prev,2))+Math.Abs(12*Math.Log(peak.Hz/next,2));
                        double score=Math.Log(peak.Level)+peak.Rise-.23*step;
                        if(score>best) {best=score; replacement=peak.Hz;}
                    }
                    if(replacement<=0 && cur<center*.45)
                        replacement=cur*Math.Pow(2,Math.Round(Math.Log(Math.Sqrt(prev*next)/cur,2)));
                    if(replacement>ceiling)replacement=prev;
                    if(replacement>0)
                        for(int j=frame.First;j<frame.End;j++)result[j]=replacement;
                }
            }
        }

        static void Solve(List<Frame> frames,int first,int end,double center,double[] times,double[] result,bool pulse=false)
        {
            if(first>=end) return;
            int pick=0;
            for(int i=first;i<end;i++)
            {
                Frame f=frames[i];
                var prev=i==first?null:frames[i-1];
                int n=f.Peaks.Length;
                f.Best=new double[n]; f.From=new int[n];
                double hold=i==first?0:Math.Min(1,Math.Max(0,(.7-(times[f.First]-times[prev.First]))/.45));
                pick=0;
                for(int j=0;j<n;j++)
                {
                    Peak p=f.Peaks[j];
                    double distance=Math.Abs(12*Math.Log(p.Hz/center,2));
                    double emission=Math.Log(p.Level)+.45*Math.Log(p.Hz/center)+p.Rise-.5
                        -.12*Math.Pow(distance,1.23);
                    if(pulse)
                    {
                        // 有明确新起音且明显强于其他候选的主音，即使跨较大的音程也要保留。
                        double prominence=n>1 ? Math.Max(0,1-f.Peaks[1].Level/f.Peaks[0].Level) : 1;
                        if (j==0 && distance<10) emission+=1.55*prominence*p.Rise;
                    }
                    double best=0;
                    if(prev!=null)
                    {
                        best=double.NegativeInfinity;
                        for(int k=0;k<prev.Peaks.Length;k++)
                        {
                            double delta=Math.Abs(12*Math.Log(p.Hz/prev.Peaks[k].Hz,2));
                            double transition=Math.Min(1.8,.125*delta);
                            if(pulse && !IsSolo(f))
                            {
                                // 快速和弦中，弱起音换声部的代价较高。清晰独奏仍可大跳。
                                double evidence=Math.Min(1,Math.Max(p.Level*p.Rise,prev.Peaks[k].Level*prev.Peaks[k].Rise));
                                transition+=Math.Min(2.8,.34*Math.Max(0,delta-2))*(1-.5*evidence);
                            }
                            double v=prev.Best[k]-hold*transition;
                            if(v>best){best=v;f.From[j]=k;}
                        }
                    }
                    f.Best[j]=emission+best;
                    if(f.Best[j]>f.Best[pick])pick=j;
                }
            }
            for(int i=end-1;i>=first;i--)
            {
                var frame=frames[i];
                double hz=frame.Peaks[pick].Hz;
                for(int j=frame.First;j<frame.End;j++) result[j]=hz;
                pick=frame.From[pick];
            }
        }

        // 对有稳定基音的冰样本做实际测频。支持自定义音色，噪音样本返回 0，改用相对调音。
        internal static double SamplePitch(float[] samples,int sr)
        {
            if(samples==null || sr<=0 || samples.Length<sr/40)return 0;
            int start=0;
            double attack=Dsp.DetectAttack(samples,sr);
            if(attack>0 && attack<.3) start=(int)(attack*sr);
            double duration=Math.Min(.058,Math.Min(4096,samples.Length-start)/(double)sr);
            var peaks=new Spectrum(sr).Extract(samples,null,sr,start/(double)sr,duration,65,1800);
            if(peaks.Length==0)return 0;
            return peaks[0].Hz;
        }
    }
}
