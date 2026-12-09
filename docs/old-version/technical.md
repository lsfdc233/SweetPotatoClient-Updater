# 旧版更新器技术文档（≤ v0.0.7-00731）

> 适用对象：SweetPotatoClient-Updater（旧版）。新 Manager 不包含以下实现。

## 1. 总体架构

```
update.exe（单文件）
├── C# .NET Framework 4.0 启动器（csc /target:exe）
│   ├── 资源 update.jar        Java 程序（release 21）
│   ├── 资源 runtime.zip       jlink 精简 Java 运行时（java.base / java.net.http /
│   │                          java.logging / jdk.crypto.ec / jdk.charsets）
│   └── 资源 mingit.zip        MinGit 2.56.1（64 位）
└── 运行时行为
    ├── 首次运行把 runtime.zip 解压到 %LOCALAPPDATA%\SweetPotatoClient-Updater\runtime
    ├── 系统没有 git 时把 mingit.zip 解压到 %LOCALAPPDATA%\SweetPotatoClient-Updater\git
    └── 用找到的 java.exe 启动 update.jar，并把控制台交还给 Java 程序
```

启动器进程只做一次性准备工作，菜单与业务逻辑都在 Java 中。

## 2. 启动流程

1. **隐藏窗口检查 Java**（双击启动、控制台为本进程独占时）：启动器调用 `ShowWindow(SW_HIDE)`，
   在无窗口状态下完成 Java 查找与运行时解压；从已有终端启动时不隐藏用户窗口。
2. Java 就绪后显示窗口，启动器启动 `java -jar <临时解压的 update.jar>`。
3. Java 打印艺术字与 `正在检查客户端文件......`。
4. 客户端检查与 Git 检查**并行**：
   - 启动器线程：系统 git 是否可用；否则释放内置 MinGit；结果写入
     `%LOCALAPPDATA%\SweetPotatoClient-Updater\git-status.txt`（`system|…` / `bundled|…` / `failed|…`）。
   - Java 线程：读取该状态文件（或直接探测系统 git），用于菜单状态与后续操作。
5. 定位客户端目录（见第 4 节）：A/B 任一通过则清屏进入主菜单；都失败则进入交互提示。
6. 最终确定客户端路径后清屏，进入主菜单。

### Java 发现顺序（00715 起）

1. 环境变量 `SweetPotatoClient_PATH` 指向的客户端：`A/jdk-25.0.5.0.3/bin/java.exe`
2. 系统 Java：`SPC_JAVA` → `JAVA_HOME` → `PATH` → 注册表（JavaSoft / Eclipse Adoptium / Microsoft / Zulu /
   Amazon Corretto / BellSoft）→ 常见安装目录（Program Files 等），仅接受 Java 21+
3. 内置运行时自解压到 `%LOCALAPPDATA%\SweetPotatoClient-Updater\runtime`

只要最终使用外部 Java（客户端 JDK 或系统 Java），启动器会删除以前自解压的 `runtime` 目录；
只有真正需要时才重新释放。

## 3. 控制台与编码

- 启动器用 Win32 `SetConsoleMode` 打开 `ENABLE_VIRTUAL_TERMINAL_PROCESSING`，Java 侧直接输出 ANSI。
- 清屏：`ESC[3J ESC[2J ESC[H`（不启动 `cmd /c cls`）。
- 控制台编码：读取 JVM 属性 `stdout.encoding` / `native.encoding`（回退 GBK），
  不再执行 `cmd /c chcp`。
- 00716 起因杀软误报，启动/切页路径上完全移除了 `cmd.exe` 与 `powershell.exe` 调用；
  仅 `install` 的文件夹选择器使用一次 PowerShell（用户主动触发）。

## 4. 客户端定位与校验

### 4.1 判定「是客户端」

宽判定（目录探测）：

- 存在 `SweetPotatoClient.json`，或
- 存在 `.git` 目录，或
- 目录顶层存在任意 `.jar`

严格判定（环境变量 / `--client` 使用，00722 起）：

- 必须是 git 仓库，且 `git rev-parse --show-toplevel` 与目录一致（不是子目录）
- `origin` 必须包含 `SweetPotatoClient` 且不包含 `updater`

### 4.2 定位优先级（00722 起）

