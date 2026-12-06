# WindowsTopBar 架构

解决方案包含一个 WPF 应用项目。应用通过 `StartupUri` 打开主窗口，随主窗口关闭退出。XAML 定义控件和样式，窗口代码负责交互、生命周期与模块协调，系统调用由各功能模块封装。 [应用入口](src/WindowsTopBar/App.xaml) · [主窗口布局](src/WindowsTopBar/MainWindow.xaml) · [窗口代码](src/WindowsTopBar/MainWindow.xaml.cs)

## 模块职责

| 模块 | 职责 |
| --- | --- |
| `AppBar` | 主屏幕停靠、工作区、全屏层级、显示器中点偏移、最大化和左右贴靠窗口的激活 |
| `AppStatusPanel` | 给中央入口让出空间，从右向左排列放得下的完整应用图标 |
| `UsageReminder`、`UsageSystemEvents` | 连续使用计时、手动休息和恢复，处理会话和电源事件 |
| `AppearanceSettings`、`ShortcutDirectory` | 本地设置读写、快捷方式目录解析和启动 |
| `PinnedShortcuts` | 创建 `Pinned`，分别读取根目录和固定目录，监听变更并缓存目标信息 |
| `PinnedShortcutOrder` | 后台读取 `Pinned/order.json`，按文件名匹配自定义优先级，异常时保留原顺序 |
| `ShellShortcut` | 在后台 STA 解析 `.lnk` 的直接可执行目标并释放 COM 对象 |
| `ShortcutIcon` | 为固定快捷方式读取同名 `.icon.xaml` 的 `Path.Data`，后台解析、冻结几何，异常时回退首字符 |
| `ShortcutApplications`、`ShortcutWindows` | 按完整路径识别运行进程，记录最近窗口，封装窗口枚举、恢复和激活 |
| `SystemStatus`、`AudioStatus`、`SystemShortcuts` | 输入法、Wi-Fi、电池、音量，以及系统快速设置与快捷键调用 |
| `MessengerWindows` | QQ、微信进程及窗口识别，接收 Shell 闪动和前台切换事件，唤出或关闭窗口 |
| `ClashVergeTray`、`ClashVergeSettings` | 运行状态、托盘提示与配置读取，执行仪表板、TUN 和退出操作 |
| `WindowBackdrop`、`ScreenColorSampler` | 原生桌面亚克力与栏底的轻微染色 |

## 窗口与布局

- 主窗口消息钩子拦截 `WM_SYSCOMMAND` 中的 `SC_CLOSE`（比较前用 `0xFFF0` 屏蔽系统保留的低四位），阻止 Alt+F4 及同类系统关闭入口。右键菜单「退出」继续直接调用 `Close()`；`WM_CLOSE` 不拦截，保留 `Process.CloseMainWindow()` 等进程管理正常关闭路径，沿用现有资源清理流程。
- 主窗口在 `SourceInitialized` 时取得 `HwndSource` 并安装消息钩子。`AppBar` 用 `ABM_NEW` 注册，经 `ABM_QUERYPOS` 和 `ABM_SETPOS` 确定主屏顶部的停靠矩形。显示器、DPI 或工作区发生变化时重新定位，收到全屏通知时调整层级。AppBar 定位失败时回退到现有工作区，正常退出时用 `ABM_REMOVE` 释放预留空间。 [AppBar](src/WindowsTopBar/AppBar.cs)
- 顶栏高 28 DIP。快速启动贴左，其右侧的固定快捷方式每个占 33 DIP，只显示左侧空间能容纳的完整按钮。输入法、快速设置和时钟占用独立的右侧列。中央按钮按主屏幕的物理中点定位，AppBar 实际范围有偏移时换算成 DIP。动态应用图区使用中央按钮与右侧常驻区之间的空间。 [中央入口设计](docs/design/central-hub.md) · [应用区布局](src/WindowsTopBar/AppStatusPanel.cs)
- 固定按钮复用现有 `StackPanel` 与按钮模板，按中央入口左边界和系统区前的可用宽度取整；溢出的按钮折叠并显示在菜单「固定项目」，可见项目不重复。布局变化同步打开的菜单，无额外自定义布局类。
- `Pinned` 列表在后台快照阶段应用 `order.json` 优先级，根目录菜单不参与排序。数组项按完整文件名、不区分大小写匹配，重复项保留首次位置；稳定排序使未列出项目继续保持文件名顺序。图标、目标信息与条目一起移动，顶栏和溢出菜单共用同一排序结果。
- 固定按钮和溢出菜单共用 XAML 图标模板：有有效几何时显示 16 DIP 单色 `Path`，否则显示首字符，颜色继承所在控件的主题前景色。同名图标采用 XML 数据读取，不使用 `XamlReader` 创建外部对象；只接受单个 `Path` 的 `Data` 属性，禁用 DTD／外部实体，文件最多 65,536 个字符。几何在后台解析并冻结供 UI 共享；固定列表按路径、目标程序和图标源数据比较，避免因重新读取产生新的几何实例而重建未变化的按钮。
- 左键点击顶栏空白处时，AppBar 按窗口层级和工作区边界选择最大化窗口或能识别的左右贴靠窗口。右键点击空白处打开主题、亚克力、使用提醒、配置目录和退出菜单。 [窗口选择](src/WindowsTopBar/AppBar.cs) · [右键菜单](src/WindowsTopBar/MainWindow.xaml)

