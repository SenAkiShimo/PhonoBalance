using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using OpenUtau.Core;
using OpenUtau.Core.Editing;
using OpenUtau.Core.Ustx;
using UstxFormat = OpenUtau.Core.Format.Ustx;

namespace PhonoBalance {
    /// <summary>
    /// Sets per-phoneme VOL so that the stable part of every sample plays at the same level.
    /// Applies to the selected notes, or to the whole part when nothing is selected.
    /// </summary>
    public class BalanceVolumeEdit : BatchEdit {
        public string Name => "PhonoBalance: Balance phoneme volume";

        public void Run(UProject project, UVoicePart part, List<UNote> selectedNotes, DocManager docManager) {
            var settings = BalanceSettings.Load();
            var notes = new HashSet<UNote>(selectedNotes.Count > 0 ? selectedNotes : part.notes);
            var phonemes = part.phonemes
                .Where(p => notes.Contains(p.Parent) && !p.Error && p.oto != null && !string.IsNullOrEmpty(p.oto.File))
                .ToList();
            if (phonemes.Count == 0) {
                return;
            }
            var track = project.tracks[part.trackNo];
            var plan = Plan(phonemes, track, settings);

            docManager.StartUndoGroup("command.batch.note", true);
            try {
                bool hasNorm = settings.SetNormZero && track.TryGetExpDescriptor(project, UstxFormat.NORM, out _);
                foreach (var (phoneme, vol) in plan) {
                    docManager.ExecuteCmd(new SetPhonemeExpressionCommand(project, track, part, phoneme, UstxFormat.VOL, vol));
                    if (hasNorm) {
                        docManager.ExecuteCmd(new SetPhonemeExpressionCommand(project, track, part, phoneme, UstxFormat.NORM, 0));
                    }
                }
            } finally {
                docManager.EndUndoGroup();
            }
        }

        internal static List<(UPhoneme phoneme, float vol)> Plan(List<UPhoneme> phonemes, UTrack track, BalanceSettings settings) {
            var fileCache = new Dictionary<string, (float[] samples, int rate)?>();
            var tails = settings.TailAliasPatterns
                .Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .ToArray();

            var measurements = phonemes
                .Select(p => LevelAnalyzer.Measure(p.oto.File, p.oto.Offset, p.oto.Consonant, p.oto.Cutoff, fileCache))
                .ToArray();
            var isHead = new bool[phonemes.Count];
            for (int i = 0; i < phonemes.Count; ++i) {
                var m = measurements[i];
                isHead[i] = m.Valid && m.VoicedMs >= settings.MinVoicedMs
                    && !tails.Any(r => r.IsMatch(phonemes[i].oto.Alias ?? string.Empty));
            }

            var headLevels = measurements.Where((m, i) => isHead[i]).Select(m => m.LevelDb).OrderBy(x => x).ToList();
            if (headLevels.Count == 0) {
                return new List<(UPhoneme, float)>();
            }
            double target = settings.TargetDb ?? headLevels[headLevels.Count / 2];
            double strength = Math.Clamp(settings.Strength, 0, 1);

            var gains = new double?[phonemes.Count];
            for (int i = 0; i < phonemes.Count; ++i) {
                if (isHead[i]) {
                    double gain = (target - measurements[i].LevelDb) * strength;
                    gains[i] = Math.Clamp(gain, -settings.MaxCutDb, settings.MaxBoostDb);
                }
            }
            for (int i = 0; i < phonemes.Count; ++i) {
                if (gains[i] != null) {
                    continue;
                }
                int before = Array.FindLastIndex(isHead, i, h => h);
                int after = Array.FindIndex(isHead, i, h => h);
                gains[i] = before >= 0 ? gains[before] : after >= 0 ? gains[after] : 0;
            }

            double exponent = settings.VolumeExponent
                ?? (track.RendererSettings?.renderer == "CLASSIC" ? 2.0 : 1.0);
            var plan = new List<(UPhoneme, float)>();
            for (int i = 0; i < phonemes.Count; ++i) {
                double vol = 100 * Math.Pow(10, gains[i]!.Value / (20 * exponent));
                plan.Add((phonemes[i], (float)Math.Round(Math.Clamp(vol, 0, 200))));
            }
            return plan;
        }
    }
}
