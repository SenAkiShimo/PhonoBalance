using System;
using System.IO;

namespace PhonoBalance {
    /// <summary>
    /// Minimal RIFF/WAVE reader. Returns mono float samples at the file's own rate.
    /// </summary>
    internal static class WavReader {
        public static bool TryRead(string path, out float[] samples, out int sampleRate) {
            samples = Array.Empty<float>();
            sampleRate = 0;
            try {
                using var stream = File.OpenRead(path);
                using var reader = new BinaryReader(stream);
                if (new string(reader.ReadChars(4)) != "RIFF") {
                    return false;
                }
                reader.ReadInt32();
                if (new string(reader.ReadChars(4)) != "WAVE") {
                    return false;
                }

                int format = 0, channels = 0, bits = 0;
                byte[]? data = null;
                while (stream.Position + 8 <= stream.Length) {
                    string id = new string(reader.ReadChars(4));
                    int size = reader.ReadInt32();
                    long next = stream.Position + size + (size & 1);
                    if (id == "fmt ") {
                        format = reader.ReadInt16();
                        channels = reader.ReadInt16();
                        sampleRate = reader.ReadInt32();
                        reader.ReadInt32();
                        reader.ReadInt16();
                        bits = reader.ReadInt16();
                        if (format == 0xFFFE && size >= 40) {
                            reader.ReadBytes(8);
                            format = reader.ReadInt16();
                        }
                    } else if (id == "data") {
                        long available = stream.Length - stream.Position;
                        data = reader.ReadBytes((int)Math.Min(size, available));
                    }
                    if (next > stream.Length) {
                        break;
                    }
                    stream.Position = next;
                }

                if (data == null || channels <= 0 || sampleRate <= 0) {
                    return false;
                }
                int bytesPerSample = bits / 8;
                if (bytesPerSample <= 0) {
                    return false;
                }
                int frames = data.Length / (bytesPerSample * channels);
                samples = new float[frames];
                for (int i = 0; i < frames; ++i) {
                    float sum = 0;
                    for (int c = 0; c < channels; ++c) {
                        sum += Decode(data, (i * channels + c) * bytesPerSample, format, bits);
                    }
                    samples[i] = sum / channels;
                }
                return true;
            } catch (Exception) {
                samples = Array.Empty<float>();
                return false;
            }
        }

        static float Decode(byte[] d, int p, int format, int bits) {
            if (format == 3) {
                return bits == 64 ? (float)BitConverter.ToDouble(d, p) : BitConverter.ToSingle(d, p);
            }
            return bits switch {
                8 => (d[p] - 128) / 128f,
                16 => BitConverter.ToInt16(d, p) / 32768f,
                24 => ((d[p] | (d[p + 1] << 8) | (d[p + 2] << 16)) << 8 >> 8) / 8388608f,
                32 => BitConverter.ToInt32(d, p) / 2147483648f,
                _ => 0f,
            };
        }
    }
}
