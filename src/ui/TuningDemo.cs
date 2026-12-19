using System;

namespace BingChart.UI
{
    internal static class TuningDemo
    {
        // 同一组固定音程经过实际的调音器和合成器，用于转换前对比风格。
        internal static float[] Render(float[] samples, int rate, int channels, Config cfg)
        {
            var mono = new float[samples.Length / channels];
            for (int i = 0; i < mono.Length; i++)
                for (int k = 0; k < channels; k++) mono[i] += samples[i * channels + k] / channels;
            var options = cfg.ToOptions();
            var chart = new IceChart { IceSampleRate = rate, SampleRate = Dsp.Rate, DurationSec = 1.8 };
            double sample = options.ConcertPitch ? LeadVoice.SamplePitch(mono,rate) : 0;
            double reference = sample>0 ? sample : 440;
            int[] tune = { 0, 4, 7, -5, 0 };
            for (int i=0; i<tune.Length; i++)
            {
                double hz = (sample>0?659.2551138:440) * Math.Pow(2, tune[i] / 12.0);
                double pitch = cfg.PitchRelative ? PitchMapper.MapPitch(hz,reference,options,out _) : 0;
                chart.Notes.Add(new IceNote { Time=i*.32, Semitone=pitch, PressCount=1 });
            }
            var pcm = IceSynth.RenderLayer(chart,mono,null,options,1f);
            IceSynth.Normalize(pcm);
            return pcm;
        }
    }
}
