# NatsunoAto 简体中文汉化

《ナツノアト》ver1.0.13 的简体中文运行时汉化。

## 适配版本

| 项 | 版本 | 说明 |
|---|---|---|
| 游戏 | ver1.0.13 | - |
| BepInEx | 6.0.0-be.697 | 发行包已内置，无需另装 |

## 安装

把发行压缩包解压到游戏根目录（与 `NatsunoAto.exe` 同级）即可，包内已包含 BepInEx 运行时。详细步骤与卸载方式见包内 `INSTALL.txt`。

## 目录

| 路径 | 内容 |
|---|---|
| `src/NatsunoAtoZh/` | BepInEx 6 插件源码 |
| `translations/zh-CN/` | 已确认的译文 JSONL |
| `translations/kana_allowlist.txt` | 允许保留假名的专有名词译法 |
| `tools/` | 提取编排、切批、配对、校验、dump 导入、版本差分与字体检查 |
| `tests/` | Python 工具链单测 |
| `sources/v1.0.13/` | 已确认的源文本索引快照 |
| `build/` | 构建脚本与安装说明 |
| `vendor/bepinex/` | BepInEx 元数据、预置配置与许可证（归档不纳入仓库） |
| `vendor/fonts/` | 内建 Noto Sans SC 中文字体与 OFL 许可 |
| `docs/` | 架构、提取、翻译、开发指南与术语表 |
| `dist/` | 本地构建输出（发行包由 Releases 分发，不入库） |

## 构建

需要 Windows、.NET SDK（可编译 net6.0）、Python 3.10+（已安装 `tools/requirements.txt`）和本地 `game/`（含 BepInEx 6 IL2CPP 与生成的 interop 程序集）。BepInEx 归档由构建脚本按 `vendor/bepinex/manifest.json` 下载并校验 SHA256。

```powershell
pwsh build/build.ps1          # 编译并暂存
pwsh build/build.ps1 -Pack    # 另生成发行 zip
```

完整环境准备、调试与发布流程见 [docs/development.md](docs/development.md)。

## 文档

[架构](docs/architecture.md) · [源文本提取](docs/extraction.md) · [翻译流程](docs/translation.md) · [术语表](docs/glossary.md) · [贡献指南](CONTRIBUTING.md) · [更新日志](CHANGELOG.md)

## 说明

非官方汉化项目，与原作者及发行方无关。游戏文本与素材的权利归原作者所有；译文数据包含运行时匹配所需的原文与中文译文。自有代码与文档以 MIT 许可发布，内置 BepInEx 的许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
