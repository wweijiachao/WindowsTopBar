# 刘海组件接入

## 当前行为

时钟始终位于左右组件之间。空闲时可见轮廓为 88 × 24 DIP。右侧电池提醒增加 56 DIP，左侧预览星星增加 28 DIP，同时出现时总宽度为 172 DIP。左侧也能预览 Codex，增加 48 DIP，与电池同时显示时总宽度为 192 DIP。星星和 Codex 均只在预览中出现，不增加日常避让宽度。

| 模块 | 职责 |
| --- | --- |
| `FloatingWindow.Clock.cs` | 注册组件，管理透明窗口、显示器避让和逐帧回调 |
| `NotchLayout.cs` | 每个组件独立保存内容、目标、速度和淡入淡出进度，统一计算布局 |
| `NotchView.cs` | 加载一次模板，复用组件容器，更新轮廓、透明度和位移 |
| `NotchBattery.cs` | 电池状态、数字、填充宽度和三位数位置修正 |
| `NotchCodex.cs` | Codex 模拟状态、显示数量、额度样式、工作动画和结果过渡 |
| `ClockSpring.cs` | 按时间采样弹簧曲线和透明度 |
| `NotchSlide.cs` | 在已确认的避让目标之间移动刘海，限制横向回弹 |
| `MainWindow.ClockPreview.cs` | 将预览选择传给刘海，恢复最新的真实提醒 |

## 刘海配色

`MainWindow.xaml` 的 `NotchSurface.Resources` 集中定义背景、主要文字、次要文字、成功、提醒和严重警告画刷。新组件可用 `{StaticResource NotchSecondary}` 等资源。电池模板根据充电状态和提醒级别设置统一的前景色，轮廓、填充、端子、闪电和百分比共用该画刷。预览面板用模拟状态驱动同一模板。

## Codex 视觉预览

工作图标复用仓库中的单色 OpenAI 标记。标准速度下，16 DIP 图标用 1.2 秒顺时针旋转 60°，正弦缓入缓出，停留 1.6 秒后从上次停下的角度继续。右侧数字为 12 DIP，右下角标为 9 DIP，均不跟随图标旋转。两种数字位置共用固定宽度，切换时不重启工作动画。关闭动画时直接显示目标状态。

完成图标为绿色描边对钩，标准速度下在 300 毫秒内描出。完成提示约 2 秒，期间保留完成前的数量。仍有任务时对钩先淡出，工作图标回来时更新数字，否则一起收起。红色失败提示约 2 秒，灰色手动停止提示约 1.2 秒，均立即显示剩余任务数。低额度使用仪表和百分比，18% 为琥珀色，5% 为红色。所有状态均由预览面板模拟。

## 新增一个左侧组件

1. 在 `MainWindow.xaml` 的 `TopClockTemplate` → `NotchSurface.Resources` 中定义内容模板。模板绑定的是组件收到的内容。单个图标可以直接复用 `NotchEmojiTemplate`。
2. 在 `FloatingWindow.Clock.cs` 的 `_notch` 注册列表中加入组件。示例为 `new NotchComponent("status", NotchSide.Left, 10, 28, "NotchEmojiTemplate")`。ID 在整个列表中唯一，排序号在同侧从小到大、由内向外。只用于预览的组件设置 `PreviewOnly = true`。
3. 在 UI 线程由状态变化事件调用 `_floatingWindow?.SetNotchContent("status", "🔔")`。传入新内容可原位更新，传入 `null` 触发退场。复杂内容建议用不可变记录，便于比较新旧状态。状态源负责订阅、异常处理和退出清理。保持 UI 线程畅通，避免在布局或渲染时读取外部状态。
4. 内容宽度按最长预期样式留出间距。注册宽度决定组件展开时增加的空间。视图按实测内容宽度限制边缘位移。对不定长文字设置上限和省略策略。可参考电池组件覆写 `CenterShift` 和 `EntryOffset` 做光学校正。
5. 若要在预览面板模拟新组件，在预览期间保留最新的真实快照，手动恢复、结束播放和关闭窗口时重新提交快照。预览专用组件显隐后调用 `ApplyLayout()` 同步与悬浮窗的避让范围。

## 动画和验证

各组件独立进出，反向时继承采样位置和速度。退场期间保留原内容，结束后释放。统一使用顶部时钟速度和回弹设置。组件伸缩、鼠标避让与置顶窗口避让共用逐帧回调，全部稳定后解除订阅。横移只改变宿主窗口的位置，组件内部坐标不变。鼠标避让依据宿主当前位置和目标布局宽度，收回完成后隐藏原生窗口。恢复时由 `NotchReveal` 驱动弹出，`NotchView` 只拉伸背景，时钟和组件同步平移。全屏切换立即生效。

在仓库根目录构建后，运行以下内存模板检查。该检查加载 XAML 并使用模拟数据，不打开窗口。

```powershell
dotnet run --artifacts-path artifacts/verification/ClockTemplateChecks --file tests/ClockTemplateChecks.cs -- artifacts/main/bin/WindowsTopBar/release/WindowsTopBar.dll
```

新增组件时覆盖同侧排序、双侧进出、动画中断、更新内容和最长文本的边缘距离。再由用户从「顶部时钟 → 预览刘海动画」确认实际缩放比例、弹性、鼠标穿透及关闭后的恢复效果。
