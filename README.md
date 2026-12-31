# Smart2To 桌面备忘录插件

桌面常驻的垂直时间轴便签（Windows / .NET 7 WPF），数据源是一份本地任务看板 Markdown（`任务看板.md`）的「即时任务」表格，并同步到 SQLite（`~/.smart2do/smart2do.db`）。

## 目录

| 路径 | 说明 |
|------|------|
| `DesktopMemo.csproj` 等 | WPF 源码（单工程，`AssemblyName=DeskMemoWidget`） |
| `release/` | 本地构建输出（不入库）：`DeskMemoWidget.exe` + `e_sqlite3.dll`（运行时需 .NET 7 Desktop Runtime） |
| `启动桌面便签.vbs` | 无窗口启动脚本（启动 `release\DeskMemoWidget.exe`） |

## 看板位置

程序按以下顺序找 `任务看板.md`：

1. 环境变量 `SMART2DO_BOARD`（显式指定看板绝对路径）；
2. 程序目录下 `board_path.txt`（第一行写看板绝对路径，可写注释 `#`）；
3. 从程序目录向上最多 5 层找 `任务看板.md`；
4. 代码内置的兜底默认路径（见 `TaskStore.cs` 中的 `DefaultBoard`，可按本机环境修改）。

> `release/board_path.txt` 属于本机配置，不入库，需要自行创建（第一行写看板绝对路径）。

## 构建

```bash
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o release
```

> 注意：单文件发布**不会**把 `e_sqlite3.dll` 打进去，需与 exe 同目录存在。

## 自检

```bash
release\DeskMemoWidget.exe --selftest
```

报告写到 `%TEMP%\deskmemo_selftest.txt`（38 项）。

## 数据

- 任务看板：`任务看板.md`（唯一输入源，人可读主稿）
- SQLite：`%USERPROFILE%\.smart2do\smart2do.db`（便签每 7 秒同步：看板变 → 写库；库侧改 → 回写看板）
- 窗口状态：看板同目录的 `.workbuddy\widget_state.json`（位置/尺寸/置顶/开关）
- 新增任务责任人：默认取环境变量 `SMART2DO_OWNER`，未设置时使用当前 Windows 用户名；也可在「责任人」列手动修改看板。
