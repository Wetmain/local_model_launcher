# 本地模型启动器

一个用于管理并一键启动本地 `llama-server` 模型的 Windows 桌面程序。

![本地模型启动器界面](<docs/screenshot.png>)

成品是单个、无需安装 .NET 运行时的可执行文件：[dist/LocalModelLauncher.exe](<dist/LocalModelLauncher.exe>)（约 50 MB）。

## 功能

- 保存多个模型配置，每个配置有自己的名称，支持新建、编辑、删除和快速切换。
- 每个模型独立配置：**备注**、模型名称、模型目录、GGUF 模型文件、可选的视觉投影 `mmproj`、别名 `--alias`、主机、端口、拆分后的常用启动参数、其他启动参数、是否自动打开网页。
- 左侧“模型列表”用**备注**作为标题（备注为空时回退显示模型名称），方便按用途区分模型。
- 常用的额外启动参数不再挤在一个文本框里：`-ngl`、`-c`、`-np`、`--jinja` 各自一个输入框/开关，并在界面上标明含义；其余参数仍可在“其他启动参数”里自由追加。
- 一键启动：自动把工作目录切换到模型目录，用等效于下面两条命令的方式启动：

  ```powershell
  cd "F:\U_seful\Models\Qwen3-VL-8B-Instruct-GGUF"
  llama-server -m "Qwen3VL-8B-Instruct-Q4_K_M.gguf" --mmproj "mmproj-Qwen3VL-8B-Instruct-Q8_0.gguf" --alias qwen3-vl-8b --host 127.0.0.1 --port 8080 -ngl 24 -c 8192 -np 1 --jinja
  ```

- 启动后自动等待 `llama-server` 的 `/health` 就绪；如果勾选了“服务就绪后自动打开网页”，会用默认浏览器打开 `http://<主机>:<端口>/`。
- 模型成功就绪并处理完网页设置后，**启动器窗口自动关闭**，`llama-server` 在没有控制台窗口的后台继续运行。
- 再次打开启动器可以查看运行状态，点击“打开网页”“查看日志”或“停止运行”。关闭启动器不会停止模型。
- 支持同时运行多个模型，只要各自使用不同端口；启动前会检查端口冲突。
- 启动失败（参数/文件校验失败、进程提前退出、等待就绪超时等）时保留窗口，显示错误信息和最近日志，便于修正。
- 配置自动保存，修改名称也会同步更新左侧列表。

## 使用

1. 双击运行 [LocalModelLauncher.exe](<dist/LocalModelLauncher.exe>)。
2. 首次启动时，程序会自动在自身目录和系统 `PATH` 中查找 `llama-server.exe`。如果没找到，点击右上角“浏览…”选择它。
3. 在左侧新建模型或选中已有模型，填写各项配置。
4. 点击“启动模型”。启动期间会显示等待进度和“取消启动”；就绪后窗口自动关闭。
5. 想停止模型：再次打开启动器，选中状态为“运行中”的模型，点击“停止运行”。

> 如果本机存在示例模型目录 `F:\U_seful\Models\Qwen3-VL-8B-Instruct-GGUF`，首次启动会自动创建一个已经填好 Qwen3‑VL‑8B 参数的示例配置。这个目录不存在时，首次启动显示空状态，点击“新建第一个模型”即可。

### 字段说明

| 字段 | 说明 |
| --- | --- |
| 备注 | 显示在左侧“模型列表”的标题；留空时回退显示模型名称。 |
| 模型名称 | 模型的名称标识，不能和其他配置的模型名称重名。 |
| 模型目录 | 启动时的当前工作目录，必须是已存在的文件夹。 |
| 模型文件 | 传给 `-m` 的 `.gguf` 文件名或路径；可以是相对模型目录的路径，也可以是绝对路径。 |
| 视觉投影（可选） | 传给 `--mmproj` 的文件；纯文本模型可以留空。 |
| 别名 | 传给 `--alias` 的模型名称，可留空。 |
| 主机 / 端口 | 传给 `--host` / `--port`；默认 `127.0.0.1:8080`。端口范围 1–65535。 |
| 启动网页 | 勾选后，在服务就绪时自动打开浏览器。命令预览里会显示实际会访问的 URL。 |

“额外启动参数”区域把常用参数拆开，并分别标明含义：

| 参数 | 含义 |
| --- | --- |
| GPU 层数（`-ngl`） | 交给 GPU 的模型层数；`0` 表示只用 CPU，可填 `24`、`auto` 或 `all`。留空则不传 `-ngl`，由 `llama-server` 自己决定。 |
| 上下文长度（`-c`） | 单次上下文最多容纳的 token 数，如 `8192`；越大越占内存/显存。留空则不传 `-c`。 |
| 并行槽位（`-np`） | 服务端并行槽位数，如 `1` 表示一次处理一个请求；`-1` 表示自动。留空则不传 `-np`。 |
| Jinja 模板（`--jinja`） | 勾选后显式追加 `--jinja`，使用模型自带的 Jinja 模板处理聊天格式和工具调用。新版 `llama-server` 默认已启用；不勾选则不传该参数。 |
| 其他启动参数 | 没有单独列出的参数追加在最后，例如 `--chat-template "chatml" --flash-attn`。包含空格的参数请用双引号包住。 |

