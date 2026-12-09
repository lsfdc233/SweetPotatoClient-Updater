# 旧版更新器文档（≤ v0.0.7-00731）

> 当前 WinUI Manager 文档：[../README.md](../README.md)  
> 当前技术文档：[../technical.md](../technical.md)  
> 当前开发规则：[../development-rules.md](../development-rules.md)

本目录归档 **SweetPotatoClient-Updater**（旧版 Java 更新器）的技术文档、更新日志与开发规则。

## 为什么归档

旧更新器是一个独立的 Gradle/Java 项目，产物为单文件 `update.exe`（C# 启动器 + 内嵌 jar / JDK 运行时 / MinGit），
通过 Git 管理 `SweetPotatoClient` 客户端仓库，并支持更新器自更新。

从 **SweetPotatoClient-Manager** 开始，项目改为 WinUI 3 / C# 原生实现：

- 不再使用 Git（改为仓库 API + archive 覆盖）
- 不再依赖 Java
- 不再有自解压启动器

旧项目源码目录已不存在，因此本目录依据开发过程中的对话记录、发布记录（Gitea Releases）整理，
作为 **v0.0.7-00731 及以前版本** 的历史参考，不代表新 Manager 的实现。

## 文档索引

| 文档 | 内容 |
|---|---|
| [changelog.md](changelog.md) | 逐版本更新日志（00037 → 00731，含未发布/作废版本） |
| [technical.md](technical.md) | 技术文档：架构、启动流程、客户端定位、更新/冲突/自更新流程 |
| [development-rules.md](development-rules.md) | 开发规则：版本号、构建、提交、发布、文档规范 |

## 版本概览

- 版本格式：`vMAJOR.MINOR.PATCH-BUILD`，例如 `v0.0.7-00731`
- 发布资产：`update-<tag>.exe` + `update-<tag>.exe.sha256`
- 更新器仓库：`https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient-Updater`
- 客户端仓库：`https://git.lsfstudio.top:21619/LiSFeDCo/SweetPotatoClient`

## 时间线

| 阶段 | 版本 | 关键变化 |
|---|---|---|
| 起步 | 00037 / 00038 | 客户端更新 + 自更新雏形；00038 误发为无更新逻辑的构建 |
| 自更新可用 | 00045 / 00046 | `[2]` 自更新（Release/SHA-256/热替换）；主菜单启动刷新上游 |
| 体验完善 | 00051 / 00054 / 00055 | name-status 改动类型、精确冲突提示、已同步页面、重命名/同窗口热替换 |
| 稳定性 | 00056 / 00057 / 00061 | Git 身份兜底、分叉固定 merge、update.exe 自身冲突热替换、按实际文件名重命名 |
| 运行时方案探索 | 00063 / 00670 / 00675 | 内嵌运行时、文件夹运行时、系统 Java、最终回到自解压到 `%LOCALAPPDATA%` |
| 依赖与状态 | 00714 / 00715 / 00716 | 内置 MinGit、Java 发现顺序、移除 cmd.exe/PowerShell 调用 |
| 交互与容错 | 00722 / 00730 / 00731 | path/install 选择器与严格客户端校验、mods 恢复与强制同步、JDK 锁延迟更新 |
