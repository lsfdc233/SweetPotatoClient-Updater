# 开发规则（旧版更新器，≤ v0.0.7-00731）

> 旧项目已由 SweetPotatoClient-Manager 取代。以下规则记录旧更新器的开发约定，
> 供查阅历史版本、复现构建或迁移参考。

## 1. 版本号规则

- 格式：`v<major>.<minor>.<patch>-<build>`，build 为 5 位数字，例如 `v0.0.7-00731`。
- 单一版本源：仓库根 `VERSION` 文件；不要在多处手写版本号。
- 构建时把 `VERSION` 写入 `version.txt` 资源，运行时由 `UpdaterInfo.VERSION` 读取。
- 版本推进：每次发布或重新打包同一功能集时递增 build；功能/兼容性变化时递增 major/minor/patch。
- Git tag 与 `VERSION` 保持一致；**推荐带 `v` 前缀**。
  历史上 00046 / 00051 / 00054 的 tag 漏了 `v`，自更新逻辑对两种都做了兼容，但发布规范仍应带 `v`。

## 2. 分支与提交

- 主开发分支 `main`，直接提交到 `main` 并推送（单人/小团队项目）。
- 提交信息：
  - 版本提交：`版本：vX.Y.Z-NNNNN；<一句话摘要>`
  - 修复提交：`修复 <问题>：<做法>` 或 `<模块>：<做法>`
  - 正文用 `- ` 列表补充细节（改了什么、为什么）。
- 一次提交只做一类改动；版本提交与功能修复尽量不要混在同一个提交里
  （历史上有混用，属于例外）。
- 不提交构建产物（`dist/`、`build/`）与 `launcher/MinGit-64-bit.zip`（大文件，构建时自动下载）。

## 3. 构建

### 3.1 环境

