# RoomTools

R.E.P.O. 房主工具与房间管理模组。按 `Insert` 打开面板。  
Host tools and room management for R.E.P.O. Press `Insert` to open.

**QQ 游戏交流群 235823110** · QQ community for game discussion and mod feedback.

## 中文

### 功能

- **房间**：查看房主、区服、人数和加入状态；管理常用房间设置、中途加入和存档保护。
- **玩家**：在线名单、治疗/复活、传送、踢出、封禁、管理员和房主转让。
- **关卡与商店**：换图、重开、跳关、返回大厅、撤离点、商店库存与抽奖。
- **物品与载具**：查找和传送场上物品、充电、恢复价值；生成装备、贵重物、怪物和载具。
- **怪物**：击杀、冻结、保护和生成。
- **升级**：共享升级、等级上限和临时调整。
- **辅助**：第三人称、灵魂出窍、透视与扫描。
- **模组管理**：查看已加载模组、编辑可读配置，并浏览 CarryFriend、ShrinkCart 等推荐模组。
- **管理员**：安装 RoomTools 的管理员可请求房主执行大部分房间操作，但不能操作房主、授予管理员或管理存档。

### 依赖与推荐模组

- **BepInEx 5**

CarryFriend 和 ShrinkCart 是可选推荐模组。RoomTools 只提供统一的模组管理入口和安装建议，不实现这些模组的运行逻辑。

### 安装

在模组管理器中搜索 `RoomTools` 并安装。CarryFriend、ShrinkCart 等推荐模组按需单独安装。手动安装步骤如下。

1. 安装 BepInEx 5。
2. 将 `RoomTools.dll` 放入 `BepInEx/plugins/`。
3. 启动游戏，按 `Insert` 打开面板。

房主安装后即可使用房间工具。客人安装后可查看同步状态、使用本机功能，并响应管理员操作。

### 配置

配置保存在：

```text
BepInEx/config/hongliyuu.roomtools.cfg
```

语言、主题、界面大小、快捷键和功能开关都可以在游戏内修改。

---

## English

### Features

- **Room**: View host, region, player count and join status; manage room settings, late joining and save protection.
- **Players**: Online roster, heal/revive, teleport, kick, ban, administrators and host transfer.
- **Levels & Shop**: Change map, restart, skip, return to lobby, extraction points, shop stock and draws.
- **Items & Vehicles**: Find and teleport scene items, recharge, restore value; spawn equipment, valuables, enemies and vehicles.
- **Enemies**: Kill, freeze, protect and spawn.
- **Upgrades**: Shared upgrades, level limits and temporary adjustments.
- **Extras**: Third-person camera, out-of-body camera and ESP/scan labels.
- **Mod manager**: View loaded mods, edit supported configuration values and browse recommended mods such as CarryFriend and ShrinkCart.
- **Admins**: Admins with RoomTools can request most room actions from the host, but cannot target the host, grant admins or manage saves.

### Dependencies and Recommended Mods

- **BepInEx 5**

CarryFriend and ShrinkCart are optional recommended mods. RoomTools only provides a unified mod management page and installation suggestions; those mods own their runtime behavior.

### Installation

Search for `RoomTools` in your mod manager. Install CarryFriend and ShrinkCart separately when needed. For manual installation, follow the steps below.

1. Install BepInEx 5.
2. Place `RoomTools.dll` in `BepInEx/plugins/`.
3. Launch the game and press `Insert`.

The host needs RoomTools for room tools. Clients with RoomTools can view synced state, use local features and respond to admin actions.

### Configuration

```text
BepInEx/config/hongliyuu.roomtools.cfg
```

Language, theme, UI scale, shortcuts and feature toggles can be changed in game.
