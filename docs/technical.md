# 技术文档

> 适用：SweetPotatoClient-Manager `v0.2.2-02202`  
> 源码基线：`main` @ `3387f3d`（文档提交后 HEAD 会前进）  
> 旧版（≤ `v0.0.7-00731`）请看 [old-version/technical.md](old-version/technical.md)，不要混用。

## 1. 总体架构

当前项目是 **非打包（unpackaged）WinUI 3 桌面应用**，.NET 10 + Windows App SDK 1.8。

```text
App
└─ MainWindow (NavigationView)
   ├─ OverviewPage
   ├─ ClientPage
   ├─ InstallPage
   ├─ UpdaterPage
   ├─ ConfigPage
   ├─ PathsPage
   └─ LogsPage

MainWindow
└─ ManagerContext
   ├─ ClientService
   │  ├─ RepositoryService ── Forgejo/Gitea HTTP API
   │  ├─ PclService
   │  └─ OptionsBackupService
   ├─ ReleaseService ─────── Manager Release API
   ├─ PlayerService ──────── Mojang API
   ├─ NotificationService ── Windows App SDK AppNotificationManager
   ├─ ConfigStore ────────── config.yaml / 旧环境变量迁移
   └─ AppEnvironment ────── 数据路径、version.txt、日志
```

关键设计原则：

- UI 页面只负责展示和触发动作，业务协调集中在 `ManagerContext`。
- 客户端更新不调用 Git，只使用仓库 HTTP API。
- 客户端版本只保存 40 位提交哈希。
- 所有会跨越 `clientPath` 的写操作都经过安全路径检查。
- 更新/安装前后保护 `options.txt` 和 PCL 配置锁。
- 通知是“尽力而为”的副作用，失败只写日志，不阻断主流程。

## 2. 技术栈与运行环境

| 项目 | 值 |
|---|---|
| 语言 | C# / WinUI 3 XAML |
| TargetFramework | `net10.0-windows10.0.19041.0` |
| 最低系统 | Windows 10 1809（`10.0.17763.0`） |
| 架构 | x64 |
| .NET | `SelfContained=true` |
| Windows App SDK | 1.8，`WindowsAppSDKSelfContained=true` |
| 打包类型 | `WindowsPackageType=None` |
| 主要包 | WindowsAppSDK 1.8、YamlDotNet 18.1.1、System.Drawing.Common 10.0.15 |
| 发布目录 | `dist\SweetPotatoClient-Manager` |
| 安装包 | `神秘红薯管理器.exe` |

Windows App SDK 自包含后，用户电脑无需预装 **Windows App Runtime 1.8**。应用目录会包含 `Microsoft.WindowsAppRuntime.dll`、`Microsoft.ui.xaml.dll`、`CoreMessagingXP.dll` 等运行时文件。

## 3. 启动流程

### 3.1 App 初始化

`App` 构造函数：

```text
InitializeComponent()
NotificationService.Initialize()
```

`NotificationService.Initialize()` 调用：

```csharp
AppNotificationManager.Default.Register();
```

注册失败只记录 `Windows 原生通知注册失败`，应用继续启动。

### 3.2 MainWindow_Loaded

`MainWindow.Loaded` 只执行一次：

1. 解析命令行 `--client=<path>`。
2. `ManagerContext.InitializeAsync(explicitClient)`：
   - 读取 `ConfigStore.Current`。
   - 把配置中的 `playerName` 写入状态。
   - 按优先级寻找客户端。
   - 如果找到 `.git` 旧客户端，执行迁移并保存路径。
   - 加载玩家头像。
   - 读取客户端快照（版本、PCL 状态）。
3. 如果 `ConfigStore.IsNewConfig == true`，弹出首次启动设置。
4. 如果客户端存在且 `version.txt` 不是 40 位十六进制哈希，弹出“无法获取客户端版本”修复确认。
5. 没有客户端 → 进入 `InstallPage`。
6. 有客户端 → 强制进入 **总览**。
7. 已有配置但玩家名为空 → 提示设置玩家名。

### 3.3 客户端定位

`AppEnvironment.ResolveClient` 按顺序尝试：

```text
--client=<path>
Config/config.yaml 的 clientPath
Environment.CurrentDirectory
AppContext.BaseDirectory（exe 所在目录）
```

候选目录需要满足 `IsClientCandidate`：

