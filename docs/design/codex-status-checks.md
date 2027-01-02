# Codex 工作状态接入与验证

## 顶栏接入

顶栏与命令 Hook 共用 `WindowsTopBar.exe`。正常启动顶栏并开启顶部时钟。Codex 每次触发命令时使用 `--codex-hook` 启动无窗口转发进程。原始标准输入可能包含提示词或回答，转发进程仅提取事件名、会话标识、轮次标识，不记录原始输入，也不打开会话文件。命名管道限当前用户，连接等待最多 150 毫秒，顶栏未运行时静默退出。一个用户只需运行一个顶栏实例。

### 用户级配置

跨项目使用时，先将支持 `--codex-hook` 的 Release 放到固定安装目录，启动该目录的顶栏。把下方示例的 `$exe` 改为安装目录中可执行文件的绝对路径，将两处 `.codex/hooks.json` 都改为用户配置文件路径。设置了 `CODEX_HOME` 时使用该目录下的 `hooks.json`，否则 Windows 默认路径为 `%USERPROFILE%\.codex\hooks.json`。已有配置只合并相应命令，保留其他 Hook。

迁移时停用原项目中同一组顶栏命令，避免重复触发。打开 Codex 设置中的 Hooks，核对来源为用户级、程序路径和参数正确，再信任四条命令。可在不同项目各新建一个本地对话验证。更新时先退出顶栏，将新版 Release 文件覆盖到相同安装目录后重新启动。命令和路径保持不变时通常无需重写配置。

### 项目配置

在仓库根目录构建 Release 后，检查项目的 `.codex/hooks.json`。如果已有四条指向当前程序的命令，可直接进入信任步骤。以下 PowerShell 示例**仅适用于没有该文件的项目**，路径按当前分支调整。已有文件请手动合并对应事件，保留其他命令和原有 `notify`。本地配置包含绝对路径，已排除在 Git 之外。

```powershell
$exe = (Resolve-Path 'artifacts/main/bin/WindowsTopBar/release/WindowsTopBar.exe' -ErrorAction Stop).Path
if (Test-Path -LiteralPath .codex/hooks.json) { throw '已有 Hook，请手动合并' }
if ($exe -notmatch '^[a-zA-Z0-9:\\._-]+$') { throw '请按本地解释器处理路径引号，见下方 Windows 命令验证' }
$hooks = [ordered]@{}
foreach ($name in 'UserPromptSubmit','Stop','Interrupt','SessionEnd') {
    $hooks[$name] = @(@{ hooks = @(@{
        type = 'command'
        command = "$exe --codex-hook"
        timeout = 2
        async = $name -ne 'SessionEnd'
    }) })
}
$json = @{ hooks = $hooks } | ConvertTo-Json -Depth 8
New-Item -Path .codex/hooks.json -ItemType File -Value $json -ErrorAction Stop
```

在 Codex 的 Hooks 设置中检查并信任上述四条命令。程序路径或参数变化后重新核对。使用加载该项目配置的本地新对话，必要时重新打开项目。云端编排不支持本地命令 Hook。停用时仅移除这四条命令。顶栏自身不会改写 Codex 配置或信任记录。

### 状态与边界

