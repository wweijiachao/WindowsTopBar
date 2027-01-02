# Windows Top Bar

Windows 11 上的轻量悬浮工具。主图标显示使用时间和聊天提醒，展开后可快速启动应用、切换窗口、查看系统状态。屏幕顶部的刘海时钟可显示电量、Codex 工作状态和剩余额度。

[快速开始](#快速开始) · [日常操作](#使用) · [Codex 接入](#codex-状态与额度) · [配置](#配置) · [登录自启](#登录自启) · [从源码构建](#构建与运行)

## 快速开始

1. 在 [GitHub Releases](https://github.com/wweijiachao/WindowsTopBar/releases) 选择 Windows x64 安装包。完整版自带运行时，精简版（`-lite.zip`）需要 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0)。
2. 将 ZIP 完整解压到固定目录，双击 `WindowsTopBar.exe`。升级前右键主图标选择「退出」，再覆盖原目录的程序文件。配置保存在 `%LOCALAPPDATA%\WindowsTopBar`。
3. 将鼠标移到主图标上，单击三角展开。右键主图标可以调整外观、提醒和顶部时钟，也可以直接查看 Codex 额度。

### v1.3.0 新增

- **Codex 状态与额度**。刘海支持多会话工作计数、完成和中断提示。可右键查看 5 小时与每周额度，也可按自定义阈值接收低额度提醒。
- **置顶窗口避让**。贴图等置顶窗口遮挡时钟时，刘海会平滑横移。遮挡减少后，刘海会逐步向屏幕中央靠拢。

## 使用

首次启动时，主屏幕顶部中央显示时钟，下方是一个 36 × 36 DIP 的置顶图标。悬浮窗不预留桌面空间，不显示在任务栏和 Alt+Tab 列表中。

| 操作 | 效果 |
| --- | --- |
| 鼠标移到主图标上 | 显示三角按钮，并提示聊天应用、使用时间或休息状态 |
| 单击三角 | 展开或立即收起。展开后鼠标移出，默认 3 秒后自动收起 |
| 左键单击主图标 | 显示 QQ 或微信提醒时唤回对应应用。显示计时图标时查看使用状态或选择「开始休息」 |
| 按住左键拖动 | 从图标、三角或展开区域拖动整个组件，松开后记住主图标的位置 |
| 右键单击主图标 | 切换主题、半透明背景、使用提醒、低电量提醒、顶部时钟、全屏自动隐藏、自动收起，查看 Codex 额度，打开配置文件目录或退出 |

**低电量提醒**默认开启。电池供电且电量偏低时，顶部刘海加宽，在时间旁显示填充式电池和百分比。刘海临时隐藏时，提醒随刘海隐藏。关闭顶部时钟后，提醒回到收起的悬浮窗。默认 20% 及以下为橙色，10% 及以下为红色。展开时电量仍在主图标左侧，沿用边框进度样式和高对比度设置。接电时取消提醒。右键主图标关闭提醒后，展开仍可查看电量。

**自动收起**默认开启。鼠标移回时取消倒计时。按住拖动、操作悬浮窗菜单或全屏隐藏期间不会自动收起。操作结束或恢复显示时，如果鼠标仍在窗外，重新开始倒计时。右键主图标取消勾选「自动收起」后，可一直保持展开，直到再次点击三角。

**临时固定电量**。开启顶部时钟后，展开悬浮窗，左键单击电池即可在刘海中固定电量，再次单击取消。接电和使用电池时均可固定。充电时显示绿色电池和闪电，达到充电保护上限后恢复普通颜色并保留百分比。拔掉电源或重启程序会取消固定。低电量提醒独立生效，取消固定后仍可能显示橙色或红色提醒。

### 顶部时钟与刘海动画

顶部时钟以深色刘海显示 24 小时制时间，鼠标点击直接穿透。鼠标靠近时刘海向上收回，离开约 500 毫秒后弹出。全屏隐藏与恢复立即生效。若已保存的悬浮窗或展开面板挡住时钟，时钟会向旁边让位。右键主图标进入「顶部时钟」，可分别切换显示、鼠标避让、置顶窗口避让和主屏全屏隐藏。时钟与悬浮窗的全屏开关相互独立。

**置顶窗口避让**默认开启。主屏顶部的其他置顶窗口（如贴图）与刘海持续重叠约 200 毫秒时，刘海平滑移到最靠近屏幕中央的可用位置，预留 8 DIP 间距。两侧等距时优先左侧，没有足够空间时保持原位。移开部分贴图后，若中央仍被遮挡，刘海会在当前一侧寻找更靠近中央的空位，目标位置稳定约 500 毫秒后再移动。原位置空出约 500 毫秒后恢复。带有 `WS_EX_TRANSPARENT` 样式的窗口会被忽略，包括部分开启鼠标穿透的贴图。其他窗口按矩形判断，透明区域也可能被计入。关闭此项不影响刘海对自身悬浮窗和面板的避让。

排查刘海未回中时，可在启动进程时临时设置环境变量 `WINDOWSTOPBAR_CLOCK_DIAGNOSTICS=1`。默认不开启。诊断日志位于 `%LOCALAPPDATA%\WindowsTopBar\clock-avoidance.log`，记录避让原因、位置、相关窗口的进程名、类名、矩形和样式，不读取窗口标题或画面。日志仅保存在本机，约 1 MiB 时轮换并保留一份备份。普通启动不再记录。

**刘海动画**包括电量伸缩、鼠标避让和置顶窗口避让。右键主图标 →「顶部时钟」→「动画速度」可选择关闭、缓慢、标准或快速。标准速度下横向展开约 380 毫秒，收起约 300 毫秒。鼠标避让时向上收回约 150 毫秒，恢复约 320 毫秒。置顶窗口避让时，刘海横移约 250 毫秒，向中央靠拢约 320 毫秒，完全回中约 380 毫秒。回弹幅度会根据可用空间收小。三种动画共用速度和弹性设置，确认遮挡和等待恢复的时间固定。

开启顶部时钟后，选择同一菜单中的「预览刘海动画」。在「电池配色」中可模拟普通 80%、充电中 80%、低电量 17% 和严重低电量 5%。预览使用固定示例值，方便直接比较颜色。「布局与动画」中的「左侧提示」显示 ⭐。「同时显示」和「全部收起」可检查双侧进出效果。「连续切换」依次演示左侧、双侧、右侧、左侧。「完整播放」同时展开两侧，停留两秒再收起。两种自动播放都会在结束时恢复真实状态。手动选择其他状态可中断播放，点击「恢复真实状态」、关闭预览面板或按 Esc 可结束模拟。

## Codex 状态与额度

右键主图标，在「顶部时钟」中勾选「显示顶部时钟」。按需要选择功能。

| 功能 | 操作 | 需要准备 |
| --- | --- | --- |
| 查看真实额度 | 右键主图标或展开后的电池区域 →「查看 Codex 额度」 | 本机可用的 Codex CLI 和已登录账号，无需 Hook |
| 显示工作、完成和中断状态 | 在本地 Codex 会话提交任务 | 配置并信任命令 Hook |
| 自动提醒低额度 | 任务结束或手动中断后自动检测 | 已信任的 Hook 和可查询额度的 Codex CLI |
| 预览动画 | 右键主图标 →「顶部时钟」→「预览刘海动画」 | 使用模拟数据，无需登录或配置 Hook |

### 工作状态与 Hook

跨项目使用建议采用[用户级配置](docs/design/codex-status-checks.md#用户级配置)。只在一个项目中使用时可选[项目配置](docs/design/codex-status-checks.md#项目配置)。请勿在两处重复注册。

1. 将顶栏放在固定目录。按配置示例合并 `UserPromptSubmit`、`Stop`、`Interrupt` 和 `SessionEnd` 四个事件，命令指向该目录下的 `WindowsTopBar.exe --codex-hook`。
2. 在 Codex 的 Hooks 设置中核对路径、参数和来源，信任这四条命令。新开一个本地 Codex 对话提交任务，查看刘海左侧的图标。
3. 如需停用，移除这四条顶栏命令，保留其他 Hook。升级时保持安装路径和参数不变，通常无需重新配置。

只有向本机发送这些事件的会话才能计入。普通聊天和云端任务可能没有本地事件。顶栏仅提取事件名、会话和轮次标识，不保存提示词或回答。

提交请求时左侧图标开始旋转，多个会话同时工作时右侧显示数量。正常结束时绿勾保留原数量约 2 秒，手动中断时灰色停止图标显示约 1.2 秒。绿勾表示观察到匹配的轮次结束信号，无法验证任务结果。只统计顶栏运行期间收到的事件，重启不补录。失败提示目前仅供预览。

### 手动查看额度

右键选择「查看 Codex 额度」后，顶栏通过本机 Codex CLI 读取默认账号的额度。查询会访问 Codex 服务，无需提交模型任务。刘海先显示 `5h`，再显示 `week`，每项停留 1.5 秒，右出左入。正常为绿色，低额度按配置显示琥珀色或红色，紧随其后显示距离重置的时间。仅返回一个有效周期时只显示该项。查看期间不闪烁，播放结束后恢复最新任务状态。

主动查看与自动提醒共用内存缓存。上次成功查询距今不足 5 分钟且已知周期均未重置时直接展示。其余情况会先显示旋转图标再展示结果。查询过程中重复点击会复用请求，播放时再次点击会重新播放。查询失败显示灰色仪表和 `--%`，可再次点击重试。重启顶栏会清空缓存。

如果菜单呈灰色，请先启用顶部时钟。若反复出现 `--%`，请检查 Codex 是否已登录。顶栏优先使用桌面应用内置的 `codex.exe`，找不到时再从 `PATH` 中查找。查询结果对应默认账号的 Codex 额度，无法区分同一额度组内的各个模型。

### 自动低额度提醒

接入 Hook 后，真实任务结束或手动中断会触发自动检测。自动查询至少间隔 5 分钟，多次请求合并，空闲时不轮询。主动查看发起或复用的查询成功后，自动检测从完成时重新计算 5 分钟间隔。

5 小时（`5h`）和每周（`week`）共用[配置文件](#配置)中的 `LowCodexQuotaThreshold` 和 `CriticalCodexQuotaThreshold` 两档阈值，默认剩余额度 ≤20% 时显示琥珀色提醒，≤10% 时显示红色。两者同时偏低时显示剩余比例更低的一项，同值优先 `5h`。任务与结果提示优先。额度提醒展开后平滑闪烁 3 次，再保持常亮，到时自动收起。关闭动画时直接常亮。

| 提醒 | 本周期首次进入该档 | 后续任务结束或中断后仍在该档 |
| --- | --- | --- |
| 琥珀色 | 15 秒 | 5 秒 |
| 红色 | 30 秒 | 10 秒 |

空闲时不会定时重复提醒。额度重置、恢复或数据失效时提前收起。CLI 不可用或查询失败时隐藏额度，工作状态照常显示。仅使用最近一次查询结果，其他设备上的消耗或账号切换要等下次查询才会反映。

### 模拟预览

在「顶部时钟 → 预览刘海动画」中可直接试用模拟数据。选择「工作 3 项」后，图标每次顺时针旋转 60°，停留后继续。数字可选「图标右侧」或「右下角标」，单任务隐藏数字，超过 9 项显示 `9+`。勾选「同时显示电池」可检查双侧间距。模拟期间仍接收真实事件，恢复时显示最新状态。

选择「完成 1 项」后，绿色描边对钩保留完成前的数字，工作图标回来时才更新。例如 3 项任务完成 1 项，刘海依次显示工作图标和 3、对钩和 3、工作图标和 2。「全部完成」在对钩提示后收起。「手动停止」和「任务失败」立即更新数量。「播放多任务演示」依次演示工作、完成一项、手动停止一项和全部完成，随后恢复真实状态。播放时切换数字位置不会打断演示，预览选项不写入配置。

选择「5h 额度 18%」或「week 额度 5%」，仪表左侧显示额度周期，右侧显示剩余百分比。前者为琥珀色，后者为红色。「双窗口低额度」模拟 5 小时剩余 8%、每周剩余 16%，只显示剩余比例较低的 `5h` 和 `8%`。提醒收起前再次点击同一按钮，可预览较短的后续提醒。

**主动查看 Codex 额度 · 模拟**位于「顶部时钟 → 预览刘海动画」。先选换页动画、重置时间和单项停留时长，再点样例。默认「右出左入」，旧内容向右滑出，新内容从左侧滑入。选择「左出左入」可让旧内容从左侧退出。「淡入淡出」保留原有换页效果。切换选项后再点同一样例即可对比。

两个百分比分别代表 `5h` 和 `week`，使用默认阈值，正常显示绿色。默认仅低额度时显示重置时间，每项停留 1.5 秒。还可选 1、2、3 秒，切换动画另计。下表以「严重 68% / 8%」为例。

| 重置时间 | 刘海依次显示 |
| --- | --- |
| 不显示 | 5h 68% → week 8% |
| 每项后显示 | 5h 68% → 5h 1小时25分 → week 8% → week 2天4小时 |
| 仅低额度时显示 | 5h 68% → week 8% → week 2天4小时 |

「加载后成功」先播放工作图标，再显示 68% 和 8%。「加载后失败」显示灰色仪表和 `--%`。点击其他样例会替换当前播放，播放结束后恢复最新真实状态。预览面板中的按钮只播放模拟数据，选项不会写入配置。查看真实额度请使用主图标右键菜单。

## 全屏与消息提醒

**全屏自动隐藏**默认开启。前台应用在悬浮窗所在屏幕全屏时，图标和阴影一起隐藏。退出全屏或切到普通窗口后，悬浮窗自动恢复原来的位置和展开状态。隐藏期间继续计时和接收聊天提醒。普通最大化或其他屏幕全屏时保持显示。右键主图标取消勾选「全屏自动隐藏」即可关闭此功能。

程序根据前台窗口的实际显示区域判断全屏。某些游戏或播放器的窗口尺寸与画面不一致时，可能无法识别。窗口变化事件漏报时，通常会在下一次两秒状态刷新时纠正。

收起时，QQ 或微信触发 Windows 任务栏闪动后，主图标换成对应应用并闪烁。右键主图标可关闭「收起时消息图标闪烁」。关闭后仍会切换图标，展开栏仍按原规则闪烁。两者都有提醒时优先显示最近一次。切到该应用或退出客户端后，显示另一条提醒或恢复计时图标。提醒仅依赖系统闪动信号，不读取聊天内容或未读数。客户端没有触发闪动时，图标不会切换。

亮屏且已解锁的时间都计入本轮，包括阅读等无需操作键鼠的时段。默认到 60 分钟显示半实心圆，90 分钟起显示琥珀色实心圆。休息中显示暂停标记，5 秒缓冲后的键鼠活动开启新一轮。锁屏、熄屏或睡眠会中断计时。关闭使用提醒时计时图标为空心圆，聊天提醒仍然生效。详见[入口设计](docs/design/central-hub.md)。

Alt+F4 不会退出。请右键选择「退出」，进程管理工具也可以通过 `WM_CLOSE` 正常关闭窗口。

## 展开后的操作

默认向右展开，右边放不下且左边更宽时改向左侧。三角始终位于主图标右侧，朝向指示展开或收起方向。紧贴右边缘时，主图标临时左移给三角留出空间，收起并移开鼠标后恢复原位。展开宽度跟随快捷方式、正在运行的应用和系统状态变化。点击「快速启动」前的竖线可唤回最大化窗口或左右贴靠窗口。

- **快速启动与固定按钮**。左键点击「快速启动 ▾」展开菜单，再点一次收起。根目录第一层的 `.lnk` 和 `.url` 显示在菜单中。应用自动创建英文子目录 `Pinned`，移入快捷方式即固定，移回根目录即取消固定；默认按文件名排序，固定项目可通过 `Pinned/order.json` 自定义顺序，不读取更深的子目录。固定按钮横排在快速启动右侧，每个宽 33 DIP，显示文件名（不含扩展名）的首个字符，英文小写转大写，悬停显示完整名称。右键可选择「打开快速启动目录」或「打开固定目录（Pinned）」。不提供拖动排序或应用内固定管理。
- **固定区域与刷新**。优先显示排在前面的完整按钮，溢出项目进入「快速启动 → 固定项目」，可见项目不重复列出。首次展开时后台读取，展开期间每 2 秒合并处理目录变更。每次打开菜单立即请求后台重读。
- **启动与切换窗口**。直接指向 `.exe` 的 `.lnk` 在点击时检查进程和窗口，不显示运行阴影，也不定时查询快捷方式对应的进程。未运行时启动；已有可用窗口但不在前台时，恢复并切到前台，效果类似 Alt+Tab；该应用已在前台时，最小化当前窗口。多窗口应用优先处理实际前台窗口，否则选择最近使用的窗口。普通菜单与「固定项目」采用相同行为，菜单以打开前的前台应用为判断依据。没有可用窗口时执行原快捷方式，由应用处理启动或托盘恢复；系统拒绝操作时提示，不因此重复启动，也不设置永久置顶。

点击导致顶栏或其菜单获得焦点时，沿用 QQ／微信的处理方式，根据此前的外部前台窗口判断是否最小化。

同一 `.exe` 的参数、文档和浏览器配置按同一个应用处理。`.url`、文档、脚本／Explorer 等已知宿主及无法解析的快捷方式保留原启动行为。间接启动器和权限不足的进程可能无法可靠识别。

- **日期、时间与系统状态**。开启顶部时钟时，展开面板末尾分两行显示月日和英文星期缩写（如 `12/28`、`MON`）。顶部时钟临时隐藏时仍显示日期，关闭顶部时钟后改为显示 `HH:mm`。悬停约 500 毫秒可查看完整中文日期和星期。Wi-Fi、音量和电池每 2 秒刷新。点击 Wi-Fi 或音量可打开快速设置。展开后左键单击电池切换刘海电量固定状态，按住可拖动，右键打开与主图标相同的设置菜单。能读取时，Wi-Fi 显示已连接网络的 SSID。电池内显示整数电量，整个轮廓从左向右按电量比例高亮，剩余部分用淡色显示，悬停可查看完整百分比。充电时边框变绿，右侧显示闪电，数字保持主题文字色。无电池时隐藏该项。识别到系统快速设置面板后，优先放在悬浮窗下方，下方不足时尝试上方，两侧都放不下时保留系统位置。
- **电池剩余时间**。使用电池供电且系统提供有效估算时，电池悬停提示显示「电池 65% · 预计剩余 3 小时 20 分钟」。不足一分钟显示「不足 1 分钟」，不显示秒数；接通电源、充电、电源状态不明或估算不可用时省略剩余时间。直接使用 Windows 估算并沿用 2 秒状态刷新，不自行预测或倒计时，数值可能随负载变化。
- **音频输出**。音量图标悬停显示系统默认多媒体输出设备名称和音量，例如「耳机 (HONOR Earbuds 4)：31%」，静音时显示「设备名称：已静音」。名称沿用 Windows 提供的显示名，设备切换后随现有 2 秒后台刷新更新；名称读取失败时仅显示百分比或「已静音」，不加「音量」前缀。应用单独指定的输出设备不在此处反映。
- **QQ 和微信**。展开时主图标显示计时状态，已运行的客户端各自显示图标，有提醒的图标持续闪动。展开和收起均保留提醒。点击可唤回窗口，主窗口已在前台时再次点击会调用客户端自己的关闭行为。从托盘唤起使用配置中的快捷键。
- **Clash Verge**。客户端运行时显示随顶栏主题变色的猫头图标。右下角的圆点表示已保存的 TUN 开关为开启，状态每 2 秒刷新。悬停可查看版本、系统代理、TUN 和当前订阅。左键单击唤出主面板，主面板已在前台时再次单击，会调用客户端自身的关闭行为，将面板关闭到托盘；无单独的双击动作。右键可选择「仪表板」或「TUN」，其中「仪表板」始终用于打开面板，TUN 前的对钩表示已保存的开关为开启，沿用每 2 秒的状态刷新。

如果两侧都放不下常驻按钮，展开区域会临时向屏幕内侧平移。工作区仍然太窄时只缩放功能区。收起后主图标回到原位，重启后默认收起。

主图标的使用状态菜单和右键设置菜单、快速启动的左右键菜单、Clash Verge 右键菜单，在点击菜单外部或切换到其他应用时关闭。菜单打开期间暂停自动收起。

### 固定快捷方式排序

在 `Pinned` 中创建 UTF-8 编码的 `order.json`，数组项使用快捷方式的完整文件名（含 `.lnk` 或 `.url`）：

```json
[
  "ChatGPT.lnk",
  "浏览器.lnk",
  "微信.lnk"
]
```

固定按钮按列表顺序从左到右排列，靠前的项目优先留在顶栏；溢出项目按相同顺序进入「固定项目」。名称匹配不区分大小写，重复名称只取第一次，不存在的文件以及空项忽略。未列出的快捷方式追加到末尾并按文件名排序。配置缺失、无法读取或格式错误时回退文件名排序，根目录菜单不受影响。移动数组中的行即可调整顺序，无需改快捷方式名称或同名矢量图标。

修改、删除或重命名 `order.json` 会沿用现有目录监听自动刷新，也可重新打开快速启动菜单立即读取。应用不自动改写排序文件，不增加计时器或空闲读盘。

### 固定快捷方式矢量图标

在 `Pinned` 中为快捷方式放入同名的 `.icon.xaml` 文件，即可用单色矢量图标替代首字符；名称不包含快捷方式原扩展名：

```text
Pinned/
  ChatGPT.lnk
  ChatGPT.icon.xaml
  微信.lnk
```

此时 ChatGPT 显示矢量图标，微信继续显示「微」。图标同时用于固定按钮和菜单「固定项目」，统一缩放至 16 DIP，并跟随主题前景色。改名、修改或删除图标后按现有目录刷新机制更新；缺失、格式错误或不支持的图标会退回首字符，快捷方式仍可正常启动。

格式是单个填充式 WPF `Path`，只读取 `Data` 属性：

```xml
<Path xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
      Data="M 2,2 L 14,2 L 14,14 L 2,14 Z" />
```

不加载完整 XAML 界面、属性元素、SVG 或多色图形；颜色和大小由顶栏模板决定，文件中的其他属性不执行。仅在目录加载／变化时后台读取和解析，不增加计时器。仓库提供 [ChatGPT.icon.xaml](assets/shortcut-icons/ChatGPT.icon.xaml) 示例，其几何路径由 [Simple Icons v15.0.0 的 OpenAI 图标](https://github.com/simple-icons/simple-icons/blob/15.0.0/icons/openai.svg) 转换，源项目采用 CC0-1.0；使用时复制到快捷方式旁，无运行时网络请求或新增依赖。


## 配置

右键单击图标，选择「打开配置文件目录」可打开 `%LOCALAPPDATA%\WindowsTopBar`。应用从其中的 `settings.json` 读取配置。文件缺失时使用默认值，首次通过菜单打开配置目录时会生成默认配置文件。

拖动结束后，应用将主图标左上角的桌面像素坐标单独保存到 `position.json`，支持负坐标。位置文件缺失、损坏或坐标已不在任何显示器上时，窗口回到主屏顶部中央。要恢复默认位置，可在退出后将该文件改名，再启动应用。

| 配置项                          | 默认值          | 用途                                  |
| ---------------------------- | ------------ | ----------------------------------- |
| `Theme`                      | `System`     | 跟随 Windows 主题，也可设为 `Light` 或 `Dark` |
| `AcrylicEnabled`             | `true`       | 控制「半透明背景」，沿用旧版配置名 |
| `ShortcutFolder`             | `Shortcuts`  | 快捷方式目录，支持绝对路径和相对于配置文件目录的路径          |
| `QqOpenShortcut`             | `Ctrl+Alt+X` | 从托盘唤起 QQ                            |
| `WeChatOpenShortcut`         | `Ctrl+Alt+W` | 从托盘唤起微信                             |
| `UsageReminderEnabled`       | `true`       | 启用连续计时和图标提醒，可右键单击图标切换 |
| `CollapsedMessengerFlashEnabled` | `true` | 收起时闪烁显示 QQ 或微信提醒，支持热更新 |
| `TopClockEnabled` | `true` | 在主屏顶部显示时钟 |
| `TopClockAnimationSpeed` | `1` | 刘海动画倍率，0 关闭，范围 0.25～3。缓慢、标准、快速分别为 0.75、1、1.5 |
| `TopClockAnimationBounce` | `0.25` | 刘海回弹强度，范围 0～0.4，0 为平滑伸缩 |
| `TopClockHideNearPointer` | `true` | 鼠标靠近时隐藏时钟 |
| `TopClockAvoidTopmost` | `true` | 刘海横向避让主屏顶部的其他置顶窗口 |
| `TopClockHideOnFullscreen` | `true` | 主屏前台应用全屏时隐藏时钟 |
| `AutoHideOnFullscreen`       | `true`       | 当前屏幕的前台应用全屏时隐藏悬浮窗 |
| `AutoCollapseEnabled`        | `true`       | 展开后鼠标移出时自动收起，可右键切换 |
| `LowBatteryReminderEnabled`  | `true`       | 在顶部刘海显示低电量提醒，关闭顶部时钟时改由悬浮窗显示，可右键切换 |
| `LowBatteryThreshold`        | `20`         | 橙色提醒的电量百分比上限，最大为 100 |
| `CriticalBatteryThreshold`   | `10`         | 红色提醒的电量百分比上限，至少为 1，须低于橙色阈值 |
| `LowCodexQuotaThreshold` | `20` | Codex 琥珀色提醒的剩余百分比上限，最高为 100 |
| `CriticalCodexQuotaThreshold` | `10` | Codex 红色提醒的剩余百分比上限，至少为 1，须低于琥珀色阈值 |
| `AutoCollapseDelaySeconds`   | `3`          | 自动收起延迟，单位为秒。填写正整数，保存后按新时长重新倒计时 |
| `UsageReminderFirstMinutes`  | `60`         | 首次提醒的累计分钟数                          |
| `UsageReminderSecondMinutes` | `90`         | 再次提醒的累计分钟数，需大于首次                    |

右键菜单中的设置改动会立即保存。深浅主题均使用无边框圆角和相同的轻阴影。「主题 → 半透明背景」开启时底色约为 94% 不透明度，关闭时使用实色。旧版亚克力开关的值继续生效，背景不再模糊桌面。高对比度模式使用系统实色和描边，隐藏阴影。

**直接编辑配置无需重启。** 保存 `settings.json` 后，应用等待约 300 毫秒再读取主题、半透明背景、顶部时钟、全屏自动隐藏、自动收起、低电量提醒和使用提醒设置。比如将 `AutoCollapseDelaySeconds` 改为 `5`，正在进行的倒计时会从 5 秒重新开始。改动快捷方式目录时，展开状态下会刷新列表，收起状态下等下次展开再读取。

从右键菜单打开配置文件目录时，程序会补齐缺失的 Codex 阈值。保存后约 300 毫秒内按仍有效的缓存额度重新判断，无需额外联网。两项均填写整数，不加百分号。数值无效时两项一起回退到 20 和 10。预览面板始终使用默认阈值，方便对比颜色。

修改提醒时点会按本轮已用时间重新判断图标。关闭使用提醒会结束本轮计时，重新开启后从零开始。运行时遇到文件暂时不可读、JSON 格式错误、无效延迟或无效提醒时点，保留上一次有效设置，修正后再次保存即可。启动时无效延迟回退到 3 秒，无效提醒时点回退至 60 和 90 分钟。

## 登录自启

打开 Windows「任务计划程序」，在「任务计划程序库」中创建或查看 `WindowsTopBar` 任务。

1. 在「常规」中选择「只在用户登录时运行」，使用普通权限。
2. 在「触发器」中选择当前账户「登录时」，延迟留空。
3. 在「操作」中选择「启动程序」，指向 Release 目录的 `WindowsTopBar.exe`。
4. 在「设置」中关闭运行时限，让悬浮窗保持运行。

可在「任务计划程序库」中禁用任务来关闭登录自启。

## 构建与运行

在 Windows 11 上安装 .NET 10 SDK，然后在仓库根目录构建并启动 Release 版本。重新构建前，右键单击悬浮图标并选择「退出」。从旧版升级时，请先从原顶栏空白处右键退出，让 Windows 释放预留空间。 [下载 .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0)

```powershell
$branch = git branch --show-current
dotnet build WindowsTopBar.slnx -c Release --artifacts-path "artifacts/$branch"
if ($LASTEXITCODE -ne 0) { throw "Release 构建失败" }
& "artifacts/$branch/bin/WindowsTopBar/release/WindowsTopBar.exe"
```

各分支的 Release 分别存放在 `artifacts/<分支名>`。有现成的 Release 目录时，可用 .NET 10 Windows 桌面运行时直接双击其中的 `WindowsTopBar.exe`。复制到其他目录时请随 EXE 保留配套文件。

## Release 打包

在 Windows 上安装 Python 3.10+、Git 和 .NET 10 SDK。先提交需要发布的修改，再在该提交上创建带说明的版本标签。以下示例使用 v1.3.0，打包已有标签时跳过第一行。

```powershell
git tag -a v1.3.0 -m "WindowsTopBar 1.3.0"
python scripts/package_release.py
```

脚本使用 Python 标准库，按自身位置定位仓库。自动读取当前提交上的 tag，检查工作区干净（包括未跟踪文件，忽略的构建产物除外），再通过进程管理尝试正常关闭 WindowsTopBar，5 秒内未退出则结束该应用进程。脚本不切换提交、不创建或推送标签、不修改用户配置、不自动启动发布程序。

同时发布 Windows x64 完整版和精简版。完整版自带 .NET 10 运行时，精简版需要用户安装 .NET 10 Desktop Runtime (x64)。两种包都将卫星语言资源限制为 `zh-Hans`，默认语言资源仍保留。脚本临时使用官方 NuGet 源，首次发布可能需要联网下载运行时，不修改全局 NuGet 配置。

`v1.3.0` 的输出目录结构见下方。ZIP 根目录直接包含可运行文件。

```text
artifacts/releases/v1.3.0/
  full/
  lite/
  WindowsTopBar-v1.3.0-win-x64.zip
  WindowsTopBar-v1.3.0-win-x64-lite.zip
```

当前提交没有标签时脚本会报错。多个标签指向当前提交时可执行 `python scripts/package_release.py --tag v1.3.0`。标签需能用作 Windows 目录名（字母、数字、点、下划线、连字符，且非保留名称）。每次用独立临时目录发布，全部发布和压缩成功后才替换该 tag 的既有输出，避免失败时压缩旧文件。替换最终目录期间若有文件占用或磁盘错误，需处理后重新运行。请勿从版本输出目录启动程序后同时重新打包。

解压 ZIP 后由用户手动验证运行、界面和系统集成，再将两个 ZIP 上传到该 tag 对应的 GitHub Release。仅执行脚本不会发布到 GitHub。

脚本的纯逻辑检查可运行 `python -m unittest discover -s tests -p test_package_release.py`，只使用临时文件和模拟发布，不启动或关闭应用、不调用桌面接口。

## 验证

[Codex 状态接入与验证](docs/design/codex-status-checks.md)包含用户级和项目级 Hook 配置、离线检查、可选的只读额度查询和桌面端手动验证。早期独立探针仅用于数据源调查。

在仓库根目录构建 Release 后，可单独运行不操作桌面的逻辑检查：

```powershell
$dll = (Resolve-Path "artifacts/$(git branch --show-current)/bin/WindowsTopBar/release/WindowsTopBar.dll").Path
dotnet run --artifacts-path artifacts/verification/ClockTemplateChecks --file tests/ClockTemplateChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/CodexQuotaChecks --file tests/CodexQuotaChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/FloatingLayoutChecks --file tests/FloatingLayoutChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/FloatingPositionChecks --file tests/FloatingPositionChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/UsageReminderChecks --file tests/UsageReminderChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/SettingsChecks --file tests/SettingsChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/SettingsWatcherChecks --file tests/SettingsWatcherChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/ClashDashboardChecks --file tests/ClashDashboardChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/AutoCollapseChecks --file tests/AutoCollapseChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/FullscreenChecks --file tests/FullscreenChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/MessengerReminderChecks --file tests/MessengerReminderChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/MenuDismissalChecks --file tests/MenuDismissalChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/ShortcutSelectionChecks --file tests/ShortcutSelectionChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/ShortcutIconChecks --file tests/ShortcutIconChecks.cs -- $dll
dotnet run --artifacts-path artifacts/verification/PinnedShortcutOrderChecks --file tests/PinnedShortcutOrderChecks.cs -- $dll

dotnet run --artifacts-path artifacts/verification/AudioInteropChecks --file tests/AudioInteropChecks.cs -- $dll

dotnet run --artifacts-path artifacts/verification/BatteryRemainingTimeChecks --file tests/BatteryRemainingTimeChecks.cs -- $dll
```

`ClashDashboardChecks` 使用模拟窗口句柄及进程 ID，检查仅对前台 Clash 主面板请求关闭，以及其他应用、弹窗、子窗口和窗口缺失的判断，不创建窗口、不调用原生接口或操作桌面。

`MenuDismissalChecks` 使用模拟窗口句柄和事件时间，检查菜单打开前的延迟事件、菜单重新打开、实际前台不匹配、正常切换应用和系统运行时刻回绕，不创建窗口、不调用原生接口或操作桌面。

`AudioInteropChecks` 仅校验音频 COM 属性结构的大小与字段偏移，不读取音频设备或操作桌面。

`BatteryRemainingTimeChecks` 用模拟电源数据检查时长格式、低电量分级、开关以及接电、充电、未知状态的降级，不调用电源接口或操作桌面。

悬浮窗需要在实际桌面手动验证。检查悬停时能否移到三角，展开后移出能否按时收起，鼠标移回或打开菜单能否取消倒计时，关闭自动收起后能否保持展开。再检查左右边缘展开及收起后主图标的位置、固定项目溢出菜单、拖动是否误触、不同缩放、重启位置恢复、系统快速设置和应用按钮操作。

以下完整回归包含桌面交互检查，由用户按需运行，代理不批量执行。

快捷方式检查覆盖目录分组、移动／重命名／删除、目录切换、异常恢复、缓存、首字图标、溢出与恢复、精确进程路径和窗口恢复。交互式检查会短暂显示测试窗口，需要已解锁的 Windows 桌面；Windows 拒绝焦点切换时验证正常降级。最终手动确认未启动时启动、后台／最小化时切到前台、已在前台时最小化，以及菜单和多窗口行为。

```powershell
$branch = git branch --show-current
$dll = (Resolve-Path "artifacts/$branch/bin/WindowsTopBar/release/WindowsTopBar.dll").Path
$checks = @(
    "FloatingLayoutChecks", "FloatingPositionChecks", "CentralHubChecks", "ClashVergeChecks", "MessengerAttentionChecks",
    "PinnedShortcutChecks", "ShortcutSelectionChecks", "ShortcutIconChecks", "PinnedShortcutOrderChecks",
    "SettingsChecks", "UsageReminderChecks", "WindowSelectionChecks"
)
foreach ($check in $checks) {
    dotnet run --artifacts-path "artifacts/verification/$check" --file "tests/$check.cs" -- $dll
    if ($LASTEXITCODE -ne 0) { throw "$check 验证失败" }
}
```

## 项目结构

```text
WindowsTopBar.slnx                       解决方案
src/WindowsTopBar/
  WindowsTopBar.csproj                   WPF 应用项目
  App.xaml / App.xaml.cs                 应用入口和启动窗口配置
  MainWindow.xaml / MainWindow.xaml.cs   悬浮窗布局、鼠标交互与窗口生命周期
  MainWindow.Codex.cs                    协调任务、自动提醒和右键额度查询
  CodexHook.cs / CodexActivity.cs        本机事件转发与多会话状态
  CodexQuotaMonitor.cs                   共享额度缓存、查询限频和提醒计时
  CodexCli.cs / CodexRateLimitClient.cs  定位本机 CLI 并读取额度
  NotchCodex.cs / NotchQuotaLookup.cs    任务提示和额度轮播
  FloatingWindow.Clock.cs                顶部时钟、刘海布局与动画
  FloatingWindow.cs                      显示器定位、工作区边界、窗口样式和阴影层管理
  FloatingWindow.Fullscreen.cs           前台窗口尺寸监听和同屏全屏判断
  FloatingLayout.cs                      展开方向、宽度与固定按钮数量计算
  AppearanceSettings.cs                  本地配置读取与保存
  SettingsWatcher.cs                     配置文件变更监听与后台重读
  ShortcutDirectory.cs                   快捷方式目录与启动
  PinnedShortcuts.cs                     固定快捷方式、首字信息和目录变更监听
  PinnedShortcutOrder.cs                 读取 order.json，稳定排列固定快捷方式
  ShortcutIcon.cs                        读取同名 Path 图标、验证几何并回退首字符
  ShellShortcut.cs                       目录变化时在后台 STA 解析 .lnk 的目标
  ShortcutApplications.cs                运行状态、最近窗口和启动／激活协调
  ShortcutWindows.cs                     公开 Win32 进程查询、窗口枚举和恢复
  MessengerReminders.cs                  聊天提醒优先级和独立清除
  MessengerWindows.cs                    QQ、微信窗口操作和系统事件
  ClashVergeTray.cs / ClashVergeSettings.cs  Clash Verge 状态与菜单操作
  SystemShortcuts.cs                     快速设置和快捷键调用
  SystemStatus.cs / AudioStatus.cs       网络、电池和音量状态
  UsageReminder.cs / UsageSystemEvents.cs  连续使用计时与 Windows 会话、电源事件
  app.manifest                           DPI 感知与运行权限
tests/                                   中央布局、计时、配置、消息提醒与窗口回归检查
docs/design/central-hub.md               中央入口的设计与验证要点
docs/design/notch-components.md          刘海组件布局与动画
docs/design/codex-status-checks.md       Codex 接入、数据边界和验证步骤
ARCHITECTURE.md                          模块职责、更新频率与生命周期
AGENTS.md                                开发、验证和安全约定
.gitignore                               构建产物及本机文件的忽略规则
```

## 开发说明

本项目在开发过程中使用 OpenAI Codex 编写代码、排查问题和整理文档。

本项目为个人自用，暂无持续开发计划。
