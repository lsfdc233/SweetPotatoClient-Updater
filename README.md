# SweetPotatoClient-Manager

SweetPotatoClient 整合包的更新器。默认启动本地 WebUI（随机端口 + 自动打开浏览器），
也保留旧的控制台 TUI（`--console`）。

- 更新器版本：见仓库根目录 `VERSION` 文件
- 更新器仓库：<https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient-Updater.git>
- 客户端仓库：<https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient.git>

## 功能

| 菜单 | 说明 |
|---|---|
| `[1] 更新 SweetPotatoClient` | `git fetch` 后展示上游提交与文件变更，确认后解锁配置 → `git pull`（失败时按冲突文件清理后重试）→ 回锁配置 → 成功后自动重启更新器 |
| `[2] 更新 SweetPotatoClient-Manager` | 查询最新 Release → 版本核对 → 下载 `SweetPotatoClient-Manager-<tag>.exe` → SHA-256 校验 → 热替换并重启 |
| `[3] +W 解锁配置文件` | 去掉 `PCL/config.v1.yml` 的只读，供 PCL 修改设置 |
| `[4] -W 回锁配置文件` | 把 Java 路径改回内置 JDK 相对路径，并恢复只读 |
| `[5] 退出` | 退出 |

WebUI 默认在 `127.0.0.1` 的随机端口启动，仅本机可访问，并在启动后打开浏览器。
启动时如果找不到有效客户端，会先进入 `boot.html` 安装页：检查 Git/Java、选择安装
目录并克隆客户端；安装成功后自动进入管理页。管理页可查看 Git/客户端/Java/配置状态，
执行客户端更新、更新器更新、配置解锁/回锁、安装或切换客户端路径。客户端/更新器更新
会弹出向导：先检查更新，展示客户端提交或 Release 说明，连续两次确认后显示进度条并
执行。WebUI 触发的客户端更新使用安全模式：失败时不会自动强制 `reset --hard`。

首屏会等云端版本查询完成（最多 6 秒）再绘制，避免一直显示「查询中...」；每次从子界面返回菜单都会清屏并清理回滚缓冲。
有新版本时会在菜单里提示，并在 `[2]` 后面标出新版本号。

## options.txt 保护

更新客户端前，Manager 会把客户端根目录的 `options.txt` 备份到
`%LOCALAPPDATA%\SweetPotatoClient-Manager\options-backup`。更新完成后，
无论 `options.txt` 是否被 Git 修改，都会用备份覆盖恢复。

备份在客户端工作区之外，不会被 `git clean` 删除。更新流程退出、失败或
发生 JDK/Manager 热重启时，下一次启动 Manager 会继续恢复未完成的备份。
如果客户端原本没有 `options.txt`，则不创建备份，也不会额外生成该文件。

## 玩家信息

启动时读取用户变量 `SweetPotatoClient_PlayerName`：

- 首页欢迎语：`欢迎！玩家名`
- boot / index 显示玩家信息卡：头像 + 玩家名
- 头像通过 Mojang API 获取 UUID 和官方皮肤纹理，由前端 canvas 裁出 128px 头像；失败时使用内置 Steve 头像
- 变量不存在时，boot.html / index.html 加载完成后弹窗提醒并可直接保存
- Manager 没有 Git 用户身份时，内置身份名字使用该玩家名，邮箱保持
  `no-reply@lsfstudio.top`

## 安装与路径优先级

更新器按以下顺序解析工具（变量可用时优先使用变量）：

- Java：`SweetPotatoClient_Java_PATH` → 系统 Java → 内置 runtime
- Git：`SweetPotatoClient_Git_PATH` → 系统 PATH 中的 Git → 内置 MinGit
- 客户端：`SweetPotatoClient_PATH` → Manager 所在客户端目录

首次安装时选择客户端安装目录（例如 `D:\minecraft\.minecraft\versions`），
会克隆到 `<选择目录>\SweetPotatoClient`，并写入：

```text
SweetPotatoClient_PATH      = <客户端根目录>
SweetPotatoClient_Git_PATH  = <客户端根目录>\git
SweetPotatoClient_Java_PATH = <客户端根目录>\jdk-25.0.5.0.3
```

安装成功后，自释放的 `%LOCALAPPDATA%\SweetPotatoClient-Manager\git`
和内置 Java runtime 会在更新器退出后清理。

## 更新器自更新（[2]）

