# Smart2Do 桌面备忘录插件

桌面常驻的垂直时间轴便签（Windows / .NET 10 WPF），数据源是一份本地任务看板 Markdown（`任务看板.md`）的「即时任务」表格，并同步到 SQLite（默认 `~/.smart2do/smart2do.db`）。项目启用 `RollForward=Major`，同一份构建可在 .NET 10 及更高版本桌面运行时上运行。

## 界面功能

- 时间轴：展示配置时间范围（**日 / 周 / 月 / 年 / 自定义天数 / 全部**，默认 **周**，即 7 天内到期或已逾期；自定义可填 1–3650 天；选「全部」则不限制）内的任务，每项显示日期 `yyyy/MM/dd` 与时间 `HH:mm:ss`，含到期倒计时、即将到期呼吸提醒、点击完成 + 撤销、右键菜单、置顶、贴边隐藏、自由缩放。
- 时间线树布局：底部左侧三段式滑动开关可切换 **左 / 中 / 右** —— 左侧时间线（默认，日期在时间线左、卡片在右）、中间时间线（时间线居中、卡片与日期左右交替）、右侧时间线（卡片在左、日期在时间线右）；选择会持久保存到窗口状态。
- 任务外观（右键「高亮提醒 / 设置颜色」）：高亮默认按时间自动（截止前 5 分钟呼吸），也可手动常亮或关闭；颜色未设置时按剩余时间自动配色（红 / 橙 / 黄 / 灰），设置后覆盖强调色与高亮色系；设置只保存在本机，不写入看板。
- 左侧边栏（默认收缩）：点击标题栏左上角的 ☰ 按钮一键展开 / 收起（同一按钮切换图标与提示），显示按状态分组（进行中 / 待确认 / 已完成 / 已废弃）的任务大纲；支持关键字搜索（ID / 事项 / 人物 / 地点等，多词同时命中）、点击分组标题单独展开/收起、标题旁按钮一键展开或收起全部分类、点击任务定位到时间轴卡片、右键改状态；展开时窗口优先向右加宽（按钮留在原处，可原地再次点击收起；右侧放不下再向左扩展）并占独立列，不遮挡任务时间轴。
- 标题栏：左上角依次为侧边栏开关 ☰、⚙ 配置（**数据库工作目录**、**日志目录**、**明暗风格**、**窗口透明度**）与明暗快速滑动开关（左浅色 / 右深色）；右上角为添加任务、钉住置顶、刷新、最小化、最大化 / 还原（也可双击标题栏切换）、退出。
- 明暗风格「跟随系统」时读取 Windows 的「应用使用浅色模式」开关并每 3 秒检测变化自动切换；卡片默认配色（红/橙/黄/灰、高亮暖橙）随主题调整，自定义颜色原样显示。

## 配置

- 点击左上角齿轮按钮修改数据库工作目录、日志目录、明暗风格、窗口透明度、字体字号与标题加粗，保存后立即生效；目录留空则使用默认目录。
- 字体：默认 `Microsoft YaHei UI, Segoe UI`，可从系统已安装字体中选择；统一设置时标题与内容共用一个字体，分开设置时分别选择。
- 字号：内容默认 12 pt（7–20，0.5 步进），统一设置时标题自动比内容大 2.5（默认 14.5 pt）；分开设置时标题（8–32）与内容各自独立；卡片日期、时间、元信息随内容字号等比联动，行高同步调整。
- 待办标题加粗：默认开启（粗体），可取消勾选恢复常规字重。
- 配置固定保存在 `%USERPROFILE%\.smart2do\settings.json`（不随目录修改而移动）。
- 更换数据库目录后会在新目录按看板重新同步建库，原数据库保留不动。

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
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false -o release
```

> 需要 .NET 10 SDK 或更高版本。单文件发布**不会**把 `e_sqlite3.dll` 打进去，需与 exe 同目录存在。

## 版本与发布

- 本地开发默认版本号写在 `DesktopMemo.csproj` 的 `<Version>`（当前 `2.0.0`）。
- 发布由 Git 标签驱动：推送形如 `v2.0.0` 的标签后，GitHub Actions 自动构建并创建 GitHub Release，产物为 `Smart2Do-<版本>-win-x64.zip`（自包含单文件 exe，已内置 .NET 10 运行时，无需本地安装 .NET；另含 README 与 `board_path.txt.sample`）。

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

报告写到 `%TEMP%\deskmemo_selftest.txt`（74 项）。

## 数据

- 任务看板：`任务看板.md`（唯一输入源，人可读主稿）
- SQLite：默认 `%USERPROFILE%\.smart2do\smart2do.db`（工作目录可在左上角配置；便签每 7 秒同步：看板变 → 写库；库侧改 → 回写看板）
- 配置：`%USERPROFILE%\.smart2do\settings.json`（数据库工作目录、日志目录、透明度百分比 `OpacityPercent`、明暗风格 `Theme`，以及字体字号 `FontFamily` / `ContentFontSize` / `TitleFontSize` / `SplitTypography` / `TitleFontFamily` / `ContentFontFamily` / `TitleBold`；目录留空用默认值，主题缺省 `system` 跟随系统，透明度缺省 100，字体缺省 Microsoft YaHei UI / Segoe UI，字号缺省 12 / 14.5，标题加粗缺省开启，时间轴范围 `TimelineRange` 缺省 `week`，自定义天数 `TimelineCustomDays` 缺省 14、范围 1–3650）
- 窗口状态：`%USERPROFILE%\.smart2do\widget_state.json`（窗口位置/开关，以及按任务 ID 保存的颜色与高亮设置）
- 日志：默认 `%USERPROFILE%\.smart2do\`（`desk_widget_drag.log`、`desk_widget_crash.log`，日志目录可在左上角配置）
- 以上运行数据均默认位于 `%USERPROFILE%\.smart2do\`，不会写到软件目录或看板目录；旧版位于 `%LOCALAPPDATA%\Smart2To\` 的配置与状态、以及更早位于看板目录 `.workbuddy\widget_state.json` 的状态，会在首次启动时自动迁移。
- 新增任务责任人：默认取环境变量 `SMART2DO_OWNER`，未设置时使用当前 Windows 用户名；也可在「责任人」列手动修改看板。