程序会自动生成 `-m`、`--mmproj`、`--alias`、`--host`、`--port` 以及上面拆分出的参数；对于已经有独立输入框的参数，不需要在“其他启动参数”里重复填写。

### 首次使用示例配置

本机检测到示例目录时，会自动填入：

| 字段 | 值 |
| --- | --- |
| 备注 | `Qwen3-VL-8B` |
| 模型名称 | `Qwen3-VL-8B` |
| 模型目录 | `F:\U_seful\Models\Qwen3-VL-8B-Instruct-GGUF` |
| 模型文件 | `Qwen3VL-8B-Instruct-Q4_K_M.gguf` |
| 视觉投影 | `mmproj-Qwen3VL-8B-Instruct-Q8_0.gguf` |
| 别名 | `qwen3-vl-8b` |
| 主机 / 端口 | `127.0.0.1` / `8080` |
| GPU 层数（-ngl） | `24` |
| 上下文长度（-c） | `8192` |
| 并行槽位（-np） | `1` |
| Jinja 模板（--jinja） | 勾选 |
| 其他启动参数 | 空 |
| 启动网页 | 勾选 |

旧版本的配置会自动迁移：原“额外启动参数”里的 `-ngl`、`-c`、`-np`、`--jinja` 会拆到各自字段，其余参数保留到“其他启动参数”，旧配置没有备注时会把原来的模型名称作为初始备注。迁移后生成的命令与原命令保持一致。

## 配置、日志与临时文件

- 配置文件：`%LOCALAPPDATA%\LocalModelLauncher\config.json`
- 启动日志：`%LOCALAPPDATA%\LocalModelLauncher\logs\`
- 崩溃记录：`%LOCALAPPDATA%\LocalModelLauncher\launcher.log`

如需把数据放到其他位置，可在启动前设置环境变量 `LOCAL_MODEL_LAUNCHER_DATA_DIR` 指向一个目录。

## 启动行为说明

- 程序的启动等待上限是 5 分钟；模型加载越慢，等待越久。等待期间启动器会显示已等待秒数。
- 启动器是隐藏启动 `llama-server` 的，日志会写入上面的 `logs` 目录，不弹出控制台窗口。
- “停止运行”只会停止由本启动器启动并记录在配置里的模型进程；在外部 PowerShell 中手动启动的服务不在管理范围内。
- 如果关闭启动器时模型正在启动，程序会先询问是否取消本次启动。
- 模型进程在启动器关闭后继续工作；但若你在任务管理器中结束它，启动器下次打开时会自动清除这条运行记录。

## 常见问题

**提示找不到 `llama-server.exe`？**  
先安装 llama.cpp（或确认 `llama-server.exe` 所在目录已加入 `PATH`），再点击右上角“浏览…”直接选择该 exe。

**提示端口被占用？**  
修改当前模型的端口，或先停止正在占用该端口的模型/程序。本程序启动的模型可以在再次打开启动器后点击“停止运行”。

**模型进程提前退出或等待超时？**  
对话框会显示最近日志，点击“查看日志”可打开完整日志。常见原因是 GGUF 文件路径不对、显存不足、参数不被当前 `llama-server` 版本支持，或端口被占用。

**“其他启动参数”需要引号吗？**  
按 Windows 命令行规则解析：`--chat-template "name with space"` 会被作为一个参数传递，含空格的路径也可以加双引号。

## 从源码构建

需要 .NET 11 SDK。仓库已带一个脚本：

```powershell
.\build.ps1
```

脚本会执行自包含的单文件发布，输出 [dist/LocalModelLauncher.exe](<dist/LocalModelLauncher.exe>)。

运行自动化测试：

```powershell
.\run-tests.ps1
```

当前 11 项测试覆盖：参数引号/解析、启动参数拆分生成、配置校验、URL 处理、配置读写与损坏备份、旧配置迁移，以及用假 `llama-server` 进程验证真实 CreateProcess 启动、后台存活、`/health` 轮询、停止和取消。

源码结构：

| 路径 | 内容 |
| --- | --- |
| [src/LocalModelLauncher](<src/LocalModelLauncher>) | WinForms 应用源码 |
| [MainForm.cs](<src/LocalModelLauncher/MainForm.cs>) | 主窗口、配置编辑、启动/停止流程 |
| [ServerProcess.cs](<src/LocalModelLauncher/ServerProcess.cs>) | 本机进程启动、日志重定向、健康检查、停止 |
| [CommandBuilder.cs](<src/LocalModelLauncher/CommandBuilder.cs>) | 参数生成与配置校验 |
| [ConfigStore.cs](<src/LocalModelLauncher/ConfigStore.cs>) | JSON 配置读写 |
| [tests/Launcher.Tests](<tests/Launcher.Tests>) | 自动化测试和假服务进程 |
| [tools/make_icon.py](<tools/make_icon.py>) | 生成应用图标 |
