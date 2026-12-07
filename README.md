# SweetPotatoClient-Manager

SweetPotatoClient 的 Windows 原生 Manager，使用 **WinUI 3 / Windows App SDK / C#/.NET**。

Java + Compose + Miuix 版本已从主分支移除，保留在 Git 历史中，可随时回滚。

## 运行要求

- Windows 10 1809 或更高版本，x64
- [Windows App Runtime 1.8 x64](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads)
- 不需要单独安装 .NET：项目使用 .NET self-contained 发布
- 全新安装客户端需要客户端内置 Git 或系统 Git

## 构建

```powershell
dotnet build -c Release -r win-x64
```

运行：

```powershell
.\bin\Release\net10.0-windows10.0.19041.0\win-x64\SweetPotatoClient-Manager.exe
```

发布多文件目录：

```powershell
.\publish.ps1
```

输出：

```text
dist\SweetPotatoClient-Manager\
```

生成可用于 Manager 自更新的 zip：

```powershell
.\publish.ps1 -Zip
```

## 实测

- 发布体积：**114.23 MB / 234 个文件**
- 启动：**约 1.7–2.3 秒**
- 形态：多文件目录，不是单文件 exe
- UI：WinUI 3 NavigationView、Fluent、Mica、原生 ContentDialog/InfoBar/ProgressBar
- 部署：Windows App SDK 框架依赖 + .NET 自包含

## 功能

- 原生导航：总览、客户端、更新器、配置、路径、运行日志、安装页
- 玩家名 `SweetPotatoClient_PlayerName`
- Mojang 官方皮肤头像
- 客户端路径、Git 分支/提交/上游状态
- 客户端更新预览、二次确认、进度与日志
- Git pull / 强制同步
- `options.txt` 更新前备份、更新后恢复
- PCL 配置自动解锁/回锁
- 选择已有客户端、安装客户端、写入用户环境变量
- Manager Release 检查
- WinUI 目录 zip 下载与替换助手
- 完整日志写入 `%LOCALAPPDATA%\SweetPotatoClient-Manager\manager.log`

## 更新方式

WinUI 版本是目录发布，Manager 自更新要求 Release 提供：

```text
SweetPotatoClient-Manager-<tag>.zip
  └─ SweetPotatoClient-Manager.exe
  └─ ...其余运行文件
```

zip 根目录必须直接包含 exe。当前旧 Release 是单文件 exe，因此自更新按钮会在没有 WinUI zip 资产时禁用。

## 已知限制

- 尚未内置 MinGit；全新安装依赖系统 Git
- 尚未做代码签名
- 尚未在全新空目录完成安装 clone 回归
- Windows App Runtime 1.8 是外部依赖

## 回滚

Java/Compose 版本仍在 Git 历史中：

```powershell
git log --oneline
git revert <winui-commit>
```
