using System;

namespace BingChart
{
    // 只描述听觉上的一组敲击。保留原始落砖时刻、物量和游戏给出的押数。
    internal static class StrikeGroups
    {
        // 首颗记录整组长度，其余记录负的组内下标。等间隔连打不会被拆成很多双押。
        public static int[] Detect(double[] times)
        {
            var sizes = new int[times.Length];
            for (int start=0; start<times.Length;)
            {
                int end=start+1;
                double widest=0;
                while (end<times.Length)
                {
                    double gap=times[end]-times[end-1];
                    if (gap>.042 || gap<-.002) break;
                    widest=Math.Max(widest,gap);
                    end++;
                }
                double separation=Math.Max(.045,1.9*widest);
                if (end>start+1 && times[end-1]-times[start]<=.065 &&
                    (start==0 || times[start]-times[start-1]>=separation) &&
                    (end==times.Length || times[end]-times[end-1]>=separation))
                {
                    sizes[start]=end-start;
                    for (int i=start+1;i<end;i++) sizes[i]=start-i;
                }
                start=end;
            }
            return sizes;
        }
    }
}