## 事件与刷新

| 功能 | 触发与工作 |
| --- | --- |
| 时钟 | 启动时立即更新，此后对齐到本地时间的整分钟。系统时间变化和自动唤醒时立即重新同步。 |
| 输入法 | 每 300 毫秒在后台读取前台线程的键盘布局。中文布局通过带超时的 IME 消息进一步判断中英文模式。读取失败时保留最近的显示。 |
| 系统状态与应用图标 | 每 2 秒在后台获取 Wi-Fi、音量、电池、聊天客户端运行状态及 Clash Verge 的 TUN 配置。 |
| 电池剩余时间 | `SystemStatus.ReadBattery` 复用同一次 `GetSystemPowerStatus` 返回的 `BatteryLifeTime`，仅在明确使用电池供电、未充电且有电池时格式化有效估算。`uint.MaxValue` 视为未知；按小时／分钟显示，不自行倒计时。窗口在电池悬停提示后追加估算，接电或数据不可用时移除，不增加原生调用、轮询或订阅。 |
| 音频输出名称 | `AudioStatus` 复用同一次默认多媒体输出端点查询，通过只读 `IPropertyStore` 获取 `PKEY_Device_FriendlyName`，与静音、音量一并返回。名称读取失败单独降级，不丢弃音量；属性值用 `PropVariantClear` 释放，COM 对象在后台读取结束时释放，无新增轮询或订阅。窗口仅组合「设备名称：百分比／已静音」，名称缺失时省略设备前缀。 |
| 使用提醒 | 复用 2 秒状态刷新，并根据锁屏、熄屏和睡眠事件即时更新。手动休息且经过 5 秒缓冲后，才在这个刷新周期内检查最近的键鼠活动。 |
| 快捷方式目录 | 启动和打开菜单时后台读取根目录及 `Pinned` 第一层，错误独立处理。`FileSystemWatcher` 的名称、目录和 LastWrite 事件只标记变更，复用 2 秒状态刷新合并事件。干净目录不读盘、不解析目标；固定列表不变时保留按钮。打开菜单时重新读取配置并切换监听，失败时再开菜单重试。异步读取串行执行，退出只锁定并释放监听，不等待磁盘或 COM 工作。 |
| 快捷方式图标 | 固定目录读取时尝试加载同名 `.icon.xaml`，不为根目录菜单额外读取图标。新增／修改／删除图标沿用已有监听及合并刷新；缺失或损坏的单个图标不影响其他项目，不增加轮询和事件订阅。 |
| 固定项目排序 | 仅在固定目录重新读取时尝试加载 `order.json`，无项目时跳过读取。名称、内容变化及删除沿用已有监听，不新增计时器或订阅；配置不存在、不可读或 JSON 格式错误时保留默认文件名顺序，不影响目录可用状态。应用只读配置，不自动生成或改写。 |
| 快捷方式点击 | 无运行阴影、无快捷方式进程轮询。目标在目录读取时缓存，点击才后台查询进程与窗口；按完整路径及当前会话匹配，仅查询有限进程信息，不读进程内存。最近窗口记录复用现有前台事件，最多保留 128 个句柄。前台判断与 QQ／微信共用 `MessengerWindows.InteractionForegroundWindow`：实际前台为 bar 或本进程弹窗时，回退最近的外部前台窗口。外部记录通过已有 Shell 和前台事件更新，不增设钩子或轮询。菜单保留打开前的判断结果；候选中优先选择该窗口，否则按最近使用顺序选择。 |
| 主题与栏底染色 | 主题、系统设置或 DWM 状态变化时重新应用外观。亚克力开启且系统处于常规对比度时，窗口可见期间每秒采样。栏下约一栏高的横带缩为 48 × 6 像素取平均色，采样后释放 GDI 资源。 |
| QQ 和微信提醒 | Windows Shell 的任务栏闪动信号触发提醒，窗口前台事件或状态检查识别到对应应用后停闪。 |
| 按需操作 | 快捷菜单打开时读取目录，Clash Verge 悬停时读取托盘提示或本地配置。单击 Clash Verge 按点击时的前台窗口决定唤出或关闭主面板，无双击判定计时器。快速设置定位仅在用户点击打开后做有限次尝试。 |