```text
version.txt 存在
或 .git 存在且 .git/config 含 SweetPotatoClient
或 mods/ 存在
或 config/ 存在
或 PCL/ 存在
或 options.txt 存在
```

`IsClient` 更严格，只接受 `version.txt` 或属于 SweetPotatoClient 的 `.git`；`IsClientCandidate` 用于允许缺少 `version.txt` 的客户端进入恢复提示。

### 3.4 首次启动设置

当配置文件不存在时：

```text
ConfigStore.IsNewConfig = true
```

`ShowFirstRunSetupAsync` 弹出：

- 玩家名（必填，≤ 32 字符）
- 客户端目录（可输入，可“浏览...”）

保存时：

1. 如果目录存在，调用 `LegacyMigrator.MigrateClient`。
2. `ConfigStore.Update` 写入 `playerName`、`clientPath`。
3. `ConfigStore.MarkConfigured` 清除首次启动标记。
4. 更新 `ManagerState`，加载头像，刷新客户端快照。

如果用户点“稍后”，配置会被标记为已配置，但玩家名可能为空；后续可在总览玩家卡或路径页补填。

### 3.5 启动页

有客户端时固定调用 `ForceOverview()`：

- `NavView.SelectedItem = 总览`
- `ContentFrame.Navigate(typeof(OverviewPage))`
- 并再次入队 `ForceOverview`，避免导航初始化阶段被覆盖。

## 4. 配置

### 4.1 AppConfig 字段

```yaml
playerName: LiSFeDCo_
clientPath: D:\minecraft\.minecraft\versions\SweetPotatoClient
repository: https://git.lsfstudio.top:21619/api/v1/repos/LiSFeDCo/SweetPotatoClient
branch: main
```

- 使用 YamlDotNet，camelCase。
- `playerName` / `clientPath` 读取时 trim。
- `repository` / `branch` 为空时填默认值。
- 不写入旧 `SweetPotatoClient_*` 环境变量。

### 4.2 可写目录回退

`ConfigStore.ResolveConfigDirectory()`：

1. 尝试 `AppContext.BaseDirectory\Config`。
2. 创建目录并写一个随机探针文件；失败则认为不可写。
3. 如果 `config.yaml` 是只读属性，也认为不可写。
4. 不可写时使用：

```text
%LOCALAPPDATA%\SweetPotatoClient-Manager\Config
```

5. 如果便携目录有旧 `config.yaml` 而本地目录没有，则复制过去。

这是为了修复安装到 `C:\Program Files` 后：

```text
Access to the path '...\Config' is denied
```

以及路径页打不开的问题。普通用户对 `Program Files` 无写权限，不能把运行期配置写在那里。

### 4.3 旧环境变量

兼容读取：

```text
SweetPotatoClient_PATH
SweetPotatoClient_Git_PATH
SweetPotatoClient_Java_PATH
SweetPotatoClient_PlayerName
```

读取顺序：进程环境变量 → `HKCU\Environment`。

迁移完成后，通过：

```text
reg delete "HKCU\Environment" /v <name> /f
```

删除这些变量。当前实现不再写入它们。

## 5. 旧 Git 客户端迁移

`LegacyMigrator.MigrateClient` 只在客户端存在 `.git` 且 `.git/config` 包含 `SweetPotatoClient` 时处理：

1. 读取 `.git/HEAD`。
2. 如果 HEAD 是 `ref: refs/heads/...`：
   - 优先读 `.git/refs/heads/...`
   - 否则从 `.git/packed-refs` 查找。
3. 将哈希写入 `version.txt`。
4. 递归删除 `.git`，重试最多 5 次。
5. 删除旧 `SweetPotatoClient_*` 环境变量。
6. 写日志。

如果缺少 `.git`：

- 有 `version.txt` 则直接返回内容；
- 没有则返回 `null`，后续进入版本缺失恢复流程。

迁移只删除 `.git`，**不删除客户端的 `git/` 目录**；当前项目的更新逻辑不再依赖它。

## 6. 客户端状态模型

`ClientSnapshot` 字段：

```text
Path
Exists
LocalVersion       version.txt
LatestVersion      compare 后的远程哈希
Behind             落后提交数
PclExists
PclReadOnly
Error
Loading
```

`ManagerContext.RefreshClientAsync` 在后台读取快照；如果路径未变，保留上一次的 `LatestVersion` / `Behind`，避免刷新时把“已检查更新”的结果清空。

## 7. 安装首版本