- `UserPromptSubmit` 按会话计数，同一会话再次提交新轮次会替换上一轮。重复提交不增加数量。已结束轮次保留 60 秒用于去重，未配对的结束事件不显示成功。
- 匹配的 `Stop` 等待 500 毫秒，期间收到中断、新轮次或会话结束会取消这次完成提示。随后对钩保留约 2 秒，多项接连完成时合并提示并保留原计数。[Codex Hook 文档](https://learn.chatgpt.com/docs/hooks)说明其他 Hook 仍可能要求继续，长延迟或遗漏事件会影响判断。绿勾不能证明任务执行成功。
- `Interrupt` 只结束匹配的轮次，灰色停止提示保留约 1.2 秒。`SessionEnd` 静默清理对应会话，并忽略该会话 2 秒内的迟到投递。没有结束事件的轮次在提交 2 小时后静默清理，超过此时间的长任务可能提前消失。重启顶栏会清空状态，无法回溯之前的任务。
- 真实任务数显示在图标右侧。预览期间仍更新真实状态，恢复时只显示当前结果。失败提示仅有模拟预览。

### 额度提醒

顶部时钟启用时，匹配的结束或中断事件触发一次额度检查。先等 500 毫秒合并相邻事件，两次自动查询开始时间至少间隔 5 分钟。限频期间如有新任务结束，最早在间隔届满时再查一次。启动、预览按钮、会话清理和额度重置均不主动查询。

右键「查看 Codex 额度」优先复用正在进行的请求，其次使用成功返回不足 5 分钟且所有已知周期均未重置的缓存。无有效缓存时立即读取，合并尚未开始的自动查询。手动发起或加入的查询成功后从完成时重新计算自动限频，单纯命中缓存不延长有效期。读取失败清空缓存，手动查看可立即重试。

顶栏通过 Windows 包管理 API 查找桌面端内置的 `codex.exe`，也可使用 PATH 中的 `codex.exe`。后台临时启动 `codex app-server --stdio`，通过[官方额度接口](https://learn.chatgpt.com/docs/app-server)读取默认账号的用量。只发送初始化和 `account/rateLimits/read` 请求，使用 `excludeResetCreditDetails=true`，不向该接口传入会话标识或内容。顶栏不读取凭据、不写入额度日志。查询超时、CLI 不可用或返回无效时清除本次提醒，保留正常工作提示。

只处理 `rateLimitsByLimitId.codex`，缺少多分组视图时兼容 `rateLimits`。按 `windowDurationMins` 识别 300 和 10080 分钟两个周期，用 100 减去 `usedPercent` 得到剩余百分比。忽略未知周期、百分比越界、缺失重置时间或已重置的窗口。两个窗口独立失效，重置本身不会弹出另一个窗口的提醒。结果仅存在内存中，无法区分同一分组内的不同模型。

### 验证顶栏

离线检查需先退出顶栏，避免争用管道。只启动带 `--codex-hook` 的无窗口进程，使用合成数据，不调用 Codex。

```powershell
dotnet run --artifacts-path artifacts/verification/CodexHookChecks --file tests/CodexHookChecks.cs -- artifacts/main/bin/WindowsTopBar/release/WindowsTopBar.dll
```

手动验证时启动 Release 并信任项目 Hook。在两个本地对话中分别提交请求，确认并行时显示 2。等待一个自然结束，观察对钩保留 2 后恢复单任务图标。手动中断另一个，确认停止提示后收起。再在工作期间切到模拟状态，关闭预览检查是否恢复最新真实状态。

以下检查默认使用合成额度验证窗口选择、过期、失败、限频、手动查询复用和轮播内容。显式在命令最后追加 `--live` 可通过本机 CLI 执行一次真实只读查询，会访问官方服务，仅报告是否找到有效周期。

```powershell
dotnet run --artifacts-path artifacts/verification/CodexQuotaChecks --file tests/CodexQuotaChecks.cs -- artifacts/main/bin/WindowsTopBar/release/WindowsTopBar.dll
```

日常使用时，若真实额度低于或等于提醒阈值（默认 20%），等任务与结果提示结束后核对刘海的周期和剩余比例。提交新任务应切回工作动画，结束后若同一周期仍在同档，应再次平滑闪烁 3 次，停留时间由首次的 15 秒（红色 30 秒）缩短为 5 秒（红色 10 秒），随后自动收起。保存新阈值后使用缓存重新判断，不触发查询。额度正常时可用预览检查固定的默认样式，无需额外消耗额度。

## 第一阶段数据源记录

以下为接入前的独立探针记录。测试环境为 Windows、Codex 桌面包 `26.1218.14179.0`、内置 CLI `0.180.0-alpha.5.1` 和 .NET SDK `10.0.404`。使用上方顶栏接入方式时无需另行安装探针。

## 只读验证结果

通过标准输入输出临时启动 `codex app-server --stdio`。每次完成 `initialize` 和 `initialized` 后，查询已加载会话、当前项目的 Hook 元数据和额度，复查已加载会话，关闭标准输入。两次均正常退出。未启动或恢复任何会话。

| 指标 | 第一次 | 第二次 |
| --- | ---: | ---: |
| 启动到初始化响应 | 355 ms | 309 ms |
| 额度请求到响应 | 611 ms | 676 ms |
| 额度查询后进程工作集 | 131.2 MiB | 131.2 MiB |
| 进程峰值工作集 | 131.2 MiB | 132.9 MiB |
| 已加载会话数，查询前 / 后 | 0 / 0 | 0 / 0 |

- **额度可用。** `account/rateLimits/read` 传入 `excludeResetCreditDetails=true`，得到一个计量分组、300 和 10080 分钟两个窗口。首次跨端对比重置时间相同，已用百分比有差异。第二次在请求前后各取一次桌面端快照，两个窗口的已用百分比和重置时间均一致。未证明每个模型都有单独额度。使用返回的窗口和分组，缺失数据按未知处理。
- **独立实例没有看到正在进行的桌面对话。** `thread/loaded/list` 仅反映该实例已加载的会话。默认共享服务的 `codex app-server daemon version` 连接失败（10050），没有启动守护进程。不能用独立实例空列表判断桌面端空闲。
- **本地桌面对话可用。** 修正 Windows 命令并重新信任后，桌面端已实际投递提交和停止事件。项目级 Hook 只覆盖加载了该配置的对话。原有 `notify` 保留。
- **性能取舍。** 上表是两次本机采样，工作集仅统计临时服务主进程。第二次额外观察的三秒内未测到 CPU 时间增量。建议额度查询按需启动、合并并限频，避免长期占用工作集。未测相同进程复用时的请求成本。

协议参见 [App Server](https://learn.chatgpt.com/docs/app-server) 和 [Hooks](https://learn.chatgpt.com/docs/hooks)。本机方法和参数通过内置 CLI 的 `app-server generate-json-schema` 核对。

## 离线检查

在仓库根目录的 PowerShell 中执行。已有探针时可直接执行最后一行。不要在运行探针时覆盖其文件。

```powershell
$dir = "artifacts/$(git branch --show-current)/codex-checks"
dotnet publish tests/CodexHookProbe.cs -c Release --no-self-contained --artifacts-path "$dir/build" -o "$dir/probe"
if ($LASTEXITCODE -ne 0) { throw "探针发布失败" }
$probe = (Resolve-Path "$dir/probe/CodexHookProbe.exe").Path
& $probe --self-test
```

[探针](../../tests/CodexHookProbe.cs)只启动自身的无窗口子进程，向随机命名、限当前用户的管道发送模拟数据。覆盖两个会话、同一会话不同轮次、中断、结束、并发、缺字段及子代理过滤。沙箱中连接返回拒绝访问，在沙箱外自测通过。修正命令后 14 次顺序发送的中位耗时 172.9 ms，另有 2 次并发发送和 3 个忽略用例通过。耗时包含子进程启动、模拟输入、管道投递和进程退出，不包含 Codex 调度、命令解释器或桌面渲染。

### Windows 命令验证

原命令在可执行路径外加双引号，后接 `--send`。在 PowerShell 中，双引号内的路径被解析成字符串，后续参数引发语法错误。[Codex 的命令执行逻辑](https://github.com/openai/codex/blob/main/codex-rs/hooks/src/engine/command_runner.rs)会根据所选解释器处理命令。当前简单路径改为直接调用，含空格等特殊字符的路径使用 PowerShell 的 `& '路径'` 形式，后者只适用于 PowerShell。

本机用修正后的简单路径分别通过 cmd、PowerShell 7 和 Windows PowerShell 启动探针，三次模拟事件均实际送达。修改命令后应重新审查并信任。

## 桌面端实测

首次配置已信任，但没有收到真实事件。修正上述引号后，`hooks/list` 确认四项均已启用且受信任。以下仅统计真实对话，排除三条模拟的 `SessionEnd`。

| 场景 | 探针观测 | 结论 |
| --- | --- | --- |
| 新建对话，正常回答 | S2、T1 依次收到 `UserPromptSubmit` 和 `Stop`，相隔约 1.87 秒 | 同一轮次的开始和停止可以配对，间隔是到达时间差，不能据此估算 Hook 延迟 |
| 已有对话继续提交 | 收到 S3、T2 的 `UserPromptSubmit` | 两个对话的标识不同，无需依赖窗口焦点 |
| S3 工作期间再次向 S2 提交 | 收到 S2、T3 的 `UserPromptSubmit` | S2 的会话编号不变，轮次由 T1 改为 T3，两个对话同时工作 |
| 手动停止 S2 | 收到 S2、T3 的 `Interrupt`，观察期间未收到该轮的 `Stop` | 仅移除 S2 的当前轮次，保留 S3，不提示成功 |

按会话和轮次回放这五个事件，活动会话数依次为 1 → 0 → 1 → 2 → 1。此结果验证了本机的数据源，未运行刘海组件。尚未验证真实 `SessionEnd`、异常退出、失败轮次和其他 Hook 要求继续的情况。不能把缺失的结束事件或超时视为完成。

## 桌面端手动验证（可选）

仅在希望验证本地会话时执行。用普通用户权限，确保项目受信任。命令 Hook 会收到包含提示词或回答的原始标准输入，探针只通过本机管道传递事件名、会话和轮次标识，仅在内存中编号，不保存输入或标识。云端编排可能不触发本地命令 Hook。

1. 在仓库根目录打开 PowerShell。以下命令打印待审查的配置，不写文件。分支不同请替换 `main`。

   ```powershell
   $probe = (Resolve-Path 'artifacts/main/codex-checks/probe/CodexHookProbe.exe').Path
   $sample = (& $probe --config) -join [Environment]::NewLine
   $sample
   ```

2. 确认四条命令都指向刚发布的探针且只有 `--send` 参数。以下命令仅新建项目级文件，已有文件时停止。不要覆盖现有配置或提交这个包含本地路径的临时文件。

   ```powershell
   if (Test-Path -LiteralPath .codex/hooks.json) { throw "已有项目 Hook，请保留原文件并手动合并" }
   New-Item -Path .codex/hooks.json -ItemType File -Value $sample -ErrorAction Stop
   & $probe --listen
   ```

3. 保持监听窗口打开。在 Codex 的 Hooks 设置中核对并信任探针，按需重新打开项目，使用新建的本地对话。不要关闭信任校验。手动完成以下检查，记录监听窗口的匿名输出即可。

| 操作 | 预期结果 |
| --- | --- |
| A 提交一条短请求，正常回答 | 同一组 S、T 收到 `UserPromptSubmit` 和 `Stop` |
| A 再提交一次 | S 不变，T 改变 |
| A、B 同时工作，先结束 B | S 不同，各自开始、结束的 T 对应，不串会话 |
| A 工作时手动停止 | 当前轮次收到 `Interrupt`，记录是否还有 `Stop` |
| 主会话实际结束 | 观察 `SessionEnd`，切换标签页不算结束 |

4. 按 Ctrl+C 停止监听。只移除此测试新增的 Hook，若整个文件由上面命令新建且没有后续改动，可移除该临时文件。保留原有 `config.toml`、`notify` 和其他 Hook。探针不会自行修改配置。

异步命令可能乱序，且 `Stop` 可能被其他 Hook 要求继续。遇到漏报、重复、中断后仍收到停止信号或桌面端无输出时，保留事件顺序和版本信息。未验证这些边界前，不将 `Stop` 直接解释为成功。监听端不可用时，常规转发尝试连接 150 ms 后放弃，返回空 JSON，不要求 Codex 继续或停止。
