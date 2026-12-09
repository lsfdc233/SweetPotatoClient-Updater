# SweetPotatoClient-Manager

SweetPotatoClient 的 Windows 原生 Manager，WinUI 3 / C#/.NET。

**不使用 Git，不依赖 Java，不再有 WebUI、Gradle 或自解压启动器。**

## 运行要求

- Windows 10 1809+，x64
- .NET 与 Windows App SDK 1.8 均已自包含，无需额外安装运行时

> v0.2.2-02202 起安装包自带 Windows App SDK 运行时，不再要求用户安装 Windows App Runtime 1.8。

## 首次启动

检测不到 `config.yaml` 时，会弹窗询问：

- 玩家名
- 客户端目录

保存后正常进入主界面。

配置位置优先使用程序目录：

```text
Config/config.yaml
```

安装在 `C:\Program Files` 等不可写目录时自动回退到：

```text
%LOCALAPPDATA%\SweetPotatoClient-Manager\Config\config.yaml
```

这样安装版能够正常保存玩家名，路径页面也不会因权限失败。

## 版本检测与恢复

启动时：

1. 如果客户端存在 `.git`，读取 HEAD 哈希，写入 `version.txt`，删除 `.git` 和旧环境变量
2. 如果 `version.txt` 缺失或内容不是 40 位提交哈希，提示：

```text
无法获取客户端版本
将从上游重新拉取客户端文件
```

确认后：

- 备份 `options.txt`
- 下载最新 archive 覆盖客户端
- 恢复 `options.txt`
- 写入新的 `version.txt`

## 客户端安装与更新

安装：

1. 请求仓库 API 获取最新提交哈希
2. 下载 archive zip
3. 解压到客户端目录
4. 写入 `version.txt`

更新：

1. 比较本地/远程哈希
2. compare API 获取落后提交和文件变更
3. 深色可滚动弹窗展示提交标题、消息、文件变更
4. 确认后下载 raw 文件、删除旧文件、写入新哈希
5. `options.txt` 备份/恢复，PCL 解锁/回锁

## Windows 原生通知

以下操作会发送 Windows 原生通知：

- 开始/完成安装首版本客户端
- 开始/完成/失败更新客户端
- 发现 Manager 更新
- 开始/完成 Manager 下载
- 客户端版本恢复

如果系统未注册通知能力，会记录日志并继续执行，不影响主流程。

## 构建安装包

```powershell
.\build-installer.ps1
```

脚本会自动：

1. 读取 `VERSION`
2. 同步修改 `SweetPotatoClient-Manager.iss` 的 `MyAppVersion`
3. 构建程序目录
4. 签名应用 exe
5. 用 Inno Setup 7 生成 `神秘红薯管理器.exe`
6. 对安装 exe 签名

前置：

- Inno Setup 7：`D:\lsfdc\IDE\Inno Setup 7\ISCC.exe`
- Windows SDK signtool
- `signing\create-cert.ps1` 首次运行生成自签名 PFX

安装默认目录：

```text
C:\Program Files\神秘红薯管理器
```

## Inno 文件清单

`[Files]` 使用目录通配：

```iss
Source: "...\dist\SweetPotatoClient-Manager\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
```

新增页面、DLL、子目录会自动打包，不再需要逐文件追加。

## 图标与签名

- 应用/安装包图标：`icon.ico`
- 自签名证书：`CN=LiSFeDCo_`
- 有效期：3 年
- 签名对象：应用 exe、安装包
- PFX/密码：`signing/`，已被 `.gitignore` 排除

注意：自签名证书在其他玩家电脑上默认仍不受信任；用户已明确接受该限制。

## 文档

- [docs/README.md](docs/README.md)：文档索引与源码地图
- [docs/technical.md](docs/technical.md)：架构、启动、安装/更新/恢复、签名与安装包
- [docs/changelog.md](docs/changelog.md)：v0.0.8-00802 → 当前版本
- [docs/development-rules.md](docs/development-rules.md)：当前开发/构建/发布规则
- [docs/handoff.md](docs/handoff.md)：当前状态与交接
- [docs/old-version/README.md](docs/old-version/README.md)：≤ v0.0.7-00731 旧 Java 更新器

## 当前版本

```text
v0.2.2-02202
```

- 启动默认页：总览
- 更新弹窗：深色块、自动换行、垂直滚动
- 安装版配置：自动回退到 `%LOCALAPPDATA%`
- 通知：Windows App SDK AppNotificationManager
- 运行库：.NET + Windows App SDK 1.8 全部自包含
- 不再需要用户安装 Windows App Runtime 1.8