### 7.1 先澄清：不是 Git 协议流式

当前实现**不是** `git clone`，也不是 Git packfile/delta 流：

- 安装：`GET /archive/{hash}.zip` 下载完整 zip，落盘后解压，再复制到目标目录；
- 更新：`GET /compare/...` 取得变更文件，再逐个 `GET /raw/...` 下载；
- 没有 `.git` 对象库、packfile、delta 解析、index/checkout 流程；
- `HttpCompletionOption.ResponseHeadersRead` 只是让 HTTP 响应**流式写入磁盘**，避免把整个 archive 读进内存，不代表“边下载边解压”；
- 当前 `InstallArchiveAsync` 必须等 zip 完整下载后才执行 `ZipFile.ExtractToDirectory`。

因此：

```text
Git clone        = smart HTTP + packfile + checkout
当前安装         = HTTP archive zip + 本地解压 + 复制
当前更新         = compare API + 逐文件 raw 下载
```

“仿照 Git”只体现在**用户语义**（比较版本、只应用变更文件、记录提交哈希），不体现在传输协议。

### 7.2 安装流程

`InstallPage`：

- 选择路径；如果叶子目录名不是 `SweetPotatoClient`，自动追加一层：

```text
<选择目录>\SweetPotatoClient
```

- `ClientService.InstallAsync` 要求目标目录为空。
- 最新哈希：`GET /git/commits/main`。
- archive 下载：`GET /archive/{hash}.zip`。
- 流程：

```text
获取最新 hash
→ 下载 archive 到 %LOCALAPPDATA%\SweetPotatoClient-Manager\temp\client-<hash前12位>.zip
→ 解压到 temp staging
→ 识别 archive 根目录
→ 复制到客户端目录
→ 写 version.txt
→ 保存 clientPath
```

archive 根识别：如果 staging 只有一个顶层目录，且该目录含 `version.txt`、`mods` 或 `config`，把它当作根目录。

### 已知规模

实际仓库 archive 约 2.0 GB；完整下载 + 解压约 173 秒（测试网络），不能按小仓库的几秒级预期设计。HTTP 客户端超时 30 分钟。

## 8. 增量更新

### 8.1 检查

`RepositoryService.CompareAsync`：

1. 读本地 `version.txt`；为空直接返回错误“客户端缺少 version.txt”。
2. `GET /git/commits/{branch}` 取最新 hash。
3. 相同则 `Behind = 0`。
4. 不同则：

```text
GET /compare/{local}...{latest}
```

从响应读取：

- `total_commits`（落后数；为 0 时回退到 commits 数）
- `commits[]`：sha、commit.message、author.name、author.date
- `files[]`：filename、previous_filename、status

对每个提交再请求：

```text
GET /git/commits/{sha}
```

补充每个提交的文件列表。该请求失败不会使整个检查失败，只是该提交没有文件明细。

状态映射：

```text
added / added    -> 新增
removed/deleted  -> 删除
renamed          -> 重命名
其他              -> 修改
```

### 8.2 展示

`UpdatePreview.FormatForDisplay()`：

- 每个提交显示 8 位 hash + 标题；
- 显示提交完整消息；
- 显示文件操作；
- 固定 40 字符宽度换行；
- 深色块内只垂直滚动，避免长路径被横向裁切。

`UiHelpers.ShowUpdatePreviewAsync` / `ConfirmUpdateAsync` 使用深色 `Border` + `ScrollViewer`，最大高度 300，内容可选中复制。

### 8.3 应用

`ClientService.UpdateAsync`：

1. `OptionsBackupService.Create(clientPath)` 备份 `options.txt` 并写路径标记。
2. `PclService.Unlock()` 解除 PCL 配置只读。
3. 过滤 `options.txt` 自身变更，避免覆盖玩家本地设置。
4. 逐项应用：
   - 删除：`DeleteTarget`
   - 重命名：删旧路径，下载新路径
   - 新增/修改：下载 raw 文件
5. 下载 URL：

```text
GET /raw/{path}?ref={hash}
```

路径按 `/` 分段 URL 编码。
6. `version.txt` 写入最新 hash。
7. 完成后：

```text
恢复 options.txt
PCL.Relock()
```

失败也会在 `finally` 中恢复 options 和锁。

### 8.4 安全路径

`ResolveSafePath` 将仓库相对路径规范化后拼到客户端根，并检查：

```text
fullPath 必须等于 clientPath
或 fullPath 位于 clientPath + 分隔符 下
```

