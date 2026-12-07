# SweetPotatoClient-Manager

SweetPotatoClient 的 Windows 原生 Manager，WinUI 3 / C#/.NET。

**不使用 Git，不依赖 Java，不再有 WebUI、Gradle 或自解压启动器。**

## 运行要求

- Windows 10 1809+，x64
- [Windows App Runtime 1.8 x64](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads)
- .NET 已自包含，无需安装 .NET

## 配置

启动器首次启动时会在程序目录创建：

```text
Config/config.yaml
```

示例：

```yaml
playerName: LiSFeDCo_
clientPath: D:\minecraft\.minecraft\versions\SweetPotatoClient
repository: https://git.lsfstudio.top:21619/api/v1/repos/LiSFeDCo/SweetPotatoClient
branch: main
```

玩家名、客户端目录都从这里读取；不再使用 `SweetPotatoClient_*` 环境变量。

## 客户端安装

不调用 `git clone`：

1. 请求仓库 API 获取最新提交哈希
2. 下载该提交的 archive zip
3. 解压到客户端目录
4. 写入客户端根目录 `version.txt`（只记录提交哈希）
5. 把客户端路径保存到 `Config/config.yaml`

## 客户端更新

1. 读取客户端 `version.txt` 中的本地哈希
2. 请求仓库最新提交哈希
3. 请求 compare API 获取落后提交和文件变更
4. 按提交展示：
   - 提交号 / 标题
   - 提交消息
   - 新增、修改、删除、重命名文件
5. 用户确认后按变更下载 raw 文件、删除旧文件
6. 更新 `version.txt`
7. `options.txt` 更新前备份、更新后恢复
8. PCL 配置自动解锁/回锁

## 旧 Git 客户端兼容

识别到已有 Git 客户端时：

1. 从 `.git/HEAD` 读取当前提交哈希
2. 写入客户端根目录 `version.txt`
3. 删除客户端 `.git`
4. 删除旧 `SweetPotatoClient_PATH` / `_Git_PATH` / `_Java_PATH` / `_PlayerName` 环境变量
5. 写入 `Config/config.yaml`

## 构建

```powershell
dotnet build -c Release -r win-x64
```

运行：

```powershell
.\bin\Release\net10.0-windows10.0.19041.0\win-x64\SweetPotatoClient-Manager.exe
```

发布：

```powershell
.\publish.ps1
```

生成 Manager 自更新 zip：

```powershell
.\publish.ps1 -Zip
```

## 实测

- 发布：约 114 MB / 234 文件
- 启动：约 1.6–2.3 秒
- 形态：多文件目录
- UI：WinUI 3 NavigationView / Fluent / Mica
- 无 Git / Java / JRE / Gradle / WebUI

## 已知限制

- archive 安装依赖仓库服务端生成大 zip，首次安装可能较慢
- Manager 自更新要求 Release 提供根目录含 exe 的 WinUI zip；当前线上旧 Release 没有该资产
- 未做代码签名
- 大仓库安装需要足够磁盘空间
