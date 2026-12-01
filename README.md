# 桌角的我 · DeskMe

一个以本人卡通形象为主角的 Windows 桌宠。主界面只有四套换装、**逗逗她 / 摸摸头**两个互动按钮，以及默认折叠的设置。

当前发布：**v3.2.0 动作扩展版**。

![互动预览](docs/interaction-preview-v32.gif)

## 下载和安装

面向 **Windows 10 / 11，64 位 x64**。发布包已包含运行所需的 .NET 运行时，使用时不需要安装 .NET SDK、Git 或另配运行时。其他系统与架构暂未提供发布包。自包含发布方式见 [Microsoft 官方说明](https://learn.microsoft.com/en-us/dotnet/core/deploying/)。

- [打开 v3.2.0 发布页](https://github.com/fin-fine/desk-me/releases/tag/v3.2.0)
- [下载 Windows x64 运行包](https://github.com/fin-fine/desk-me/releases/download/v3.2.0/DeskMe-v3.2.0-win-x64.zip)
- [下载 SHA-256 校验文件](https://github.com/fin-fine/desk-me/releases/download/v3.2.0/SHA256SUMS.txt)
- [给豆包的安装指令](docs/INSTALL_WITH_DOUBAO.md)

最直接的用法：下载 ZIP 并校验，解压到独立文件夹，双击其中的 `DeskMe.exe`。请保留整个文件夹，包含 `Assets` 和所有运行库。

仓库提供的 [安装脚本](scripts/install.ps1) 会下载指定版本、核对 SHA-256、安装到当前用户目录并建立桌面快捷方式。默认位置为：

```text
%LOCALAPPDATA%\Programs\DeskMe\versions\v3.2.0
```

它不需要管理员权限，不添加开机启动。若旧桌宠仍在运行，先从其面板选择“退出”，再启动新版本。重新打开已运行的程序会唤出面板，不会另开一只桌宠。

## 怎么玩

直接点她也可以互动：点头部摸头，点身体轻戳；按住头部片刻会继续摸头，按住并移动则是拖动。右键、通知区域图标或再次打开程序可以进入面板。

同一种操作会根据节奏与刚才的反应变化：

- 慢慢逗，她会躲开、假躲，或反过来伸手碰鼠标。
- 短时间戳得太急，她会鼓脸；停手后自己探头。
- 鼓脸时第一次摸头先缓和，再摸一次会靠过来。
- 连续温柔摸头，第三次害羞藏脸，第五次打哈欠；停手后眯一小会儿。轻戳会惊醒，轻摸会靠过来。
- 提起时收腿，悬空久了会低头看脚。快速左右或上下反复晃动，她会先慌张，再晕乎乎地摇头。
- 晃晕后放下，会缓约 3 秒，再扶额站稳、整理衣服；摸头可以让她提前缓过来。
- 轻轻放下、快速拖动后松手、悬空久了再放下，会有不同的落地反应。普通搬动不会轻易触发眩晕。

四套造型为日常、狗耳出游、红黑古装、墨绿旗袍，每套 24 张、共 96 张透明关键帧。新增左右眩晕、扶额站稳、整理衣服、打哈欠和悬空收腿姿态。主界面仍只有两个互动按钮，没有需要照顾的数值或任务。

保留的本人原话为“干什么？”、“怎么说？”、“滚……不是，我不是这个意思”，作为对应回应组的首条。第三句整句显示，保留改口部分。其余台词仍是设计文案，动作仍属试演，不代表已经完整模拟本人习惯。

## Windows 联动

设置默认折叠，可分别开关：

| 联动 | 行为与范围 |
|---|---|
| 鼠标 | 靠近时回应；快速靠近可主动躲避。 |
| 键盘 | 判断是否有输入活动，不读取输入文字。 |
| 播放器 | 读取 Windows SMTC 会话的播放/暂停状态，不控制播放器；未提供该会话的播放器无法联动。 |
| 应用窗口 | 先点目标普通窗口，再从通知区域打开设置并勾选跟随；目标最小化或关闭后回桌角。 |
| 全屏 | 检测到全屏应用时收起，退出全屏后回来。 |
| 专注 | 暂停主动互动，恢复后继续陪伴。 |

还可以调整大小或开启点击穿透。开启穿透后，从通知区域或再次打开程序进入设置。

装扮、位置和设置保存在本机 `%LOCALAPPDATA%\DeskMe\state.json`，不会随下载自动同步到其他电脑。旧故事数据只作存档兼容，不再启动或显示。详见 [数据与隐私说明](docs/PRIVACY.md)。

## 启动后消失或退出

请按[排查说明](docs/TROUBLESHOOTING.md)收集启动参数、进程状态、退出码和相关日志。排查脚本只收集本机证据，不会自动上传报告。

另一台电脑曾报告 v3.1.0 启动后退出，目前仍待该机日志确认原因；本次动作扩展不代表已修复这一问题。

## 从源码构建

开发环境需要 Windows 和 .NET 10 SDK。在仓库根目录运行：

```powershell
dotnet run --project tests/TeaseCheck/TeaseCheck.csproj -c Release
dotnet run --project tests/DragCheck/DragCheck.csproj -c Release
dotnet publish src/DeskMe.csproj -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o artifacts/win-x64
```

WPF 发布不启用 trimming。运行 `artifacts/win-x64/DeskMe.exe`，并保留发布目录内的全部文件。

测试覆盖互动时序、晃动识别与误触、短期记忆、重复输入合并、动作中断、旧存档兼容和界面布局。本机已验证单屏 175% 缩放；不同缩放比例的多屏组合尚未遍历实测。