否则抛出：

```text
仓库路径越界：<path>
```

防止 API 返回 `../` 之类路径覆盖客户端外部文件。

## 9. 版本缺失/损坏恢复

触发条件：

```text
客户端候选目录存在
且 version.txt 不存在/为空/不是 40 位十六进制哈希
```

启动时弹出确认：

```text
无法获取客户端版本
将从上游重新拉取客户端文件
会先备份 options.txt，完成后恢复
本地文件可能被上游覆盖
```

确认后 `ClientService.RecoverAsync`：

1. 备份 `options.txt`。
2. PCL 解锁。
3. 获取最新 hash。
4. 下载 archive，**覆盖式复制到现有客户端目录**。
5. 写 `version.txt`。
6. 恢复 `options.txt`。
7. PCL 回锁。

与空目录安装的区别：

- 安装要求空目录，使用 archive 解压后复制；
- 恢复允许非空目录，archive 文件覆盖同名文件，旧文件不会主动删除；
- 两者都写 `version.txt`。

## 10. Manager 自更新

`ReleaseService.FetchLatestAsync`：

```text
GET https://git.lsfstudio.top:21619/api/v1/repos/LiSFeDCo/SweetPotatoClient-Updater/releases/latest
```

选择资产：

1. 优先名字以 `.zip` 结尾且包含 `manager` 的资产；
2. 否则名字以 `.exe` 结尾且包含 `manager` 或 `update` 的资产；
3. 如果同名 `.sha256` 存在，读取 SHA-256。

版本比较：`v?major.minor.patch(-build)?`，比较 4 段数字；没有 build 视为 0。

`UpdateAvailable` 由 `IsNewer(tag, AppInfo.Version)` 判断。

### 应用自更新

`ApplyFolderUpdateAsync` 只接受 **目录 zip**：

1. 下载 zip 到 temp。
2. 如果 Release 提供 SHA-256，校验。
3. 解压，要求根目录直接有 `SweetPotatoClient-Manager.exe`。
4. 写 PowerShell 助手 `apply-winui-update.ps1`。
5. 助手等待当前进程退出，然后：

```powershell
robocopy "<staging>" "<currentDir>" /MIR /XD "<currentDir>\Config"
Start-Process "<currentExe>" -WorkingDirectory "<currentDir>"
```

6. 当前进程在启动助手后 `Application.Current.Exit()`。

限制：

- 当前 Release 必须提供 WinUI 目录 zip；
- 没有 zip 时按钮不可用，日志提示“当前 Release 没有 WinUI 目录 zip”；
- 便携版 Config 会被排除覆盖；安装版配置在 `%LOCALAPPDATA%`，与程序目录无关。

## 11. Windows 原生通知

`NotificationService`：

```csharp
AppNotificationManager.Default.Register();
```

发送：

```csharp
new AppNotificationBuilder()
    .AddText(title)
    .AddText(message)
    .BuildNotification();
```

已接入：

| 动作 | 通知 |
|---|---|
| 首版本安装 | 开始安装 / 完成 / 失败 |
| 客户端更新 | 开始 / 完成 / 失败 |
| 客户端恢复 | 开始 / 完成 / 失败 |
| Manager 检查 | 发现更新 |
| Manager 更新 | 开始下载 / 下载完成 / 失败 |

失败只写日志，不抛出到 UI。

## 12. 玩家名与头像

`PlayerService`：

- 玩家名 trim；不能为空；≤ 32 字符。
- 写入 `config.yaml`。
- Mojang：

```text
GET https://api.mojang.com/users/profiles/minecraft/{name}
GET https://sessionserver.mojang.com/session/minecraft/profile/{uuid}
```

- 解码 Base64 `textures`，取 `SKIN.url`。
- 下载皮肤，裁切 8×8 头部并放大到 128×128；支持 64×64 皮肤的第二层头部。
- 缓存于 `%TEMP%\SweetPotatoClient-Manager-WinUI\avatar-<safeName>.png`。
- 失败回退 `Assets\steve.png`。

## 13. PCL 配置锁与 options.txt

### PCL

`PclService` 操作：

```text
<client>\PCL\config.v1.yml
```

- 不存在：`Exists=false`。
- 只读属性：视为锁定。
- `Unlock()` 清除 `FileAttributes.ReadOnly`。
- `Relock()` 设置只读。

