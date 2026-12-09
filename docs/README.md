# SweetPotatoClient-Manager 文档

本目录是 **SweetPotatoClient-Manager**（WinUI 3 / C# 原生管理器）的当前技术文档、更新日志和开发规则。

> 当前版本：`v0.2.4-02301`  
> 代码基线：`main` @ `90a11ff`（v0.2.4-02301；文档提交后 HEAD 会前进）  
> 最后整理：2026-12-09

## 1. 文档索引

| 文档 | 内容 | 适合谁 |
|---|---|---|
| [technical.md](technical.md) | 架构、启动流程、配置、安装/更新/恢复、仓库 API、构建与安装包 | 接手开发、排查问题 |
| [changelog.md](changelog.md) | `v0.0.8-00802` → `v0.2.4-02301` 的逐版本变更 | 发布、回滚、追问题 |
| [development-rules.md](development-rules.md) | 版本号、Tag、提交、源码约定、构建/签名、测试与文档规则 | 所有开发者 |
| [handoff.md](handoff.md) | 当前部署、产物哈希、已验证事实、未完成事项 | 接手/新会话 |
| [old-version/README.md](old-version/README.md) | `≤ v0.0.7-00731` 旧 Java 更新器文档索引 | 查历史实现 |

旧版文档保留在 [`old-version/`](old-version/)，**不要**把旧 Java/Git 更新器的规则套到当前 WinUI Manager 上。

## 2. 项目定位

SweetPotatoClient 的 Windows 原生管理器，负责：

- 安装 SweetPotatoClient 首版本
- 检查并增量更新客户端
- 管理客户端路径、玩家名和 PCL 配置锁
- 迁移旧 Git 客户端
- 在 `version.txt` 缺失/损坏时从上游恢复
- 更新 Manager 自身
- 通过 Windows 原生通知报告关键操作
- 通过 Inno Setup 生成已签名安装包

当前实现的核心边界：

```text
内置 Git smart HTTP v2 fetch（不依赖 Git 可执行文件）
不依赖 Java / JRE / JDK
不使用 WebUI / Compose / Gradle
不使用自解压启动器
不使用 .git 对象库，只保留 .sweetpotato 清单/树缓存
客户端版本同时记录在 version.txt（40 位提交哈希）
```

### v0.2.4-02301 新增

- v0.2.3 已切换为内置 Git 协议流式 pack
- 增量更新只传输变更对象；无缺失基对象时实测 `8e87926 → ce095560` 仅 22 个 pack 对象
- 新增 thin-pack 支持与本地基对象解析
- 新增 pack SHA-1 流式校验
- 旧客户端无 manifest：先 `filter blob:none` 只拉 tree 建立基线
- 构建脚本生成 Manager 自更新目录 zip
- 不再下载完整 archive zip

### v0.2.3-02202 新增

- 安装/更新改为内置 Git smart HTTP v2 fetch
- `.sweetpotato/manifest.json` + `.sweetpotato/trees` 缓存
- 旧客户端没有 manifest 时建立基线

## 3. 当前版本与产物

| 项目 | 值 |
|---|---|
| 当前版本 | `v0.2.4-02301` |
| 程序目标 | `net10.0-windows10.0.19041.0`，WinUI 3 |
| 最低系统 | Windows 10 1809+，x64 |
| .NET | 自包含 |
| Windows App SDK | 1.8，自包含 |
| 应用目录 | 约 216.95 MB / 520 文件 |
| 安装包 | `神秘红薯管理器.exe`，约 60.78 MB |
| 安装目录 | `C:\Program Files\神秘红薯管理器`（默认） |
| 签名 | 自签名证书 `CN=LiSFeDCo_`，应用 exe 与安装包均签名 |

### 为什么 v0.2.2-02202 变大

`v0.2.2-02201` 是 framework-dependent Windows App SDK，缺少运行时的用户会看到：

```text
Required components of the Windows App Runtime are missing
```

`v0.2.2-02202` 将 `WindowsAppSDKSelfContained` 设为 `true`，Windows App SDK 运行时随程序目录分发，因此安装包从约 33.8 MB 增大到约 60.78 MB；`v0.2.4-02301` 保持自包含。

## 4. 快速入口

### 运行

