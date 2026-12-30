# 月桥移动控制端的构建与测试

## 源码

使用 Python 3.9 以上和 Go 1.27.5。在仓库根目录运行下面的命令。构建脚本先复制固定版本的上游代码，再替换主界面、启动流程、身份验证、线路选择、输入和串流浮层。请单独获取上游项目及其子模块。请把签名材料和网络配置放在源码树之外。

| 组件 | 版本和用途 |
| --- | --- |
| [Moonlight Android](https://github.com/moonlight-stream/moonlight-android/tree/b48494cb96bff23d8886c4775cc4f39a1075495d) | 12.2，Android 解码、输入和音频 |
| [Moonlight iOS](https://github.com/moonlight-stream/moonlight-ios/tree/adb8372cd374f923b32e4070fb4476aedcc2618a) | 9.0.2 源码树，UIKit 播放器、VideoToolbox 和触控 |
| [moonlight-common-c](https://github.com/moonlight-stream/moonlight-common-c) | Android 固定于 `874ac9548f1bd6f095ef2b435c42cdde460e7821`，iOS 固定于 `b9260364ceec3cdf41cd617aab11a7a0bdbdbc6c`，包含各自的 ENet 和 nanors 子模块 |
| [moonlight-mobile-deps](https://github.com/moonlight-stream/moonlight-mobile-deps) | iOS 沿用上游 `setup-deps.py` 校验的 v4 依赖。Android 沿用固定源码树中的 OpenSSL 和 Opus，Java 依赖见 `app/build.gradle`。 |
| [月桥网络](../link) | 使用 Go、Pion ICE/STUN/TURN、quic-go、Coder WebSocket 等。版本和依赖校验值见 `link/go.mod`、`link/go.sum`。Android 专用网络接口适配器见 `mobile/android/netiface`。 |

客户端遵循仓库根目录的 [GPL v3](../LICENSE)。网络代码的许可见 [link/LICENSE](../link/LICENSE)。上游版权及第三方许可保留在对应目录。应用仅加载随包的本地页面，JS 层可发出有限的控制命令，串流和证书处理交由原生层完成。手机没有主机端、审批和添加成员权限。

## 安卓

安装 JDK 21、Android SDK 37、Build Tools 36 和 37、NDK 29.0.14206865，设置 `ANDROID_HOME` 和 `JAVA_HOME`。Windows 建议使用短路径。将自建服务器导出的配置 `MoonLink.network` 放到仓库外，将路径写入环境变量 `ML_PROFILE`。不要使用主机身份文件。

```powershell
git clone https://github.com/moonlight-stream/moonlight-android.git mobile/vendor/android
git -C mobile/vendor/android checkout --detach b48494cb96bff23d8886c4775cc4f39a1075495d
git -C mobile/vendor/android submodule update --init --recursive
python mobile/build-net.py arm64-v8a x86_64 armeabi-v7a
python mobile/prepare_android.py --upstream mobile/vendor/android --dest mobile/out/android --profile $env:ML_PROFILE
Set-Location mobile/out/android
.\gradlew.bat :app:assembleNonRootRelease
```

APK 位于 `app/build/outputs/apk/nonRoot/release`。用 `zipalign -P 16 -f 4` 对齐，接着用自己的 Android 签名密钥通过 `apksigner sign` 签名，再执行 `apksigner verify --verbose` 和 `zipalign -c -P 16 4` 校验。更新已安装的客户端时须使用同一签名密钥。版本号要同步修改两个平台的生成器、UI 默认值及 IPA 校验信息。

## iPhone

在 macOS 使用 Xcode 27.1 和 iPhoneOS SDK 27.1，执行 `bash mobile/build-ios.sh mobile/out/device`，输出目录需为空。公开源码不附带云端工作流。

取得本地空白模板后在本机运行下列命令。脚本验证主程序、SDL3、系统平台、包标识、资源和界面，写入配套网络的公开配置并保留可执行权限。主程序的部署目标为 16.0，预编译的 SDL3 需要 17.0。打包时按两者中的较高值设定应用最低系统版本。输出 IPA 仍需自行签名，签名时应包含 `Frameworks/SDL3.framework`。

```powershell
python mobile/finish_ipa.py MoonLink-template.ipa --profile $env:ML_PROFILE --out MoonLink-0.7.1-iOS-unsigned.ipa
```

若只改了本地页面、图标样式或配色，且没有改变原生桥接协议，可复用自行保存的匹配模板。给上面的命令加 `--refresh-ui`，即可在 Windows 本机重打未签名包，不启动 Actions。脚本只接受原始 0.7.1 空白模板，并检查原生代码和构建输入的摘要。原生播放器、网络层或编译设置变化后须重新编译。完成后仍需自行签名安装。

从归档中的 iOS 源码离线准备工程时，可以先运行 `python mobile/build-net.py ios`，然后用 `python mobile/prepare_ios.py --upstream mobile/vendor/ios --dest mobile/out/ios` 生成工程，在输出目录运行 `python3 setup-deps.py` 获取并校验依赖，按 `build-ios.sh` 中的 Xcode 参数打包。Windows 下 `--check` 仅检查生成的工程源码，不编译真机程序。

## 本机测试

```powershell
python mobile/bundle.py --preview mobile/out/preview.html
python -m pip install playwright
python -m playwright install chromium webkit
python mobile/tests/ui_test.py
python mobile/tests/check_release.py --windows MoonLink-0.6.0-Win-x64.zip --apk MoonLink-0.7.1-Android.apk --ipa MoonLink-0.7.1-iOS-unsigned.ipa
Set-Location link
go test -tags moonlinktest -count=1 ./...
```

- 预览模式仅使用演示设备和模拟桌面。正式客户端不打包演示脚本。界面测试通过本地事件检查入网、画质、搜索、切换主题、证书变化、取消连接和断开操作。预览页在 Chromium 和 WebKit 下各检查四个窗口尺寸，验证统计条与上下两排按键的间距及键盘收起后的恢复。
- 验证原生串流界面时，分别先打开「键盘」和先打开「性能」，再打开另一项。检查辅助按键、输入框、收起和断开操作。切换触摸模式，折叠并展开工具栏，使输入法候选栏变高或变矮。统计应整行显示，空间紧张时优先保留延迟和帧率。收起键盘后应自动恢复完整统计，不应改变串流画面的缩放或统计开关状态。
- 网络测试覆盖本人设备的控制指令边界、回环地址、直连、两种中转及撤销。不要在默认测试中注入真实网络的测试授权或管理凭据。
- `mobile/tests/MobileHost.cs` 只可在专门的 `HOST_FIXTURE` 和 `TEST_MESH` 测试构建中使用。隔离测试使用一次性身份、回环信令和不同的串流端口。安卓模拟器需使用 `--fixture` 构建测试网络库及测试应用。正式包使用单独的输出目录和正式网络库。
