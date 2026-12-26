# 源文本提取

## 输入与依赖

| 输入 | 位置 | 说明 |
|---|---|---|
| 游戏资源 | `game/NatsunoAto_Data/` | 原版 ver1.0.13，含 `*.assets`、`level0`…`level5`、`StreamingAssets/readme.txt` |
| IL2CPP 元数据 | `game/NatsunoAto_Data/il2cpp_data/Metadata/global-metadata.dat` | 自研读取器直接解析字符串字面量表 |
| 现有译文 | `translations/zh-CN/u*.jsonl` | 用于确认哪些字符串字面量已进入语料（见下文） |
| Python 依赖 | `tools/requirements.txt` | `UnityPy==1.25.4` |

安装依赖并检查环境：

```powershell
python -m pip install -r tools/requirements.txt
python tools/l10n.py doctor
```

字符串字面量直接读取游戏目录内的 `global-metadata.dat`。读取器当前只支持 Unity 2022.3 使用的 metadata version 29；如果游戏升级到其他 Unity 版本，会明确报不支持的版本号，需要按新布局扩展 `tools/extract_sources.py` 中的读取器。

## 提取范围

`tools/extract_sources.py` 读取 `NatsunoAto_Data` 顶层所有 `*.assets` 和 `level*`，并做以下处理：

| 来源 | 处理方式 |
|---|---|
| MonoBehaviour 通用字符串 | 扫描序列化对象里的长度前缀 UTF-8 字符串，只保留含日文/日文标点的字符串（允许全角空格和零宽字符）；按 MonoScript 解析类名，按类名分到 `ui_system` / `ui_data` / `ui_misc` |
| LoadingTipsData.tips | 仍在通用字符串扫描范围内（`ui_data`）；运行时由 `LoadingScreenTipsDisplay` 拼成 `TIPS: ` + 正文，插件负责拆前缀后按正文查译文；`extract-stats.json` 记录 `tips_objects` / `tips_strings` |
| PixelCrushers DialogueDatabase | 按类型解析：角色 `Name`（`names`）、条目的 `Dialogue Text` / `Menu Text`（`dialogue`）、`Sequence` 中的 `ShowUnlockNotice` 通知文本（`dialogue`），以及变量 `Initial Value`（`ui_system`）；不提取 `Description`、`VoiceDirection`、`VoiceText`、`Title`、`Sequence` 中的代码 |
| QuestData | 只提取 `displayName`、`unlockHint`（`ui_data`）；`description` 属于开发说明，不提取 |
| ContactModeDefinition | 只提取 `idleGuideMessage`、`actionGuideMessage`（`ui_data`）；`startBarkVoiceLabel` 是语音标签，不提取 |
| TextAsset | 逐行提取含日文的行；跳过 `enemy list`、`LineBreaking*`、`*-template` 等生成数据 |
| StreamingAssets/readme.txt | 逐行提取含日文的行（`readme`） |
| IL2CPP 字符串字面量 | 从 `global-metadata.dat` 的字符串字面量表取含日文的唯一字符串；**只有已经在译文中的字符串才进入语料**（`literals`），其余写入候选清单 |

开发者专用类（`DialogueSystemTrigger`、`MainGameSceneController`、`CharacterPosController`、`ProgressBasedObjectController`、`BakeryLightmapManager`、`MMF_Player`、`ColliderGizmoDrawer`）的字符串不会进入语料；`TMP_FontAsset` 自带的全字符表字符串同样排除。类名列表和类别表都集中在 `tools/extract_sources.py` 顶部，游戏更新后按需调整。

DialogueDatabase 的解析器会校验是否刚好读完序列化数据；长度不符时该对象会报 warning 并回退到通用字符串扫描，避免在字段布局变化时静默产生错误记录。

### 字面量的确认规则

IL2CPP 字符串字面量里有大量日志、异常、开发注释（v1.0.13 共 3,521 条含日文字面量）。项目采用“译文即确认”的规则：

- 已经存在于 `translations/zh-CN/u*.jsonl` 的字面量进入源语料，避免依赖人工维护的确认表；
- 其余字面量全部输出到 `build/gen/literal-candidates.tsv`（带粗分类提示，如 `log-prefix`、`multiline`、`code`、`debug`、`candidate`），供更新时人工浏览；
- 候选清单第二列是 metadata 字面量表索引，仅作来源定位，不是运行时地址；
- 新版本中尚未出现的显示字面量，主要靠插件运行时的 `dump/untranslated.tsv` 发现；实机显示并翻译后，下次提取会自动把它纳入字面量语料。

真正的显示范围以运行时为准：静态提取负责提前覆盖，dump 循环负责补漏。

## 输出

运行 `python tools/l10n.py extract` 会生成（`build/` 不入库）：

| 文件 | 内容 |
|---|---|
| `build/gen/extracted.jsonl` | 去重后的唯一源文本记录 |
| `build/gen/extract-stats.json` | 扫描统计、分类计数、与现有译文的覆盖对照 |
| `build/gen/literal-candidates.tsv` | 未确认的字面量候选（`hint`、`location`、`source` 三列） |
| `build/gen/records.jsonl` | 排序后的源索引 |
| `build/gen/batches/*.tsv` | 翻译批次（`id`、`category`、`context`、`source`） |
| `build/gen/manifest.json` | 批次数、字节数、分类统计 |

记录格式与插件无关：

```json
{"key":"u<sha1(原文)[:12]>","original":"…","category":"dialogue","contexts":["DialogueDatabase/4/… | speaker=アキ"],"ids":["db/conv4/entry…/dialogue"]}
```

`key` 由原文哈希得到，译文文件按原文索引；即使提取器版本变化，原文不变的条目会继续复用现有译文。版本确认后，把源索引快照保存到仓库：

```powershell
python tools/l10n.py snapshot --version 1.0.13
```

生成 `sources/v1.0.13/records.jsonl.gz` 和 `manifest.json`。`verify` 和 `prepare` 在没有 `build/gen/` 时自动回退到最新的 `sources/` 快照，因此全新检出也能校验覆盖率、重新切批。

## 常用命令

```powershell
python tools/l10n.py extract              # 扫描游戏 + 字面量，写 extracted 并重新切批
python tools/l10n.py prepare              # 只重新切批：extracted.jsonl 或最新快照
python tools/l10n.py verify               # 格式校验 + 覆盖率校验
python tools/l10n.py diff --against sources/v1.0.13/records.jsonl.gz
python tools/l10n.py diff --against sources/v1.0.13/records.jsonl.gz --write-batches
python tools/l10n.py snapshot --version 1.0.14
python tools/l10n.py dump <untranslated.tsv>   # 运行时未命中文本 -> dNNN 批次
python tools/l10n.py pair <batch-id>           # 纯文本译文 -> 记录键分片 JSONL（校验后）
python tools/l10n.py doctor
```

也可以脱离 `l10n.py` 单独提取：

```powershell
python tools/extract_sources.py --game-root game `
  --translations translations/zh-CN --out build/gen
```

## 注意事项

- `literal-candidates.tsv` 中的大多数条目不是玩家可见文本，不要整表翻译；优先处理 `candidate`，其余通过运行时 dump 或截图确认。
- 范围规则和类别表在 `tools/extract_sources.py` 顶部。新增了开发者专用类或新的数据类时，更新对应列表。
- `UnityPy` 版本固定在 `tools/requirements.txt`；升级后先用当前版本跑 `extract`，确认 `unique_sources` 和分类计数没有意外变化。
- IL2CPP 字面量读取当前只支持 metadata version 29；游戏换 Unity 版本后先扩展读取器，不要用 `--no-literals` 生成快照。
