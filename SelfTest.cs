using System;
using System.IO;
using System.Linq;
using System.Text;

namespace DesktopMemo
{
    /// <summary>
    /// 无界面自检：不依赖鼠标/屏幕，直接验证缩放计算与看板回写逻辑。
    /// 用法：DeskMemoWidget.exe --selftest
    /// 输出：逐项 PASS/FAIL；退出码 0 全部通过，1 有失败。
    /// </summary>
    internal static class SelfTest
    {
        public static int Run()
        {
            // WinExe 没有控制台，把结果同时写到临时报告文件，调用方读文件即可
            var reportPath = Path.Combine(Path.GetTempPath(), "deskmemo_selftest.txt");
            var sb = new StringBuilder();
            Action<string> say = s => { sb.AppendLine(s); try { Console.WriteLine(s); } catch { } };

            int fail = 0;
            Action<string, bool> check = (name, ok) =>
            {
                say((ok ? "PASS  " : "FAIL  ") + name);
                if (!ok) fail++;
            };

            const double minW = 252, minH = 156;
            double wl = 0, wt = 0;
            var start = new ResizeMath.Rect(1000, 500, 350, 404);

            // 1) 右下角：dx=+60, dy=+40 -> 宽+60，高+40，位置不动
            var r = ResizeMath.Compute(start, 60, 40, false, false, true, true, minW, minH, wl, wt);
            check("BR 角放大：尺寸 410x444，位置不变", r.Width == 410 && r.Height == 444 && r.Left == 1000 && r.Top == 500);

            // 2) 右下角缩到最小
            r = ResizeMath.Compute(start, -9999, -9999, false, false, true, true, minW, minH, wl, wt);
            check("BR 角：不小于最小尺寸 252x156", r.Width == minW && r.Height == minH);

            // 3) 左上角：dx=+50, dy=+30 -> 宽-50, 高-30, 且左/上各右移/下移
            r = ResizeMath.Compute(start, 50, 30, true, true, false, false, minW, minH, wl, wt);
            check("TL 角缩小：位置随之右移下移，右边下边不动",
                r.Width == 300 && r.Height == 374 && r.Left == 1050 && r.Top == 530 &&
                Math.Abs((r.Left + r.Width) - (start.Left + start.Width)) < 0.01 &&
                Math.Abs((r.Top + r.Height) - (start.Top + start.Height)) < 0.01);

            // 4) 左下角：dx=+30, dy=+20 -> 宽-30(左边右移), 高+20
            r = ResizeMath.Compute(start, 30, 20, true, false, false, true, minW, minH, wl, wt);
            check("BL 角：宽减高增", r.Width == 320 && r.Height == 424 && r.Left == 1030 && r.Top == 500);

            // 5) 右上角：dx=+40, dy=+20 -> 宽+40, 高-20(上边下移)
            r = ResizeMath.Compute(start, 40, 20, false, true, true, false, minW, minH, wl, wt);
            check("TR 角：宽增高减", r.Width == 390 && r.Height == 384 && r.Left == 1000 && r.Top == 520);

            // 6) 右边中间：只改宽
            r = ResizeMath.Compute(start, 40, 0, false, false, true, false, minW, minH, wl, wt);
            check("右边：只改宽", r.Width == 390 && r.Height == 404 && r.Left == 1000 && r.Top == 500);

            // 7) 左边中间：改宽且左边跟着走
            r = ResizeMath.Compute(start, 40, 0, true, false, false, false, minW, minH, wl, wt);
            check("左边：宽减且左移", r.Width == 310 && r.Left == 1040 && r.Height == 404);

            // 8) 上边中间：只改高，上边跟着走
            r = ResizeMath.Compute(start, 0, 30, false, true, false, false, minW, minH, wl, wt);
            check("上边：高减且上移", r.Height == 374 && r.Top == 530 && r.Width == 350);

            // 9) 下边中间：只改高
            r = ResizeMath.Compute(start, 0, 30, false, false, false, true, minW, minH, wl, wt);
            check("下边：只改高", r.Height == 434 && r.Top == 500 && r.Width == 350);

            // 10) 左/上拖出屏幕：不得越界，且尺寸不跌破最小
            r = ResizeMath.Compute(start, -9999, -9999, true, true, false, false, minW, minH, 100, 200);
            check("TL 拖出屏幕：左边/上边被夹到工作区边界",
                r.Left >= 100 && r.Top >= 200 && r.Width >= minW && r.Height >= minH);
            say($"      (clamped rect = {r})");

            // 10.5) 即将到期（≤5 分钟）判定：只有 0..5 分钟为真
            foreach (var (mins, expect) in new[] { (-1, false), (0, true), (2, true), (5, true), (5.5, false), (6, false), (30, false) })
            {
                var item = new TaskItem { Id = "T9", Desc = "test", Delta = TimeSpan.FromMinutes(mins), Due = DateTime.Now.AddMinutes(mins) };
                var vm = TaskVm.From(item, true, false);
                check($"即将到期判定 delta={mins}分钟 -> {expect}", vm.IsDueSoon == expect);
            }

            // 10.6) 已完成任务仍展示（置灰），已废弃不展示
            {
                var cDir = Path.Combine(Path.GetTempPath(), "deskmemo_done_selftest_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(cDir);
                var cBoard = Path.Combine(cDir, "任务看板.md");
                var dueText = DateTime.Now.AddMinutes(2).ToString("yyyy-MM-dd HH:mm");
                File.WriteAllText(cBoard,
                    "# 任务看板\n\n## 即时任务\n\n" +
                    "| ID | 事项 | 时间 | 地点 | 人物 | 任务 | 注意 | 其他 | 责任人 | 截止 | 提出日期 | 状态 |\n" +
                    "|----|------|------|------|------|------|------|------|--------|------|---------|------|\n" +
                    $"| T1 | 已经做完的事 | | | | | | | 测试员 | {dueText} | 12-30 | `已完成` |\n" +
                    $"| T2 | 作废的事 | | | | | | | 测试员 | {dueText} | 12-30 | `已废弃` |\n",
                    new UTF8Encoding(false));
                var cs = new TaskBoard(cBoard, Path.Combine(cDir, "widget_state.json"));
                var vt = cs.VisibleTasks(DateTime.Now, 3);
                var only = vt.Find(t => t.Id == "T1");
                check("看板：已完成任务保留展示，已废弃不展示", vt.Count == 1 && only != null && only.Status == "已完成");
                if (only != null)
                {
                    var dvm = TaskVm.From(only, true, true);
                    check("已完成卡片：置灰、显示「已完成」、不呼吸闪烁",
                        dvm.IsCompleted && dvm.CardOpacity < 0.7 && dvm.Meta == "已完成" && !dvm.IsDueSoon
                        && dvm.TitleDecorations != null && dvm.Accent != null);
                }
                try { Directory.Delete(cDir, true); } catch { }
            }

            // 11) 钉住状态读写
            var dir = Path.Combine(Path.GetTempPath(), "deskmemo_selftest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var statePath = Path.Combine(dir, "widget_state.json");
            File.WriteAllText(statePath, "{\"X\":10,\"Y\":20,\"W\":350,\"H\":404,\"Pinned\":true,\"LastChange\":null}", new UTF8Encoding(false));
            var st = new TaskBoard(Path.Combine(dir, "任务看板.md"), statePath);
            var loaded = st.LoadState();
            check("状态：Pinned 字段可读回", loaded.Pinned == true && loaded.W == 350);
            st.UpdateState(s => { s.Pinned = false; });
            check("状态：UpdateState 只改目标字段，其余保留", st.LoadState().Pinned == false && st.LoadState().W == 350);
            // 缺省（旧状态文件无 Pinned 字段）应视为置顶
            File.WriteAllText(statePath, "{\"X\":1,\"Y\":2,\"W\":350,\"H\":404}", new UTF8Encoding(false));
            check("状态：旧文件无 Pinned 字段时读取为 null（代码按默认置顶处理）", st.LoadState().Pinned == null);
            // 物理像素位置字段（跨屏保存/恢复用）
            File.WriteAllText(statePath, "{\"PX\":-2823,\"PY\":341,\"PW\":659,\"PH\":404,\"Pinned\":false}", new UTF8Encoding(false));
            var phys = st.LoadState();
            check("状态：物理像素位置字段 PX/PY/PW/PH 可读回",
                phys.PX == -2823 && phys.PY == 341 && phys.PW == 659 && phys.PH == 404);
            // 贴边隐藏开关默认关闭，开启状态可持久化
            check("状态：EdgeHide 缺省为 null（代码按关闭处理）", phys.EdgeHide == null);
            st.UpdateState(s => { s.EdgeHide = true; });
            check("状态：EdgeHide 开关可持久化", st.LoadState().EdgeHide == true);
            // 显示已完成开关：缺省为 null（代码按开启处理），关闭状态可持久化
            File.WriteAllText(statePath, "{\"PX\":1,\"PY\":2,\"PW\":350,\"PH\":404,\"Pinned\":false}", new UTF8Encoding(false));
            check("状态：ShowDone 缺省为 null（代码按显示已完成处理）", st.LoadState().ShowDone == null);
            st.UpdateState(s => { s.ShowDone = false; });
            check("状态：ShowDone 开关可持久化", st.LoadState().ShowDone == false);
            try { File.Delete(statePath); Directory.Delete(dir, true); } catch { }

            // 11.5) 运行时数据目录与旧状态迁移：不再写入软件目录/看板目录的 .workbuddy
            var rdd = TaskBoard.RuntimeDataDir();
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            check("状态：运行时数据目录位于 UserProfile\\.smart2do",
                rdd.EndsWith(Path.Combine(".smart2do"), StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(userProfile) || rdd.StartsWith(userProfile, StringComparison.OrdinalIgnoreCase)));
            var mDir = Path.Combine(Path.GetTempPath(), "deskmemo_migrate_selftest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(mDir);
            var mBoard = Path.Combine(mDir, "任务看板.md");
            File.WriteAllText(mBoard, "# 任务看板\n", new UTF8Encoding(false));
            var legacyDir = Path.Combine(mDir, ".workbuddy");
            Directory.CreateDirectory(legacyDir);
            File.WriteAllText(Path.Combine(legacyDir, "widget_state.json"),
                "{\"X\":12,\"Y\":34,\"Pinned\":false}", new UTF8Encoding(false));
            var newState = Path.Combine(mDir, "new_state.json");
            var mtb = new TaskBoard(mBoard, newState);
            var migrated = mtb.LoadState();
            check("状态：旧 .workbuddy/widget_state.json 自动迁移到新位置",
                migrated.X == 12 && migrated.Y == 34 && migrated.Pinned == false && File.Exists(newState));
            try { Directory.Delete(mDir, true); } catch { }

            // 12) 看板解析与状态回写（对临时副本）
            var tmpDir = Path.Combine(Path.GetTempPath(), "deskmemo_board_selftest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            var tmpBoard = Path.Combine(tmpDir, "任务看板.md");
            var realBoard = new TaskBoard().BoardPath;
            File.Copy(realBoard, tmpBoard, true);
            var board = new TaskBoard(tmpBoard, Path.Combine(tmpDir, "widget_state.json"));
            var before = board.ReadBoardTasks().Find(t => t.Id == "T2")?.Status;
            bool okSet = board.SetStatus("T2", "已完成");
            var afterDone = board.ReadBoardTasks().Find(t => t.Id == "T2")?.Status;
            bool okBack = board.SetStatus("T2", before ?? "进行中");
            var afterBack = board.ReadBoardTasks().Find(t => t.Id == "T2")?.Status;
            check("看板：状态回写为已完成并可改回原状态",
                okSet && afterDone == "已完成" && okBack && afterBack == before);
            say($"      (T2 {before} -> {afterDone} -> {afterBack})");
            try { File.Delete(tmpBoard); Directory.Delete(tmpDir, true); } catch { }

            // 13) AddTask：往临时副本追加一条，列顺序/ID/状态正确，可读回
            {
                var aDir = Path.Combine(Path.GetTempPath(), "deskmemo_add_selftest_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(aDir);
                var aBoard = Path.Combine(aDir, "任务看板.md");
                File.Copy(new TaskBoard().BoardPath, aBoard, true);
                var ts = new TaskBoard(aBoard, Path.Combine(aDir, "widget_state.json"));
                var newId = ts.AddTask("自检事项", "明天 9:00", "会议室 A", "张三", "做点什么", "注意带伞", "备注", "测试员", "2026-12-31 18:00");
                var all = ts.ReadBoardTasks();
                var added = all.Find(t => t.Id == newId);
                bool rowOk = added != null
                    && added.Desc == "自检事项" && added.Time == "明天 9:00" && added.Place == "会议室 A"
                    && added.People == "张三" && added.Task == "做点什么" && added.Note == "注意带伞" && added.Other == "备注"
                    && added.Owner == "测试员" && added.DueText == "2026-12-31 18:00" && added.Status == "进行中";
                check("AddTask：新增任务写入临时看板且各列解析正确", newId != null && rowOk);
                say("      (new id = " + newId + ")");
                try { Directory.Delete(aDir, true); } catch { }
            }

            // 14) SQLite 存储：默认工作目录、同步、回写、导出
            {
                var defaultDb = SqliteStore.DefaultDbPath();
                check("SQLite：默认库路径在家目录 .smart2do/smart2do.db",
                    defaultDb.EndsWith(Path.Combine(".smart2do", "smart2do.db"), StringComparison.OrdinalIgnoreCase)
                    && defaultDb.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase));

                var sDir = Path.Combine(Path.GetTempPath(), "deskmemo_sqlite_selftest_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(sDir);
                var sBoard = Path.Combine(sDir, "任务看板.md");
                File.Copy(new TaskBoard().BoardPath, sBoard, true);
                var sDb = new SqliteStore(Path.Combine(sDir, ".smart2do", "smart2do.db"));

                // 首次同步：MD → SQLite
                sDb.SyncFromMarkdown(sBoard, "任务看板.md", out var merged, out var needsExport);
                var all = sDb.ReadBoardTasks(DateTime.Now);
                check("SQLite：首次同步把看板任务全部写入且无错误",
                    sDb.LastError == null && !needsExport && all.Count == merged.Count && all.Count >= 4 && all.Find(t => t.Id == "T2") != null);
                var t2 = all.Find(t => t.Id == "T2");
                check("SQLite：任务字段完整（六段式 + 状态 + 截止）",
                    t2 != null && t2.Desc.Contains("年终述职") && t2.Status == "已完成" && t2.Due != null && t2.Proposed == "12-25" && t2.Source == "任务看板.md");

                // 幂等：无变化时不报错、不重复
                sDb.SyncFromMarkdown(sBoard, "任务看板.md", out _, out var need2);
                check("SQLite：重复同步幂等（无变化、不需要回写）", sDb.LastError == null && !need2 && sDb.ReadBoardTasks(DateTime.Now).Count == all.Count);

                // Markdown 侧新增任务 → 同步进 SQLite
                var nb = new TaskBoard(sBoard, Path.Combine(sDir, "widget_state.json"));
                var newId = nb.AddTask("同步测试事项", "明天 10:00", "会议室 B", "李四", "同步任务", "无", "无", "测试员", "2027-01-02 10:00");
                sDb.SyncFromMarkdown(sBoard, "任务看板.md", out _, out _);
                var added = sDb.ReadBoardTasks(DateTime.Now).Find(t => t.Id == newId);
                check("SQLite：Markdown 新增任务能同步进库", newId != null && added != null && added.Desc == "同步测试事项" && added.Status == "进行中");

                // SQLite 侧改状态 → 同步时检测到「只有库变了」→ 回写 Markdown
                bool stOk = sDb.UpdateStatus(newId, "已完成");
                sDb.SyncFromMarkdown(sBoard, "任务看板.md", out _, out var need3);
                string mdStatus = new TaskBoard(sBoard).ReadBoardTasks().Find(t => t.Id == newId)?.Status;
                bool expOk = need3 && sDb.ExportToBoard(sBoard);
                if (need3) sDb.MarkExported(sBoard);
                string mdStatus2 = new TaskBoard(sBoard).ReadBoardTasks().Find(t => t.Id == newId)?.Status;
                check("SQLite：库侧状态变更会被检测并回写看板", stOk && need3 && expOk && mdStatus == "进行中" && mdStatus2 == "已完成");

                // 导出后两边重新一致：再次同步不应再要求回写
                sDb.SyncFromMarkdown(sBoard, "任务看板.md", out _, out var need4);
                var afterExp = new TaskBoard(sBoard).ReadBoardTasks().Find(t => t.Id == newId);
                check("SQLite：导出后看板与库一致（列未丢失、状态保留）",
                    !need4 && afterExp != null && afterExp.Status == "已完成" && afterExp.DueText == "2027-01-02 10:00" && afterExp.Owner == "测试员");

                // Markdown 侧删除任务 → 库中同步删除
                var boardLines = File.ReadAllLines(sBoard, Encoding.UTF8).Where(l => !l.StartsWith("| " + newId + " ")).ToArray();
                File.WriteAllLines(sBoard, boardLines, new UTF8Encoding(false));
                sDb.SyncFromMarkdown(sBoard, "任务看板.md", out _, out _);
                check("SQLite：看板删除的任务从库中移除", sDb.ReadBoardTasks(DateTime.Now).Find(t => t.Id == newId) == null);

                // 可见任务筛选（窗口 3 天内）
                var vis = sDb.VisibleTasks(DateTime.Now, 3);
                check("SQLite：可见任务筛选正常（T2 已完成仍在列表、T3 远期不在）",
                    vis.Exists(t => t.Id == "T2") && !vis.Exists(t => t.Id == "T3"));

                try { Directory.Delete(sDir, true); } catch { }
            }

            // 15) 侧边栏任务大纲：按状态分组、截止排序、搜索过滤、分组收起
            {
                var now = new DateTime(2026, 12, 31, 12, 0, 0);
                var sample = new System.Collections.Generic.List<TaskItem>
                {
                    new TaskItem { Id = "T1", Desc = "写年终总结", Status = "进行中", Due = now.AddHours(2), DueText = "2026-12-31 14:00" },
                    new TaskItem { Id = "T3", Desc = "整理会议纪要", Status = "进行中", People = "张三", Due = now.AddDays(2), DueText = "2027-01-02 12:00" },
                    new TaskItem { Id = "T5", Desc = "待确认事项", Status = "待确认" },
                    new TaskItem { Id = "T2", Desc = "年终述职材料", Status = "已完成", Due = now.AddHours(-1), DueText = "2026-12-31 11:00" },
                    new TaskItem { Id = "T4", Desc = "废弃事项", Status = "已废弃", Due = now.AddDays(1), DueText = "2027-01-01 12:00" },
                };
                var none = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);

                var all = OutlineBuilder.Build(sample, "", none, now);
                bool grouped = all.Count == 9
                    && all[0].IsGroup && all[0].GroupName == "进行中" && all[0].GroupCount == "2"
                    && all[1].Id == "T1" && all[2].Id == "T3"
                    && all[3].IsGroup && all[3].GroupName == "待确认" && all[4].Id == "T5"
                    && all[5].IsGroup && all[5].GroupName == "已完成" && all[6].Id == "T2" && all[6].TitleDecorations != null
                    && all[7].IsGroup && all[7].GroupName == "已废弃" && all[8].Id == "T4";
                check("大纲：按状态分组（进行中/待确认/已完成/已废弃）且组内按截止排序", grouped);

                var hit = OutlineBuilder.Build(sample, "年终", none, now);
                check("大纲：搜索「年终」只保留命中的任务与所属分组",
                    hit.Count == 4 && hit[0].GroupName == "进行中" && hit[1].Id == "T1"
                    && hit[2].GroupName == "已完成" && hit[3].Id == "T2");

                var multi = OutlineBuilder.Build(sample, "T3 张三", none, now);
                var miss = OutlineBuilder.Build(sample, "不存在XYZ", none, now);
                check("大纲：多关键字需同时命中；无匹配返回空",
                    multi.Count == 2 && multi[1].Id == "T3" && miss.Count == 0);

                var collapsed = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal) { "进行中" };
                var folded = OutlineBuilder.Build(sample, "", collapsed, now);
                bool foldOk = folded.Count == 7 && folded[0].IsGroup && folded[0].GroupName == "进行中"
                    && folded[0].GroupGlyph == "\uE76C" && folded[1].IsGroup && folded[1].GroupName == "待确认";
                var searchExpanded = OutlineBuilder.Build(sample, "T1", collapsed, now);
                check("大纲：分组可收起；搜索时强制展开命中分组",
                    foldOk && searchExpanded.Count == 2 && searchExpanded[1].Id == "T1");
            }

            // 16) 配置：settings.json 读写、目录默认值与数据库路径解析
            {
                var cfgDir = Path.Combine(Path.GetTempPath(), "deskmemo_cfg_selftest_" + Guid.NewGuid().ToString("N"));
                var cfgPath = Path.Combine(cfgDir, "settings.json");
                var empty = AppSettings.ReadFile(cfgPath);
                check("配置：配置文件缺失时回退空配置（使用默认目录）", empty.DbDir == null && empty.LogDir == null);
                check("配置：透明度默认 100%、明暗风格默认跟随系统",
                    AppSettings.NormalizeOpacity(empty.OpacityPercent) == 100
                    && AppSettings.NormalizeTheme(empty.Theme) == AppSettings.ThemeSystem
                    && AppSettings.NormalizeTheme(null) == AppSettings.ThemeSystem);

                AppSettings.WriteFile(cfgPath, @"D://Smart2ToData", @"D://Smart2ToLogs", 75, "light");
                var cfgLoaded = AppSettings.ReadFile(cfgPath);
                check("配置：数据库工作目录、日志目录、透明度与明暗风格可持久化读回",
                    cfgLoaded.DbDir == @"D://Smart2ToData" && cfgLoaded.LogDir == @"D://Smart2ToLogs"
                    && cfgLoaded.OpacityPercent == 75 && cfgLoaded.Theme == "light");

                // 旧目录配置迁移：保留字体等配置，旧默认日志目录清空以跟随新默认
                var migOldDir = Path.Combine(cfgDir, "old");
                var migNewDir = Path.Combine(cfgDir, "new");
                Directory.CreateDirectory(migOldDir);
                var oldCfg = Path.Combine(migOldDir, "settings.json");
                AppSettings.WriteFile(oldCfg, null, migOldDir, 88, "dark", "KaiTi", null, null, 12, 14.5, false, true);
                var migNewCfg = Path.Combine(migNewDir, "settings.json");
                check("配置：旧版 settings.json 自动迁移（保留字体字号，旧默认日志目录改随新默认，不覆盖已有配置）",
                    AppSettings.MigrateSettingsFile(oldCfg, migNewCfg, migOldDir)
                    && File.Exists(migNewCfg)
                    && AppSettings.ReadFile(migNewCfg).LogDir == null
                    && AppSettings.ReadFile(migNewCfg).FontFamily == "KaiTi"
                    && AppSettings.ReadFile(migNewCfg).OpacityPercent == 88
                    && !AppSettings.MigrateSettingsFile(oldCfg, migNewCfg, migOldDir));

                check("时间轴范围：默认周（7 天），支持日/月/年/全部，非法值回退周",
                    AppSettings.NormalizeTimelineRange(null) == AppSettings.RangeWeek
                    && AppSettings.NormalizeTimelineRange("bogus") == AppSettings.RangeWeek
                    && AppSettings.NormalizeTimelineRange("ALL") == AppSettings.RangeAll
                    && AppSettings.TimelineRangeWindow(null) == TimeSpan.FromDays(7)
                    && AppSettings.TimelineRangeWindow("day") == TimeSpan.FromDays(1)
                    && AppSettings.TimelineRangeWindow("week") == TimeSpan.FromDays(7)
                    && AppSettings.TimelineRangeWindow("month") == TimeSpan.FromDays(30)
                    && AppSettings.TimelineRangeWindow("year") == TimeSpan.FromDays(365)
                    && AppSettings.TimelineRangeWindow("all") == null);
                var trCfg = Path.Combine(cfgDir, "range_settings.json");
                AppSettings.WriteFile(trCfg, null, null, null, null, null, null, null, null, null, null, null, null);
                check("时间轴范围：旧配置无该字段时回退默认周，保存后可读回全部",
                    AppSettings.ReadFile(trCfg).TimelineRange == AppSettings.RangeWeek
                    && AppSettings.NormalizeTimelineRange(AppSettings.ReadFile(trCfg).TimelineRange) == AppSettings.RangeWeek);
                AppSettings.WriteFile(trCfg, null, null, null, null, null, null, null, null, null, null, null, "all");
                check("时间轴范围：写入 all 后可读回",
                    AppSettings.ReadFile(trCfg).TimelineRange == AppSettings.RangeAll);
                check("时间轴范围：自定义天数按 1–3650 夹取，非法回退默认 14",
                    TimeSpan.FromDays(30) == AppSettings.TimelineRangeWindow("custom", 30)
                    && AppSettings.TimelineRangeWindow("custom", 99999) == TimeSpan.FromDays(3650)
                    && AppSettings.TimelineRangeWindow("custom", 0) == TimeSpan.FromDays(1)
                    && AppSettings.TimelineRangeWindow("custom", null) == TimeSpan.FromDays(14)
                    && AppSettings.NormalizeTimelineRange("custom") == AppSettings.RangeCustom);
                AppSettings.WriteFile(trCfg, null, null, null, null, null, null, null, null, null, null, null, "custom", 21);
                check("时间轴范围：写入 custom + 天数后可读回（21 天）",
                    AppSettings.ReadFile(trCfg).TimelineRange == AppSettings.RangeCustom
                    && AppSettings.ReadFile(trCfg).TimelineCustomDays == 21
                    && AppSettings.TimelineRangeWindow(AppSettings.ReadFile(trCfg).TimelineRange,
                        AppSettings.ReadFile(trCfg).TimelineCustomDays) == TimeSpan.FromDays(21));

                check("配置：数据库文件为 <工作目录>\\smart2do.db，留空走默认目录",
                    AppSettings.DbPathFor(@"D:\Smart2ToData") == Path.Combine(@"D:\Smart2ToData", "smart2do.db")
                    && AppSettings.DbPathFor("") == Path.Combine(AppSettings.DefaultDbDir, "smart2do.db")
                    && AppSettings.DefaultLogDir == TaskBoard.RuntimeDataDir());

                // 字体 / 字号配置
                AppSettings.WriteFile(cfgPath, null, null, 100, "dark", "KaiTi", "SimSun", "Microsoft YaHei UI", 10, 13.5, true, true);
                var tf = AppSettings.ReadFile(cfgPath);
                check("字体：统一 / 分开字体、分开开关、字号与标题加粗可持久化读回",
                    tf.FontFamily == "KaiTi" && tf.TitleFontFamily == "SimSun" && tf.ContentFontFamily == "Microsoft YaHei UI"
                    && tf.ContentFontSize == 10 && tf.TitleFontSize == 13.5
                    && tf.SplitTypography == true && tf.TitleBold == true);

                AppSettings.WriteFile(cfgPath, null, null, 100, "light");
                var tfDefault = AppSettings.ReadFile(cfgPath);
                check("字体：旧配置无字体字段时回退默认（统一字体、12 / 14.5、加粗、不分开）",
                    tfDefault.FontFamily == AppSettings.DefaultFontFamily
                    && tfDefault.ContentFontSize == 12 && tfDefault.TitleFontSize == 14.5
                    && tfDefault.SplitTypography == false && tfDefault.TitleBold == true);

                check("字体：字号按 0.5 步进并夹在范围内，非法值回退默认",
                    AppSettings.NormalizeFontSize(99, 12, 7, 20) == 20
                    && AppSettings.NormalizeFontSize(1, 12, 7, 20) == 7
                    && AppSettings.NormalizeFontSize(9.26, 12, 7, 20) == 9.5
                    && AppSettings.NormalizeFontSize(9.74, 12, 7, 20) == 9.5
                    && AppSettings.NormalizeFontSize(double.NaN, 12, 7, 20) == 12
                    && AppSettings.NormalizeFontSize(null, 12, 7, 20) == 12);

                check("字体：统一字体留空回退默认，分开字体名去空白，空字体回退默认字体对象",
                    AppSettings.NormalizeFontFamily("") == AppSettings.DefaultFontFamily
                    && AppSettings.NormalizeFontFamily("  楷体 ") == "楷体"
                    && AppSettings.NormalizeFontName("  楷体 ") == "楷体"
                    && Typography.ToFontFamily("").Source == AppSettings.DefaultFontFamily
                    && Typography.ToFontFamily("KaiTi").Source == "KaiTi");
                try { Directory.Delete(cfgDir, true); } catch { }
            }

            // 17) 任务外观：自定义颜色 / 手动高亮（未设置时保持默认：按剩余时间配色 + 截止前 5 分钟呼吸）
            {
                var now = new DateTime(2026, 12, 31, 12, 0, 0);
                TaskItem Make(TimeSpan delta) => new TaskItem
                {
                    Id = "T1", Desc = "样式测试", Status = "进行中",
                    Due = now + delta, Delta = delta, DueText = (now + delta).ToString("yyyy-MM-dd HH:mm"),
                };
                System.Windows.Media.Color ColorOf(System.Windows.Media.Brush b)
                    => (b as System.Windows.Media.SolidColorBrush)?.Color ?? default;

                var far = Make(TimeSpan.FromHours(30));   // 超过 1 天：默认强调色为黄色
                var near = Make(TimeSpan.FromMinutes(2));

                var defFar = TaskVm.From(far, true, true);
                check("时间轴：左侧日期显示为 yyyy/MM/dd（含年份），下方时间为 HH:mm:ss",
                    defFar.DateText == "2027/01/01" && defFar.DateText.Length == 10
                    && defFar.DateText[4] == '/' && defFar.DateText[7] == '/'
                    && defFar.TimeText == "18:00:00");

                // 时间线树布局：0 左（默认）/ 1 中（左右交替）/ 2 右
                var layoutRight = TaskVm.From(far, true, true, null, 2, false);
                check("时间线布局：左侧（默认）箭头朝左日期右对齐；右侧模式箭头朝右日期左对齐",
                    defFar.ArrowLeftVis == System.Windows.Visibility.Visible
                    && defFar.ArrowRightVis == System.Windows.Visibility.Collapsed
                    && defFar.DateAlign == System.Windows.HorizontalAlignment.Right
                    && defFar.CenterLeftVis == System.Windows.Visibility.Collapsed
                    && defFar.CenterRightVis == System.Windows.Visibility.Collapsed
                    && layoutRight.ArrowLeftVis == System.Windows.Visibility.Collapsed
                    && layoutRight.ArrowRightVis == System.Windows.Visibility.Visible
                    && layoutRight.DateAlign == System.Windows.HorizontalAlignment.Left);
                var centerLeft = TaskVm.From(far, true, true, null, 1, true);
                var centerRight = TaskVm.From(far, true, true, null, 1, false);
                check("时间线布局：中间左右交替（左列项箭头朝右、右列项箭头朝左）",
                    centerLeft.CenterLeftVis == System.Windows.Visibility.Visible
                    && centerLeft.CenterRightVis == System.Windows.Visibility.Collapsed
                    && centerLeft.ArrowRightVis == System.Windows.Visibility.Visible
                    && centerRight.CenterRightVis == System.Windows.Visibility.Visible
                    && centerRight.CenterLeftVis == System.Windows.Visibility.Collapsed
                    && centerRight.ArrowLeftVis == System.Windows.Visibility.Visible);
                var defNear = TaskVm.From(near, true, true);
                check("外观：未设置颜色/高亮时走默认（远期默认强调色且不呼吸、临期自动呼吸）",
                    !defFar.HasCustomColor && !defFar.IsHighlighted && !defFar.IsDueSoon
                    && ColorOf(defFar.Accent) == ThemeManager.CurrentPalette.TaskAccent
                    && defNear.IsHighlighted && defNear.IsDueSoon);

                var blue = new TaskStyle { Color = "#5aa9ff" };
                var custom = TaskVm.From(far, true, true, blue);
                check("外观：设置颜色后覆盖默认强调色且仍按时间决定是否呼吸",
                    custom.HasCustomColor && ColorOf(custom.Accent) == System.Windows.Media.Color.FromRgb(0x5A, 0xA9, 0xFF)
                    && !custom.IsHighlighted);

                var forced = TaskVm.From(far, true, true, new TaskStyle { Color = "#5AA9FF", Highlight = true });
                check("外观：手动高亮让远期任务也进入高亮，并采用自定义色系",
                    forced.IsHighlighted && !forced.IsDueSoon
                    && ColorOf(forced.HighlightBorder) == System.Windows.Media.Color.FromRgb(0x5A, 0xA9, 0xFF)
                    && ColorOf(forced.HighlightBackground) != System.Windows.Media.Color.FromRgb(0x3B, 0x2F, 0x1B));

                var muted = TaskVm.From(near, true, true, new TaskStyle { Highlight = false });
                check("外观：关闭高亮后临期任务不再呼吸（自动判定仍为即将到期）",
                    muted.IsDueSoon && !muted.IsHighlighted);

                var doneItem = Make(TimeSpan.FromMinutes(2));
                doneItem.Status = "已完成";
                var doneVm = TaskVm.From(doneItem, true, true, new TaskStyle { Highlight = true, Color = "#52D273" });
                check("外观：已完成任务即使手动高亮也不呼吸，自定义颜色仍可显示",
                    doneVm.IsCompleted && !doneVm.IsHighlighted
                    && ColorOf(doneVm.Accent) == System.Windows.Media.Color.FromRgb(0x52, 0xD2, 0x73));

                check("外观：颜色规范化（大小写/缺 # 补全）与非法值回退",
                    TaskStylePalette.NormalizeColor("5aa9ff") == "#5AA9FF"
                    && TaskStylePalette.NormalizeColor("#abc") == "#AABBCC"
                    && TaskStylePalette.NormalizeColor("not-a-color") == null
                    && TaskStylePalette.NameOf("#5AA9FF") == "蓝色"
                    && new TaskStyle { Color = "", Highlight = null }.IsEmpty
                    && !new TaskStyle { Highlight = false }.IsEmpty);

                var styleBoard = new TaskBoard(Path.Combine(Path.GetTempPath(), "no_board.md"), statePath: Path.Combine(Path.GetTempPath(), "deskmemo_style_state_" + Guid.NewGuid().ToString("N") + ".json"));
                styleBoard.UpdateState(s =>
                {
                    s.TaskStyles = new System.Collections.Generic.Dictionary<string, TaskStyle>
                    {
                        ["T1"] = new TaskStyle { Color = "#5AA9FF", Highlight = true },
                        ["T2"] = new TaskStyle { Highlight = false },
                    };
                });
                var styleLoaded = styleBoard.LoadState();
                var savedT1 = styleLoaded.TaskStyles != null && styleLoaded.TaskStyles.TryGetValue("T1", out var s1) ? s1 : null;
                var savedT2 = styleLoaded.TaskStyles != null && styleLoaded.TaskStyles.TryGetValue("T2", out var s2) ? s2 : null;
                check("外观：颜色与高亮随状态文件持久化读回",
                    savedT1 != null && savedT1.Color == "#5AA9FF" && savedT1.Highlight == true
                    && savedT2 != null && savedT2.Color == null && savedT2.Highlight == false);
                try { File.Delete(styleBoard.StatePath); } catch { }

                var outlineTasks = new System.Collections.Generic.List<TaskItem> { far };
                var styleMap = new System.Collections.Generic.Dictionary<string, TaskStyle> { ["T1"] = new TaskStyle { Color = "#5AA9FF" } };
                var outlineStyled = OutlineBuilder.Build(outlineTasks, "", new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal), now, styleMap);
                check("外观：侧边栏大纲同步使用自定义颜色",
                    outlineStyled.Count == 2 && ColorOf(outlineStyled[1].Accent) == System.Windows.Media.Color.FromRgb(0x5A, 0xA9, 0xFF));
            }

            // 18) 主题与透明度：解析规则、钳制、调色板差异
            {
                check("主题：跟随系统时按系统开关解析浅色/深色",
                    ThemeManager.ResolveTheme("system", true) == ThemeKind.Light
                    && ThemeManager.ResolveTheme("system", false) == ThemeKind.Dark);
                check("主题：浅色/深色固定模式不受系统开关影响",
                    ThemeManager.ResolveTheme("light", false) == ThemeKind.Light
                    && ThemeManager.ResolveTheme("dark", true) == ThemeKind.Dark
                    && ThemeManager.ResolveTheme("unknown", false) == ThemeKind.Dark);
                check("主题：浅色调色板与深色调色板配色不同（卡片底色/文字/强调色）",
                    ThemePalette.Light.CardBackground != ThemePalette.Dark.CardBackground
                    && ThemePalette.Light.Text != ThemePalette.Dark.Text
                    && ThemePalette.Light.TaskAccent != ThemePalette.Dark.TaskAccent);
                check("透明度：百分比规范化并夹在 40–100，系数换算正确",
                    AppSettings.NormalizeOpacity(10) == 40
                    && AppSettings.NormalizeOpacity(250) == 100
                    && AppSettings.NormalizeOpacity(double.NaN) == 100
                    && Math.Abs(AppSettings.OpacityFactor(70) - 0.70) < 0.0001
                    && Math.Abs(AppSettings.OpacityFactor(0) - 0.40) < 0.0001);
                check("主题：主题规范化仅接受 system/light/dark",
                    AppSettings.NormalizeTheme(" LIGHT ") == "light"
                    && AppSettings.NormalizeTheme("dark") == "dark"
                    && AppSettings.NormalizeTheme("neon") == "system");
            }

            say(fail == 0 ? "ALL PASS" : $"{fail} FAILED");
            try { File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false)); } catch { }
            return fail == 0 ? 0 : 1;
        }
    }
}
