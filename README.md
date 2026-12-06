# Native build

本目录是 SweetPotatoClient-Manager 的 Compose Desktop 原生重构版本。

## 技术栈

- JDK 21
- Kotlin 2.5.0
- Compose Multiplatform 1.13.0
- Miuix 0.9.4
- Gradle 9.6

## 开发运行

```powershell
.\gradlew.bat run
```

## 打包

```powershell
.\gradlew.bat dist
```

产物：

- `..\SweetPotatoClient-Manager.exe`：单文件 exe，直接替换旧版
- `dist\SweetPotatoClient-Manager-v0.1.0-01001.exe`：Release 副本

exe 使用现有单文件启动器嵌入 fat jar、精简 JRE 和 MinGit；
新 Manager 不再启动 WebUI、HTTP 服务或浏览器。

## 当前功能

- 原生 Miuix 界面：总览、客户端、更新器、配置、路径、运行日志
- 客户端 Git 状态、检查更新、更新预览和二次确认
- options.txt 更新前备份、更新后强制恢复
- PCL 配置解锁/回锁
- Manager Release 检查、下载、SHA-256 校验和热替换
- SweetPotatoClient_PlayerName、官方 Mojang 皮肤头像、欢迎语
- Git 内置身份使用玩家名
- 安装/选择已有客户端、写入用户环境变量

## 注意

当前构建直接替换旧 WebUI 版本，不再生成 `update.exe` 兼容副本。
