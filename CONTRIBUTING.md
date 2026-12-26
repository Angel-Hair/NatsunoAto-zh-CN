# 贡献指南

欢迎提交翻译补漏、插件修复和文档改进。开始前请先读 [README](README.md) 与 [开发指南](docs/development.md)。

## 不要提交的内容

- 游戏本体、资源文件、`BepInEx/interop/` 等从游戏生成的程序集。
- 发行 zip、BepInEx 归档、`dist/` 暂存目录。
- 日志、`dump/`、个人存档、截图中的游戏素材。
- 任何 token、用户名、本机绝对路径。

这些内容已在 `.gitignore` 中忽略；如果发现遗漏，请先修 `.gitignore` 再提交。

## 修改后检查

```powershell
python tools/l10n.py verify
python tools/fonts.py check
python -m unittest discover -s tests -v
```

涉及运行时（Hook、匹配、字体）的改动需要执行 [开发指南](docs/development.md) 中的实机回归清单，并在 PR 中写明确认过的项目。公开 CI 无法编译插件，因为它依赖本地游戏生成的 interop 程序集。

译文修改走 [翻译流程](docs/translation.md)：先在批次 TSV 上生成纯文本译文，用 `l10n.py pair` 校验后写入分片 JSONL，不要手工改分片行。

## 提交信息

沿用历史中的前缀风格：

- `feat:` 新功能
- `fix:` 修复
- `docs:` 文档
- `build:` 构建、依赖和打包
- `refactor:` 不改变行为的重构
- `test:` 测试
- `chore:` 杂项

一个 PR 尽量只解决一类问题；重构与行为变更分开提交，便于回归和回溯。

## 报告问题

请在 Issue 中提供：

- 游戏版本、插件版本、操作系统；
- 复现步骤、预期结果与实际结果；
- `BepInEx/LogOutput.log` 与相关 `dump/untranslated.tsv` 或 `dump/tofu.tsv`；
- 涉及翻译时给出原文、译文和出现位置的截图或界面路径。

不要附带上完整游戏文件或个人存档。

## 许可

提交的代码与文档按仓库的 MIT 许可发布。译文数据是对游戏文本的翻译成果，游戏原文权利归原权利人所有；提交译文即表示确认该部分用于本项目的翻译分发。
