# 从源码构建月桥远程

以下路径相对于仓库根目录。依赖中的子模块源码已经包含在仓库中，可以直接构建。

## 构建

在 Windows x64 上使用 Visual Studio 2022 的 x64 开发人员 PowerShell。安装 Go 1.27.5、Python 3.10 或更高版本、MSVC、Windows SDK、.NET Framework 4.8 和 Qt 6.12.0 的 MSVC 2022 x64 套件，确保 `qmake`、`nmake`、`curl.exe`、`cl.exe` 可用。Qt 需要 Core、Gui、Network、Svg。选用较短、不含空格的工作路径。测试用 MSVC 14.44 与 Windows SDK 10.0.26100.0。

```powershell
$env:CL = "/utf-8 /MP6"
.\Build-MoonLink.ps1
.\Build-Installer.ps1
```

公开版只构建通用客户端，必须使用空的输出目录。请在运行时导入自己的网络配置。

构建脚本校验并使用官方 Windows 开发库、运行库、WebView2 SDK 和 Sunshine 官方 MSI。打包主机组件只读取 MSI 的表和内嵌文件，不执行安装动作。安装器构建使用 SHA-256 固定的 WiX 工具集。首次构建要访问 GitHub、NuGet 和 Go 模块仓库。Go 依赖由 `link/go.mod` 与 `link/go.sum` 固定并校验。`core/libs/windows` 按需展开。已包含上游子模块源码和编译好的语言资源，修改翻译时请用 Qt 的 lrelease 更新对应文件。项目目录外无需安装 Moonlight。

- `build/setup/MoonLink-Setup-0.6.0-x64.msi` 是安装包，在当前用户下安装月桥，支持 Windows 的修复和卸载。
- `dist/MoonLinkNet.exe` 在本地管道收发命令，为每次会话建立设备身份验证、直连与加密中转。`build/hub` 包含 Linux x86-64 服务、systemd 单元、反向代理示例与依赖许可。见 [自建服务器](自建服务器.md)。
- `dist/MoonLink.exe` 是桌面入口。分发整个未用过的 `dist` 目录。
- `dist/Moonlight/MoonLinkCore.exe` 提供串流、SDL 输入、设备发现、配对与本机能力检测。无参数运行只返回提示。`portable.dat` 与便携资料保留原路径。
- `build/MoonLink-preview.html` 是不连接任何设备的本地交互演示。
- `-BuildDir`、`-OutDir`、`-SdkDir`、`-ArchiveDir` 可以指定构建、发布、WebView2 SDK、归档缓存目录。离线构建需提前备好 `deps.zip`、`combined.zip`、`Sunshine-Windows-AMD64-installer.msi`、`wix.3.14.1.zip` 和解压后的 WebView2 包。`-PackageOnly` 仅适用于 C++ 内核及其依赖均未改动的情况。
- 单独导出网页可运行 `.\src\export.ps1 -Destination .\MoonLink-preview.html`。

## 代码位置

| 模块 | 文件 |
| --- | --- |
| HTML、样式、状态与事件 | `src/index.html` |
| Windows 窗口、原生标题栏按钮与缩放 | `src/Window.cs` |
| 月桥组网、首次授权、设备身份与网络组件生命周期 | `src/Network.cs`、`link/cmd/moonlink-link` |
| 连接协商、流量转发和服务器 | `link/node.go`、`link/route.go`、`link/bridge.go`、`link/hub.go`、`link/cmd/moonlink-hub` |
| Tailscale 兼容模式、命令行选项与本地配置 | `src/Engine.cs`、`src/Preferences.cs` |
| 内核进程、事件传递、取消 | `src/Bridge.cs`、`core/app/moonbridge.h` |
| 原生叠加绘制和输入 | `core/app/streaming/video/moonhud.h`、`core/app/streaming/moontoolbar.inl` |
| 渲染器与输入接线 | `core/app/streaming/session.cpp`、`core/app/streaming/video` |
| 本机被控生命周期、授权与提示 | `src/Hosting.cs`、`src/HostRuntime.cs`、`src/SunshineApi.cs`、`src/ShareNotice.cs` |
| 组件提取、MSI 文件清单与安装界面 | `tools/prepare_host.py`、`tools/windows_msi.py`、`packaging/manifest.py`、`packaging/MoonLink.wxs` |
| 上游子模块与控制器数据 | `core/moonlight-common-c`、`core/qmdnsengine`、`core/h264bitstream`、`core/app/SDL_GameControllerDB` |

## 验证

使用 Python 3.10 或更新的版本以及本机 WebView2。浏览器测试需要安装 Python 的 playwright 包和 Microsoft Edge。用刚构建、未运行过的发布目录执行以下命令。

