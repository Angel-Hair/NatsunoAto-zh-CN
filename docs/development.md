# 开发指南

面向修改插件、提取器或构建流程的贡献者。用户安装说明见 [README](../README.md)。

## 环境要求

| 依赖 | 要求 | 说明 |
|---|---|---|
| 操作系统 | Windows | 构建脚本使用 PowerShell 和 `Compress-Archive`；检查脚本可跨平台运行 |
| .NET SDK | 能编译 `net6.0` 目标 | 已用 SDK 7.0 / 9.0 验证；目标框架保持 `net6.0` 与游戏运行时一致 |
| Python | 3.10+ | 3.12 已验证；`tools/requirements.txt` 固定 UnityPy 与 fonttools 版本 |
| 游戏 | 原版 ver1.0.13 | 放在仓库的 `game/`（已在 `.gitignore` 中忽略） |
| BepInEx | 见 `vendor/bepinex/manifest.json` | 本地游戏目录需要先安装并启动一次，以生成 interop 程序集 |

## 首次准备

1. 把原版 ver1.0.13 游戏复制到仓库的 `game/` 目录（与 `NatsunoAto.exe` 同级）。
2. 下载 `vendor/bepinex/manifest.json` 中所列的 BepInEx 归档，解压到 `game/`；该归档不入库，构建脚本也会按 manifest 下载到 `vendor/bepinex/downloads/` 并校验 SHA256。
3. 启动一次游戏，让 BepInEx 生成 `game/BepInEx/interop/`。这些程序集由游戏本身生成，不随仓库分发，因此公开 CI 无法编译插件。
4. 安装 Python 依赖：

```powershell
python -m pip install -r tools/requirements.txt
python tools/l10n.py doctor
```

`doctor` 会检查游戏数据、BepInEx core、interop、IL2CPP metadata、译文目录、源索引、字体以及 Python 依赖。

## 构建

```powershell
pwsh build/build.ps1
pwsh build/build.ps1 -Pack
```

- 插件版本号只在 `src/NatsunoAtoZh/Plugin.cs` 的 `PluginVersion` 中维护；构建脚本读取它来命名暂存包和 zip。
- BepInEx 版本、下载地址、SHA256 和预置配置路径在 `vendor/bepinex/manifest.json` 中维护；归档缓存位于 `vendor/bepinex/downloads/`（忽略入库）。
- 构建前会校验字体 SHA256、运行 `python tools/fonts.py check`，并通过 `dotnet build` 编译插件。
- 可选参数：`-GameDir <路径>` 指定游戏目录；`-BepInExZip <路径>` 使用本地归档；`-NoDownload` 禁止下载（缓存缺失时报错）；`-Pack` 生成 `dist/NatsunoAtoZh-<版本>.zip`。
- 暂存目录为 `dist/NatsunoAtoZh/`，包含 BepInEx 运行时、预置 `BepInEx.cfg`、插件 DLL、字体、译文、安装说明与许可证。`dist/*.zip` 不提交到 Git，发行包通过 GitHub Releases 分发。

## 校验与测试

```powershell
python tools/l10n.py verify
python tools/fonts.py check
python -m unittest discover -s tests -v
```

- `verify` 校验译文 JSONL、记录键分片、占位符、假名、换行和覆盖率。仓库内没有 `build/gen/` 时会自动回退到最新 `sources/` 快照。
- `fonts.py check` 校验内置字体覆盖全部译文用字和当前源索引用字。
- `tests/` 是 Python 标准库 `unittest`，不需要游戏文件，可在公开 CI 上运行。
- 公开 CI（`.github/workflows/checks.yml`）只执行以上检查；完整插件编译需要本地游戏生成的 interop 程序集，建议在发布前本地执行。若需要自动构建，可配置带游戏的 Windows 自托管 Runner。

## 调试

运行时配置文件位于游戏目录的 `BepInEx/config/natsunoato.zh.cfg`，日志位于 `BepInEx/LogOutput.log`。插件目录为 `BepInEx/plugins/NatsunoAtoZh/`。

| 配置项 | 作用 |
|---|---|
| `General.Enabled` | 开关文本翻译 |
| `General.DumpUntranslated` | 将未命中显示文本写入 `dump/untranslated.tsv` |
| `General.SweepIntervalSeconds` | 定时扫描间隔，默认 2 秒 |
| `Font.Path` | 指定自定义 TTF/OTF/TTC；留空使用内置 Noto Sans SC |
| `Font.Debug` | 记录字体候选、字体切换和逐文本字形校验 |
| `Text.Debug` | 对每个组件与原文记录一次翻译来源（`parse`、`settext`、`onenable`、`sweep` 等） |

诊断文件：

- `dump/untranslated.tsv`：来源 + 原文（换行转义），交给 `python tools/l10n.py dump <文件>` 生成补译批次。
- `dump/tofu.tsv`：缺失字形码点、文本与组件路径。
- `BepInEx/LogOutput.log`：插件加载、字体创建、Hook 成败的第一手日志。

## 实机回归清单

每次改动运行时 Hook、匹配或字体逻辑后，至少检查：

- [ ] 启动到标题画面，无崩溃；日志中 Hook 与字体初始化成功。
- [ ] 标题、主菜单、设置、存档界面文本正常。
- [ ] 对话字幕、选项、说话人名翻译正确；打字机逐字显示时没有半句误翻。
- [ ] `TIPS:` 提示正文翻译且前缀保留。
- [ ] 料理结果、计数器、日期等运行时拼接文本翻译正确，不出现半中半日。
- [ ] 中文使用中文字体且无缺字；日文原文恢复游戏原字体。
- [ ] 旧版 UGUI `Text` 文本能翻译且文字不消失。
- [ ] 存档/读档、切换场景、退出重进后仍能翻译；未命中文本写入 dump。
- [ ] `Font.Debug` 下检查 `dump/tofu.tsv` 为空或确认缺字来源。

## 发布流程

1. 更新 `src/NatsunoAtoZh/Plugin.cs` 的 `PluginVersion`。
2. 在 [CHANGELOG.md](../CHANGELOG.md) 记录变更。
3. 运行校验与测试，再执行 `pwsh build/build.ps1 -Pack`。
4. 打 tag（`v<版本>`），在 GitHub 创建 Release，上传 `dist/NatsunoAtoZh-<版本>.zip` 并附 SHA256SUMS。
5. 不要上传游戏文件、interop 程序集、日志、dump 或源代码之外的构建缓存。

## 版本与依赖维护

- **游戏更新**：按 [extraction.md](extraction.md) 重新提取，与旧 `sources/` 快照做 `diff`，只翻译新增文本；必要时更新 `tools/extract_sources.py` 中的类表和 metadata 版本。
- **BepInEx 升级**：更新 `vendor/bepinex/manifest.json`、对应版本的预置 `BepInEx.cfg`、本说明中的版本引用和 `THIRD-PARTY-NOTICES.md`，再跑完整构建与实机回归。
- **翻译补漏**：按 [translation.md](translation.md) 的 dump 循环处理。
