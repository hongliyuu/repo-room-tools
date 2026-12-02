# RoomTools 技术选型

## 项目结构

`RoomTools.csproj` 位于仓库根目录，是 Visual Studio 的入口。项目采用单个 C# 插件，以功能为主组织源码。

BepInEx 入口和插件运行代码放在 `Plugin`。菜单归 `UI`，玩家操作和存档检查点归各自功能目录。场上物品等仍在整理的模块按优化清单推进。 [项目优化清单](OPTIMIZATION.md)

```text
repo-room-tools/
├── RoomTools.csproj
├── assets/                 内嵌到 DLL 的界面资源与来源许可
├── src/
│   ├── Plugin/             BepInEx 入口、功能接线和补丁装卸
│   ├── Features/           房间、玩家、物品、载具等功能模块
│   ├── Game/               跨功能共用的游戏接入
│   ├── UI/
│   │   ├── Menu/           主窗口、菜单接线、窗口输入诊断和组件预览页
│   │   ├── Controls/       侧栏、按钮、页签、列表和确认
│   │   │   └── Fields/     文本、下拉、滑条、开关、改键和调色板
│   │   └── Styling/        主题色系、字号和基础布局样式
│   └── Localization/       语言登记、界面文案和游戏对象词表
└── docs/                   功能说明、技术约定和优化清单
```

### 模块职责和依赖

| 位置 | 负责什么 |
| --- | --- |
| `Features/<功能>/` | 同一功能的页面、设置、操作和专用补丁放在一起。比如物品列表、分类筛选和物品操作归物品模块。目录内按类的职责命名，文件多到影响查找时再分子目录。 |
| `Game/` | 多个功能共用的游戏接入，例如原版菜单输入和 Photon 房间上下文。业务补丁归属对应功能模块，共用接入代码可供各模块调用。 |
| `UI/Controls/` | 放跨页复用的侧栏、页签、按钮、列表和搜索筛选等控件。`SearchFilters.cs` 组合文本框与分类下拉框。 |
| `UI/Controls/Fields/` | 放带编辑交互的控件。文本框、下拉框和整数滑条分别归 `TextFields.cs`、`DropdownFields.cs` 和 `SliderFields.cs`。 |
| `UI/Styling/` | `UiTheme.cs` 定义色系，`UiStyle.cs` 统一颜色、字号、基础行布局和边框。 |
| `UI/Menu/ComponentPreviewPage.cs` | 用样例数据组装公共控件，供游戏内评审。 |
| `Localization/` | 按语言解析界面文案，维护物品等游戏对象的本地化词表。 |
| `Plugin/RoomToolsPlugin.cs` | BepInEx 发现的插件类型，向运行模块转发 Unity 生命周期事件。 |
| `Plugin/RoomToolsRuntime.cs` | 按功能组装模块、注册菜单，并调度房间刷新、对局输入和场景重置。 |
| `Plugin/PluginLifetime.cs` | 按功能管理 Harmony 补丁和释放操作，处理装载失败与卸载。 |
| `UI/Menu/RoomToolsMenu.cs` | 接收各功能的页面注册，组装导航和页签，处理窗口开关、切换语言或色系后的重建和刷新。 |

- 页面依赖对应功能和公共控件。菜单组装代码认识具体页面。窗口和导航容器接收页面实例，功能规则、专用补丁和同步代码依赖业务状态与游戏接口。
- 操作入口负责权限、场景和目标验证。页面读取可用状态，玩家点击后由入口按当前状态再次校验。
- 物品和载具各自拥有分类、字段和专用操作。两者共用的列表样式归 `UI`，共用的传送与落点检查可沿用现有操作入口。等调用方和边界明确后，再确定共享实现的目录归属。
- 新增代码优先放在职责对应的目录。修改已有功能时，可以连同涉及的文件按此结构整理，跨模块迁移按 [项目优化清单](OPTIMIZATION.md) 处理。

### 新版 UI 的落点