```powershell
Push-Location .\link
go mod verify
go vet ./...
go test -count=1 ./...
Pop-Location
.\tests\Check.ps1 -NativeHud -Browser
.\tests\CheckWindow.ps1
python -X utf8 .\tests\CheckInstaller.py .\build\setup\MoonLink-Setup-0.6.0-x64.msi .\dist
.\tests\CheckHost.ps1 -Video
.\tests\CheckTwoWay.ps1
.\tests\CheckMesh.ps1
.\tests\CheckMesh.ps1 -Personal
```

脚本在 `build/verify-*` 下创建隔离副本。`Library.py` 验证便携偏好、主机与应用变更、手柄映射。`Loopback.py` 启动仅绑定 127.0.0.1 的未配对测试服务，验证 PIN、取消、错误与可见窗口。`SelfTest.cs` 核对内核支持的串流选项。`Caption.py` 测试两套主题、五档缩放和三种窗口宽度。`NativeHudTest.cpp` 检查实际操作栏的鼠标、触控、快捷键及图层。`NativeStartupTest.cpp` 在 Windows 下用 SDL 验证窗口化、无边框全屏和独占全屏的首帧遮挡、异常超时、输入与窗口边框恢复。`CheckWindow.ps1` 在单独的 WebView2 配置中加载正式版 `MoonLink.exe`，模拟点击按钮上下边缘并断言 Windows 的实际窗口状态。测试目录可能含临时身份，勿分发。

`CheckInstaller.py` 通过只读 MSI 表、Cabinet 逐文件校验和不执行安装的条件检查验证安装包。`HostPage.py` 覆盖离线界面，包括配对、权限和只读模式。`CheckHost.ps1` 编译仅绑定 `127.0.0.1:53689` 的测试版，使用独立凭据并强制关闭输入和声音，验证真实 Sunshine 的同意、拒绝、错误 PIN、重启和授权管理。`-Video` 会在本机回环播放当前桌面。`CheckTwoWay.ps1` 使用两个独立 WebView2 及串流内核实例，分别发起和接收配对并轮流串流。两个测试共用一个本机端口，应顺序运行。仅在有可用显示器且没有其他 Sunshine 或 Apollo 运行的测试电脑上运行。

`CheckMesh.ps1` 使用两个本机 WebView2 窗口、两套临时身份、本地服务器、真实串流内核和仅回环的内置 Sunshine。测试入网自动待机、手动关闭、进程重启和断网恢复、拒绝、首次授权、已授权直连、暂停和恢复、移除后重新授权、反向串流、视频字节、共享提示和托盘断开。测试专用构建可屏蔽 ICE 候选，验证真实的超时回退，不会改动系统或云防火墙。该测试转发本机桌面，强制关闭输入和音频，只允许回环地址。三个有被控端的测试须依次运行。

`go test ./...` 默认只使用本机测试服务，覆盖设备身份、入网、直连、TURN、HTTPS、切换线路与撤权。`go run ./cmd/check <配置文件>` 在 `link` 下运行，使用临时身份验证指定的服务器，并测试 STUN。公网测试需显式选择，常规构建和测试无需网络管理员的密钥。

`CheckMesh.ps1 -Personal` 另测个人网络。临时设备使用专门生成的本机网络，入网后两个方向均首次串流，全程监测确认弹窗和 PIN。测试还覆盖配对前后的暂停、重启保留、恢复、共享端断开、用户移除及网络重连。两端共用一个桌面，因此测试器轮流使用编码器，测试配置强制关闭输入与音频。

正式构建不定义 `HOST_FIXTURE`、`TEST_HOST_WINDOW`、`TEST_MESH`、`TEST_WINDOW` 或 `moonlinktest`。独立联网模式下，Sunshine 及其管理接口只监听本机回环地址。转发组件只开放串流协议需要的端口，排除管理 API。客户端将网络身份和授权关联用 Windows DPAPI 当前用户模式保存。只有兼容模式才使用经网卡核对的 Tailscale 地址。前端无法读取管理密码或独立联网模式的内部 PIN。

`tests/VideoFrameCheck.h` 用于可选的本机视频帧回归。用独立构建目录，编译时追加 `/DMOONLINK_FRAME_CHECK` 到 `$env:CL`。在该测试版的 `Moonlight` 目录中以 `osd-preview` 运行 `MoonLinkCore.exe`，可设置 `MOONLINK_WALLPAPER` 指向 `src/lake.png`。检查返回码为 0，并检查展开和收起两种画面 `rendered-frame.png` 和 `rendered-dock.png`。此模式用本地构造的 YUV 帧检查 SDL 叠加和收起后的画面，不与远端配对。正式构建不定义这个宏。

实际串流体验还需两台获授权的设备联调。请分别检查跨网打洞、HTTPS 中转、视频编解码、键鼠及手柄、HDR、全屏切换、断开和恢复。
