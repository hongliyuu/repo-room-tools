# RoomTools

R.E.P.O. 房主工具与房间管理模组。按 `Insert` 打开面板。  
Host tools and room management for R.E.P.O. Press `Insert` to open the panel.

项目地址 / Source: https://github.com/hongliyuu/repo-room-tools

## 中文

### 功能

- **房间**：查看房主、区服、人数和加入状态；管理人数上限、中途加入与存档保护。
- **玩家**：在线名单、治疗与复活、传送、踢出、封禁、管理员，以及玩家能力开关。
- **对局**：换图、重开、跳关、返回大厅、撤离点、商店库存与抽奖。
- **怪物**：击杀、冻结、保护、刷怪倍率、珠子规则与生成怪物。
- **物品**：查找和传送场上物品、充电、恢复价值；生成装备与贵重物，场上列表按装备与贵重物分页。
- **载具**：载具规则、货舱与电池；场上列表和透视标签显示车上存放的金额。
- **个人**：第三人称、灵魂出窍、透视与扫描、小地图，以及左下角对局状态面板（玩家名单、血量、距本机距离）。
- **模组管理**：查看已加载模组、编辑可读配置、恢复默认。
- **设置**：语言、主题、界面大小、快捷键、诊断日志开关，以及更新日志页签。
- **管理员**：安装 RoomTools 的管理员可请求房主执行大部分房间操作，但不能操作房主、授予管理员或管理存档。

### 依赖

- **BepInEx 5**

### 安装

在模组管理器中搜索 `RoomTools` 并安装。手动安装步骤如下。

1. 安装 BepInEx 5。
2. 将 `RoomTools.dll` 放入 `BepInEx/plugins/`。
3. 启动游戏，按 `Insert` 打开面板。

房主安装后即可使用房间工具。客人安装后可查看同步状态、使用本机功能，并响应管理员操作。

### 配置

配置保存在：

```text
BepInEx/config/hongliyuu.roomtools.cfg
```

语言、主题、界面大小、快捷键和功能开关都可以在游戏内修改。更新日志的已读版本记在同一文件里。

诊断日志默认关闭。在「设置 → 日志」中打开后，加载性能、加载面板、中途加入与装备链路的记录会写入 BepInEx 本地日志，便于排查问题。

### 问题反馈

遇到问题或有建议，请到 [GitHub Issues](https://github.com/hongliyuu/repo-room-tools/issues) 提交。附上 RoomTools 版本、BepInEx 版本、复现步骤和相关日志；日志可在「设置 → 日志」开启诊断日志后获取。

---

## English

### Features

- **Room**: View host, region, player count and join status; manage capacity, late joining and save protection.
- **Players**: Online roster, heal and revive, teleport, kick, ban, administrators, plus ability switches.
- **Match**: Change map, restart, skip, return to lobby, extraction points, shop stock and draws.
- **Enemies**: Kill, freeze, protect, spawn multiplier, orb rules and spawning.
- **Items**: Find and teleport scene items, recharge, restore value; spawn equipment and valuables, with the on-field list split into Equipment and Valuables tabs.
- **Vehicles**: Vehicle rules, cargo and batteries; on-field lists and labels show the value stored in each vehicle.
- **Personal**: Third-person camera, out-of-body camera, ESP and scan, minimap, and the lower-left match status panel (roster, health, distance).
- **Mod manager**: View loaded mods, edit supported configuration values and restore defaults.
- **Settings**: Language, theme, UI scale, shortcuts, diagnostic log toggles and the changelog tab.
- **Admins**: Admins with RoomTools can request most room actions from the host, but cannot target the host, grant admins or manage saves.

### Dependencies

- **BepInEx 5**

### Installation

Search for `RoomTools` in your mod manager. For manual installation, follow the steps below.

1. Install BepInEx 5.
2. Place `RoomTools.dll` in `BepInEx/plugins/`.
3. Launch the game and press `Insert`.

The host needs RoomTools for room tools. Clients with RoomTools can view synced state, use local features and respond to admin actions.

### Configuration

```text
BepInEx/config/hongliyuu.roomtools.cfg
```

Language, theme, UI scale, shortcuts and feature toggles can be changed in game. The last version whose changelog you opened is stored in the same file.

Diagnostic logging is off by default. Enable it under Settings → Logs to write loading, panel, late-join and equipment records to the local BepInEx log.

### Report an issue

Report bugs and suggestions on [GitHub Issues](https://github.com/hongliyuu/repo-room-tools/issues). Include the RoomTools version, BepInEx version, steps to reproduce and relevant logs; enable diagnostic logging under Settings → Logs to collect them.

---

## 许可 / License

本项目代码采用 [MIT 许可证](LICENSE)；菜单图标来自上游 MIT 图标集，许可见 [`assets/menu-icons/LICENSE`](assets/menu-icons/LICENSE)。  
Code is licensed under [MIT](LICENSE); menu icons are from an upstream MIT icon set, see [`assets/menu-icons/LICENSE`](assets/menu-icons/LICENSE).
