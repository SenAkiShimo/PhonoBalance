using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PhonoBalance {
    internal readonly struct Measurement {
        public readonly bool Valid;
        /// <summary>Median RMS level of the voiced frames after the consonant, in dBFS.</summary>
        public readonly double LevelDb;
        /// <summary>Total length of voiced frames after the consonant, in ms.</summary>
        public readonly double VoicedMs;

        public Measurement(bool valid, double levelDb, double voicedMs) {
            Valid = valid;
            LevelDb = levelDb;
            VoicedMs = voicedMs;
        }

        public static readonly Measurement Invalid = new Measurement(false, 0, 0);
    }

    /// <summary>
    /// Measures the level of the stable part of an oto entry: from the end of the
    /// consonant (fixed) region to the cutoff, voiced frames only.
    /// </summary>
    internal static class LevelAnalyzer {
        const double FrameMs = 40;
        const double HopMs = 10;
        const double MinF0 = 70;
        const double MaxF0 = 800;
        const double VoicingThreshold = 0.6;
        const double GateDb = 30;

        static readonly ConcurrentDictionary<string, Measurement> cache = new();

        public static Measurement Measure(string file, double offsetMs, double consonantMs, double cutoffMs,
                Dictionary<string, (float[] samples, int rate)?> fileCache) {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) {
                return Measurement.Invalid;
            }
            long stamp = File.GetLastWriteTimeUtc(file).Ticks;
            string key = $"{file}|{stamp}|{offsetMs:F3}|{consonantMs:F3}|{cutoffMs:F3}";
            if (cache.TryGetValue(key, out var cached)) {
                return cached;
            }
            if (!fileCache.TryGetValue(file, out var wav)) {
                wav = WavReader.TryRead(file, out var s, out var r) ? (s, r) : null;
                fileCache[file] = wav;
            }
            var result = wav == null
                ? Measurement.Invalid
                : Measure(wav.Value.samples, wav.Value.rate, offsetMs, consonantMs, cutoffMs);
            cache[key] = result;
            return result;
        }

        public static Measurement Measure(float[] samples, int rate, double offsetMs, double consonantMs, double cutoffMs) {
            double lengthMs = samples.Length * 1000.0 / rate;
            double endMs = cutoffMs >= 0 ? lengthMs - cutoffMs : offsetMs - cutoffMs;
            double startMs = offsetMs + Math.Max(0, consonantMs);
            endMs = Math.Min(endMs, lengthMs);
            if (endMs - startMs < FrameMs) {
                return Measurement.Invalid;
            }

            int decim = Math.Max(1, (int)Math.Round(rate / 11025.0));
            int dRate = rate / decim;
            int frameLen = (int)(FrameMs * rate / 1000);
            int hop = (int)(HopMs * rate / 1000);
            int first = (int)(startMs * rate / 1000);
            int last = (int)(endMs * rate / 1000) - frameLen;

            var levels = new List<double>();
            var voiced = new List<bool>();
            var buf = new double[frameLen / decim];
            int minLag = (int)(dRate / MaxF0);
            int maxLag = Math.Min((int)(dRate / MinF0), buf.Length / 2);

            for (int p = first; p <= last; p += hop) {
                double energy = 0;
                for (int i = 0; i < frameLen; ++i) {
                    double v = samples[p + i];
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
                if (voiced[i] && levels[i] >= gate) {
                    picked.Add(levels[i]);
                }
            }
            if (picked.Count == 0) {
                return new Measurement(true, levels.Max(), 0);
            }
            picked.Sort();
            double median = picked[picked.Count / 2];
            return new Measurement(true, median, picked.Count * HopMs);
        }

        static double Periodicity(double[] x, int minLag, int maxLag) {
            int n = x.Length;
            double mean = x.Average();
            double best = 0;
            for (int lag = Math.Max(1, minLag); lag <= maxLag; ++lag) {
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
