# 在另一台电脑上用豆包安装

适用 Windows 10 / 11 x64。以下指令用于安装已经发布的程序，不要求豆包重新生成项目。

把下面整段发给豆包：

```text
请帮我在这台 Windows 电脑上安装“桌角的我”桌宠 v3.1.0。

官方仓库：https://github.com/fin-fine/desk-me
指定发布页：https://github.com/fin-fine/desk-me/releases/tag/v3.1.0
运行包：https://github.com/fin-fine/desk-me/releases/download/v3.1.0/DeskMe-v3.1.0-win-x64.zip
校验文件：https://github.com/fin-fine/desk-me/releases/download/v3.1.0/SHA256SUMS.txt

先确认系统是 Windows 10/11、x64，然后下载这两个发布文件，核对运行包的 SHA-256；校验不一致或下载失败时停止并告诉我原因。

使用官方仓库 scripts/install.ps1 的安装步骤，或执行同等的本地步骤：校验后把运行包完整解压到当前用户的 %LOCALAPPDATA%\Programs\DeskMe\versions\v3.1.0，保留所有文件，在桌面建立“桌角的我”快捷方式，指向 DeskMe.exe，工作目录设为它所在的文件夹，最后启动。

这是包含 .NET 运行时的发布包，不用重新编译，也不用另装 .NET SDK、Git 或开发环境。不修改 %LOCALAPPDATA%\DeskMe 中已有的存档，不设置开机自启；如旧版正在运行，提醒我先从桌宠面板退出。

如果你不能操作这台电脑，请明确说明，并给我可复制到 PowerShell 的安装步骤，不要声称已经安装。不要索要 GitHub 密码或令牌；遇到 Windows 安全确认窗口时让我手动确认，不关闭安全保护，不更改系统级执行策略，不使用未知镜像或直接执行未检查的远程脚本。
```

公开发布包不需要登录 GitHub。安装结果应是一个桌面快捷方式和可启动的桌宠；装扮与设置在新电脑上独立保存。

## 手动核对下载文件

在 PowerShell 中运行以下命令，替换 ZIP 的实际下载路径，然后与 `SHA256SUMS.txt` 中同名文件的哈希比较：

```powershell
Get-FileHash -LiteralPath "C:\实际下载目录\DeskMe-v3.1.0-win-x64.zip" -Algorithm SHA256
```

校验一致后解压整个 ZIP，再运行 `DeskMe.exe`。仅移动 EXE 会丢失动画或运行库。

## 使用仓库内的安装脚本

先将固定版本中的 [install.ps1](https://github.com/fin-fine/desk-me/blob/v3.1.0/scripts/install.ps1) 保存到本机，并查看脚本。脚本使用 GitHub 发布包与校验文件，默认无需参数。若当前 PowerShell 允许本地脚本运行，可以在脚本所在目录执行：

```powershell
.\install.ps1
```

脚本默认安装到当前用户目录、建立桌面快捷方式并启动桌宠。`-NoLaunch` 可只安装，`-NoShortcut` 可不创建快捷方式。若系统阻止运行脚本，可以使用上面的手动解压方式，无需调整系统级策略。

源码构建只面向开发时使用；普通安装直接下载 Release 中的 ZIP。
