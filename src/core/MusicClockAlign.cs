// 比较游戏判定时钟和正在推进的原曲播放头。先扣除谱面 offset 与倒计时形成的
// 时间原点差，再跟踪设备校准与量化引起的小幅残差。播放头冻结时保持已测得的值。
using System;

namespace BingChart
{
    /// <summary>
    /// 估计并应用「原曲播放头 − 原点差 − 判定时钟」这个常数偏移（秒）。
    /// 0 = 没测到（此时 Apply 原样返回，退化成老行为）。
    /// </summary>
    public class MusicClockAlign
    {
        /// <summary>当前估计的偏移（秒）。已经扣除谱面原点差。</summary>
        public double Offset { get; private set; }
        /// <summary>是否已经测到过有效偏移。false 时 Apply 不做任何改动。</summary>
        public bool Ready { get; private set; }
        /// <summary>采信了多少帧（诊断用）。</summary>
        public int Samples { get; private set; }
        /// <summary>最近一次测到的原始差（未平滑，诊断用）。</summary>
        public double LastRaw { get; private set; }

        /// <summary>
        /// 多久没看到原曲推进就认为它停了（秒）。
        /// 取小一点更安全：判「停了」要快（否则冻结期的假值有机会混进来），
        /// 而判「还在走」只要 song.time 每帧更新就永远成立（实测它确实每帧都变）。
        /// </summary>
        public const double HoldSec = 0.15;
        /// <summary>平滑系数：越小越稳、收敛越慢。</summary>
        public const double Smooth = 0.08;
        /// <summary>偏移的合理上限（秒）。超出就当成「不是同一首歌 / 读错了」，不采信。</summary>
        public const double MaxAbsSec = 0.080; // 仅允许小幅设备残差，避免按原曲偏差移动整段落点
        /// <summary>
        /// 已锁定后允许的漂移带（秒）。原曲暂停时播放头会冻住、而判定时钟还在走，
        /// 两者的差会一路变化 —— 这一条把那种假值挡掉（校准值本身是常数，不会突然变）。
        /// </summary>
        public const double TrackBandSec = 0.030;

        // 此值绑定到当前冰轨，单次重开和暂停不会改变它。
        public double AudioOrigin { get; set; }

        double lastMusic = -1.0;      // 上一帧的原曲播放头
        double lastAdvance = -1e9;    // 原曲最后一次「确实推进了」的时刻

        public void Reset()
        {
            Offset = 0; Ready = false; Samples = 0; LastRaw = 0;
            lastMusic = -1.0; lastAdvance = -1e9;
        }

        /// <summary>
        /// 每帧喂一次。
        /// </summary>
        /// <param name="musicPos">原曲 AudioSource 的播放头（秒）；读不到给负数。</param>
        /// <param name="clockPos">判定时钟（songposition_minusi，秒）；读不到给负数。</param>
        /// <param name="now">当前时刻（秒，用 Time.unscaledTime 即可，单调递增）。</param>
        public void Update(double musicPos, double clockPos, double now)
        {
            // 原曲还没加载/没起播 → 不采信（也顺手清掉「上一帧位置」，
            // 免得下一帧拿一个冻结值和它比出「推进」的假象）
            if (musicPos <= 0.001 || clockPos <= -0.5)
            {
                lastMusic = -1.0;
                return;
            }

            // 原曲这一帧有没有真的往前走？（跨了负数说明是回退/重开，不算推进）
            bool advanced = lastMusic >= 0.0 && musicPos > lastMusic + 1e-6 && musicPos-lastMusic < .5;
            lastMusic = musicPos;
            if (!advanced) return;
            lastAdvance = now;

            double off = musicPos - AudioOrigin - clockPos;
            LastRaw = off;
            if (off < -MaxAbsSec || off > MaxAbsSec) return;   // 量级不对 → 不采信

            if (!Ready) { Offset = off; Ready = true; Samples = 1; return; }

            // 已锁定：只接受小幅漂移（挡掉「原曲冻住、判定时钟还在走」那种假值）
            if (Math.Abs(off - Offset) > TrackBandSec) return;

            Offset = Offset * (1.0 - Smooth) + off * Smooth;
            Samples++;
        }

        /// <summary>把判定时钟换算成「原曲播放头」。没测到偏移时原样返回。</summary>
        public double Apply(double clockPos)
        {
            return Ready ? clockPos + Offset : clockPos;
        }

        /// <summary>原曲现在在不在走（带 0.35s 保持）。</summary>
        public bool MusicRunning(double now) { return now - lastAdvance <= HoldSec; }

        /// <summary>写进日志/诊断区的一行字。</summary>
        public string Describe()
        {
            if (!Ready) return "对齐原曲：未测到（按判定时钟走）";
            return "对齐原曲 " + (Offset * 1000.0).ToString("+0;-0;0") + "ms（采信 " + Samples + " 帧）";
        }
    }
}
