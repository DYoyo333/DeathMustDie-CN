# DeathMustDie-CN

Simplified Chinese localization and enhanced equipment tooltips for Death Must Die.

A community patch for the Windows 64-bit Steam build of Death Must Die. Version 1.0.0 was tested with game version 0.8.8a.

## 安装与卸载

1. 退出游戏，从 [Releases](https://github.com/DYoyo333/DeathMustDie-CN/releases/latest) 下载并完整解压统一入口 ZIP。
2. 双击 Start.cmd，输入 1 并按 Enter 安装。安装成功后从 Steam 启动游戏。
3. 卸载时退出游戏，打开同一菜单，输入 2 并按 Enter。

安装包已包含 BepInEx 和所需依赖。菜单中可检查安装、指定游戏目录或撤销最近一次安装。详见 [1.0.0 发布说明](docs/1.0.0.txt)。

## Features

- Simplified Chinese menus, character stats, equipment, affixes, blessings, dialogue, and patch notes.
- Equipment comparisons group base stats, regular affixes, and effects. Base damage and damage bonuses have separate labels. DPS and its comparison delta appear in bold at the end of their sections.
- The Windows terminal installer supports installation, removal, and rollback.

## Building the plugins

With the .NET SDK and a local Windows game installation containing BepInEx, set the game directory and build the projects from the repository root.

```powershell
$game = 'D:\SteamLibrary\steamapps\common\Death Must Die'
dotnet build src/Chinese/Chinese.csproj -c Release "-p:GameRoot=$game"
dotnet build src/TooltipSort/TooltipSort.csproj -c Release "-p:GameRoot=$game"
```

The standalone installer and font are distributed in the release ZIP. Third-party notices and the bundled licenses are included in its licenses directory.
