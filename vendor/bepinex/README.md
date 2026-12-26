# 内置 BepInEx

发行包内置的 BepInEx 6 运行时元数据与预置配置。归档本身不入库，构建时由 `build/build.ps1` 按 `manifest.json` 下载、校验 SHA256 后使用。

- BepInEx：6.0.0-be.697（提交 `53625800b86f6c68751445248260edf0b27a71c2`）
- 来源：BepInEx 官方 bleeding-edge 构建（`builds.bepinex.dev`），二进制未改动
- 元数据：`manifest.json`（版本、下载 URL、归档名、SHA256、预置配置路径）
- 缓存：`downloads/`（已在 `.gitignore` 中忽略，构建时自动创建）
- 预置配置：`6.0.0-be.697/BepInEx.cfg`。在默认配置基础上只把 `[Logging.Console] Enabled` 设为 `false`，其余保持默认。
- 归档内容：`winhttp.dll`、`doorstop_config.ini`、`.doorstop_version`、`dotnet/`、`BepInEx/core/` 等官方发行内容
- 不包含：`BepInEx/interop/`（首次启动时生成）和其他插件

构建脚本优先使用 `vendor/bepinex/downloads/` 中的缓存；缺失时下载。离线环境可以用 `-BepInExZip <路径>` 指定本地归档，归档仍会按 `manifest.json` 的 SHA256 校验。

许可声明与许可全文见仓库根部的 [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md) 和 `vendor/bepinex/licenses/`。

升级 BepInEx 时，更新 `manifest.json` 的版本、提交、URL、归档名和 SHA256，放入新的预置 `BepInEx.cfg`，再同步更新本说明、`THIRD-PARTY-NOTICES.md` 与 `docs/development.md` 中的版本引用。