输入法和状态读取通过后台任务执行，每类刷新最多保留一个正在执行的读取。WPF 控件由窗口线程更新。关闭窗口时取消等待中的操作，停止计时器，解除消息钩子和事件订阅，并释放原生资源。 [窗口代码](src/WindowsTopBar/MainWindow.xaml.cs) · [屏幕采样](src/WindowsTopBar/ScreenColorSampler.cs) · [快速设置](src/WindowsTopBar/SystemShortcuts.cs)

## 系统集成边界

- QQ 和微信从托盘唤起时使用用户配置的快捷键。闪动提醒使用 Shell 窗口事件及前台状态，应用只处理客户端和窗口状态。 [聊天窗口集成](src/WindowsTopBar/MessengerWindows.cs)
- 快捷方式仅对直接 `.exe` 目标识别应用。同一程序参数不区分，文档、URL、脚本宿主和无法解析的目标走原启动方式。选中的窗口在点击时已处于前台，则用 `ShowWindowAsync(SW_MINIMIZE)` 最小化；否则恢复并申请前台焦点。拒绝操作时提示而不重新启动；没有可用窗口时让原链接处理启动或托盘唤醒。窗口关闭会取消待执行的激活等待，目录和状态任务完成后不再更新 UI。
- 快速设置使用任务栏的系统按钮，调用失败时发送 `Win+A`。识别到系统面板后尝试对齐顶栏右端下方。 [快速设置集成](src/WindowsTopBar/SystemShortcuts.cs)
- Clash Verge 的 TUN 圆点及菜单对钩读取已保存的开关，复用 2 秒状态刷新；菜单打开时同步最近状态，快捷键发送失败时不保留菜单自动切换产生的对钩状态。悬浮信息优先取系统托盘，回退到本地配置。仪表板由运行中的应用响应再次启动，菜单 TUN 操作使用其已配置的全局快捷键，菜单不提供退出操作。 [托盘集成](src/WindowsTopBar/ClashVergeTray.cs) · [配置读取](src/WindowsTopBar/ClashVergeSettings.cs)
- Clash 图标左键点击在 UI 线程保存 `InteractionForegroundWindow`，并串行执行主面板操作。在后台按现有托盘窗口获取 Clash 可执行文件及进程 ID；仅当点击时的前台属于该进程、等于其 `MainWindowHandle`、可见且未最小化时，发送 `WM_CLOSE`，由客户端自身处理关闭到托盘。其他情况沿用再次启动可执行文件唤出主面板。关闭请求失败时提示，不再补发唤出；操作前检查退出取消。右键「仪表板」始终执行唤出，不切换关闭。不增加轮询或依赖。
- Clash Verge 右键菜单、快速启动右键菜单和左键列表复用 `MessengerWindows.ForegroundWindowChanged` 事件。各菜单在 `Opened` 时记录本次打开的系统运行时刻，在 `Closed` 时移除记录；仅当外部窗口事件的产生时刻晚于本次打开、且事件窗口仍是实际前台时关闭。WinEvent 保留原生事件时间，Shell 通知使用 `GetMessageTime`，避免延迟到达的旧事件误关新菜单；32 位时刻比较处理回绕。事件过滤本进程窗口，菜单自身获取焦点不会触发关闭。不增加钩子或轮询。

## 验证

Release 构建后运行自动检查，覆盖设置、Clash Verge 配置、QQ 和微信闪动、窗口选择、使用计时、中央布局及固定快捷方式目录变更。 [验证命令](README.md#验证)

在 Windows 11 上手动检查不同缩放下的顶栏与时钟、最大化和全屏切换、正常退出后的工作区、锁屏或睡眠恢复后的计时，以及快速设置和各客户端的实际窗体行为。
