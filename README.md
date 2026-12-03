# RoomTools

R.E.P.O. 房主工具与房间管理模组。按 `Insert` 打开面板。

## 中文

### 功能

- **房间**：查看房主、区服、人数和加入状态；管理常用房间设置、中途加入和存档保护。
- **玩家**：在线名单、治疗/复活、传送、踢出、封禁、管理员和房主转让。
- **关卡与商店**：换图、重开、跳关、返回大厅、撤离点、商店库存与抽奖。
- **物品与载具**：查找和传送场上物品、充电、恢复价值；生成装备、贵重物、怪物和载具。
- **怪物**：击杀、冻结、保护和生成。
- **升级**：共享升级、等级上限和临时调整。
- **辅助**：第三人称、灵魂出窍、透视与扫描、背起队友。
- **管理员**：安装 RoomTools 的管理员可请求房主执行大部分房间操作，但不能操作房主、授予管理员或管理存档。

### 安装

1. 安装 BepInEx 5。
2. 将 `RoomTools.dll` 放入 `BepInEx/plugins/`。
3. 启动游戏，按 `Insert` 打开面板。

必需依赖：

- **BepInEx 5**
- **ScalerCore 1.1.1 或更高**
- **CarryFriend 1.0.5**

请先安装以上依赖。ScalerCore 用于购物车货物缩小和队友缩放，CarryFriend 用于背起队友。

房主安装即可使用房间工具。客人安装后可以查看同步状态、使用本机功能并接收管理员操作。

### 配置

配置保存在：

```text
BepInEx/config/hongliyuu.roomtools.cfg
```

语言、主题、界面大小、快捷键和功能开关都可以在游戏内修改。

### 兼容性

- 基础房间功能支持原版客户端加入。
- 管理员请求、部分同步和界面功能需要双方安装 RoomTools。
- 购物车缩小需要 ScalerCore 1.1.1 或更高；“背起队友”需要 CarryFriend 1.0.5。两者均为必需依赖。

### 已知问题

- 房主交接后，新房主在当前关卡内可能无法恢复中途加入，需要等下一关。
- 临时升级只在当前房主内存中保留，换关或房主交接后清空。
- 管理员不能操作房主，也不能授予/撤销管理员或管理存档。

---

## English

### Features

- **Room**: View host, region, player count and join status; manage room settings, late joining and save protection.
- **Players**: Online roster, heal/revive, teleport, kick, ban, administrators and host transfer.
- **Level & Shop**: Change map, restart, skip, return to lobby, extraction points, shop stock and draws.
- **Items & Vehicles**: Find and teleport scene items, recharge, restore value; spawn equipment, valuables, enemies and vehicles.
- **Enemies**: Kill, freeze, protect and spawn.
- **Upgrades**: Shared upgrades, level limits and temporary adjustments.
- **Extras**: Third-person camera, out-of-body camera, ESP/scan labels and carrying teammates.
- **Admins**: Admins with RoomTools can request most room actions from the host, but cannot target the host, grant admins or manage saves.

### Installation

1. Install BepInEx 5.
2. Place `RoomTools.dll` in `BepInEx/plugins/`.
3. Launch the game and press `Insert`.

Required dependencies:

- **BepInEx 5**
- **ScalerCore 1.1.1 or newer**
- **CarryFriend 1.0.5**

Install these dependencies first. ScalerCore provides cart cargo shrinking and teammate scaling. CarryFriend provides teammate carrying.

The host needs RoomTools for room tools. Clients with RoomTools can view synced state, use local features and receive admin actions.

### Configuration

```text
BepInEx/config/hongliyuu.roomtools.cfg
```

Language, theme, UI scale, shortcuts and feature toggles can be changed in game.

### Compatibility

- Vanilla clients can join and use basic room features.
- Admin requests, some synchronization and UI features require RoomTools on both sides.
- Cart shrinking requires ScalerCore 1.1.1 or newer. Carrying teammates requires CarryFriend 1.0.5. Both are required dependencies.

### Known Issues

- After a host transfer, the new host may be unable to restore late joining in the current level until the next level.
- Temporary upgrades are kept in host memory only and clear on level change or host transfer.
- Admins cannot target the host, grant/revoke admins or manage saves.