1. `--client=<目录>`（若提供）
2. 环境变量 `SweetPotatoClient_PATH`（严格校验；无效则忽略并提示）
3. `update.exe` 所在目录 / 当前工作目录（宽判定）

若环境变量指向的客户端与 `update.exe` 所在目录**不是同一个**，以 `update.exe` 所在目录为准，
并用 `setx` 覆盖 `SweetPotatoClient_PATH`（解决环境变量残留指向旧客户端的问题）。

### 4.3 交互分支（A/B 均失败）

```
未检测到客户端实例，输入 path 手动选择路径或输入 install 进行全新安装：
```

- `path`（不区分大小写）：先打印并等待 Git 就绪，再弹出
  「选择 SweetPotatoClient 路径」文件夹选择器；选中目录若不合格会重新询问。
- `install`：先打印并等待 Git 就绪，再弹出
  「选择 SweetPotatoClient 全新安装位置」；随后在该目录执行
  `git clone https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient.git`，
  成功后写入 `SweetPotatoClient_PATH`。
- 也兼容直接输入路径。
- 文件夹选择器脚本以 UTF-8 **带 BOM** 写入，结果写入 UTF-8 文件再读取，
  避免 PowerShell 5.1 ANSI 解析导致中文乱码。

## 5. 客户端更新（`[1]`）

1. `git fetch --prune`，读取上游 `origin/main`。
2. 展示上游最近提交、`--name-status` 改动类型（新增 / 删除 / 修改 / 重命名 / 复制）。
3. `ahead/behind` 判定：
   - 落后 0：显示「已经与上游同步」页面；
   - 落后 > 0：继续。
4. 冲突预检（只提示真正会丢本地内容的文件）：
   - 已跟踪文件：`git status` 有改动；
   - 未跟踪 / 被 `.gitignore` 忽略：`git hash-object` 与上游 blob 比较，内容不同才算冲突。
5. 用户确认后，先对冲突文件做 `prepareForPull`：
   - 已跟踪 → `git checkout -- <文件>` 还原；
   - 未跟踪 → 删除。
6. `git -c pull.rebase=false pull --no-rebase --no-edit`。
7. pull 失败时的恢复顺序（00730 起）：

   a. **mods 恢复**（不影响玩家配置）：
      `git merge --abort` → `git fetch --prune` → `git checkout <上游> -- mods`
      → 若本地已提交过 mods 改动，自动提交这次恢复 → 重试 pull。
   b. 仍失败：尝试解析 pull 输出中的冲突文件并清理后重试。
   c. 仍失败：交互提示是否**强制同步到上游**；`update -y` 自动执行：
      `fetch` → `reset --hard <上游>` → `clean -fd`（不删除被忽略的文件）。

8. JDK 锁（00731 起）：若本次改动会触碰当前正在使用的客户端 JDK
   （`java.home` 在客户端目录内，且 incoming 含该目录或 `jdk-` 前缀路径），
   不直接 pull，而是：
   - 提示「本次更新包含正在使用的 JDK，将在本进程退出后由助手完成更新并重启」；
   - 启动助手副本（`update.exe --deferred-git <repo> <pid> <exe>`）后退出，释放 `lib/modules` 等文件锁；
   - 助手等待进程退出 → pull → 失败则 merge abort / fetch / 恢复 mods → 再 pull → 仍失败则强制同步；
   - 完成后启动 `update.exe`。

## 6. 更新器自更新（`[2]`）

1. 请求 Gitea API：`releases/latest`，解析 tag、正文、assets（正则解析 JSON）。
2. 版本比较：`vMAJOR.MINOR.PATCH-BUILD`（数字逐段比较）。
3. 选择资产：`update-<tag>.exe`；兼容 tag 带/不带 `v` 前缀；找不到时回退为「首个含 update 的 exe」。
4. 下载到 `update.exe.new`，同时下载 `.sha256` 并**强制校验**（缺失或哈希不匹配拒绝更新）。
5. 创建「替换助手」：把当前 `update.exe` 复制到 `%TEMP%\sweetpotato-updater\apply-helper-<pid>.exe`，
   以 `--apply-update <source> <target> <pid>` 启动后，本进程退出。
