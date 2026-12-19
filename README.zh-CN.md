# Minecraft4OSU (osu! Minecraft Ruleset)

[English](README.md) | 简体中文

> **在 osu!lazer 里玩 Minecraft！** ~~也许以后也能在 Minecraft 里玩 osu!？~~

Minecraft4OSU 是一个面向 **osu!lazer** 的自定义规则集（Ruleset），通过独立的跨进程原生宿主（`Minecraft4OSU.Host.exe`）启动并将 Minecraft 实例直接嵌入到 osu!lazer 画面中。

## 特性概览

- **跨进程宿主架构**：通过独立的 `Minecraft4OSU.Host.exe` 进程托管 JVM，配合 Win32 Job Object 与 IPC 管理生命周期，与 osu!lazer 主进程隔离。
- **低开销画面与输入桥接**：支持 DXGI / OpenGL / Vulkan 采集桥接与共享内存回退，并通过 SDL3 / 共享输入环形缓冲区转发键鼠输入。
- **选歌界面实例发现**：自动扫描 `.minecraft/versions/` 目录下的实例并展示在 osu!lazer 的 Song Select 界面（同时支持读取 PCL 元数据）。
- **零原版资源打包**：仓库与 DLL 不包含任何 Minecraft 图标或游戏资源，运行时优先加载自定义图标或用户本地 `.minecraft` 资产，找不到时自动回退到 `FontAwesome.Solid.Cube`。

## 运行环境要求

- **操作系统**：Windows x64
- **osu!lazer**：需与 [`Directory.Build.props`](Directory.Build.props) 中配置的 `ppy.osu.Game` 版本兼容
- **运行时**：[.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)（当前构建为框架依赖模式）
- **Minecraft**：用户本地已有的 `.minecraft` 目录及兼容的 Java 运行时（本仓库不包含）

## 使用方法

1. 下载或自行构建以下两个输出文件：
   - `osu.Game.Rulesets.Minecraft.dll`
   - `Minecraft4OSU.Host.exe`
2. 将**两个文件**一起放入 osu!lazer 的 `rulesets` 目录（例如 `%APPDATA%\osu\rulesets\`）。
3. 启动 **osu!lazer**，并将当前规则集切换为 **Minecraft**。
4. 打开规则集设置，填写你的 `.minecraft` 目录路径。
5. 进入 **Song Select**（选歌界面），即可浏览并启动 `<.minecraft>/versions/` 下检测到的实例。

> 可选：如需自定义规则集图标，可在 rulesets 目录下放置 `minecraft_icon.png` 或 `icon.png`。

## 从源码构建

### 环境要求

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Windows x64

### 标准构建（NuGet）

默认情况下，仓库直接从 NuGet 还原 `ppy.osu.Game` 与 `ppy.osu.Framework`，无需额外拉取外部源码：

```bat
dotnet build Minecraft4OSU.slnx -c Release
```

也可以使用自带的构建脚本，编译规则集并发布单文件宿主程序到 `publish/` 目录：

```bat
build.bat
```

在脚本或 CI 中使用 `/nopause` 可跳过结束时的暂停提示：

```bat
build.bat /nopause
```

构建产物位于：

```text
publish/
├── osu.Game.Rulesets.Minecraft.dll
└── Minecraft4OSU.Host.exe
```

### 使用本地 `osu` / `osu-framework` 源码开发（可选）

如果你希望直接使用本地的 `osu` 与 `osu-framework` 源码而不是 NuGet 包，可在仓库根目录创建一个被 `.gitignore` 忽略的 `Directory.Build.local.props`：

```xml
<Project>
  <PropertyGroup>
    <UseLocalOsu>true</UseLocalOsu>
    <LocalOsuFrameworkProject>$(MSBuildThisFileDirectory)..\osu-framework\osu.Framework\osu.Framework.csproj</LocalOsuFrameworkProject>
    <LocalOsuGameProject>$(MSBuildThisFileDirectory)..\osu\osu.Game\osu.Game.csproj</LocalOsuGameProject>
    <LocalRulesetsDeployDir>path\to\your\osu\rulesets\</LocalRulesetsDeployDir>
  </PropertyGroup>
</Project>
```

- 随时可通过 `-p:UseLocalOsu=false` 强制切换回 NuGet 包（切换模式后建议执行 `dotnet restore --force`）。
- 如需在构建后自动复制到本地 `rulesets` 目录，可自行创建被 `.gitignore` 忽略的 `build.local.bat`，在内部调用 `build.bat /nopause` 后复制 `publish/` 中的文件。

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。

### 第三方组件声明

- [osu!](https://github.com/ppy/osu) 与 [osu-framework](https://github.com/ppy/osu-framework) — MIT License
- [Lib.Harmony](https://github.com/pardeike/Harmony)（构建时嵌入 `0Harmony.dll`）— MIT License
- [PCL-CE](https://github.com/PCL-Community/PCL-CE) — Apache License 2.0（参考用于 Minecraft 实例与启动元数据集成）

## 免责与版权声明

Minecraft4OSU 是一个独立的爱好者项目，与 **Mojang Studios**、**Microsoft**、**ppy Pty Ltd**（osu!）以及 **PCL-Community**（PCL-CE）**均无**官方关联、背书或隶属关系。

- "Minecraft" 是 Mojang AB / Microsoft Corporation 的商标。
- "osu!" 是 ppy Pty Ltd 的商标。
- 本仓库**不包含且不分发**任何 Minecraft 游戏本体文件、资源资产、启动器或账号凭据。请确保你拥有正版 Minecraft 并使用自己的本地安装。
