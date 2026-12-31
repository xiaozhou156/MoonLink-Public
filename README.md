<p align="center">
  <img src="mobile/ios/MoonLinkIcon.png" width="64" alt="月桥远程">
</p>

<h1 align="center">月桥远程 · MoonLink</h1>

<p align="center">
  用电脑或手机，连回你的 Windows 桌面。<br>
  局域网连接　·　P2P 直连　·　自建服务器中转
</p>

<p align="center">
  <strong><a href="https://xiaozhou156.github.io/MoonLink-Public/">立即体验在线演示</a></strong>
  &nbsp;·&nbsp;
  <strong><a href="https://github.com/xiaozhou156/MoonLink-Public/releases/latest">下载 Windows 通用版</a></strong>
</p>

<p align="center">
  <a href="#电脑端">电脑端</a> ·
  <a href="#手机端">手机端</a> ·
  <a href="#在线与离线演示">体验指南</a> ·
  <a href="#构建与部署">构建与部署</a>
</p>

## 电脑端

[体验 Windows 界面 ↗](https://xiaozhou156.github.io/MoonLink-Public/#desktop)　·　[安装与首次连接](docs/使用说明.md)

在「全部设备」选一台在线电脑，点「进入桌面」继续工作，或从「游戏与应用」启动远端程序。

<p align="center">
  <a href="docs/screenshots/windows.png"><picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/windows-dark.png">
    <img src="docs/screenshots/windows.png" width="100%" alt="Windows 设备页。最近连接的书房游戏主机和其他电脑的在线状态、线路与延迟">
  </picture></a>
</p>

<p align="center"><sub>Windows 0.6.0 · 截图中的设备和性能数据均为模拟值。</sub></p>

<details>
<summary><strong>查看串流工具栏和性能统计</strong></summary>

画面卡顿时，按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>Shift</kbd> + <kbd>S</kbd> 查看网络延迟、丢帧和解码耗时。用顶部工具栏切换窗口模式或断开连接。

![电脑端串流画面，顶部是操作栏，左侧显示码率、网络延迟、丢帧和解码耗时](docs/screenshots/windows-stream.png)

</details>

## 手机端

[体验手机界面 ↗](https://xiaozhou156.github.io/MoonLink-Public/#mobile)　·　[手机端说明](mobile/README.md)

在 Android 或 iPhone 上点「进入桌面」，可以直接触摸操作，也可以切到触控板模式，单指移动指针、双指滚动页面。

<p align="center">
  <a href="docs/screenshots/mobile.png"><picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/mobile-dark.png">
    <img src="docs/screenshots/mobile.png" width="32%" alt="手机端选择设备，书房工作站和游戏电脑可连接">
  </picture></a>
  <a href="docs/screenshots/mobile-quality.png"><picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/mobile-quality-dark.png">
    <img src="docs/screenshots/mobile-quality.png" width="32%" alt="手机端串流设置，可调整分辨率、帧率、码率和视频编码">
  </picture></a>
  <a href="docs/screenshots/mobile-guide.png"><picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/mobile-guide-dark.png">
    <img src="docs/screenshots/mobile-guide.png" width="32%" alt="手机端触控指南，演示鼠标操作、文字输入和退出方式">
  </picture></a>
</p>

<p align="center"><sub>手机端 0.7.1 · 设备列表、串流设置与触控指南（点击放大）</sub></p>

**横屏操作**　点「键盘」调出快捷键，点「性能」查看线路、延迟和帧率。轻点向下箭头即可收起工具栏。

![手机横屏操作 Windows 桌面，顶部为触控模式和性能统计，底部为 Esc、Ctrl、Alt 等快捷键](docs/screenshots/mobile-stream.png)

## 在线与离线演示

[在浏览器中打开月桥](https://xiaozhou156.github.io/MoonLink-Public/)，无需下载或登录。页面按屏幕大小选择界面，随时可以用顶部按钮切换。

- **电脑端**　点「书房游戏主机」的「进入桌面」，试试顶部的「性能统计」。
- **手机端**　选择「书房工作站」，转动手机横屏体验触控板和快捷键。在电脑上也能切换到手机端，点「横屏串流」直接体验。
- **分享**　点底部链接图标，复制当前电脑端或手机端的演示链接。重置后会恢复示例数据。

演示只使用模拟设备，不会连接真实电脑。请勿输入真实设备信息或 PIN。

没网时可用 [Release 中的双端离线演示包](https://github.com/xiaozhou156/MoonLink-Public/releases/latest)，完整解压后在浏览器中打开 `index.html`。开发者可参阅 [演示构建和测试](web/README.md)。

## 构建与部署

[发布页](https://github.com/xiaozhou156/MoonLink-Public/releases/latest) 提供 Windows x64 安装包、便携包、源码和 SHA-256 校验值。Windows 通用版未签名，不预设网络，也不提供公共中转服务。手机端提供源码与浏览器演示。

- **电脑互连**　在两台 Windows 10 / 11 x64 电脑上运行月桥。首次连接时，在共享端确认请求。参阅 [Windows 构建指南](docs/BUILD.md) 和 [使用说明](docs/使用说明.md)。
- **手机控制电脑**　需要自建网络和支持个人模式的 Windows 主机。请先看 [手机端说明](mobile/README.md)，再按 [Android 与 iOS 构建指南](mobile/BUILD.md) 编译。
- **自建中转**　准备一台 Linux x86-64 服务器和一台 Windows 管理电脑，按 [服务器部署指南](docs/自建服务器.md) 配置。

> 只批准自己核对过的设备。手机端构建会写入指定网络的配置，请勿公开分发生成的 APK 或 IPA。参阅 [安全与发布说明](SECURITY.md)。

### 源码与许可

[Windows 界面](src) · [串流内核](core) · [网络与服务端](link) · [移动客户端](mobile)

月桥基于 Moonlight 和 Sunshine 构建，采用 [GNU GPL v3](LICENSE)。第三方组件保留各自的版权与许可，详见 [桌面组件与来源](docs/组件与来源.md) 和 [移动组件与来源](mobile/BUILD.md)。
