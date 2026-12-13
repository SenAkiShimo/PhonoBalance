# PhonoBalance

OpenUtau 批量编辑插件：按原音实际响度，为每个音素写入补偿用的 VOL，使拼接声库中不同原音之间的音量保持一致。

An OpenUtau batch-edit plugin that balances per-phoneme volume for concatenative (CV / CVVC / VCV) voicebanks.

## 原理

- 对每个音素，读取 OpenUtau 最终解析到的 oto 条目（已包含前缀映射与后缀）。
- 在原音的稳定段（consonant 之后到 cutoff）中，取有声帧 RMS 的中位数作为该原音的电平。
- 以所处理音素电平的中位数（或指定的 `targetDb`）为目标，计算每个音素的增益，换算为 VOL 写入。
- 稳定段有声部分过短的音素（VC 过渡、`a R` 之类的结尾、呼吸）不单独计算，沿用前一个音素的增益，避免尾音被单独放大。
- 默认同时将处理过的音素的 NORM（P flag）设为 0，避免重采样器再次逐音归一化。

不修改 DYN 曲线，DYN 仍留给调音使用。修改通过 OpenUtau 的编辑命令完成，可撤销。

## 环境要求

- OpenUtau **0.1.570 alpha 及以上**（外部批量编辑插件从该系列开始支持）。0.1.565 / 0.1.567 正式版不可用。
- 开发与测试基于 0.1.577.16-alpha。插件按 OpenUtau 版本编译，升级 OpenUtau 后建议重新编译。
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
2. 打开批量编辑菜单，执行 **PhonoBalance: Balance phoneme volume**。
3. 重新渲染。不满意可直接撤销。

修改歌词、换声库或调整 oto 后，需要重新执行一次。之后的音量表现请用 DYN 调整，不要再手动改 VOL，否则会覆盖补偿值。

## 设置

插件目录下的 `PhonoBalance.json`：

| 键 | 默认 | 说明 |
|---|---|---|
| `strength` | `1.0` | 补偿强度，0–1 |
| `targetDb` | `null` | 目标电平（dBFS）。`null` 为所处理音素的中位数 |
| `maxBoostDb` | `6.0` | 最大提升量 |
| `maxCutDb` | `12.0` | 最大衰减量 |
| `minVoicedMs` | `60` | 稳定段有声部分短于此值时，沿用前一音素的增益 |
| `volumeExponent` | `null` | VOL 与增益的换算指数。`null` 时按渲染器自动选择：CLASSIC 为 2，其他为 1 |
| `setNormZero` | `true` | 是否将处理过的音素的 NORM 设为 0 |
| `tailAliasPatterns` | 见文件 | 始终沿用前一音素增益的 alias（正则表达式） |

关于 `volumeExponent`：在 CLASSIC 渲染器中，VOL 既作为音量参数传给重采样器，又作为包络的高度由 wavtool 应用，实际增益约为 (VOL/100)²；WORLDLINE-R 系列只应用一次。若实际听感与预期不符，可手动指定。

## 已知限制

- VOL 范围为 0–200，单个音素的提升量有上限。差距较大时可降低 `targetDb`，再用音轨音量整体拉回。
- 补偿以音素为单位，音素内部为恒定值。
- 仅读取 WAV 格式的原音文件。

## License

TBD
