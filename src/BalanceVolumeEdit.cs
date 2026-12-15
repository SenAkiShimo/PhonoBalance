using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using OpenUtau.Core;
using OpenUtau.Core.Editing;
using OpenUtau.Core.Render;
using OpenUtau.Core.Ustx;
using UstxFormat = OpenUtau.Core.Format.Ustx;

namespace PhonoBalance {
    /// <summary>
    /// Renders the part with the track's own renderer, measures the voiced level of each
    /// phoneme in the result and adjusts its VOL so that all of them play at the same level.
    /// Applies to the selected notes, or to the whole part when nothing is selected.
    /// </summary>
    public class BalanceVolumeEdit : BatchEdit {
        const int SampleRate = 44100;
        const double EdgeGuardMs = 10;

        public string Name => "PhonoBalance: Balance phoneme volume";
        public bool IsAsync => true;

        public void Run(UProject project, UVoicePart part, List<UNote> selectedNotes, DocManager docManager) {
            RunAsync(project, part, selectedNotes, docManager, (_, _) => { }, CancellationToken.None);
        }

        public void RunAsync(UProject project, UVoicePart part, List<UNote> selectedNotes, DocManager docManager,
                Action<int, int> setProgressCallback, CancellationToken cancellationToken) {
            RunCore(project, part, selectedNotes, docManager, setProgressCallback, cancellationToken)
                .GetAwaiter().GetResult();
        }

        async Task RunCore(UProject project, UVoicePart part, List<UNote> selectedNotes, DocManager docManager,
                Action<int, int> setProgress, CancellationToken cancellationToken) {
            var settings = BalanceSettings.Load();
            var track = project.tracks[part.trackNo];
            var renderer = track.RendererSettings.Renderer;
            if (renderer == null) {
                throw new InvalidOperationException("The track has no renderer.");
            }
            var notes = new HashSet<UNote>(selectedNotes.Count > 0 ? selectedNotes : part.notes);
            var targets = part.phonemes.Where(p => notes.Contains(p.Parent) && !p.Error).ToList();
            if (targets.Count == 0) {
                return;
            }
            var tails = settings.TailAliasPatterns
                .Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .ToArray();
            double exponent = settings.VolumeExponent ?? (track.RendererSettings.renderer == "CLASSIC" ? 2.0 : 1.0);
            int passes = Math.Clamp(settings.Passes, 1, 4);
            double strength = Math.Clamp(settings.Strength, 0, 1);
            double? target = settings.TargetDb;
            var history = new Dictionary<UPhoneme, (double volLog, double level)>();

            await OnUiThread(() => {
                docManager.StartUndoGroup();
                if (settings.SetNormZero && track.TryGetExpDescriptor(project, UstxFormat.NORM, out _)) {
                    foreach (var phoneme in targets) {
                        docManager.ExecuteCmd(new SetPhonemeExpressionCommand(project, track, part, phoneme, UstxFormat.NORM, 0));
                    }
                }
            });

            try {
                for (int pass = 0; pass < passes && !cancellationToken.IsCancellationRequested; ++pass) {
                    var measured = await MeasureRendered(project, track, part, renderer, targets,
                        pass, passes, setProgress, cancellationToken);
                    if (cancellationToken.IsCancellationRequested) {
                        break;
                    }

                    var isHead = targets.Select(p => measured.TryGetValue(p, out var m)
                        && m.Valid && m.VoicedMs >= settings.MinVoicedMs
                        && !tails.Any(r => r.IsMatch(p.phoneme ?? string.Empty))).ToArray();
                    var headLevels = targets.Where((p, i) => isHead[i]).Select(p => measured[p].LevelDb)
                        .OrderBy(x => x).ToList();
                    if (headLevels.Count == 0) {
                        break;
                    }
                    target ??= headLevels[headLevels.Count / 2];

                    // Change of VOL, in 20*log10(VOL/100), wanted for each phoneme. The level-per-VOL slope is
                    // the renderer's exponent at first and is measured from the previous pass afterwards.
                    var steps = new double?[targets.Count];
                    for (int i = 0; i < targets.Count; ++i) {
                        if (!isHead[i]) {
                            continue;
                        }
                        var phoneme = targets[i];
                        double level = measured[phoneme].LevelDb;
                        double volLog = VolLog(phoneme.GetExpression(project, track, UstxFormat.VOL).Item1);
                        double slope = exponent;
                        if (history.TryGetValue(phoneme, out var last) && Math.Abs(volLog - last.volLog) > 0.25) {
                            slope = Math.Clamp((level - last.level) / (volLog - last.volLog), 0.5, 3.0);
                        }
                        history[phoneme] = (volLog, level);
                        steps[i] = (target.Value - level) * strength / slope;
                    }
                    for (int i = 0; i < targets.Count; ++i) {
                        if (steps[i] == null) {
                            int before = Array.FindLastIndex(isHead, i, h => h);
                            int after = Array.FindIndex(isHead, i, h => h);
                            int from = before >= 0 ? before : after;
                            steps[i] = from >= 0 ? steps[from] : 0;
                        }
                    }

                    var updates = new List<(UPhoneme phoneme, float vol)>();
                    for (int i = 0; i < targets.Count; ++i) {
                        var phoneme = targets[i];
                        double volLog = VolLog(phoneme.GetExpression(project, track, UstxFormat.VOL).Item1) + steps[i]!.Value;
                        volLog = Math.Clamp(volLog, -settings.MaxCutDb / exponent, settings.MaxBoostDb / exponent);
                        double vol = 100 * Math.Pow(10, volLog / 20);
                        updates.Add((phoneme, (float)Math.Round(Math.Clamp(vol, 0, 200))));
                    }

                    await OnUiThread(() => {
                        foreach (var (phoneme, vol) in updates) {
                            docManager.ExecuteCmd(new SetPhonemeExpressionCommand(project, track, part, phoneme, UstxFormat.VOL, vol));
                        }
                    });
                }
            } finally {
                await OnUiThread(docManager.EndUndoGroup);
            }
        }

