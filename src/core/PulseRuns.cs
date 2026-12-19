using System;
using System.Collections.Generic;

namespace BingChart
{
    // 雪花常靠反复切速抵消转角。连续等间隔落点决定拍距，密集的切速簇决定边界。
    internal static class PulseRuns
    {
        internal static bool[] Detect(ParsedChart chart, double[] times)
        {
            var mask = new bool[times.Length];
            var changes = new List<int>();
            for (int first=0; first+1<times.Length;)
            {
                double step=times[first+1]-times[first];
                if (step<.030 || step>.125) { first++; continue; }
                int last=first+1;
                while (last+1<times.Length &&
                    Math.Abs(times[last+1]-times[last]-step)<Math.Max(.0015,.025*step)) last++;
                if (last-first>=15)
                {
                    changes.Clear();
                    for (int j=first+1; j<=last; j++)
                    {
                        double prev=chart.Notes[j-1].Bpm, next=chart.Notes[j].Bpm;
                        bool change=Math.Abs(next-prev)>.015*Math.Max(prev,next);
                        if (chart.BpmAt!=null && chart.BpmAt.Length==times.Length)
                        {
                            double a=chart.BpmAt[j-1], b=chart.BpmAt[j];
                            change = Math.Abs(a-b)>.015*Math.Max(a,b);
                        }
                        if (change) changes.Add(j);
                    }
                    for (int i=0; i<changes.Count;)
                    {
                        int end=i+1;
                        while (end<changes.Count && changes[end]-changes[end-1]<=7) end++;
                        if (end-i>=4 && changes[end-1]-changes[i]>=10)
                            for (int j=changes[i]-1; j<=changes[end-1]; j++) mask[j]=true;
                        i=end;
                    }
                }
                first=last;
            }
            return mask;
        }

        // 以原曲每个落点前后的频谱增量衡量重音。先求重复拍型，再保留局部力度变化。
        // 不指定强拍起点。证据弱时不附加规律性强弱，也不把变速事件当成重音。
        internal static float[] Dynamics(bool[] mask, double[] times, float[] mono, float[] side, int rate)
        {
            var gains=new float[mask.Length];
            if (mono==null) return gains;
            const int n=2048;
            var re=new float[n]; var im=new float[n]; var prior=new double[n/2];
            var strength=new double[times.Length];
            for (int start=0; start<mask.Length;)
            {
                if (!mask[start]) { start++; continue; }
                int end=start+1;
                while(end<mask.Length && mask[end]) end++;
                int length=end-start;
                int win=Math.Max(64,Math.Min(n,(int)((times[end-1]-times[start])/(length-1)*rate*.85)));
                var window=new float[win];
                for (int i=0;i<win;i++) window[i]=(float)(.5-.5*Math.Cos(2*Math.PI*i/(win-1)));
                double mean=0;
                for (int j=start;j<end;j++)
                {
                    int at=(int)Math.Round((times[j]+.004)*rate);
                    if (at<win || at+win>mono.Length) continue;
                    double energy=0;
                    for (int pass=-1;pass<=0;pass++)
                    {
                        for(int i=0;i<win;i++)
                        {
                            int k=at+pass*win+i;
                            re[i]=mono[k]*window[i];
                            im[i]=side==null ? 0 : side[k]*window[i];
                        }
                        Array.Clear(re,win,n-win); Array.Clear(im,win,n-win);
                        Fft.Forward(re,im);
                        for(int i=1;i<n/2;i++)
                        {
                            double mag=Math.Sqrt(re[i]*re[i]+im[i]*im[i]+re[n-i]*re[n-i]+im[n-i]*im[n-i]);
                            if (pass<0) prior[i]=mag;
                            else if (mag>prior[i]) energy+=(mag-prior[i])*(mag-prior[i]);
                        }
                    }
                    mean+=strength[j]=Math.Sqrt(energy);
                }
                mean/=length;
                double best=.075;
                double[] pattern=null;
                if (mean>1e-6)
                {
                    foreach(int period in new[]{2,3,4,6,8})
                    {
                        int cycles=length/period;
                        if(cycles<4) continue;
                        var phase=new double[period];
                        for(int i=0;i<cycles*period;i++)
                            phase[i%period]+=Math.Min(1.65,strength[start+i]/mean)/cycles;
                        double avg=0;
                        foreach(double p in phase) avg+=p/period;
                        double score=0;
                        for(int i=0;i<period;i++)
                        {
                            phase[i]-=avg;
                            score+=phase[i]*phase[i]/period;
                        }
                        score=Math.Sqrt(score)-.005*period;
                        if (score>best) { best=score; pattern=phase; }
                    }
                }
                for(int j=start;j<end;j++)
                {
                    double local=mean<1e-6?0:strength[j]/mean-1;
                    double beat=pattern==null?0:pattern[(j-start)%pattern.Length];
                    gains[j]=(float)Math.Max(.81,Math.Min(1.23,1+.31*local+.95*beat));
                }
                start=end;
            }
            return gains;
        }
    }
}
