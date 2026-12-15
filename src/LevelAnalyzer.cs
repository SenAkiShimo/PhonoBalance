using System;
using System.Collections.Generic;
using System.Linq;

namespace PhonoBalance {
    internal readonly struct Measurement {
        public readonly bool Valid;
        /// <summary>Median RMS level of the voiced frames, in dBFS.</summary>
        public readonly double LevelDb;
        /// <summary>Total length of the voiced frames, in ms.</summary>
        public readonly double VoicedMs;

        public Measurement(bool valid, double levelDb, double voicedMs) {
            Valid = valid;
            LevelDb = levelDb;
            VoicedMs = voicedMs;
        }

        public static readonly Measurement Invalid = new Measurement(false, 0, 0);
    }

    /// <summary>
    /// Level of the voiced frames inside a range of rendered audio.
    /// </summary>
    internal static class LevelAnalyzer {
        const double FrameMs = 40;
        const double HopMs = 10;
        const double MinF0 = 70;
        const double MaxF0 = 1200;
        const double VoicingThreshold = 0.6;
        const double GateDb = 30;

        /// <param name="gain">Optional per-sample gain already applied to the audio; it is divided out.</param>
        public static Measurement Measure(float[] samples, int rate, int start, int end, Func<int, float>? gain = null) {
            start = Math.Max(0, start);
            end = Math.Min(samples.Length, end);
            int frameLen = (int)(FrameMs * rate / 1000);
            int hop = (int)(HopMs * rate / 1000);
            if (end - start < frameLen) {
                return Measurement.Invalid;
            }

            int decim = Math.Max(1, (int)Math.Round(rate / 11025.0));
            int dRate = rate / decim;
            var buf = new double[frameLen / decim];
            int minLag = Math.Max(1, (int)(dRate / MaxF0));
            int maxLag = Math.Min((int)(dRate / MinF0), buf.Length / 2);

            var levels = new List<double>();
            var voiced = new List<bool>();
            for (int p = start; p + frameLen <= end; p += hop) {
                double energy = 0;
                for (int i = 0; i < frameLen; ++i) {
                    double v = samples[p + i];
                    if (gain != null) {
                        float g = gain(p + i);
                        v = g > 1e-4f ? v / g : 0;
                    }
                    energy += v * v;
                }
                double rms = Math.Sqrt(energy / frameLen);
                levels.Add(rms > 1e-9 ? 20 * Math.Log10(rms) : -180);

                for (int i = 0; i < buf.Length; ++i) {
                    double sum = 0;
                    int b = p + i * decim;
                    for (int k = 0; k < decim; ++k) {
                        sum += samples[b + k];
                    }
                    buf[i] = sum / decim;
                }
                voiced.Add(Periodicity(buf, minLag, maxLag) >= VoicingThreshold);
            }

            if (levels.Count == 0) {
                return Measurement.Invalid;
            }
            double gate = levels.Max() - GateDb;
            var picked = new List<double>();
            for (int i = 0; i < levels.Count; ++i) {
                if (voiced[i] && levels[i] >= gate && levels[i] > -90) {
                    picked.Add(levels[i]);
                }
            }
            if (picked.Count == 0) {
                return new Measurement(true, levels.Max(), 0);
            }
            picked.Sort();
            return new Measurement(true, picked[picked.Count / 2], picked.Count * HopMs);
        }

        static double Periodicity(double[] x, int minLag, int maxLag) {
            int n = x.Length;
            double mean = x.Average();
            double best = 0;
            for (int lag = minLag; lag <= maxLag; ++lag) {
                double xy = 0, xx = 0, yy = 0;
                for (int i = 0; i + lag < n; ++i) {
                    double a = x[i] - mean;
                    double b = x[i + lag] - mean;
                    xy += a * b;
                    xx += a * a;
                    yy += b * b;
                }
                if (xx > 0 && yy > 0) {
                    double r = xy / Math.Sqrt(xx * yy);
                    if (r > best) {
                        best = r;
                    }
                }
            }
            return best;
        }
    }
}