        static async Task<Dictionary<UPhoneme, Measurement>> MeasureRendered(UProject project, UTrack track,
                UVoicePart part, IRenderer renderer, List<UPhoneme> targets, int pass, int passes,
                Action<int, int> setProgress, CancellationToken cancellationToken) {
            var byTick = new Dictionary<(int, string), UPhoneme>();
            foreach (var phoneme in targets) {
                byTick[(part.position + phoneme.position, phoneme.phoneme)] = phoneme;
            }

            var phrases = RenderPhrase.FromPart(project, track, part)
                .Where(ph => ph.phones.Any(p => byTick.ContainsKey((ph.position + p.position, p.phoneme))))
                .ToList();
            var result = new Dictionary<UPhoneme, Measurement>();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            for (int k = 0; k < phrases.Count; ++k) {
                setProgress(pass * phrases.Count + k, passes * phrases.Count);
                if (cts.IsCancellationRequested) {
                    break;
                }
                var phrase = phrases[k];
                var rendered = await renderer.Render(phrase, new Progress(phrase.phones.Length), part.trackNo, cts);
                if (rendered?.samples == null || rendered.samples.Length == 0) {
                    continue;
                }
                double startMs = rendered.positionMs - rendered.leadingMs;
                var dynamics = DynamicsGain(phrase, rendered);

                for (int i = 0; i < phrase.phones.Length; ++i) {
                    var phone = phrase.phones[i];
                    if (!byTick.TryGetValue((phrase.position + phone.position, phone.phoneme), out var phoneme)) {
                        continue;
                    }
                    double fromMs = phone.positionMs + EdgeGuardMs;
                    double toMs = phone.endMs;
                    if (i + 1 < phrase.phones.Length) {
                        var next = phrase.phones[i + 1];
                        toMs = Math.Min(toMs, next.positionMs - next.preutterMs);
                    }
                    toMs -= EdgeGuardMs;
                    int from = (int)((fromMs - startMs) / 1000 * SampleRate);
                    int to = (int)((toMs - startMs) / 1000 * SampleRate);
                    result[phoneme] = LevelAnalyzer.Measure(rendered.samples, SampleRate, from, to, dynamics);
                }
            }
            setProgress((pass + 1) * phrases.Count, passes * phrases.Count);
            return result;
        }

        /// <summary>
        /// The DYN gain the renderer applied to each sample (same interpolation as
        /// Renderers.ApplyDynamics), so that it can be divided out of the measurement.
        /// </summary>
        static Func<int, float>? DynamicsGain(RenderPhrase phrase, RenderResult rendered) {
            const int interval = 5;
            var dynamics = phrase.dynamics;
            if (dynamics == null || dynamics.Length == 0) {
                return null;
            }
            var gain = new float[rendered.samples.Length];
            int startTick = phrase.position - phrase.leading;
            double startMs = rendered.positionMs - rendered.leadingMs;
            int startSample = 0;
            for (int i = 0; i < dynamics.Length; ++i) {
                int endTick = startTick + interval;
                double endMs = phrase.timeAxis.TickPosToMsPos(endTick);
                int endSample = Math.Min((int)((endMs - startMs) / 1000 * SampleRate), gain.Length);
                float a = dynamics[i];
                float b = i + 1 == dynamics.Length ? dynamics[i] : dynamics[i + 1];
                for (int j = startSample; j < endSample; ++j) {
                    gain[j] = a + (b - a) * (j - startSample) / (endSample - startSample);
                }
                startTick = endTick;
                startSample = Math.Max(startSample, endSample);
            }
            for (int j = startSample; j < gain.Length; ++j) {
                gain[j] = 1;
            }
            return j => gain[j];
        }

        static double VolLog(float vol) => 20 * Math.Log10(Math.Max(vol, 1f) / 100.0);

        static Task OnUiThread(Action action) {
            var post = DocManager.Inst.PostOnUIThread;
            if (post == null) {
                action();
                return Task.CompletedTask;
            }
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            post(() => {
                try {
                    action();
                    tcs.SetResult();
                } catch (Exception e) {
                    tcs.SetException(e);
                }
            });
            return tcs.Task;
        }
    }
}
