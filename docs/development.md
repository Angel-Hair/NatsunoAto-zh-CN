# 开发指南

面向修改插件、提取器或构建流程的贡献者。用户安装说明见 [README](../README.md)。

## 环境要求

| 依赖 | 要求 | 说明 |
|---|---|---|
| 操作系统 | Windows | 本地编译脚本使用 PowerShell；打包与检查脚本可跨平台运行 |
| .NET SDK | 能编译 `net6.0` 目标；核心逻辑测试目标 `net8.0` | 已用 SDK 9.0 验证；插件目标框架保持 `net6.0` 与游戏运行时一致 |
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
- 构建成功后会把 DLL 复制到 `dist/BepInEx/plugins/NatsunoAtoZh/NatsunoAtoZh.dll`，并生成 `build-info.json`（记录版本、源码哈希、DLL 哈希和 BepInEx 信息）。这两个文件需要提交到 Git，供公开 CI 校验和打包。
- 可选参数：`-GameDir <路径>` 指定游戏目录；`-BepInExZip <路径>` 使用本地归档；`-NoDownload` 禁止下载（缓存缺失时报错）；`-Pack` 调用 `build/package.py` 生成 `dist/NatsunoAtoZh-<版本>.zip` 和 `.sha256`。
- 打包逻辑统一在 `build/package.py`：读取上述入库 DLL，按 `vendor/bepinex/manifest.json` 下载并校验 BepInEx，在 `build/gen/package/` 暂存并生成 zip。`dist/*.zip`、`.sha256` 与暂存目录不提交到 Git，发行包通过 GitHub Releases 分发。
- 源码或 csproj 变化后需要重新运行 `pwsh build/build.ps1` 并提交更新后的 DLL 与 `build-info.json`；可用 `python build/package.py --verify-source` 在本地或 CI 校验一致。

## 校验与测试

```powershell
python tools/l10n.py verify
python tools/fonts.py check
python -m unittest discover -s tests -v
dotnet run --project tests/NatsunoAtoZh.Core.Tests/NatsunoAtoZh.Core.Tests.csproj -c Release
python build/package.py --verify-source
```

- `verify` 校验译文 JSONL、记录键分片、占位符、假名、换行和覆盖率。仓库内没有 `build/gen/` 时会自动回退到最新 `sources/` 快照。
- `fonts.py check` 校验内置字体覆盖全部译文用字和当前源索引用字。
- `tests/` 下的 Python 测试使用标准库 `unittest`；`tests/NatsunoAtoZh.Core.Tests/` 是纯逻辑回归项目，直接链接 `src/NatsunoAtoZh/Core/` 的源码，不依赖 Unity/BepInEx 或游戏文件，两者都可在公开 CI 上运行。
- 公开 CI（`.github/workflows/checks.yml`）执行以上检查；完整插件编译需要本地游戏生成的 interop 程序集，建议在发布前本地执行。
- 发布 GitHub Release 后，`.github/workflows/release.yml` 会校验并打包入库 DLL，再自动把 zip 与 `.sha256` 附加到该 Release；`workflow_dispatch` 可用于先验证打包流程。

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

## 发布前流程

1. 更新 `src/NatsunoAtoZh/Plugin.cs` 的 `PluginVersion`。
2. 在 [CHANGELOG.md](../CHANGELOG.md) 记录变更。
3. 运行校验与测试，再执行 `pwsh build/build.ps1` 更新入库 DLL 与 `build-info.json`。
4. 提交源码与 `dist/BepInEx/plugins/NatsunoAtoZh/` 下的产物，打 tag 并发布 Release；自动 Release 工作流会打包并附加 zip 与 `.sha256`。本地可用 `pwsh build/build.ps1 -Pack` 先验证打包。

> 不要上传游戏文件、interop 程序集、日志、dump 或 `dist/BepInEx/plugins/NatsunoAtoZh/` 之外的构建缓存。

## 版本与依赖维护

- **游戏更新**：按 [extraction.md](extraction.md) 重新提取，与旧 `sources/` 快照做 `diff`，只翻译新增文本；必要时更新 `tools/extract_sources.py` 中的类表和 metadata 版本。
- **BepInEx 升级**：更新 `vendor/bepinex/manifest.json`、对应版本的预置 `BepInEx.cfg`、本说明中的版本引用和 `THIRD-PARTY-NOTICES.md`，再跑完整构建与实机回归。
- **翻译补漏**：按 [translation.md](translation.md) 的 dump 循环处理。
