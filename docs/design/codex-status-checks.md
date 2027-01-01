# Codex 状态数据源验证

本阶段只验证数据源和本地事件转发。顶栏没有注册 Codex 组件或启动后台服务。测试环境为 Windows、Codex 桌面包 `26.1218.14179.0`、内置 CLI `0.180.0-alpha.5.1` 和 .NET SDK `10.0.404`。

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
