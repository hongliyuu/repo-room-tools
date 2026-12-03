# RoomTools

RoomTools 是 R.E.P.O. 的房主工具与房间管理模组。它在游戏内提供 UI Toolkit 面板，用于房间设置、玩家管理、对局操作、物品与载具工具、共享升级和界面增强。

- 游戏基准：R.E.P.O. v0.5.4
- 加载器：BepInEx 5
- 目标框架：`.NET Standard 2.1`
- 面板快捷键：`Insert`

## 功能概览

| 一级菜单 | 主要功能 |
| --- | --- |
| 房间 | 房间概况、房主/区服、人数上限、中途加入、存档保护 |
| 玩家 | 在线名单、身份与模组标记、治疗/复活、传送、踢出、封禁、管理员 |
| 关卡与商店 | 换图、重开、跳关、回大厅、撤离点、商店库存与抽奖规则 |
| 怪物 | 场上怪物、击杀、冻结、保护、生成怪物、刷怪倍率 |
| 物品 | 场景物品、生成装备与贵重物、保护与珠子、电量与充电站 |
| 载具 | 场上载具、生成载具、载具设置、购物车缩放 |
| 装扮 | 第三人称、灵魂出窍 |
| 透视与扫描 | 常显/扫描标签、颜色、距离与附加信息 |
| 共享升级 | 团队共享、等级上限、临时调整 |
| 背起队友 | CarryFriend 配置入口与背负快捷键说明 |
| 设置 | 主题、语言、界面大小、快捷键、麦克风音乐、操作日志 |

更完整的页面归属和验收说明见 [功能清单](docs/FEATURES.md) 与 [功能与界面设计](docs/DESIGN.md)。

## 权限模型

- 房主和单机拥有完整权限。
- 安装 RoomTools 的管理员可以通过房主代理执行玩家、场景、怪物、生成、房间、对局、升级和封禁操作。
- 管理员不能操作房主，不能授予/撤销管理员，不能删除、读取或重开房主存档。
- 原版客户端可以加入房间并使用基础功能；依赖 RoomTools 客户端的同步、管理员请求和部分房间功能需要双方安装。

## 环境要求

- R.E.P.O. 游戏本体
- BepInEx 5（当前开发基线为 `5.4.23.5`）
- .NET SDK（用于构建）
- 可选：CarryFriend `zichen.carryfriend`，用于“背起队友”页面

## 构建

在仓库根目录执行：

```powershell
dotnet build -c Release
```

产物：

```text
bin\Release\RoomTools.dll
bin\Release\RoomTools.pdb
```

首次构建前，在仓库根目录创建 `RoomTools.local.props`，填写本机游戏和 BepInEx 路径：

```xml
<Project>
  <PropertyGroup>
    <GameDir>C:/SteamLibrary/steamapps/common/REPO</GameDir>
    <BepInExCoreDir>C:/Gale/profiles/RoomTools Test/BepInEx/core</BepInExCoreDir>
  </PropertyGroup>
</Project>
```

`RoomTools.local.props` 已被 Git 忽略，不应提交。

## 安装与部署

正常安装：

```text
<Gale profile>\BepInEx\plugins\RoomTools\RoomTools.dll
```

使用 ScriptEngine 热重载时，把 `RoomTools.dll` 和 `RoomTools.pdb` 放到：

```text
<Gale profile>\BepInEx\scripts\
```

同一个配置只能从 `plugins` 或 `scripts` 其中一个位置加载，不能同时放两份。

## 配置

配置保存在：

```text
<Gale profile>\BepInEx\config\hongliyuu.roomtools.cfg
```

界面语言、主题、界面大小、快捷键、功能开关和房间默认设置均可在游戏内修改并持久化。房主共享配置会同步给安装 RoomTools 的客人。

## 使用

1. 进入游戏并加载存档或房间。
2. 按 `Insert` 打开 RoomTools。
3. 左侧选择功能，右侧页签切换子页面。
4. 窗口可拖动，右下角可调整大小。
5. `Esc` 可取消快捷键录入；关闭面板不会退出游戏。

## 兼容性说明

- CarryFriend 为软依赖；未安装时“背起队友”页会显示安装提示，其他功能不受影响。
- 房间规则以房主为准；客人只能查看共享设置。
- 管理员请求需要房主在线并安装 RoomTools。
- 纯原版客户端无法接收 RoomTools 专属的界面同步、部分房间状态和管理员请求。

## 项目结构

```text
src/
  Plugin/        BepInEx 入口、运行时接线、补丁生命周期
  Features/      按功能组织的页面、设置、操作和专用补丁
  Game/          跨功能共用的游戏接入与联机状态
  UI/            UI Toolkit 窗口、控件、主题和菜单接线
  Localization/  语言登记、界面文案和游戏对象词表
assets/          随 DLL 嵌入的菜单图标及来源许可
docs/            功能、设计、技术和优化文档
```

## 已知限制

- 房主交接后，新房主在当前关卡内通常无法重建中途加入所需的场景缓存，需要等下一关恢复。
- 临时升级只保存在当前房主内存中，换关、重开或房主交接后清空。
- 管理员授权、管理员名单和存档管理保留为房主专属。
- 部分功能仍需双机或原版客机实测，具体待办见 [功能清单](docs/FEATURES.md)。

## 相关文档

- [功能清单](docs/FEATURES.md)
- [功能与界面设计](docs/DESIGN.md)
- [技术选型](docs/TECHNICAL.md)
- [优化清单](docs/OPTIMIZATION.md)
