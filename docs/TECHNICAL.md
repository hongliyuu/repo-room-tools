# RoomTools 技术选型

## 项目结构

`RoomTools.csproj` 位于仓库根目录，是 Visual Studio 的项目入口。代码集中在 `src/`，技术方案和功能清单放在 `docs/`。

- `src/RoomToolsPlugin.cs` 负责插件启动、关闭和界面刷新。
- `src/Game/` 放原版菜单接入、Harmony 补丁和玩家数据读取。
- `src/UI/` 放共用窗口、拖动、调整尺寸和基础样式。
- `src/Features/Players/` 放玩家页和它使用的数据。后续房间、升级和存档各用自己的功能目录，共用同一套窗口。
- `src/Localization/` 放界面文案和语言选择逻辑。

## 插件与游戏接口

- 用 C# 编写一个 `RoomTools.csproj`，目标框架为 `netstandard2.1`。使用本机 .NET SDK 构建，由 BepInEx 5 Mono 加载。开发基线为本机的 Unity `6000.3.28f1` 和 R.E.P.O. 社区包所用的 BepInEx `5.4.23.5`。上游另有 `5.4.23.6` 稳定版，主要改进 macOS 兼容性。BepInEx 6 的 `pre.2` 发布说明仍建议 Unity Mono 模组使用 5。 [R.E.P.O. 社区开发指南](https://repomods.com/harmonyx.html) · [R.E.P.O. BepInExPack](https://thunderstore.io/c/repo/p/BepInEx/BepInExPack/) · [5.4.23.6 发布说明](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) · [6.0.0-pre.2 发布说明](https://github.com/BepInEx/BepInEx/releases/tag/v6.0.0-pre.2)
- 编译时通过本机路径引用游戏程序集和 BepInEx，路径通过 MSBuild 属性指定，项目仓库只保存自己的源码、资源和文档。
- 优先调用游戏已有的房间、玩家、关卡和存档操作。需要观察或扩展行为时用 HarmonyX。Steam 房间、Photon 会话和游戏内部调用集中在游戏适配代码里。复活、生成原版对象和切换场景都可以参考已有模组的实现。 [DarkSpider AdminMenu](https://thunderstore.io/c/repo/p/DarkSpider/AdminMenu/)

## 游戏内界面

- **首选 Unity UI Toolkit，先过游戏内验证。** 用 UXML 编排界面、USS 统一样式、C# 连接状态和动作。列表复用 `ListView` 行模板。房间、玩家、升级和存档页共用样式与组件，窗口调整宽度时由布局规则重排。Unity 6.3 的玩家运行时支持这些能力，本机游戏程序集也包含 `UIDocument`、`PanelSettings` 和 `ListView` 公共类型。 [Unity 界面系统](https://docs.unity.com/en-us/engine/6000.3/manual/uitoolkits/ui-system-compare) · [UI Toolkit 运行时](https://docs.unity.com/en-us/engine/6000.3/manual/uitoolkits/uielements/uie-support-for-runtime-ui)
- 先在游戏里验证一页玩家列表，覆盖 UI 资源加载、原版暂停菜单的输入焦点、中文输入、窗口移动与调整大小、切场景重开和关闭后恢复输入。若资源或输入接入无法稳定工作，采用已有 R.E.P.O. 模组先例的 **uGUI + TextMeshPro**。 [Unity 运行时输入](https://docs.unity.com/en-us/engine/6000.3/manual/uitoolkits/uielements/uie-support-for-runtime-ui/uie-render-runtime-ui/uie-runtime-event-system) · [Imperium Repo 发布包分析](https://old.thunderstore.io/c/repo/p/giosuel/Imperium_Repo/source/)
- 统一窗口、列表、滑条和确认弹窗。标题栏移动窗口，角落调整宽高，切页保留位置与尺寸。宽窗口使用列表和详情两栏，缩窄时重排，正文单独滚动。低频细节在当前页展开。
- 界面读取当前状态并提交操作。简中和英文用文本键与资源表，支持跟随游戏语言。日志保存事件与参数，打开时按当前语言显示。

## 功能组织与数据

- 同一个项目内按房间、玩家、对局、存档组织功能。页面调用对应功能入口，房主端统一检查权限、目标和当前阶段。游戏适配集中处理版本差异。
- 沿用游戏的联机流程。共享升级由房主维护当前团队值，购买、手动修改、晚加入和重进沿用同一套规则。按目标值补齐，重试时同一操作只生效一次。
- 用 BepInEx 保存界面偏好，用本地 JSON 保存封禁、授权和操作记录。游戏存档沿用原版格式，备份、恢复和删除统一走存档功能入口。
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

游戏内验证时，把 Release 生成的 `bin/Release/netstandard2.1/RoomTools.dll` 放入独立 Gale 测试配置的 `BepInEx/plugins`。用该配置启动游戏，在游戏主菜单、房主大厅、暂停菜单或对局中按 `Insert` 开关 RoomTools。检查名单刷新、拖动、调整尺寸、滚动和关闭后恢复原版输入。

在 RoomTools 的「设置」中点击「开关 RoomTools」右侧的当前按键，再按下新键。按 `Esc` 取消录入。修改立即生效并保存到 Gale 配置下的 `BepInEx/config/hongliyuu.roomtools.cfg` 中的 `[Input] / ToggleMenu`。

鼠标在窗口内时，点击和滚轮由 RoomTools 处理。可直接点击窗口外的原版菜单。在窗口内按下鼠标后，即使拖出窗口，松手也由 RoomTools 处理。验证时将窗口拖到原版按钮上，分别点击窗口内外，并拖动右下角到窗口外再松手。
