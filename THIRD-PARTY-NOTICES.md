# 第三方组件与许可

本仓库自有的代码与文档以 MIT 许可发布，见 [LICENSE](LICENSE)。以下第三方组件不适用该许可，遵循各自的许可条款。

发行包内置 BepInEx 6.0.0-be.697 的 Unity IL2CPP（win-x64）运行环境，由 BepInEx、UnityDoorstop、.NET 运行时以及 BepInEx 自带的若干库组成。这些文件来自 BepInEx 官方 bleeding-edge 构建（`builds.bepinex.dev`），二进制未做修改；唯一的改动是预置的 `BepInEx.cfg` 关闭了控制台。归档不纳入仓库，构建时按 `vendor/bepinex/manifest.json` 下载并校验 SHA256。发行包同时内置一份 Noto Sans SC 中文字体及其 OFL 许可证。

包内不包含游戏本体、游戏资源文件、游戏字体或原图。仓库与发行包中的译文数据（`translations/zh-CN/*.jsonl`）和源文本索引（`sources/v*/records.jsonl.gz`）包含运行时匹配所需的日文原文与中文译文；游戏原文及相关素材的权利归原作者及发行方所有。

## 随包分发的组件

| 组件 | 版本 | 包内文件 | 许可 | 来源 |
|---|---|---|---|---|
| BepInEx | 6.0.0-be.697（`5362580`） | `BepInEx/core/*` | LGPL-2.1 | <https://github.com/BepInEx/BepInEx> |
| UnityDoorstop | 4.5.0 | `winhttp.dll`、`doorstop_config.ini`、`.doorstop_version` | LGPL-2.1 | <https://github.com/NeighTools/UnityDoorstop> |
| .NET 运行时 | 6.0.7 | `dotnet/*` | MIT | <https://github.com/dotnet/runtime> |
| Il2CppInterop | 1.4.6-ci.426 | `Il2CppInterop.*.dll` | LGPL-3.0 | <https://github.com/BepInEx/Il2CppInterop> |
| HarmonyX | 2.10.2 | `0Harmony.dll` | MIT | <https://github.com/BepInEx/HarmonyX> |
| MonoMod | 随 BepInEx 6 分发 | `MonoMod.RuntimeDetour.dll`、`MonoMod.Utils.dll` | MIT | <https://github.com/MonoMod/MonoMod> |
| Mono.Cecil | 随 BepInEx 6 分发 | `Mono.Cecil*.dll` | MIT | <https://github.com/jbevain/cecil> |
| Cpp2IL / LibCpp2IL / Disarm / WasmDisassembler / StableNameDotNet | 随 BepInEx 6 分发 | 对应 DLL | MIT | <https://github.com/SamboyCoding/Cpp2IL>、<https://github.com/BepInEx> |
| AsmResolver | 随 BepInEx 6 分发 | `AsmResolver*.dll` | MIT | <https://github.com/Washi1337/AsmResolver> |
| AssetRipper.CIL / AssetRipper.Primitives | 随 BepInEx 6 分发 | 对应 DLL | MIT 及其他上游许可 | <https://github.com/AssetRipper/AssetRipper> |
| Iced | 随 BepInEx 6 分发 | `Iced.dll` | MIT | <https://github.com/icedland/iced> |
| Dobby | 随 BepInEx 6 分发 | `dobby.dll` | Apache-2.0 | <https://github.com/jmpews/Dobby> |
| Gee.External.Capstone、SemanticVersioning 等 | 随 BepInEx 6 分发 | 对应 DLL | 各上游许可 | 见各组件上游仓库 |
| Noto Sans SC | Regular（静态实例，源自 2.04 可变字体的 `wght=400`） | `BepInEx/plugins/NatsunoAtoZh/fonts/NotoSansSC-Regular.ttf` | SIL OFL-1.1 | <https://fonts.google.com/noto/specimen/Noto+Sans+SC> |

许可全文放在 `vendor/bepinex/licenses/` 和 `vendor/fonts/OFL.txt`，构建时随包复制到 `LICENSES/`（字体许可为 `LICENSES/NotoSansSC-OFL.txt`）。未能直接取得全文的组件按其上游仓库的许可分发；各二进制文件保持原样。

## 游戏内容

游戏文本、角色、图像、音频及其他游戏素材的权利归原作者及发行方所有。本项目只分发翻译相关文本、自有代码和上述第三方运行时。