- JDK 21（Gradle 使用 `JAVA_HOME`），Gradle Wrapper 9.x（离线可用）。
- .NET Framework 自带的 `csc.exe`（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`）。

### 3.2 命令

```bat
gradlew.bat --offline --no-daemon --console=plain clean build -PskipClientCopy=true
```

- 默认会把 `update.exe` 复制到客户端根目录（上一级目录）；
- **`-PskipClientCopy=true`**：只产出 `dist/update-<版本>.exe`，不覆盖客户端根目录（发布构建推荐）。
- `build` 会自动：
  1. `generateVersion`：写 `version.txt`；
  2. `jar`：生成 Java 程序；
  3. `embeddedRuntime` + `runtimeZip`：jlink 生成精简运行时并打包；
  4. `prepareMinGit`：缺失时下载 MinGit；
  5. `buildExe`：csc 生成单文件 `update.exe`（内嵌 jar / runtime.zip / mingit.zip）。

### 3.3 运行时模块

jlink 模块集合固定为：

```
java.base,java.net.http,java.logging,jdk.crypto.ec,jdk.charsets
```

新增依赖（如新协议/字符集）时需要同步调整，并验证首次解压后程序可启动。

## 4. 发布

- 发布前：`dist/` 中准备
  - `update-<tag>.exe`
  - `update-<tag>.exe.sha256`（**必须**，内容为 `hash  filename`，LF 换行）
- Release：
  - tag：`vX.Y.Z-NNNNN`（与 `VERSION` 一致）
  - 附件：上述两个文件
  - 正文：**前 12 行纯文本**（版本、摘要、下载文件、大小、SHA-256、校验文件、升级方式），
    从第 13 行开始才写完整 Markdown（标题、表格等）。原因：更新器 `[2]` 只显示前 12 行且不渲染 Markdown。
- 更新器 `[2]` 对 `.sha256` 是强制的：缺失或哈希不匹配会拒绝更新，发布时不要漏传。
- **重新打包同一版本号后必须重新生成 `.sha256` 并重新上传**；
  旧哈希的附件视为作废（历史 00722 / 00730 都出现过同日二次构建）。

## 5. 代码约定

- 语言/基线：
  - Java：`options.release = 21`；不引入需要额外运行时模块的库。
  - C# 启动器：.NET Framework 4.0 语法（`csc`），不要使用 `ProcessStartInfo.ArgumentList` 等 Core 专属 API。
- 启动器（C#）职责仅限：Java 发现、控制台处理、解压运行时/MinGit、替换助手模式
  （`--apply-update` / `--apply-update-pull` / `--deferred-git` / `--clear-console`）。
- 业务逻辑集中在 Java；新增功能优先放 Java，避免启动器越来越重。
- 所有 git 调用统一走 `Git.run` / `Git.executable()`：
  - 使用解析后的 git 路径（系统 git 或内置 MinGit 绝对路径），不要硬编码 `"git"`；
  - 设置 `GIT_TERMINAL_PROMPT=0`；
  - 缺少用户身份时注入兜底身份 `Player <no-reply@lsfstudio.top>`（不写用户配置）。
- 客户端路径判定：
  - 宽判定：`SweetPotatoClient.json` / `.git` / 顶层 `*.jar`；
  - 严格判定（环境变量 / `--client`）：git 仓库 + `--show-toplevel` 一致 + origin 指向 SweetPotatoClient。
- 环境变量 `SweetPotatoClient_PATH` 是用户级持久配置：
  - 只在确定有效时写入；
  - 与 `update.exe` 所在目录不一致时以 exe 目录为准并覆盖。
- 控制台：
  - **不要在启动/切页路径调用 `cmd.exe` / `powershell.exe`**（杀软误报）；
  - 清屏用 ANSI（VT 由启动器用 Win32 开启）；
  - 编码读 JVM 属性 `stdout.encoding` / `native.encoding`（回退 GBK）；
  - 文件夹选择器脚本必须 UTF-8 **带 BOM** 写入，选择结果写 UTF-8 文件再读取。
- 文件锁：
  - 不要在当前 JVM 运行期间覆盖它自己使用的 JDK（`lib/modules` 等）；
  - 需要更新 JDK 时用 `--deferred-git` 助手在进程退出后执行。
- 更新策略：
  - pull 固定 `--no-rebase --no-edit`；
  - 冲突只清理「上游会改到 ∩ 本地有改动」的文件；
  - 无法处理时优先只恢复 `mods/`，再兜底强制同步（`reset --hard` + `clean -fd`，不删被忽略文件）；
  - 强制同步前解锁 PCL 配置，结束后回锁。

## 6. 文档规范

- 历史版本资料放在新项目的 `docs/old-version/`，至少包含：
  - `README.md`：索引、沿革、时间线；
  - `changelog.md`：逐版本发布说明与历史问题；
  - `technical.md`：架构、流程、路径、环境变量；
  - `development-rules.md`：本文件。
- 技术文档中的路径、变量名、命令行必须与实际产物一致；
  不确定的历史细节标注「据开发记录」，不要臆造源码实现。
- 新项目（Manager）的文档不要混入旧更新器规则，旧文档明确标注适用范围。

## 7. 自测清单（发布前）

1. `update.exe --version` 输出 `VERSION` 内容；
2. 全新目录（无 Java）首次运行：能自解压运行时并启动；
3. 有系统 Java / 客户端 JDK 时不重复解压，且会清理旧 `runtime`；
4. 系统有 git → 不释放 MinGit；无 git → 释放后 `[1]` 可用；
5. `[2]` 指向测试 Release：下载 → SHA-256 校验 → 同窗口替换重启；
6. `[1]` 正常 pull、冲突清理、mods 恢复、强制同步（沙箱验证）；
7. 更新包含当前 `update.exe` 时：改名 + `update -y` 热重启成功；
8. 更新包含正在使用的 JDK 时：延迟助手完成更新并重启；
9. 中文路径 / 中文选择器不乱码；
10. `install` 在无系统 git 时能用内置 MinGit 完成 clone。