更新、恢复时自动解锁/回锁；配置页提供手动解锁/锁定。

### options.txt

`OptionsBackupService`：

```text
%LOCALAPPDATA%\SweetPotatoClient-Manager\options-backup\options.txt
%LOCALAPPDATA%\SweetPotatoClient-Manager\options-backup\options.path
```

- `Create`：存在 options.txt 时复制，写入完整客户端路径。
- `RestorePending`：路径必须与当前客户端完全一致，才恢复并删除备份。
- 更新和恢复流程过滤仓库中的 `options.txt` 变更，避免覆盖玩家设置。

## 14. 数据路径与日志

```text
%LOCALAPPDATA%\SweetPotatoClient-Manager\
├─ manager.log
├─ temp\
│  ├─ client-<hash前12位>.zip
│  ├─ extract-<guid>\
│  └─ apply-winui-update.ps1
└─ options-backup\
```

`AppEnvironment.Log` 失败不影响主流程。

## 15. 安装包与构建

### 15.1 publish

`publish.ps1`：

```powershell
dotnet build -c Release -r win-x64
robocopy bin\Release\net10.0-windows10.0.19041.0\win-x64 dist\SweetPotatoClient-Manager /MIR
```

排除源目录中的 `dist` / `signing`，避免把发布目录再次嵌入。

### 15.2 Inno Setup

`SweetPotatoClient-Manager.iss`：

- `DefaultDirName={autopf}\{#MyAppName}` → `C:\Program Files\神秘红薯管理器`
- `OutputBaseFilename=神秘红薯管理器`
- `SetupIconFile=icon.ico`
- `AppId` 固定，升级安装保持同一产品身份
- `[Files]` 使用目录递归通配：

```iss
Source: "...\dist\SweetPotatoClient-Manager\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "...\icon.ico"; DestDir: "{app}"; Flags: ignoreversion
```

新增页面/DLL/子目录会自动进入安装包，不需要逐文件维护。

### 15.3 一键构建

`build-installer.ps1` 顺序：

```text
读取 VERSION
→ 更新 iss 的 #define MyAppVersion
→ publish.ps1
→ 签名应用 exe
→ ISCC.exe 编译安装包
→ 签名安装包
```

这是为了避免出现“程序版本和安装包版本不一致”以及“安装包未签名/应用未签名”的情况。

### 15.4 签名

`signing/create-cert.ps1`：

- 自签名证书 `CN=LiSFeDCo_`
- RSA 3072 / SHA-256
- 3 年
- 导出 PFX / CER，随机密码写 `signing/password.txt`
- 导入当前用户 `TrustedPublisher`；Root 在 UI 受限时用 `certutil -user -addstore` 处理

`signing/sign.ps1`：

- 使用 Windows SDK 最新 x64 `signtool.exe`
- `/fd SHA256`
- DigiCert 时间戳
- 失败时重试不带时间戳
- 验证签名

自签名证书在其他电脑默认不受信任；用户已明确接受“其他玩家可能看到未知发布者”的限制。

## 16. 构建尺寸参考

`v0.2.2-02202` 自包含：

```text
dist 目录：约 216.64 MB / 515 文件
安装包：约 60.65 MB
```

`v0.2.2-02201` framework-dependent：

```text
dist：约 115.98 MB / 238 文件
安装包：约 33.84 MB
```

如果后续需要减小安装包，可恢复 framework-dependent 并在 Inno 中捆绑 Windows App Runtime 安装器；但当前选择是**自包含优先**，避免用户缺运行时。

## 17. 已知限制与注意事项

1. **archive 很大**：客户端仓库约 2.2 GB，首次安装/恢复需要较长下载时间。
2. **Manager 自更新依赖 zip 资产**：Release 没有目录 zip 时不能自动更新。
3. **自签名证书**：其他机器默认不信任，SmartScreen 可能提示。
4. **恢复是覆盖式**：不删除本地多出来的旧文件；只保证上游同名文件被覆盖。
5. **旧 Git 迁移**只删 `.git`，不处理客户端内其他 Git 辅助目录。
6. **tag 历史被修正过**：`v0.2.0-02001/02002` 和 `v0.2.1-02107` 是对旧 tag 的重命名/重指；详见 changelog。
7. **Program Files 安装版配置**在 `%LOCALAPPDATA%`，重装/卸载不会自动删除。
8. **Windows App Runtime 运行时报错**在 `v0.2.2-02202` 已通过自包含解决。