- 页面和功能交互放在对应的 `Features` 模块。搜索框、分类下拉、按钮状态、行高和窄窗规则等需要跨页一致的部分，由 `UI` 提供。物品、载具和怪物页面各自负责列表字段和操作。
- 通过 C# 实现共用的按钮、页签和胶囊开关样式。在「设置 → 界面」的主题色系下拉框中切换浅蓝、青绿和雾紫，默认浅蓝。色系使用同一套控件尺寸与布局，样式随 `RoomTools.dll` 一起编译。
- `PageTabs` 管理子页装卸，与生成页的类别切换、组件预览共用 `TabStrip`。`ToggleFields` 提供开、关及同步未知三种胶囊外观。应用按钮、写入配置和权限判断由功能页和业务入口负责。
- 样式参考工作区的 `D:\WorkSpace\repo\unity-ui-toolkit-design-system-main`。从 `Assets/DesignSystem/Resources/UI/Styles/DesignSystem/` 查看配色、尺寸及交互状态。 [上游设计系统](https://github.com/sinanata/unity-ui-toolkit-design-system)
- `Controls/SidebarNavigation.cs` 管理左侧导航的选中态和紧凑模式。导航图标取自上游 MIT 图标集，转换为 PNG 后与许可证一起放在本仓库的 `assets/menu-icons/`，编译时嵌入 `RoomTools.dll`。
- 菜单按功能登记页面和刷新操作。列表在对应页面显示时更新。房间同步、自动复活和存档检查点各自按照游戏条件运行。样板前先验证菜单的打开、切页、切语言和热重载。
- 新版主面板和公共控件验证通过后，用「场上物品」样板检查实际业务交互，同时调整物品模块的职责。后续按功能把页面改版和结构调整一起推进。 [实施顺序](OPTIMIZATION.md#实施顺序)

## 插件与游戏接口

- 用 C# 编写一个 `RoomTools.csproj`，目标框架为 `netstandard2.1`。使用本机 .NET SDK 构建，由 BepInEx 5 Mono 加载。开发基线为本机的 Unity `6000.3.28f1` 和 R.E.P.O. 社区包所用的 BepInEx `5.4.23.5`。上游另有 `5.4.23.6` 稳定版，主要改进 macOS 兼容性。BepInEx 6 的 `pre.2` 发布说明仍建议 Unity Mono 模组使用 5。 [R.E.P.O. 社区开发指南](https://repomods.com/harmonyx.html) · [R.E.P.O. BepInExPack](https://thunderstore.io/c/repo/p/BepInEx/BepInExPack/) · [5.4.23.6 发布说明](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) · [6.0.0-pre.2 发布说明](https://github.com/BepInEx/BepInEx/releases/tag/v6.0.0-pre.2)
- 编译时通过本机路径引用游戏程序集和 BepInEx，路径通过 MSBuild 属性指定，项目仓库只保存自己的源码、资源和文档。
- 优先调用游戏已有的房间、玩家、关卡和存档操作。需要观察或扩展行为时用 HarmonyX。Steam 房间、Photon 会话和游戏内部调用集中在游戏适配代码里。复活、生成原版对象和切换场景都可以参考已有模组的实现。 [DarkSpider AdminMenu](https://thunderstore.io/c/repo/p/DarkSpider/AdminMenu/)

## 游戏内界面

- 游戏内界面使用 Unity UI Toolkit。当前由 C# 构建界面元素，共用窗口、样式和控件。窗口宽度变化时页面重新排版。 [UI Toolkit 运行时](https://docs.unity.com/en-us/engine/6000.3/manual/uitoolkits/uielements/uie-support-for-runtime-ui)
- 在「场上物品」样板中验证原版菜单的输入焦点、中文输入、窗口拖动和调整大小。切关、关闭面板和热重载后核对输入是否正确恢复。 [Unity 运行时输入](https://docs.unity.com/en-us/engine/6000.3/manual/uitoolkits/uielements/uie-support-for-runtime-ui/uie-render-runtime-ui/uie-runtime-event-system)
- 标题栏移动窗口，角落调整宽高，切页保留位置与尺寸。一级菜单在左侧，子标签在右侧顶部。玩家名单独立滚动，操作区在宽窗位于右侧，在窄窗移至上方。 [界面评审稿](DESIGN.md)
- 存档使用 Unity `ListView` 提供固定行高、滚动和行复用。表格按存档、关卡、保存日期和备份数量分列。 [Carbon 数据表](https://www.carbondesignsystem.com/building-blocks/core/components/data-table/guidelines)
- 界面读取当前状态并提交操作。当前提供简中和英文，支持跟随游戏语言。物品页改版后，集中管理语言选项、词表和字体回退，并在物品页验证长文本布局。日志保存事件与参数，打开时按当前语言显示。 [多语言扩展计划](OPTIMIZATION.md#多语言扩展)

## 功能组织与数据

- 同一个项目内按功能模块组织。页面调用对应入口，由游戏适配核对目标和当前阶段。每个功能在实施与联机验证时确认房主、管理员和普通玩家的操作权限及客户端要求，按实际支持开放入口。
- 沿用游戏的联机流程。共享升级由房主维护当前团队值，购买、手动修改、晚加入和重进沿用同一套规则。按目标值补齐，重试时同一操作只生效一次。
- 用 BepInEx 保存界面偏好。目标设计中，大厅封禁跟随当前房间会话，永久封禁和持久授权保存在本地。存档沿用原版格式，区分团灭触发的自动删档与房主在存档页确认的手动删除。 [功能与界面评审稿](DESIGN.md)
- 参考模组按功能逐项研究。复用代码时记录来源、提交和许可证。现有布局和扩展范围见功能清单。 [FEATURES.md](FEATURES.md)

## 初期开发记录

1. 建一个可编译、可由 BepInEx 加载的插件。在独立 Gale 测试配置中接入一页 UI Toolkit 玩家列表，按界面验收项确定正式前端。
2. 接真实房间信息和玩家名单，验证玩家进入和退出后的刷新。用手动复活验证菜单操作能到达游戏逻辑，并核对原版客机看到的结果。
3. 验证进行中的关卡允许原版客机加入。对照加入阶段、团队升级上调与下调、物品栏、金钱和撤离点状态，再跑一次掉线重进。

## 本地构建

用 Visual Studio 的「文件 → 打开 → 项目/解决方案」打开 `RoomTools.csproj`，然后选择「生成解决方案」。命令行也可以在仓库根目录执行 `dotnet build -c Release`。Release 产物直接输出到 `bin/Release/`。

换电脑或移动游戏时，在项目同目录创建或修改 `RoomTools.local.props`，填入本机的两个引用路径。这个文件由 Git 忽略。

```xml
<Project>
  <PropertyGroup>
    <GameDir>C:/SteamLibrary/steamapps/common/REPO</GameDir>
    <BepInExCoreDir>C:/Gale/profiles/RoomTools Test/BepInEx/core</BepInExCoreDir>
  </PropertyGroup>
</Project>
```

游戏内验证使用独立 Gale 测试配置。通过 ScriptEngine 热重载时，将 Release 生成的 `RoomTools.dll` 和 `RoomTools.pdb` 放到 `BepInEx/scripts`，在游戏内按 `F6`。常规 BepInEx 加载使用 `BepInEx/plugins`。同一配置只从一个目录加载 RoomTools。

在游戏主菜单、联机大厅、暂停菜单或对局中按 `Insert` 开关 RoomTools。「设置 → 面板快捷键」可改绑，按 `Esc` 取消录入。「界面大小」通过下拉框选 70%、80%、90%、100%、110%、120% 或 125%，其他配置值按默认的 100% 处理。偏好保存在 Gale 配置下的 `BepInEx/config/hongliyuu.roomtools.cfg`。

鼠标在窗口内时，点击和滚轮由 RoomTools 处理。可直接点击窗口外的原版菜单。在窗口内按下鼠标后，即使拖出窗口，松手也由 RoomTools 处理。验证时将窗口拖到原版按钮上，分别点击窗口内外，并拖动右下角到窗口外再松手。

## 当前联机功能

- 「玩家 → 救援」的设置保存在本机。房主读取死亡头部的原版发现状态，并按所选条件发起一次复活。团灭时含倒计时的模式可暂缓失败切关。手动和自动共用原版复活与治疗接口，选定其他位置时在原版复活后同步位置。
- 防自动删档拦截原版 `DataDirector.SaveDeleteCheck`。原版写档允许自建公开房，首关就绪后给缺档的当前场次创建首份存档。无人复活时读取关数匹配的存档，通过原版场景切换重载当前地图，重开期间保护已有档位。
- 「房间」显示在线房间的人数、阶段和加入状态。左下角状态读取房间同步的公开房名称。「关卡与商店 → 关卡」使用原版 `ChangeLevel` 处理场景切换。「关卡与商店 → 撤离点」沿用游戏的点位状态机。
- 关卡加载超过 3 秒时，房主可看到已确认生成的人数与仍在等待的玩家。提示依据游戏收到的阶段确认，超时原因未知时明确显示未知。

联机时核对房间设置、指定地图和撤离点的原版客机表现。用测试档确认删除后档位移出列表，并分别验收单人和联机读档。功能进度与后续核对点见 [FEATURES.md](FEATURES.md)。