6. 助手等待旧 PID 退出 → 覆盖目标 → 删除临时文件 → 在**同一个控制台窗口**启动新版本。
   启动器正常启动时会清理 `<exe 名>.new` / `<exe 名>.old`。

## 7. 更新器自身冲突（`update.exe` 出现在客户端更新中）

当 `[1]` 的 incoming 包含当前更新器文件（如客户端仓库重新跟踪 `update.exe`）：

1. 选择 `y` 后把正在运行的更新器改名为 `<实际文件名>.old`
   （`update.exe` / `updater.exe` / `1233.exe` 均按实际文件名处理）；
2. 用改名后的 exe 以 `update -y --client=<目录>` 热重启；
3. 新实例自动模式完成 pull；
4. 拉起 pull 下来的新 `update.exe` 并退出；新版本启动时清理 `.old`。

重命名失败时回退到「导出 `.new` + 助手 pull + 覆盖」方案。

## 8. Git 身份与网络

- 启动时检查 `user.name` / `user.email`，缺失时通过环境变量注入兜底身份：
  `Player <no-reply@lsfstudio.top>`（不修改用户 git 配置）。
- pull 固定 `--no-rebase --no-edit`，避免 `Need to specify how to reconcile divergent branches`。
- 所有 git 调用设置 `GIT_TERMINAL_PROMPT=0`，避免凭据弹窗卡死。
- Git 执行使用统一解析的路径：系统 git 或内置 MinGit 的绝对路径；
  所有需要 git 的流程（pull / clone / 助手）都使用该路径。

## 9. Git 状态展示

- 主菜单：`（Git已就绪）` / `（等待Git就绪...）`（00722 起不再显示 git 路径）。
- `path` / `install` 回车后：打印 `正在检查 Git 状态......`，就绪后显示 `Git 已就绪` 再弹选择器。

## 10. 配置文件锁（PCL）

- `PCL/config.v1.yml` 由 `config.v1.yml.template` 生成，通过 `DosFileAttributeView` 设为只读；
- `[3] +W` 解锁（供 PCL 修改设置），`[4] -W` 回锁；
- 回锁时把 Java 路径固定为内置 JDK 相对路径 `./jdk-25.0.5.0.3/bin/java.exe`；
- 更新流程会在 pull / 强制同步前解锁、结束后回锁；
- 客户端仓库 `.gitignore` 不再跟踪 `update.exe`（改由 Release 分发），避免 pull 覆盖运行中的更新器。

## 11. 关键路径与环境变量

| 名称 | 说明 |
|---|---|
| `%LOCALAPPDATA%\SweetPotatoClient-Updater\runtime` | 内置 Java 运行时解压位置 |
| `%LOCALAPPDATA%\SweetPotatoClient-Updater\git` | 内置 MinGit 解压位置 |
| `%LOCALAPPDATA%\SweetPotatoClient-Updater\git-status.txt` | 启动器写给 Java 的 Git 状态（`system|…` / `bundled|…` / `failed|…`） |
| `%TEMP%\sweetpotato-updater\` | 内嵌 jar 解压（带哈希）与替换助手副本 |
| `SPC_UPDATER_EXE` | 启动器传给 Java 的当前 exe 路径 |
| `SPC_UPDATER_ANSI` | 启动器开启 VT 后置 `1`（旧逻辑） |
| `SweetPotatoClient_PATH` | 客户端目录（用户级环境变量，`setx` 写入） |
| `SPC_JAVA` | 指定 Java（exe 或 Java 根目录） |
| `NO_COLOR` / `--no-color` | 关闭颜色 |
| `SPC_PICK_DIR` | 测试用：跳过文件夹选择器，直接返回指定目录 |

## 12. 版本号与发布

- 单一版本源：仓库根 `VERSION`（如 `v0.0.7-00731`），构建时写入 `version.txt` 资源。
- tag 与 `VERSION` 一致；历史发布混用带/不带 `v` 前缀（00046 / 00051 / 00054 无 `v`），
  更新器自更新对两种都能识别。
- 发布资产必须成对：`update-<tag>.exe` + `update-<tag>.exe.sha256`（GNU sha256sum 格式，LF）。
- Release 正文前 12 行会被更新器原样显示（不渲染 Markdown），因此前 12 行保持纯文本摘要。
