# PhonoBalance

English | [简体中文](README.zh-CN.md)

An OpenUtau batch-edit plugin that measures how loud each phoneme actually comes out of the renderer and sets a per-phoneme VOL, so that the phonemes of a concatenative (CV / CVVC / VCV) voicebank play at an even level.

## How it works

- The selected range is rendered with the track's own renderer (CLASSIC, WORLDLINE-R, etc.), and the voiced level of each phoneme is measured in the rendered audio. Level changes caused by pitch shifting, stretching, flags and the resampler itself are all taken into account.
- Renderers apply DYN to their output. It is divided out before measuring, so the DYN curve drawn while tuning does not affect the compensation.
- Each phoneme's VOL is adjusted toward the median level of the processed phonemes (or a fixed `targetDb`). By default this runs three render–measure–correct passes; from the second pass on, the relation between VOL and level is taken from what the previous pass actually measured.
- Phonemes with too little voiced audio of their own (VC transitions, endings such as `a R`, breaths) are not measured on their own. They take the adjustment of the phoneme before them, so endings are not boosted by themselves.
- NORM (the P flag) of the processed phonemes is set to 0 by default, so the resampler does not normalize each note again.

The DYN curve is never modified and stays available for tuning. All changes are applied as a single undoable step.

## Requirements

- OpenUtau **0.1.576 or later**. 0.1.565 / 0.1.567 do not load external batch-edit plugins.
- The plugin is compiled against a specific OpenUtau version. Rebuild it after upgrading OpenUtau.
- .NET 10 SDK (build only).

## Build and install (macOS)

By default the project references `/Applications/OpenUtau.app/Contents/MacOS/OpenUtau.Core.dll`.

```bash
cd ~/PhonoBalance
dotnet build -c Release
mkdir -p ~/Library/OpenUtau/Plugins/PhonoBalance
cp bin/Release/net10.0/PhonoBalance.dll bin/Release/net10.0/PhonoBalance.json ~/Library/OpenUtau/Plugins/PhonoBalance/
```

If OpenUtau is installed elsewhere:

```bash
dotnet build -c Release -p:OpenUtauDir="/path/to/folder/containing/OpenUtau.Core.dll"
```

On Windows, the plugin folder is `Plugins` next to the OpenUtau executable.

## Usage

1. Select the notes to process in the piano roll (nothing selected processes the whole part).
2. Run **PhonoBalance: Balance phoneme volume** from the batch-edit menu. It renders several passes and shows progress.
3. Undo if the result is not what you want.

Run it again after changing lyrics, pitch, voicebank or oto. Shape dynamics with DYN afterwards; editing VOL by hand overwrites the compensation.

## Settings

`PhonoBalance.json` in the plugin folder:

| Key | Default | Description |
|---|---|---|
| `strength` | `1.0` | Amount of correction, 0–1 |
| `targetDb` | `null` | Target level in dBFS. `null` uses the median of the processed phonemes |
| `maxBoostDb` | `12.0` | Maximum boost |
| `maxCutDb` | `12.0` | Maximum cut |
| `minVoicedMs` | `60` | Phonemes with less voiced audio than this take the adjustment of the previous phoneme |
| `volumeExponent` | `null` | VOL exponent for the first pass. `null` picks by renderer: 2 for CLASSIC, 1 otherwise. Later passes use the measured value |
| `passes` | `3` | Number of render–measure–correct passes, 1–4 |
| `setNormZero` | `true` | Set NORM to 0 on processed phonemes |
| `tailAliasPatterns` | see file | Aliases (regular expressions) that always take the previous phoneme's adjustment |

In the CLASSIC renderer, VOL is passed to the resampler as its volume and also applied by the wavtool as the envelope height, so the effective gain is about (VOL/100)². The WORLDLINE-R renderers apply it once. If the exponent is off, the following passes correct it from the measurements.

## Limitations

- VOL ranges from 0 to 200, which limits the boost per phoneme. For large differences, lower `targetDb` and raise the track volume instead.
- Compensation is one value per phoneme. Use DYN for level changes within a phoneme.
- Every pass re-renders the changed phonemes, which takes longer with slow resamplers.

## License

[MIT](LICENSE)