```text
dist\SweetPotatoClient-Manager\SweetPotatoClient-Manager.exe
```

或已安装后的：

```text
C:\Program Files\神秘红薯管理器\SweetPotatoClient-Manager.exe
```

### 构建程序目录

```powershell
.\publish.ps1
```

### 构建并签名安装包

```powershell
.\build-installer.ps1
```

前置：

- Inno Setup 7：`D:\lsfdc\IDE\Inno Setup 7\ISCC.exe`
- Windows SDK `signtool.exe`
- `signing/` 下的自签名 PFX（首次构建自动生成）

### 配置文件

便携/可写目录：

```text
Config\config.yaml
```

安装到只读目录：

```text
%LOCALAPPDATA%\SweetPotatoClient-Manager\Config\config.yaml
```

### 数据与日志

```text
%LOCALAPPDATA%\SweetPotatoClient-Manager\
├─ manager.log
├─ temp\
└─ options-backup\
```

## 5. 源码地图

| 路径 | 作用 |
|---|---|
| `App.xaml.cs` | WinUI Application，初始化原生通知 |
| `MainWindow.xaml(.cs)` | 主窗口、导航、首次启动、版本恢复入口 |
| `Views/OverviewPage` | 总览、客户端状态、Manager 检查 |
| `Views/ClientPage` | 客户端检查/更新 |
| `Views/InstallPage` | 首版本安装、选择已有客户端 |
| `Views/UpdaterPage` | Manager 自更新 |
| `Views/ConfigPage` | PCL 配置锁 |
| `Views/PathsPage` | 路径、配置、哈希展示 |
| `Views/LogsPage` | 运行日志 |
| `Services/ManagerContext.cs` | UI 与业务服务之间的协调层 |
| `Services/AppConfig.cs` | `config.yaml`、旧环境变量、旧 Git 迁移 |
| `Services/AppEnvironment.cs` | 路径、客户端判定、`version.txt`、日志 |
| `Services/ClientService.cs` | 安装、增量更新、恢复、options/PCL |
| `Services/RepositoryService.cs` | Forgejo/Gitea 仓库 API（预览/兼容） |
| `Services/Git/GitSmartHttpClient.cs` | Git smart HTTP v2 发现、ls-refs、fetch |
| `Services/Git/GitPackReader.cs` | pack、zlib、ofs/ref delta 解析 |
| `Services/Git/SweetPotatoManifest.cs` | `.sweetpotato/manifest.json` 与树缓存 |
| `Services/Git/GitStreamingService.cs` | Git 安装/更新/恢复、工作区写入 |
| `Services/ReleaseService.cs` | Manager Release 检查与自更新助手 |
| `Services/NotificationService.cs` | Windows 原生通知 |
| `Services/PlayerService.cs` | 玩家名、Mojang 头像 |
| `Services/PclService.cs` | PCL 配置只读锁、options 备份 |
| `SweetPotatoClient-Manager.iss` | Inno Setup 7 安装脚本 |
| `build-installer.ps1` | 版本同步、构建、签名、打包 |
| `signing/` | 自签名证书创建/签名脚本，敏感文件被忽略 |

## 6. 版本历史分界

| 范围 | 文档位置 | 技术栈 |
|---|---|---|
| `≤ v0.0.7-00731` | [old-version](old-version/) | Java 更新器 + C# 启动器 + Git/MinGit + JDK |
| `v0.0.8-00802` → `v0.1.0-01001` | [changelog.md](changelog.md) | 过渡期；WebUI → Compose Desktop / Miuix |
| `v0.2.0-02001` 起 | [technical.md](technical.md) | WinUI 3 / C#，无 Git/Java |

> 旧版源码目录已不存在；`old-version/` 依据开发记录和发布记录整理，不应当作当前源码事实。

## 7. 阅读建议

- 新会话/接手：先看 [handoff.md](handoff.md) 确认当前现场
- 只想知道怎么用：看根目录 [README.md](../README.md)
- 接手功能开发：先读 [development-rules.md](development-rules.md) → [technical.md](technical.md)
- 排查用户问题：看 [technical.md](technical.md) 的启动、配置、恢复、安装包章节
- 查某版本改了什么：看 [changelog.md](changelog.md)
- 查 00731 及以前：看 [old-version/technical.md](old-version/technical.md)
