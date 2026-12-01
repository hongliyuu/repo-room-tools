# RoomTools 技术选型

## 项目结构

`RoomTools.csproj` 位于仓库根目录，是 Visual Studio 的项目入口。代码集中在 `src/`，技术方案和功能清单放在 `docs/`。

- `src/RoomToolsPlugin.cs` 负责插件启动、关闭和界面刷新。
- `src/Game/` 放原版菜单接入、Harmony 补丁和玩家数据读取。
- `src/UI/` 放共用窗口、拖动、调整尺寸和基础样式。
- `src/Features/` 按玩家、房间、对局、存档和设置组织，各模块共用同一套窗口。
- `src/Localization/` 放界面文案和语言选择逻辑。

## 插件与游戏接口

- 用 C# 编写一个 `RoomTools.csproj`，目标框架为 `netstandard2.1`。使用本机 .NET SDK 构建，由 BepInEx 5 Mono 加载。开发基线为本机的 Unity `6000.3.28f1` 和 R.E.P.O. 社区包所用的 BepInEx `5.4.23.5`。上游另有 `5.4.23.6` 稳定版，主要改进 macOS 兼容性。BepInEx 6 的 `pre.2` 发布说明仍建议 Unity Mono 模组使用 5。 [R.E.P.O. 社区开发指南](https://repomods.com/harmonyx.html) · [R.E.P.O. BepInExPack](https://thunderstore.io/c/repo/p/BepInEx/BepInExPack/) · [5.4.23.6 发布说明](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) · [6.0.0-pre.2 发布说明](https://github.com/BepInEx/BepInEx/releases/tag/v6.0.0-pre.2)
- 编译时通过本机路径引用游戏程序集和 BepInEx，路径通过 MSBuild 属性指定，项目仓库只保存自己的源码、资源和文档。
- 优先调用游戏已有的房间、玩家、关卡和存档操作。需要观察或扩展行为时用 HarmonyX。Steam 房间、Photon 会话和游戏内部调用集中在游戏适配代码里。复活、生成原版对象和切换场景都可以参考已有模组的实现。 [DarkSpider AdminMenu](https://thunderstore.io/c/repo/p/DarkSpider/AdminMenu/)

## 游戏内界面

- 游戏内界面使用 Unity UI Toolkit。当前由 C# 构建界面元素，共用窗口、样式和控件。窗口宽度变化时页面重新排版。 [UI Toolkit 运行时](https://docs.unity.com/en-us/engine/6000.3/manual/uitoolkits/uielements/uie-support-for-runtime-ui)
- 先在游戏里验证一页玩家列表，覆盖 UI 资源加载、原版暂停菜单的输入焦点、中文输入、窗口移动与调整大小、切场景重开和关闭后恢复输入。若资源或输入接入无法稳定工作，采用已有 R.E.P.O. 模组先例的 **uGUI + TextMeshPro**。 [Unity 运行时输入](https://docs.unity.com/en-us/engine/6000.3/manual/uitoolkits/uielements/uie-support-for-runtime-ui/uie-render-runtime-ui/uie-runtime-event-system) · [Imperium Repo 发布包分析](https://old.thunderstore.io/c/repo/p/giosuel/Imperium_Repo/source/)
- 标题栏移动窗口，角落调整宽高，切页保留位置与尺寸。一级菜单在左侧，子标签在右侧顶部。玩家名单独立滚动，操作区在宽窗位于右侧，在窄窗移至上方。 [界面评审稿](DESIGN.md)
- 存档使用 Unity `ListView` 提供固定行高、滚动和行复用。表格按存档、关卡、保存日期和备份数量分列。 [Carbon 数据表](https://www.carbondesignsystem.com/building-blocks/core/components/data-table/guidelines)
- 界面读取当前状态并提交操作。简中和英文用文本键与资源表，支持跟随游戏语言。日志保存事件与参数，打开时按当前语言显示。

## 功能组织与数据

- 同一个项目内按功能模块组织。页面调用对应入口，由游戏适配核对目标和当前阶段。每个功能在实施与联机验证时确认房主、管理员和普通玩家的操作权限及客户端要求，按实际支持开放入口。
- 沿用游戏的联机流程。共享升级由房主维护当前团队值，购买、手动修改、晚加入和重进沿用同一套规则。按目标值补齐，重试时同一操作只生效一次。
- 用 BepInEx 保存界面偏好。目标设计中，大厅封禁跟随当前房间会话，永久封禁和持久授权保存在本地。存档沿用原版格式，区分团灭触发的自动删档与房主在存档页确认的手动删除。 [功能与界面评审稿](DESIGN.md)
- 参考模组按功能逐项研究。复用代码时记录来源、提交和许可证。现有布局和扩展范围见功能清单。 [FEATURES.md](FEATURES.md)

## 开工顺序

1. 建一个可编译、可由 BepInEx 加载的插件。在独立 Gale 测试配置中接入一页 UI Toolkit 玩家列表，按界面验收项确定正式前端。
2. 接真实房间信息和玩家名单，验证玩家进入和退出后的刷新。用手动复活验证菜单操作能到达游戏逻辑，并核对原版客机看到的结果。
3. 验证进行中的关卡允许原版客机加入。对照加入阶段、团队升级上调与下调、物品栏、金钱和撤离点状态，再跑一次掉线重进。

## 本地构建

用 Visual Studio 的「文件 → 打开 → 项目/解决方案」打开 `RoomTools.csproj`，然后选择「生成解决方案」。命令行也可以在仓库根目录执行 `dotnet build -c Release`。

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

在游戏主菜单、联机大厅、暂停菜单或对局中按 `Insert` 开关 RoomTools。「设置 → 面板快捷键」可改绑，按 `Esc` 取消录入。「界面大小」支持 70%–125% 实时缩放，新版默认的 100% 对应原版 RoomTools 的 90% 大小。偏好保存在 Gale 配置下的 `BepInEx/config/hongliyuu.roomtools.cfg`。

鼠标在窗口内时，点击和滚轮由 RoomTools 处理。可直接点击窗口外的原版菜单。在窗口内按下鼠标后，即使拖出窗口，松手也由 RoomTools 处理。验证时将窗口拖到原版按钮上，分别点击窗口内外，并拖动右下角到窗口外再松手。

## 当前联机功能

- 「玩家 → 救援」的设置保存在本机。房主读取死亡头部的原版发现状态，并按所选条件发起一次复活。团灭时含倒计时的模式可暂缓失败切关。手动和自动共用原版复活与治疗接口，选定其他位置时在原版复活后同步位置。
- 防自动删档拦截原版 `DataDirector.SaveDeleteCheck`。原版写档允许自建公开房，首关就绪后给缺档的当前场次创建首份存档。无人复活时读取关数匹配的存档，通过原版场景切换重载当前地图，重开期间保护已有档位。
- 「房间」显示在线房间的人数、阶段和加入状态。左下角状态读取房间同步的公开房名称。「关卡与商店 → 关卡」使用原版 `ChangeLevel` 处理场景切换。「关卡与商店 → 撤离点」沿用游戏的点位状态机。
- 关卡加载超过 3 秒时，房主可看到已确认生成的人数与仍在等待的玩家。提示依据游戏收到的阶段确认，超时原因未知时明确显示未知。

联机时核对房间设置、指定地图和撤离点的原版客机表现。用测试档确认删除后档位移出列表，并分别验收单人和联机读档。功能进度与后续核对点见 [FEATURES.md](FEATURES.md)。
