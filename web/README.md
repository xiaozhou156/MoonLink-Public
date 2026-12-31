# 月桥在线演示

[打开演示](https://xiaozhou156.github.io/MoonLink-Public/) · [电脑端](https://xiaozhou156.github.io/MoonLink-Public/#desktop) · [手机端](https://xiaozhou156.github.io/MoonLink-Public/#mobile)

页面只展示模拟设备。桌面视图来自 `src/index.html`，手机视图由 `mobile/bundle.py` 以预览模式生成。页面把设置保留在内存里，重置、切换设备类型或刷新时清空。浏览器只需加载静态文件，演示不调用 MoonLink 服务，也不会连接真实设备。

## 构建

使用 Python 3.9 或更新版本，在仓库根目录执行以下命令。输出目录需要为空，不存在的目录会自动创建。

```sh
python web/build.py build/site
python web/build.py --offline build/offline
```

- `build/site` 是静态站点，所有页面共用一张背景图。可通过 `python -m http.server 8000 --bind 127.0.0.1 --directory build/site` 在本机预览。GitHub Pages 使用独立的 `gh-pages` 分支，根目录只包含这套生成文件和 `.nojekyll`。部署到其他域名时，请同步调整页面链接与 `build.py` 中的图片来源限制。
- `build/offline` 可压缩为离线包。解压后打开 `index.html` 切换两端，或直接使用包含内嵌背景图的 `desktop.html` 或 `mobile.html`。

## 检查交互

测试需要 Playwright。默认使用 Chromium，也可用 `--browser` 指定本机的 Chromium 或 Edge 可执行文件，或通过 `--engine webkit` 测试 WebKit。网址需以斜杠结尾。

```sh
python -m pip install playwright
python -m playwright install chromium webkit
python web/test_demo.py build/offline
python web/test_demo.py https://xiaozhou156.github.io/MoonLink-Public/
python web/test_demo.py https://xiaozhou156.github.io/MoonLink-Public/ --engine webkit
```

测试覆盖设备切换、模拟串流、键盘和统计面板、旋转、重置、全屏及两个直达链接，并检查是否发起了站点以外的请求。
