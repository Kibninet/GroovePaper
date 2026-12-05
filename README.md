# 唱片小组件

<img src="windows/Assets/GroovePaper-logo.png" width="88" alt="GroovePaper">

## Windows 10 / 11

Windows x64 有两个下载包。升级时先从右键菜单退出旧版，再用新包里的程序覆盖原来的 `GroovePaper.exe`。保留原路径和文件名，任务栏快捷方式和开机自启可以继续使用。

- 轻量版 `GroovePaper-1.9.3-Windows-x64-Lite.zip`，解压后运行 `GroovePaper.exe`。使用系统已有的 [.NET 8 Windows Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0)。
- 独立版 `GroovePaper-1.9.3-Windows-x64.exe`，随包携带 .NET 和 WPF 运行库，双击即可运行。覆盖安装时把下载的文件改名为 `GroovePaper.exe`。

已发布版本可在 [GitHub Releases](https://github.com/Kibninet/GroovePaper/releases) 下载。

- 专辑封面铺满唱片外圈，银灰同心环保留中心孔和孔沿阴影，贴边时可透出桌面。
- 右键菜单里的「开机自启」可让小组件随 Windows 登录启动。开关状态以系统的启动项为准；换了位置或升级后，会自动改成当前这份程序。
- 手动启动和开机自启都从 320 个 Windows 逻辑像素开始。玻璃 Logo 开场以 [Glass Reveal](https://glass.lr-luorui.cn/) 为参考，按原导出动画的 68 帧在本地绘制矢量轮廓。亚克力板向下展开时，唱片或暂停封面同步落入，底部的小号刻字随即淡出。Windows 关闭动画效果时直接显示播放器。
- 亚克力板随 Windows 应用浅色或深色模式和强调色变化。右键「亚克力颜色」可指定并保存面板颜色，开场 Logo 使用相应的互补色。
- 拖到屏幕任一边缘松手，唱片会贴边，亚克力面板和投影渐隐。默认只留半张唱片和一行透明底的当前歌词。鼠标靠近唱片后，歌名、前后歌词、播放控件和本机次数会浮出。右键可隐藏歌词或关闭吸附。
- 贴边后，右键选「贴边歌词位置 → 拖动调整」，拖住歌词上方的「拖动歌词」，松手即保存。四条边分别记住位置。菜单中的「恢复默认」只重置当前边，歌词会回到唱片旁。
- 拖动右下角或按住 Ctrl 滚动鼠标滚轮可缩放，贴边时也能用滚轮。歌词字号随盘面同比缩放，歌词按屏幕可用空间排行。窗口边长支持 96–1440 个 Windows 逻辑像素，最大尺寸受当前屏幕可用空间限制。
- 点击唱片或波形暂停，封面随即下滑。点击封面恢复播放。
- 播放时，鼠标移入卡片可切歌或打开歌词。换歌时旧唱片抽出，新唱片再进场，贴边时沿所贴边缘进出。暂停或贴边时也可右键切歌。
- 抓住唱片朝所贴的屏幕边缘拖一下并松手，可以切到下一首。亚克力状态下朝最近的屏幕边缘拖动也可切歌。拖卡片空白处可以移动和吸附。
- 当前网易云曲目有专辑 ID 时，右键「播放该专辑」会打开网易云音乐并播放该专辑。
- 点击歌名，正在播放的整张唱片跨在亚克力侧边继续转，歌手、歌名和时间沿另一侧竖排。网易云可从本地队列预览最多五首。QQ 音乐已在运行且向 Windows 无障碍接口暴露了播放队列时，会按正在播放的曲名和歌手定位并显示后续曲目。未取得队列时显示可用的「上一首」和「下一首」。点空白或按 Esc 收起。
- 点击队列唱片会通过现有会话在后台切歌。确认选中曲目后，旧唱片滑开，选中的唱片从叠放位置移到最前面继续旋转。切换过程中会核对每一首的位置，顺序变化时停止，并在唱片栏显示结果。
- 歌词随进度逐行滚动，当前行在中间高亮。网易云优先用歌曲 ID 取歌词，其他来源在显示歌词时自动按曲名、歌手、专辑和时长匹配时间戳歌词。右键可打开本地 LRC。
- 在右键菜单「歌词颜色」中可自定义颜色或恢复默认，悬浮和贴边歌词共用这一设置。
- 本机收听次数从新版开始记录。每次实际播放满 30 秒计一次。不到 60 秒的曲目，播放满一半计一次。暂停时间和拖动跳过的时长不计入。

## 播放与计时

应用读取 Windows 系统媒体会话。QQ 音乐、Spotify、Apple Music、酷狗、酷我和浏览器等播放器上报的曲名、封面、进度和播放控制均可接入。右键「音乐来源」可以自动跟随或指定一个当前可用的播放器。Windows 网易云音乐桌面端还通过本地播放事件同步播放、暂停、恢复和拖动进度，从本地播放队列读取歌手、总时长和专辑封面。播放事件读取参考 [dsh-cloudmusic-player](https://github.com/jx70/dsh-cloudmusic-player)。播放器缺少实时进度或总时长时，对应位置显示 `−:−−`。

封面以播放器上报的图为准，缺失时尝试用网易云公开曲库匹配。跨平台歌词会查询 [LRCLIB](https://lrclib.net/) 和网易云。查询只使用曲目元数据。

切歌优先调用当前播放器的系统媒体会话，确认曲目更新后才算完成。网易云没有系统媒体会话或会话拒绝切歌时，可以使用它的默认全局快捷键 `Ctrl+Alt+←/→`。快捷键需要在网易云设置中启用，切歌时可把网易云留在后台。没有系统媒体会话时，播放和暂停使用网易云的 `Ctrl+Alt+P`。

完整卡片使用亚克力、柔和投影和 IBM Plex Mono 字体。暂停时封面从圆弧展开到整个卡片，恢复播放时收回。

## 源码构建

```powershell
dotnet publish ./windows/GroovePaper.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o ./dist/windows-release
dotnet publish ./windows/GroovePaper.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -o ./dist/windows-release-lite
Compress-Archive -Path ./dist/windows-release-lite/GroovePaper.exe -DestinationPath ./dist/GroovePaper-1.9.3-Windows-x64-Lite.zip -CompressionLevel Optimal
```

Windows 构建需要 .NET 8 SDK。字体许可见 `shared/IBM-Plex-OFL.txt`。
