using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhonoBalance {
    internal class BalanceSettings {
        /// <summary>0 to 1. How much of the measured difference is corrected.</summary>
        [JsonPropertyName("strength")] public double Strength { get; set; } = 1.0;

        /// <summary>Target level in dBFS. Null uses the median level of the processed phonemes.</summary>
        [JsonPropertyName("targetDb")] public double? TargetDb { get; set; }

        [JsonPropertyName("maxBoostDb")] public double MaxBoostDb { get; set; } = 12.0;
        [JsonPropertyName("maxCutDb")] public double MaxCutDb { get; set; } = 12.0;

        /// <summary>
        /// Phonemes with less voiced audio than this in their own span are treated as
        /// transitions (VC, endings) and take the gain of the phoneme before them.
        /// </summary>
        [JsonPropertyName("minVoicedMs")] public double MinVoicedMs { get; set; } = 60;

        /// <summary>
        /// How VOL maps to gain. Null picks by renderer: CLASSIC applies VOL in both the
        /// resampler and the envelope (2), other renderers apply it once (1).
        /// </summary>
        [JsonPropertyName("volumeExponent")] public double? VolumeExponent { get; set; }

        /// <summary>Number of render-and-correct rounds. The second round removes most of the residual error.</summary>
        [JsonPropertyName("passes")] public int Passes { get; set; } = 3;

        /// <summary>Sets NORM (P flag) to 0 on processed phonemes so the resampler does not normalize again.</summary>
        [JsonPropertyName("setNormZero")] public bool SetNormZero { get; set; } = true;

        /// <summary>Regular expressions for aliases that always take the previous phoneme's gain.</summary>
        [JsonPropertyName("tailAliasPatterns")]
        public string[] TailAliasPatterns { get; set; } = { @"\sR$", @"\s-$", "息", "^br", "^breath" };

        public static BalanceSettings Load() {
            try {
                string? dir = Path.GetDirectoryName(typeof(BalanceSettings).Assembly.Location);
                if (dir != null) {
                    string path = Path.Combine(dir, "PhonoBalance.json");
                    if (File.Exists(path)) {
                        var options = new JsonSerializerOptions {
                            ReadCommentHandling = JsonCommentHandling.Skip,
                            AllowTrailingCommas = true,
                        };
                        return JsonSerializer.Deserialize<BalanceSettings>(File.ReadAllText(path), options)
                            ?? new BalanceSettings();
                    }
                }
            } catch (Exception) {
            }
            return new BalanceSettings();
        }
    }
}
