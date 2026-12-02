# DeathMustDie-CN

《Death Must Die》简体中文汉化与装备提示框增强。1.0.0 已在 Windows 64 位 Steam 版游戏 v0.8.8a 上实测。

## 1080p 实机效果

![1080p 实机截图，军械库中的双栏装备对比](docs/images/1080p-equipment-comparison.png)

图中左侧是「神圣匕首」，右侧是「神罚 放逐之 剑」。基础伤害与伤害加成分别显示，每秒伤害及对比差值分别加粗置底。

## 安装与卸载

1. 退出游戏，下载并完整解压统一入口 ZIP。 [下载发布版](https://github.com/DYoyo333/DeathMustDie-CN/releases/latest)
2. 双击 `Start.cmd`，输入 `1` 并按 Enter 安装。安装成功后从 Steam 启动游戏。
3. 卸载时退出游戏，打开同一菜单，输入 `2` 并按 Enter。

安装包已包含 BepInEx 和所需依赖。菜单中还可以检查安装、指定游戏目录和撤销最近一次安装。 [1.0.0 发布说明](docs/1.0.0.txt)

## 功能

- **简体中文汉化**覆盖菜单、角色属性、装备、词缀、赐福、对话和更新日志。旧版更新日志已逐条校订，统一用词。
- **装备提示框增强**依次显示基础属性、普通词缀和特效，各组内按名称从短到长排列。品质加粗，职业专属提示跟在装备类别后面。
- **中文终端菜单**提供一键安装、一键卸载和撤销最近一次安装。

## 编译插件

准备 .NET SDK 和已安装 BepInEx 的 Windows 版游戏。在仓库根目录打开 PowerShell，把下方的路径换成你的游戏目录，然后编译两个插件。

```powershell
$game = 'D:\SteamLibrary\steamapps\common\Death Must Die'
dotnet build src/Chinese/Chinese.csproj -c Release "-p:GameRoot=$game"
dotnet build src/TooltipSort/TooltipSort.csproj -c Release "-p:GameRoot=$game"
```

可直接使用的安装器、字体及第三方许可证随发布 ZIP 提供。
