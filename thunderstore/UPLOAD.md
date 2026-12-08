# 雷霆上传清单

每次发布新版本时按这份清单填写，避免漏项。

## 上传前

1. 三处版本号一致：
   - `thunderstore/manifest.json` 的 `version_number`
   - `src/Plugin/RoomToolsPlugin.cs` 的 `PluginVersion`
   - `assets/changelog.json` 第一条的 `version`
2. `assets/changelog.json` 已补上本版条目（`kind` 取 `added` / `changed` / `fixed`）。
3. `README.md` 已按本版实际功能更新。
4. 构建 Release 并打包，包内只放：

```text
manifest.json
icon.png
README.md
BepInEx/plugins/RoomTools.dll
```

产物放在 `bin/hongliyuu-RoomTools-<版本>.zip`。不要把这个清单和其他文档打进包，雷霆只读根目录的 `manifest.json`、`icon.png`、`README.md`（可选 `CHANGELOG.md`）。

## 填写项

| 字段 | 取值 |
| --- | --- |
| Upload file | `bin/hongliyuu-RoomTools-<版本>.zip` |
| Team | `hongliyuu` |
| Communities | `R.E.P.O.` |
| Categories | `Mods`、`Tools`、`Server-side`、`AI Generated` |
| Contains NSFW content | `No` |

- **Mods**：主分类。
- **Tools**：作为管理工具，与 Mods 同时选不冲突。
- **Server-side**：房间操作只在房主端生效。
- **AI Generated**：代码或资产含 AI 生成内容时必须标注；若某一版没有，提交前取消勾选。
- 若分类列表出现 **Client-side**，一并勾上：客机装了可看同步状态、用本机功能、响应管理员操作。

## 首次上传与后续更新

- 首次发布：顶部 `Upload` 或 https://thunderstore.io/upload/ ，新建包。
- 后续版本：同一个上传入口，传同名包会作为新版本追加。
- 同一版本号不能重复上传，改内容必须再抬版本。

上传后进审核队列，通过后包页显示新版本号。