1. 请求 `GET /api/v1/repos/LiSFeDCo/SweetPotatoClient-Updater/releases/latest`；
2. 读 `tag_name`（如 `v0.0.3-00038`）与本地版本比较；
3. 在附件里找 `SweetPotatoClient-Manager-<tag>.exe`，并找同名 `.sha256`；
4. 下载到 `SweetPotatoClient-Manager.exe.new`，用 `.sha256` 校验（**没有校验文件会拒绝更新**）；
5. 热替换：把当前 `SweetPotatoClient-Manager.exe` 复制成临时「替换助手」→ 当前进程退出 → 助手覆盖 `SweetPotatoClient-Manager.exe` 并重启新版本。

> Release 发布要求：附件名必须是 `SweetPotatoClient-Manager-vX.Y.Z-NNNNN.exe`，并同时上传 `SweetPotatoClient-Manager-vX.Y.Z-NNNNN.exe.sha256`
> （内容为 `<hash>  <文件名>`，GNU sha256sum 格式）。

## 构建

需要 **JDK 21+**（Gradle 用来编译）。单文件 exe 由 .NET Framework 自带的 `csc` 生成（Windows 10/11 默认就有）。

```bat
build.bat
```

或手动：

```bat
gradlew.bat --no-daemon build
```

产物：

```
SweetPotatoClient\SweetPotatoClient-Manager.exe                          <- 直接生成到客户端根目录（单文件，约 30 KB）
SweetPotatoClient-Manager\dist\SweetPotatoClient-Manager-<版本号>.exe    <- 带版本号的 Release 副本（如 SweetPotatoClient-Manager-v0.0.3-00038.exe）
SweetPotatoClient-Manager\build\libs\SweetPotatoClient-Manager-<版本号>.jar
```

> `SweetPotatoClient-Manager.exe` 是单文件启动器：内置了 `update.jar`，运行时自动使用客户端自带的 JDK
> （`jdk-*/bin/java.exe`），不需要额外的 `runtime/` 目录。
> 每次 `gradlew build` / `build.bat` 都会把新的 `SweetPotatoClient-Manager.exe` 输出到 `SweetPotatoClient` 根目录。

可选：需要自带运行时的 app-image 时执行 `gradlew packageExe`，输出到 `dist/SweetPotatoClient-Manager`。

## 运行

把 `SweetPotatoClient-Manager.exe` 放到 `SweetPotatoClient` 根目录即可双击运行；默认启动本地 WebUI
（随机端口，自动打开浏览器）。

```bat
SweetPotatoClient-Manager.exe                        :: 启动 WebUI（随机端口 + 自动浏览器）
SweetPotatoClient-Manager.exe --console              :: 使用旧控制台 TUI
SweetPotatoClient-Manager.exe --no-browser           :: 启动 WebUI 但不自动打开浏览器
SweetPotatoClient-Manager.exe --client=D:\path\to\SweetPotatoClient
SweetPotatoClient-Manager.exe --color                :: 强制彩色（默认自动检测）
SweetPotatoClient-Manager.exe --no-color             :: 关闭颜色
SweetPotatoClient-Manager.exe --version              :: 显示版本
SweetPotatoClient-Manager.exe update [-y]            :: 直接执行客户端更新（-y 自动确认，无交互）
SweetPotatoClient-Manager.exe updater-update         :: 直接更新更新器
```

颜色：

- 由 `SweetPotatoClient-Manager.exe` 启动时给控制台打开 ANSI/VT 转义（`SetConsoleMode` + `ENABLE_VIRTUAL_TERMINAL_PROCESSING`），
  所以 cmd / conhost / Windows Terminal 都能显示彩色；
- 直接 `java -jar update.jar` 运行时，只有 Windows Terminal 等原生支持 ANSI 的终端才会彩色；
- 设置环境变量 `NO_COLOR=1` 可强制关闭彩色。

## 版本号

版本格式：`v主.次.修订-构建号`，例如 `v0.0.3-00038`。

- 唯一来源是仓库根目录的 **`VERSION`** 文件；构建脚本和运行时（jar 内 `version.txt`）都读它，不会出现两处不一致；
- 构建号递增：`gradlew.bat bumpVersion`（例：`v0.0.3-00037` → `v0.0.3-00038`）；
- 要手改版本：直接编辑 `VERSION` 文件后重新构建；
- `SweetPotatoClient-Manager.exe --version` 和主菜单里的「更新器版本」都显示该值。

## 目录

```
src/main/java/top/lsfstudio/spcupdater/
  Main.java        菜单与各项流程
  Ui.java          控制台界面（ASCII 横幅 / 颜色 / 输入）
  Git.java         git 命令封装
  PclConfig.java   PCL 配置只读锁 + Java 路径修复
  UpdaterInfo.java 版本与仓库地址
launcher/
  UpdateLauncher.cs 单文件 exe 启动器（内嵌 jar，调用客户端 JDK）
```
