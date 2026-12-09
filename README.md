# SweetPotatoClient-Manager

SweetPotatoClient 的 Windows 原生 Manager，WinUI 3 / C#/.NET。

**不使用 Git 可执行文件，不依赖 Java，不使用 WebUI、Gradle 或自解压启动器。**

客户端安装与更新使用项目内置的最小 **Git smart HTTP v2 fetch** 实现：

```text
ls-refs
→ 协商 have
→ 下载 packfile（side-band-64k）
→ 解析 commit/tree/blob 与 ofs/ref delta
→ 写入工作区
```

不创建 `.git` 对象库，只保留轻量：

```text
.sweetpotato/manifest.json
.sweetpotato/trees/*.tree
version.txt
```

## 运行要求

- Windows 10 1809+，x64
- .NET 与 Windows App SDK 1.8 均已自包含，无需额外安装运行时
- 首次安装/恢复需要下载仓库 pack；客户端仓库约 2.3 GB

## 首次启动

检测不到 `config.yaml` 时，会弹窗询问：

- 玩家名
- 客户端目录

配置位置优先使用程序目录：

```text
Config/config.yaml
```

安装在 `C:\Program Files` 等不可写目录时自动回退到：

```text
%LOCALAPPDATA%\SweetPotatoClient-Manager\Config\config.yaml
```

## Git 流式安装与更新

### 安装

1. `GET /info/refs?service=git-upload-pack` 发现 protocol v2
2. `ls-refs` 获取 `refs/heads/main`
3. `fetch` 请求 `want <latest>`、`deepen 1`，下载 shallow pack
4. 解析 pack，重建 commit → tree → blob
5. 写入空客户端目录
6. 写 `version.txt` 和 `.sweetpotato/manifest.json`

### 增量更新

1. 读取 `.sweetpotato/manifest.json` 的当前 commit/tree/文件清单
2. `ls-refs` 获取最新 commit
3. `fetch` 发送 `want <latest>`、`have <local>`、`shallow <local>`
4. 只下载变更对象的 pack
5. 用 tree 缓存解析未变更子树
6. 对比新旧清单，写入/删除/重命名文件
7. 更新 manifest 和 `version.txt`

相比 archive zip：

- 不下载完整 zip
- 不把完整 zip 解压到临时目录再复制
- pack 通过 HTTP 流式读取
- 增量更新只传输变更对象

### 旧版兼容

- 检测到客户端 `.git`：读取 HEAD 哈希，写 `version.txt`，删除 `.git` 和旧环境变量
- 没有 manifest 的旧客户端：首次更新会回退到完整 Git 快照建立 manifest
- `version.txt` 缺失/损坏：提示后从上游完整 Git 快照恢复

更新/恢复仍会备份并恢复 `options.txt`，并自动解锁/回锁 PCL 配置。

## Windows 原生通知

已接入：

- 安装首版本开始/完成/失败
- 客户端更新开始/完成/失败
- 客户端恢复开始/完成/失败
- 发现 Manager 更新
- Manager 下载开始/完成/失败

通知失败只写日志，不阻断主流程。

## 构建安装包

```powershell
.\build-installer.ps1
```

脚本会自动：

1. 读取 `VERSION`
2. 同步修改 Inno 的 `MyAppVersion`
3. 构建自包含程序目录
4. 签名应用 exe
5. Inno Setup 7 编译安装包
6. 签名安装包

输出：

```text
神秘红薯管理器.exe
```

安装目录：

```text
C:\Program Files\神秘红薯管理器
```

Inno `[Files]` 使用目录通配；新增文件/子目录会自动打包。

## 签名

- 自签名证书：`CN=LiSFeDCo_`
- PFX/密码在 `signing/`，已被 git 忽略
- 应用和安装包均签名
- 其他玩家电脑默认仍可能显示未知发布者

## 文档

- [docs/README.md](docs/README.md)：文档索引
- [docs/technical.md](docs/technical.md)：Git 协议、pack 解析、安装/更新、构建
- [docs/changelog.md](docs/changelog.md)：当前版本更新日志
- [docs/development-rules.md](docs/development-rules.md)：开发/构建/发布规则
- [docs/handoff.md](docs/handoff.md)：当前状态与交接
- [docs/old-version/README.md](docs/old-version/README.md)：≤ v0.0.7-00731 旧更新器

## 当前版本

```text
v0.2.3-02202
```

- 客户端安装/更新：内置 Git smart HTTP v2 fetch
- 无 Git 可执行文件、无 `.git`
- 轻量 `.sweetpotato` manifest/tree 缓存
- 安装包自带 .NET + Windows App SDK
- 启动默认页：总览
- 深色可滚动更新弹窗
- 安装版配置自动回退 LocalAppData
