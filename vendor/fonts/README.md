# 内置中文字体

发行包内置的中文字体，供运行时仅用于译文（中文）文本的字形渲染。

- 字体：Noto Sans SC Regular（TrueType）
- 文件：`NotoSansSC-Regular.ttf`
- 字形：从 Noto Sans SC 可变字体（`NotoSansSC-VF.ttf`，版本 2.04，`wght` 100–900）生成 `wght=400` 的静态实例，完整保留字库（约 30,890 个码位）
- 许可：SIL Open Font License 1.1，全文见同目录 `OFL.txt`；版权声明保留在字体 name 表中
- SHA256：见同目录 `SHA256.txt`；构建时校验
- 覆盖：`python tools/fonts.py check` 校验字体覆盖全部译文用字和当前源文本；当前语料无缺字

构建时把字体复制到 `BepInEx/plugins/NatsunoAtoZh/fonts/`，把 `OFL.txt` 复制到安装包根目录的 `LICENSES/NotoSansSC-OFL.txt`。

若需替换字体，把新的 TTF/OTF/TTC 放到插件 `fonts/` 并命名为 `NotoSansSC-Regular.ttf`，同步更新本目录文件、`SHA256.txt` 和 `THIRD-PARTY-NOTICES.md`。
