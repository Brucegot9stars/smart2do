# Smart2To 桌面备忘录插件

桌面常驻的垂直时间轴便签（Windows / .NET 10 WPF），数据源是一份本地任务看板 Markdown（`任务看板.md`）的「即时任务」表格，并同步到 SQLite（`~/.smart2do/smart2do.db`）。项目启用 `RollForward=Major`，同一份构建可在 .NET 10 及更高版本桌面运行时上运行。

## 目录

| 路径 | 说明 |
|------|------|
| `DesktopMemo.csproj` 等 | WPF 源码（单工程，`AssemblyName=DeskMemoWidget`） |
| `release/` | 本地构建输出（不入库）：`DeskMemoWidget.exe` + `e_sqlite3.dll`（运行时需 .NET 10 或更高版本 Desktop Runtime） |
| `启动桌面便签.vbs` | 无窗口启动脚本（启动 `release\DeskMemoWidget.exe`） |

## 看板位置

程序按以下顺序找 `任务看板.md`：

1. 环境变量 `SMART2DO_BOARD`（显式指定看板绝对路径）；
2. 程序目录下 `board_path.txt`（第一行写看板绝对路径，可写注释 `#`）；
3. 从程序目录向上最多 5 层找 `任务看板.md`；
4. 代码内置的兜底默认路径（见 `TaskStore.cs` 的 `FindBoard`，默认为「文档」目录下的 `任务看板.md`，可按本机环境修改）。

> `release/board_path.txt` 属于本机配置，不入库，需要自行创建（第一行写看板绝对路径）。

## 构建

```bash
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o release
```

> 需要 .NET 10 SDK 或更高版本。单文件发布**不会**把 `e_sqlite3.dll` 打进去，需与 exe 同目录存在。

## 版本与发布

- 本地开发默认版本号写在 `DesktopMemo.csproj` 的 `<Version>`（当前 `2.0.0`）。
- 发布由 Git 标签驱动：推送形如 `v2.0.0` 的标签后，GitHub Actions 自动构建并创建 GitHub Release，产物为 `Smart2To-<版本>-win-x64.zip`（含 exe、`e_sqlite3.dll`、README 与 `board_path.txt.sample`）。

```bash
git tag v2.0.0
git push origin main
git push origin v2.0.0
```

工作流文件：`.github/workflows/release.yml`；标签版本号会通过 `-p:Version=` 覆盖 csproj 默认版本。

## 自检

```bash
release\DeskMemoWidget.exe --selftest
```

报告写到 `%TEMP%\deskmemo_selftest.txt`（40 项）。

## 数据

- 任务看板：`任务看板.md`（唯一输入源，人可读主稿）
- SQLite：`%USERPROFILE%\.smart2do\smart2do.db`（便签每 7 秒同步：看板变 → 写库；库侧改 → 回写看板）
- 窗口状态与日志：`%LOCALAPPDATA%\Smart2To\`（`widget_state.json`、`desk_widget_drag.log`、`desk_widget_crash.log`）；不会写到软件目录或看板目录。旧版位于看板目录 `.workbuddy\widget_state.json` 的状态会在首次启动时自动迁移。
- 新增任务责任人：默认取环境变量 `SMART2DO_OWNER`，未设置时使用当前 Windows 用户名；也可在「责任人」列手动修改看板。
