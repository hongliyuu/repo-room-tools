# 雷霆上传清单

每次发布新版本时按这份清单走，顺序不要调换：先定版本号和文档，再打包校验，最后提交、打 tag、上传。

## 1. 定版本号

四处必须一致，漏一处包页就会显示旧版本：

- `thunderstore/manifest.json` 的 `version_number`
- `src/Plugin/RoomToolsPlugin.cs` 的 `PluginVersion`
- `assets/changelog.json` 第一条的 `version`
- `README.md` 第一段正文里的「当前版本 `x.y.z`」与 `currently \`x.y.z\``

## 2. 更新文档与更新日志

- `assets/changelog.json` 补本版条目：`version`、`date`、`sections`（`kind` 取 `added` / `changed` / `fixed`），中英文都要写。游戏内更新日志页签读的就是这个文件。
- `README.md` 按本版实际功能改，删掉已移除功能的描述，新增功能要写进去。
- README 里引用的图片必须是公网直链，包内文件在包页上不会当图片显示。

## 3. 构建并打包

构建 Release，包内只放这四个文件，且都在 zip 根目录：

```text
manifest.json
icon.png
README.md
BepInEx/plugins/RoomTools.dll
```

产物放在 `bin/hongliyuu-RoomTools-<版本>.zip`。不要把这个清单和其他文档打进包，雷霆只读根目录的 `manifest.json`、`icon.png`、`README.md`（可选 `CHANGELOG.md`）。

## 4. 校验包

- `unzip -l` 确认是四个文件、无多余目录层级；套了一层文件夹会直接被拒（Missing required files）。
- `md5sum` 核对包内 `BepInEx/plugins/RoomTools.dll` 与 `bin/Release/RoomTools.dll` 一致，防止打进旧 DLL。
- `icon.png` 必须正好 256×256 PNG，`README.md` 存 UTF-8 无 BOM。
- `manifest.json` 丢进 https://thunderstore.io/tools/manifest-v1-validator/ 校验。
- 用模组管理器的「导入本地模组」装这个 zip，在**干净配置**里启动一次：能加载、能按 `Insert` 打开、日志无 RoomTools 相关报错。

## 5. 提交并打 tag

```bash
git add thunderstore/manifest.json README.md assets/changelog.json src/Plugin/RoomToolsPlugin.cs
git commit -m "chore: 发布 <版本>"
git tag v<版本>
```

tag 打在含版本号改动的这个提交上，格式跟已有 `v0.1.0`、`v0.0.1` 一致。推送按自己的节奏来，不在这一步默认执行。

## 6. 上传

https://thunderstore.io/package/create/ 上传 `bin/hongliyuu-RoomTools-<版本>.zip`，填下表。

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
- 分类以 R.E.P.O. 社区上传页实际列出的为准，名字对不上就按页面上最接近的选。
- NSFW 标记上传后不能改，且不跨版本继承，每版都要重设。

## 7. 上传后

- 同一版本号不能重复上传，改内容必须再抬版本；同名包再传即新版本。
- 进审核队列，通过后包页显示新版本号。
- 打开包页核对：图标、README 渲染、简介、分类、NSFW 标记、依赖列表。
- README 与 CHANGELOG 上传后还能直接编辑，不用重发版本；模组文件不能改。
