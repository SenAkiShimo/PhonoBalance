# PhonoBalance

OpenUtau 批量编辑插件：按原音实际响度，为每个音素写入补偿用的 VOL，使拼接声库中不同原音之间的音量保持一致。

An OpenUtau batch-edit plugin that balances per-phoneme volume for concatenative (CV / CVVC / VCV) voicebanks.

## 原理

- 用当前音轨自己的渲染器（CLASSIC、WORLDLINE-R 等）渲染所选范围，测量每个音素在**渲染结果**中的有声响度。移调、拉伸、flag、重采样器本身带来的响度变化都会被计入。
- 渲染器会把 DYN 乘进结果，测量时将其除去，因此调音用的 DYN 不影响补偿。
- 以所处理音素响度的中位数（或指定的 `targetDb`）为目标，调整每个音素的 VOL。默认进行 3 轮"渲染—测量—修正"，第二轮起根据上一轮的实测变化量修正 VOL 与响度的换算关系。
- 有声部分过短的音素（VC 过渡、`a R` 之类的结尾、呼吸）不单独计算，沿用前一个音素的调整量，避免尾音被单独放大。
- 默认将处理过的音素的 NORM（P flag）设为 0，避免重采样器再次逐音归一化。

不修改 DYN 曲线，DYN 仍留给调音使用。全部修改合并为一次操作，可撤销。

## 环境要求

- OpenUtau **0.1.576 及以上**。0.1.565 / 0.1.567 不支持外部批量编辑插件。
- 插件按 OpenUtau 版本编译，升级 OpenUtau 后需要重新编译。
- .NET 10 SDK（仅编译时需要）。

## 编译与安装（macOS）

默认从 `/Applications/OpenUtau.app/Contents/MacOS/OpenUtau.Core.dll` 引用 OpenUtau。

```bash
cd ~/PhonoBalance
dotnet build -c Release
mkdir -p ~/Library/OpenUtau/Plugins/PhonoBalance
cp bin/Release/net10.0/PhonoBalance.dll bin/Release/net10.0/PhonoBalance.json ~/Library/OpenUtau/Plugins/PhonoBalance/
```

OpenUtau 不在默认位置时：

```bash
dotnet build -c Release -p:OpenUtauDir="/path/to/folder/containing/OpenUtau.Core.dll"
```

Windows 下插件目录为 OpenUtau 所在目录下的 `Plugins` 文件夹。

## 使用

1. 在钢琴窗中选中要处理的音符（不选则处理整个分段）。
2. 打开批量编辑菜单，执行 **PhonoBalance: Balance phoneme volume**。执行期间会渲染数轮，显示进度。
3. 不满意可直接撤销。

修改歌词、音高、换声库或调整 oto 后，需要重新执行一次。之后的音量表现请用 DYN 调整，不要再手动改 VOL，否则会覆盖补偿值。

## 设置

插件目录下的 `PhonoBalance.json`：

| 键 | 默认 | 说明 |
|---|---|---|
| `strength` | `1.0` | 补偿强度，0–1 |
| `targetDb` | `null` | 目标电平（dBFS）。`null` 为所处理音素的中位数 |
| `maxBoostDb` | `12.0` | 最大提升量 |
| `maxCutDb` | `12.0` | 最大衰减量 |
| `minVoicedMs` | `60` | 音素自身区间内有声部分短于此值时，沿用前一音素的调整量 |
| `volumeExponent` | `null` | 第一轮使用的 VOL 换算指数。`null` 时按渲染器自动选择：CLASSIC 为 2，其他为 1。之后各轮改用实测值 |
| `passes` | `3` | 渲染—测量—修正的轮数，1–4 |
| `setNormZero` | `true` | 是否将处理过的音素的 NORM 设为 0 |
| `tailAliasPatterns` | 见文件 | 始终沿用前一音素增益的 alias（正则表达式） |

在 CLASSIC 渲染器中，VOL 既作为音量参数传给重采样器，又作为包络高度由 wavtool 应用，实际增益约为 (VOL/100)²；WORLDLINE-R 系列只应用一次。指数设错时，后续轮次会按实测结果自动纠正。

## 已知限制

- VOL 范围为 0–200，单个音素的提升量有上限。差距较大时可降低 `targetDb`，再用音轨音量整体拉回。
- 补偿以音素为单位，音素内部为恒定值；音素内部的起伏请用 DYN 处理。
- 每轮都需要重新渲染被修改的音素，使用较慢的重采样器时耗时较长。

## License

TBD
