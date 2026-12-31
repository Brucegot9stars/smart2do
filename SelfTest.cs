using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;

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
            // 最小化悬浮计时图标开关：缺省为 null（代码按开启处理），关闭状态可持久化
            check("状态：DockIcon 缺省为 null（代码按开启处理）", st.LoadState().DockIcon == null);
            st.UpdateState(s => { s.DockIcon = false; });
            check("状态：DockIcon 开关可持久化", st.LoadState().DockIcon == false);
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
                    && added.Owner == "测试员" && added.DueText == "2026-12-31 18:00" && added.Status == "未开始";
                check("AddTask：新增任务写入临时看板且各列解析正确", newId != null && rowOk);
                say("      (new id = " + newId + ")");

                // 编辑已添加任务：六段内容 + 截止回写，ID / 责任人 / 提出日期 / 状态保持不变
                string proposed0 = added?.Proposed ?? "";
                bool editOk = newId != null && ts.UpdateTask(newId, "改后事项", "后天 14:00", "会议室 B", "李四",
                    "改后任务", "改后注意", "改后备注", "2027-01-05 09:30") == newId;
                var edited = ts.ReadBoardTasks().Find(t => t.Id == newId);
                bool editRowOk = edited != null
                    && edited.Desc == "改后事项" && edited.Time == "后天 14:00" && edited.Place == "会议室 B"
                    && edited.People == "李四" && edited.Task == "改后任务" && edited.Note == "改后注意"
                    && edited.Other == "改后备注" && edited.DueText == "2027-01-05 09:30"
                    && edited.Owner == "测试员" && edited.Proposed == proposed0
                    && edited.Status == "未开始" && ts.ReadBoardTasks().Count == all.Count;
                check("UpdateTask：编辑已添加任务回写六段内容与截止，保留 ID / 责任人 / 提出日期 / 状态", editOk && editRowOk);
                check("UpdateTask：任务不存在时不改动文件并返回 null",
                    ts.UpdateTask("T99999", "x", "", "", "", "", "", "", "2027-01-01 00:00") == null
                    && ts.ReadBoardTasks().Count == all.Count);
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
                check("SQLite：Markdown 新增任务能同步进库", newId != null && added != null && added.Desc == "同步测试事项" && added.Status == "未开始");

                // Markdown 侧编辑任务 → 同步进 SQLite（事项 / 截止更新，状态不变）
                bool mdEditOk = newId != null && nb.UpdateTask(newId, "同步编辑后事项", "明天 11:00", "会议室 C", "王五",
                    "同步任务2", "注意2", "备注2", "2027-01-03 11:00") == newId;
                sDb.SyncFromMarkdown(sBoard, "任务看板.md", out _, out var needEdit);
                var editedRow = sDb.ReadBoardTasks(DateTime.Now).Find(t => t.Id == newId);
                check("SQLite：Markdown 编辑任务能同步进库（字段更新、状态保留）",
                    mdEditOk && !needEdit && editedRow != null && editedRow.Desc == "同步编辑后事项"
                    && editedRow.Place == "会议室 C" && editedRow.DueText == "2027-01-03 11:00"
                    && editedRow.Status == "未开始" && editedRow.Owner == "测试员");

                // SQLite 侧改状态 → 同步时检测到「只有库变了」→ 回写 Markdown
                bool stOk = sDb.UpdateStatus(newId, "已完成");
                sDb.SyncFromMarkdown(sBoard, "任务看板.md", out _, out var need3);
                string mdStatus = new TaskBoard(sBoard).ReadBoardTasks().Find(t => t.Id == newId)?.Status;
                bool expOk = need3 && sDb.ExportToBoard(sBoard);
                if (need3) sDb.MarkExported(sBoard);
                string mdStatus2 = new TaskBoard(sBoard).ReadBoardTasks().Find(t => t.Id == newId)?.Status;
                check("SQLite：库侧状态变更会被检测并回写看板", stOk && need3 && expOk && mdStatus == "未开始" && mdStatus2 == "已完成");

                // 导出后两边重新一致：再次同步不应再要求回写
                sDb.SyncFromMarkdown(sBoard, "任务看板.md", out _, out var need4);
                var afterExp = new TaskBoard(sBoard).ReadBoardTasks().Find(t => t.Id == newId);
                check("SQLite：导出后看板与库一致（列未丢失、状态保留）",
                    !need4 && afterExp != null && afterExp.Status == "已完成" && afterExp.DueText == "2027-01-03 11:00" && afterExp.Owner == "测试员"
                    && afterExp.Desc == "同步编辑后事项" && afterExp.Place == "会议室 C");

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
                    && all[7].IsGroup && all[7].GroupName == "取消" && all[8].Id == "T4";
                check("大纲：按状态分组（进行中/待确认/已完成/取消，旧已废弃归一为取消）且组内按截止排序", grouped);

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
                check("配置：番茄计数严厉模式默认关闭（缺省回退 false），可随 settings.json 开启并读回",
                    new AppSettings().StrictPomodoro == null
                    && tfDefault.StrictPomodoro == false);
                AppSettings.WriteFile(cfgPath, null, null, 100, "light", null, null, null, null, null, null, null, null, null, true);
                check("配置：严厉模式开启后写入 settings.json 可读回 true",
                    AppSettings.ReadFile(cfgPath).StrictPomodoro == true);

                // 任务编辑页面「空项不展示」：默认展示；勾选后可读写回来，且不影响严厉模式
                AppSettings.WriteFile(cfgPath, null, null, 100, "light");
                var tfHideDefault = AppSettings.ReadFile(cfgPath);
                check("配置：任务编辑页面「空项不展示」默认关闭（默认展示全部项），缺省回退 false",
                    new AppSettings().HideEmptyTaskFields == null
                    && tfHideDefault.HideEmptyTaskFields == false);
                AppSettings.WriteFile(cfgPath, null, null, 100, "light", null, null, null, null, null, null, null, null, null, true, true);
                var tfHideOn = AppSettings.ReadFile(cfgPath);
                check("配置：空项不展示开启后写入 settings.json 可读回 true，严厉模式保持不变",
                    tfHideOn.HideEmptyTaskFields == true && tfHideOn.StrictPomodoro == true);
                // 时间轴卡片「空项不展示」：默认展示全部项（空值为 —）；开启后仅折叠空项，事项始终展示
                var hideItem = new TaskItem
                {
                    Id = "T1", Desc = "空项测试", Time = "10:00", Place = "", People = "  ", Task = "", Note = "", Other = "",
                    Due = new DateTime(2026, 12, 31, 18, 0, 0), Delta = TimeSpan.FromHours(2),
                };
                var vmShowAll = TaskVm.From(hideItem, true, true, null, 0, false, null, false, null, 0, false);
                var vmHideEmpty = TaskVm.From(hideItem, true, true, null, 0, false, null, false, null, 0, true);
                check("时间轴卡片：空项不展示默认关闭时全部字段行展示，空值显示为 —",
                    vmShowAll.TimeVis == System.Windows.Visibility.Visible && vmShowAll.PlaceVis == System.Windows.Visibility.Visible
                    && vmShowAll.PeopleVis == System.Windows.Visibility.Visible && vmShowAll.TaskVis == System.Windows.Visibility.Visible
                    && vmShowAll.NoteVis == System.Windows.Visibility.Visible && vmShowAll.OtherVis == System.Windows.Visibility.Visible
                    && vmShowAll.FieldPlace == "—" && vmShowAll.FieldPeople == "—");
                check("时间轴卡片：开启空项不展示后仅折叠空项（事项始终展示，有内容的项保留）",
                    vmHideEmpty.TimeVis == System.Windows.Visibility.Visible
                    && vmHideEmpty.PlaceVis == System.Windows.Visibility.Collapsed && vmHideEmpty.PeopleVis == System.Windows.Visibility.Collapsed
                    && vmHideEmpty.TaskVis == System.Windows.Visibility.Collapsed && vmHideEmpty.NoteVis == System.Windows.Visibility.Collapsed
                    && vmHideEmpty.OtherVis == System.Windows.Visibility.Collapsed
                    && vmHideEmpty.FieldMatter == "空项测试" && vmHideEmpty.FieldTime == "10:00"
                    && TaskVm.FieldRowVis(false, "") == System.Windows.Visibility.Visible
                    && TaskVm.FieldRowVis(true, "") == System.Windows.Visibility.Collapsed
                    && TaskVm.FieldRowVis(true, "有内容") == System.Windows.Visibility.Visible);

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

            // 19) 任务状态体系：推荐六态与兼容映射
            {
                check("状态：推荐集合为 未开始/进行中/挂起/待确认/已完成/取消，旧已废弃归一为取消",
                    TaskStatus.Order.Length == 6
                    && TaskStatus.Order.Contains("未开始") && TaskStatus.Order.Contains("进行中")
                    && TaskStatus.Order.Contains("挂起") && TaskStatus.Order.Contains("待确认")
                    && TaskStatus.Order.Contains("已完成") && TaskStatus.Order.Contains("取消")
                    && TaskStatus.Normalize("已废弃") == TaskStatus.Cancelled
                    && TaskStatus.Normalize("") == TaskStatus.NotStarted
                    && TaskStatus.Normalize(" `进行中` ") == TaskStatus.InProgress
                    && TaskStatus.IsVisible("未开始") && TaskStatus.IsVisible("挂起")
                    && !TaskStatus.IsVisible("取消") && !TaskStatus.IsVisible("已废弃"));
            }

            // 20) 番茄钟：状态机、focus_sessions 记录表、年度/任务统计、会话持久化
            {
                var fDir = Path.Combine(Path.GetTempPath(), "deskmemo_focus_selftest_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(fDir);
                var fDb = new SqliteStore(Path.Combine(fDir, "smart2do.db"));
                var statusCalls = new System.Collections.Generic.List<string>();
                var fc = new FocusController { Db = fDb, ApplyStatus = (id, st) => statusCalls.Add(id + ":" + st) };
                var t0 = new DateTime(2026, 3, 1, 9, 0, 0);

                fc.Start("T1", "写方案", t0);
                var r1 = fDb.ReadFocusRecords("T1");
                check("番茄钟：Start With Tomato 进入进行中并开启计时段，写入 focus_sessions",
                    fc.Phase == FocusPhase.Running && fc.CurrentTaskId == "T1"
                    && statusCalls.Contains("T1:进行中")
                    && r1.Count == 1 && r1[0].StartedAt == t0 && r1[0].EndedAt == null
                    && r1[0].EndReason == "running" && r1[0].SegmentNo == 1 && r1[0].Day == "2026-03-01");
                check("番茄钟：计时按当前段时间实时累计，格式化 HH:mm:ss",
                    (int)fc.ElapsedSeconds(t0.AddSeconds(90)) == 90
                    && FocusController.FormatElapsed(3661) == "01:01:01"
                    && FocusController.FormatElapsed(-5) == "00:00:00");

                fc.Pause(t0.AddMinutes(10));   // 本段 600 秒
                var recPaused = fDb.ReadFocusRecords("T1")[0];
                check("番茄钟：暂停转为挂起并记录中断时间与本段时长",
                    fc.Phase == FocusPhase.Suspended && statusCalls.Contains("T1:挂起")
                    && recPaused.EndReason == "paused" && (int)recPaused.DurationSeconds == 600
                    && recPaused.SuspendStartedAt == t0.AddMinutes(10) && recPaused.EndedAt == t0.AddMinutes(10));

                fc.Resume(t0.AddMinutes(12));  // 挂起中断 120 秒
                var recsAfterResume = fDb.ReadFocusRecords("T1");
                check("番茄钟：继续后开启新计时段并补写挂起中断时长",
                    fc.Phase == FocusPhase.Running && recsAfterResume.Count == 2
                    && recsAfterResume[0].ResumedAt == t0.AddMinutes(12) && (int)recsAfterResume[0].SuspendSeconds == 120
                    && recsAfterResume[1].StartReason == "resume" && recsAfterResume[1].SegmentNo == 2);
                check("番茄钟：恢复后累计时长包含之前计时段",
                    (int)fc.ElapsedSeconds(t0.AddMinutes(13)) == 660);

                fc.Start("T2", "另一个任务", t0.AddMinutes(15));   // T1 第二段 180 秒，自动挂起
                var t1Recs = fDb.ReadFocusRecords("T1");
                check("番茄钟：启动新任务自动挂起上一个进行中任务并保存当前计时段",
                    fc.CurrentTaskId == "T2" && fc.Phase == FocusPhase.Running
                    && statusCalls[statusCalls.Count - 1] == "T2:进行中"
                    && t1Recs.Count == 2 && t1Recs[1].EndReason == "switched"
                    && (int)t1Recs[1].DurationSeconds == 180
                    && t1Recs[1].SuspendStartedAt == t0.AddMinutes(15));

                fc.Reset(true, t0.AddMinutes(16)); // T2 第一段 60 秒；保持进行中并从零继续
                var t2Recs = fDb.ReadFocusRecords("T2");
                check("番茄钟：重置保持当前状态（写入记录并清空本次计时）",
                    fc.Phase == FocusPhase.Running && fc.CurrentTaskId == "T2"
                    && (int)fc.ElapsedSeconds(t0.AddMinutes(16).AddSeconds(10)) == 10
                    && t2Recs.Count == 2 && t2Recs[0].EndReason == "reset"
                    && (int)t2Recs[0].DurationSeconds == 60 && t2Recs[1].StartReason == "reset_keep");

                fc.Reset(false, t0.AddMinutes(17)); // 回到未开始
                var t2Recs2 = fDb.ReadFocusRecords("T2");
                check("番茄钟：重置回到未开始并结束会话",
                    fc.Phase == FocusPhase.Idle && fc.CurrentTaskId == null
                    && statusCalls.Contains("T2:未开始")
                    && t2Recs2[t2Recs2.Count - 1].EndReason == "reset");

                fc.Start("T3", "三号任务", t0.AddHours(2));
                fc.Stop(t0.AddHours(2).AddSeconds(300));
                var t3Recs = fDb.ReadFocusRecords("T3");
                check("番茄钟：停止标记已完成并结算数据",
                    fc.Phase == FocusPhase.Idle && statusCalls.Contains("T3:已完成")
                    && t3Recs.Count == 1 && t3Recs[0].EndReason == "stopped"
                    && (int)t3Recs[0].DurationSeconds == 300
                    && t3Recs[0].EndedAt == t0.AddHours(2).AddSeconds(300));

                var daySums = fDb.SummarizeFocusByDay(2026);
                var taskSums = fDb.SummarizeFocusByTask(2026);
                check("耗时统计：可按日 / 按任务汇总，并支持年度过滤",
                    daySums.Count == 1 && daySums[0].Day == "2026-03-01"
                    && (int)daySums[0].TotalSeconds == 1200
                    && (int)fDb.TotalFocusSeconds(2026) == 1200
                    && taskSums.Exists(x => x.TaskId == "T1" && (int)x.TotalSeconds == 780 && x.Segments == 2)
                    && taskSums.Exists(x => x.TaskId == "T2" && (int)x.TotalSeconds == 120 && x.Segments == 2)
                    && taskSums.Exists(x => x.TaskId == "T3" && (int)x.TotalSeconds == 300)
                    && fDb.SummarizeFocusByTask(2025).Count == 0
                    && fDb.TotalFocusSeconds(2025) == 0);

                // 耗费番茄数：有效工时每 25min（1500s）折算 1 个番茄，保留两位小数；记录在时间统计表 focus_sessions.pomodoro_count
                check("番茄钟：有效工时按 25min 折算番茄数并保留两位小数",
                    PomodoroMath.Count(1500) == 1.0
                    && PomodoroMath.Count(3750) == 2.5
                    && PomodoroMath.Count(0) == 0
                    && PomodoroMath.Count(-30) == 0
                    && PomodoroMath.Format(PomodoroMath.Count(600)) == "0.40"
                    && PomodoroMath.Format(PomodoroMath.Count(100)) == "0.07"
                    && PomodoroMath.Format(PomodoroMath.Count(3333)) == "2.22"
                    && PomodoroMath.Format(0) == "0.00"
                    && PomodoroMath.Format(2.5) == "2.50");
                var pomoRecsT1 = fDb.ReadFocusRecords("T1");
                var pomoRecsT3 = fDb.ReadFocusRecords("T3");
                check("番茄钟：时间统计表每段记录耗费番茄数（duration_seconds / 1500，两位小数）",
                    pomoRecsT1.Count == 2
                    && PomodoroMath.Format(pomoRecsT1[0].PomodoroCount) == "0.40"
                    && PomodoroMath.Format(pomoRecsT1[1].PomodoroCount) == "0.12"
                    && pomoRecsT3.Count == 1
                    && PomodoroMath.Format(pomoRecsT3[0].PomodoroCount) == "0.20");
                check("番茄钟：任务完成后的耗费番茄数按有效总工时汇总（T1 780s=0.52、T2 120s=0.08、T3 300s=0.20）",
                    PomodoroMath.Format(fDb.TaskPomodoroCount("T1")) == "0.52"
                    && PomodoroMath.Format(fDb.TaskPomodoroCount("T2")) == "0.08"
                    && PomodoroMath.Format(fDb.TaskPomodoroCount("T3")) == "0.20"
                    && PomodoroMath.Format(fDb.TaskPomodoroCount("T9")) == "0.00"
                    && taskSums.Exists(x => x.TaskId == "T1" && PomodoroMath.Format(x.PomodoroCount) == "0.52")
                    && taskSums.Exists(x => x.TaskId == "T2" && PomodoroMath.Format(x.PomodoroCount) == "0.08")
                    && taskSums.Exists(x => x.TaskId == "T3" && PomodoroMath.Format(x.PomodoroCount) == "0.20"));

                // 严厉模式番茄计数：未满 25min 被中断不记录，未满 25min 被完成仍记录
                check("番茄钟：严厉模式折算规则（关闭按工时；开启后中断未满25min记0、完成照记、满25min照记）",
                    PomodoroMath.CountForSegment(600, "paused", false) == 0.40
                    && PomodoroMath.CountForSegment(600, "stopped", false) == 0.40
                    && PomodoroMath.CountForSegment(600, "paused", true) == 0
                    && PomodoroMath.CountForSegment(1499, "paused", true) == 0
                    && PomodoroMath.CountForSegment(1499, "switched", true) == 0
                    && PomodoroMath.CountForSegment(1499, "reset", true) == 0
                    && PomodoroMath.CountForSegment(1500, "paused", true) == 1.0
                    && PomodoroMath.CountForSegment(3000, "switched", true) == 2.0
                    && PomodoroMath.CountForSegment(600, "stopped", true) == 0.40
                    && PomodoroMath.CountForSegment(100, "stopped", true) == 0.07
                    && PomodoroMath.CountForSegment(0, "stopped", true) == 0);
                var sDb = new SqliteStore(Path.Combine(fDir, "strict_focus.db"));
                var sc = new FocusController { Db = sDb, ApplyStatus = (id, st) => { }, StrictPomodoro = true };
                var s0 = new DateTime(2026, 4, 1, 9, 0, 0);
                // S1：10min 暂停（中断→0）→ 继续 30min 暂停（满 25min→1.20）→ 挂起中停止（完成，仍 1.20）
                sc.Start("S1", "严厉一", s0);
                sc.Pause(s0.AddMinutes(10));
                sc.Resume(s0.AddMinutes(11));
                sc.Pause(s0.AddMinutes(41));
                sc.Stop(s0.AddMinutes(42));
                var s1Recs = sDb.ReadFocusRecords("S1");
                check("番茄钟：严厉模式下未满 25min 被中断（暂停 / 切换 / 重置）记 0，满 25min 计时段照常折算",
                    s1Recs.Count == 2
                    && s1Recs[0].EndReason == "paused" && PomodoroMath.Format(s1Recs[0].PomodoroCount) == "0.00"
                    && s1Recs[1].EndReason == "stopped" && PomodoroMath.Format(s1Recs[1].PomodoroCount) == "1.20"
                    && PomodoroMath.Format(sDb.TaskPomodoroCount("S1")) == "1.20"
                    && sDb.SummarizeFocusByTask(2026).Any(x => x.TaskId == "S1" && PomodoroMath.Format(x.PomodoroCount) == "1.20"));
                // S2：未满 25min 先暂停（0），挂起中直接停止（完成）→ 该段重新结算记录 0.40
                sc.Start("S2", "严厉二", s0.AddHours(1));
                sc.Pause(s0.AddHours(1).AddMinutes(10));
                var s2AfterPause = sDb.ReadFocusRecords("S2");
                sc.Stop(s0.AddHours(1).AddMinutes(12));
                var s2Recs = sDb.ReadFocusRecords("S2");
                check("番茄钟：严厉模式下未满 25min 挂起后直接完成（停止）仍记录番茄数（0.40）",
                    s2AfterPause.Count == 1 && PomodoroMath.Format(s2AfterPause[0].PomodoroCount) == "0.00"
                    && s2Recs.Count == 1 && s2Recs[0].EndReason == "stopped"
                    && PomodoroMath.Format(s2Recs[0].PomodoroCount) == "0.40"
                    && PomodoroMath.Format(sDb.TaskPomodoroCount("S2")) == "0.40");
                // S3：未满 25min 直接停止（完成）→ 0.40
                sc.Start("S3", "严厉三", s0.AddHours(2));
                sc.Stop(s0.AddHours(2).AddMinutes(10));
                // S4 被 S5 切换中断（switched <25min → 0），S5 完成 10min → 0.40
                sc.Start("S4", "严厉四", s0.AddHours(3));
                sc.Start("S5", "严厉五", s0.AddHours(3).AddMinutes(10));
                sc.Stop(s0.AddHours(3).AddMinutes(20));
                var s4Recs = sDb.ReadFocusRecords("S4");
                var s3Recs = sDb.ReadFocusRecords("S3");
                var s5Recs = sDb.ReadFocusRecords("S5");
                check("番茄钟：严厉模式下切换任务中断（未满 25min）记 0，未满 25min 完成任务记 0.40",
                    s4Recs.Count == 1 && s4Recs[0].EndReason == "switched"
                    && PomodoroMath.Format(s4Recs[0].PomodoroCount) == "0.00"
                    && PomodoroMath.Format(sDb.TaskPomodoroCount("S4")) == "0.00"
                    && s3Recs.Count == 1 && s3Recs[0].EndReason == "stopped"
                    && PomodoroMath.Format(s3Recs[0].PomodoroCount) == "0.40"
                    && s5Recs.Count == 1 && PomodoroMath.Format(s5Recs[0].PomodoroCount) == "0.40");
                // 同行严厉模式关闭：同样的 10min 暂停仍按工时记录 0.40
                var nc = new FocusController { Db = sDb, ApplyStatus = (id, st) => { }, StrictPomodoro = false };
                nc.Start("N1", "常规", s0.AddHours(4));
                nc.Pause(s0.AddHours(4).AddMinutes(10));
                var n1Recs = sDb.ReadFocusRecords("N1");
                check("番茄钟：严厉模式关闭时未满 25min 被中断仍按有效工时记录番茄数（0.40）",
                    n1Recs.Count == 1 && n1Recs[0].EndReason == "paused"
                    && PomodoroMath.Format(n1Recs[0].PomodoroCount) == "0.40"
                    && PomodoroMath.Format(sDb.TaskPomodoroCount("N1")) == "0.40");

                // 旧库迁移：focus_sessions 老表缺少 pomodoro_count 列时自动补列并按历史时长回填
                var migPath = Path.Combine(fDir, "legacy_focus.db");
                using (var migConn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = migPath, Pooling = false }.ToString()))
                {
                    migConn.Open();
                    using var mc = migConn.CreateCommand();
                    mc.CommandText = @"CREATE TABLE focus_sessions (
    id INTEGER PRIMARY KEY AUTOINCREMENT, task_id TEXT NOT NULL, task_title TEXT NOT NULL DEFAULT '',
    segment_no INTEGER NOT NULL DEFAULT 1, start_reason TEXT NOT NULL DEFAULT 'start', started_at TEXT NOT NULL,
    ended_at TEXT, duration_seconds REAL NOT NULL DEFAULT 0, suspend_started_at TEXT, resumed_at TEXT,
    suspend_seconds REAL NOT NULL DEFAULT 0, end_reason TEXT NOT NULL DEFAULT 'running', day TEXT NOT NULL DEFAULT '',
    created_at TEXT NOT NULL DEFAULT (datetime('now','localtime')), updated_at TEXT NOT NULL DEFAULT (datetime('now','localtime')));
INSERT INTO focus_sessions(task_id, started_at, ended_at, duration_seconds, end_reason, day)
VALUES('T7', '2026-03-01 09:00:00', '2026-03-01 09:25:00', 1500, 'stopped', '2026-03-01');";
                    mc.ExecuteNonQuery();
                }
                var legacyDb = new SqliteStore(migPath);
                var legacyRecs = legacyDb.ReadFocusRecords("T7");
                check("番茄钟：旧库 focus_sessions 自动迁移补列 pomodoro_count 并按有效时长回填",
                    legacyRecs.Count == 1
                    && PomodoroMath.Format(legacyRecs[0].PomodoroCount) == "1.00"
                    && PomodoroMath.Format(legacyDb.TaskPomodoroCount("T7")) == "1.00");

                // 最后完成任务的斜向红章印：仅该任务卡片显示，文本为两位小数番茄数（高亮态不置灰过头）
                var stampDone = new TaskItem { Id = "T3", Desc = "红章任务", Status = TaskStatus.Completed, Due = new DateTime(2026, 3, 1, 10, 0, 0) };
                var stampOther = new TaskItem { Id = "T4", Desc = "较早完成", Status = TaskStatus.Completed, Due = new DateTime(2026, 3, 1, 10, 0, 0) };
                var stampRunning = new TaskItem { Id = "T3", Desc = "仍在进行", Status = TaskStatus.InProgress, Due = new DateTime(2026, 3, 1, 10, 0, 0) };
                var stampVm = TaskVm.From(stampDone, true, true, null, 0, false, null, false, "T3", 1.25);
                var stampVmOther = TaskVm.From(stampOther, true, true, null, 0, false, null, false, "T3", 1.25);
                var stampVmRunning = TaskVm.From(stampRunning, true, true, null, 0, false, null, false, "T3", 1.25);
                check("红章印：仅最后完成的任务卡片显示红章并展示两位小数番茄数（0.00 / 2.50 补零）",
                    stampVm.StampVis == System.Windows.Visibility.Visible && stampVm.StampText == "1.25"
                    && stampVm.CardOpacity > stampVmOther.CardOpacity
                    && stampVmOther.StampVis == System.Windows.Visibility.Collapsed && stampVmOther.StampText == ""
                    && stampVmRunning.StampVis == System.Windows.Visibility.Collapsed
                    && TaskVm.From(stampDone, true, true, null, 0, false, null, false, "T3", 0).StampText == "0.00"
                    && TaskVm.From(stampDone, true, true, null, 0, false, null, false, "T3", 2.5).StampText == "2.50"
                    && TaskVm.From(stampDone, true, true, null, 0, false, null, false, null, 1.25).StampVis == System.Windows.Visibility.Collapsed);

                var stampStatePath = Path.Combine(fDir, "stamp_state.json");
                var stampStore = new TaskBoard(Path.Combine(Path.GetTempPath(), "no_board.md"), statePath: stampStatePath);
                stampStore.UpdateState(x =>
                {
                    x.LastCompletedTaskId = "T3";
                    x.LastCompletedPomodoro = 1.25;
                    x.LastCompletedAt = "2026-03-01 11:00:00";
                });
                var stampLoaded = stampStore.LoadState();
                check("红章印：最后完成任务 ID / 耗费番茄数 / 完成时间随 widget_state.json 持久化",
                    stampLoaded.LastCompletedTaskId == "T3"
                    && stampLoaded.LastCompletedPomodoro == 1.25
                    && stampLoaded.LastCompletedAt == "2026-03-01 11:00:00");

                // 会话状态持久化（widget_state.json → ActiveFocus）与恢复
                var fStateBoard = new TaskBoard(Path.Combine(Path.GetTempPath(), "no_board.md"),
                    statePath: Path.Combine(fDir, "focus_state.json"));
                var snap = new FocusSessionState
                {
                    TaskId = "T9", TaskTitle = "持久化", SegmentNo = 2, SegmentId = 5,
                    AccumulatedSeconds = 120, SegmentStartedAt = new DateTime(2026, 3, 1, 10, 0, 0),
                    Paused = true, SuspendedAt = new DateTime(2026, 3, 1, 10, 2, 0),
                };
                fStateBoard.UpdateState(x => x.ActiveFocus = snap);
                var loadedFocus = fStateBoard.LoadState().ActiveFocus;
                var fc2 = new FocusController();
                fc2.Restore(loadedFocus, new DateTime(2026, 3, 1, 10, 5, 0));
                check("番茄钟：会话状态随 widget_state.json 持久化并恢复（挂起态计时冻结）",
                    loadedFocus != null && loadedFocus.TaskId == "T9" && loadedFocus.SegmentNo == 2
                    && fc2.Phase == FocusPhase.Suspended && (int)fc2.ElapsedSeconds(new DateTime(2026, 3, 1, 10, 5, 0)) == 120);

                // 外部状态修改（右键/左键改状态）同步结束或挂起会话
                var fc3 = new FocusController { Db = fDb, ApplyStatus = (id, st) => { } };
                fc3.Start("T4", "外部同步", t0.AddDays(1));
                fc3.OnStatusChangedExternally("T4", TaskStatus.Completed, t0.AddDays(1).AddSeconds(45));
                var t4Recs = fDb.ReadFocusRecords("T4");
                check("番茄钟：外部标记已完成时自动结算并结束会话",
                    fc3.Phase == FocusPhase.Idle && t4Recs.Count == 1
                    && t4Recs[0].EndReason == "stopped" && (int)t4Recs[0].DurationSeconds == 45);

                // 最小化悬浮计时图标（任务号 + 计时面板）：文本格式、默认位置、夹取、吸附屏幕边缘、靠边隐藏 / 恢复把手
                check("番茄钟：悬浮计时图标文本格式为「任务代号 HH:mm:ss」",
                    FocusDockLayout.ComposeText("T4", FocusController.FormatElapsed(30)) == "T4 00:00:30"
                    && FocusDockLayout.ComposeText("", "00:00:00") == "T? 00:00:00");

                const int wL = 0, wT = 0, wR = 1920, wB = 1032, iw = 120, ih = 30;
                FocusDockLayout.DefaultPos(wL, wT, wR, wB, iw, ih, FocusDockLayout.DefaultMargin, out int dx0, out int dy0);
                check("番茄钟：悬浮图标默认位于工作区右下角（留 16 边距）",
                    dx0 == wR - iw - 16 && dy0 == wB - ih - 16);

                FocusDockLayout.Clamp(9999, -50, wL, wT, wR, wB, iw, ih, out int c1x, out int c1y);
                FocusDockLayout.Clamp(-30, 9999, wL, wT, wR, wB, iw, ih, out int c2x, out int c2y);
                check("番茄钟：悬浮图标拖动不超出工作区（四边夹取）",
                    c1x == wR - iw && c1y == wT && c2x == wL && c2y == wB - ih);

                FocusDockLayout.Snap(400, 15, iw, ih, wL, wT, wR, wB, 24, out int sTx, out int sTy, out var sTe);
                FocusDockLayout.Snap(11, 400, iw, ih, wL, wT, wR, wB, 24, out int sLx, out int sLy, out var sLe);
                FocusDockLayout.Snap(1790, 400, iw, ih, wL, wT, wR, wB, 24, out int sRx, out int sRy, out var sRe);
                FocusDockLayout.Snap(600, 400, iw, ih, wL, wT, wR, wB, 24, out int sNx, out int sNy, out var sNe);
                check("番茄钟：拖到屏幕边缘附近自动吸附对应边，远离边缘保持自由位置",
                    sTe == FocusDockEdge.Top && sTy == wT && sTx == 400
                    && sLe == FocusDockEdge.Left && sLx == wL && sLy == 400
                    && sRe == FocusDockEdge.Right && sRx == wR - iw && sRy == 400
                    && sNe == FocusDockEdge.None && sNx == 600 && sNy == 400);

                FocusDockLayout.HiddenPos(1800, 400, iw, ih, wL, wT, wR, wB, FocusDockEdge.Right, 8, out int hRx, out int hRy);
                FocusDockLayout.HiddenPos(0, 400, iw, ih, wL, wT, wR, wB, FocusDockEdge.Left, 8, out int hLx, out int hLy);
                FocusDockLayout.HiddenPos(400, 0, iw, ih, wL, wT, wR, wB, FocusDockEdge.Top, 8, out int hTx, out int hTy);
                FocusDockLayout.HiddenPos(400, 1002, iw, ih, wL, wT, wR, wB, FocusDockEdge.Bottom, 8, out int hBx, out int hBy);
                check("番茄钟：靠边隐藏后仅在屏幕内留下 8px 可见把手（四边）",
                    hRx == wR - 8 && hRy == 400 && hRx + iw > wR
                    && hLx == -(iw - 8) && hLy == 400 && hLx + iw == 8
                    && hTx == 400 && hTy == -(ih - 8) && hTy + ih == 8
                    && hBx == 400 && hBy == wB - 8 && hBy + ih > wB);

                FocusDockLayout.RevealRect(1800, 400, iw, ih, wL, wT, wR, wB, FocusDockEdge.Right, 8,
                    out int rl, out int rt, out int rr, out int rb);
                check("番茄钟：靠边隐藏后悬停可见把手热区即可恢复显示（把手外不触发）",
                    rl == wR - 8 && rt == 400 && rr == wR && rb == 400 + ih
                    && FocusDockLayout.IsPointIn(1915, 410, rl, rt, rr, rb)
                    && !FocusDockLayout.IsPointIn(1900, 410, rl, rt, rr, rb)
                    && !FocusDockLayout.IsPointIn(1921, 410, rl, rt, rr, rb));

                check("番茄钟：悬浮图标拖动 / 单击按 4px 位移阈值区分",
                    !FocusDockLayout.ExceedsDragThreshold(3, 0)
                    && FocusDockLayout.ExceedsDragThreshold(4, 0)
                    && FocusDockLayout.ExceedsDragThreshold(0, -5));

                // 最小化悬浮图标开关：缺省开启；靠边吸附/隐藏跟随主界面「贴边隐藏」配置
                check("番茄钟：最小化悬浮图标开关缺省开启（仅显式关闭时关闭）",
                    FocusDockLayout.IsDockEnabled(null) && FocusDockLayout.IsDockEnabled(true)
                    && !FocusDockLayout.IsDockEnabled(false));

                FocusDockLayout.DropPosition(false, 1700, 15, iw, ih, wL, wT, wR, wB, 24,
                    out int dOffX, out int dOffY, out var dOffE);
                FocusDockLayout.DropPosition(false, 9999, -50, iw, ih, wL, wT, wR, wB, 24,
                    out int dClampX, out int dClampY, out var dClampE);
                FocusDockLayout.DropPosition(true, 1900, 15, iw, ih, wL, wT, wR, wB, 24,
                    out int dOnX, out int dOnY, out var dOnE);
                check("番茄钟：靠边隐藏关闭时悬浮图标释放不吸附（仅夹回工作区），开启时吸附边缘",
                    dOffE == FocusDockEdge.None && dOffX == 1700 && dOffY == 15
                    && dClampE == FocusDockEdge.None && dClampX == wR - iw && dClampY == wT
                    && dOnE != FocusDockEdge.None && (dOnX == wR - iw || dOnY == wT));


                try { Directory.Delete(fDir, true); } catch { }
            }

            // 15) 时间轴分类（任务类 / 备忘类）：注册表、独立表格读写、转表、转换分析、视图颜色、SQLite 双表、可见性、大纲
            {
                // 15.1 分类注册表
                check("分类：注册表含任务/备忘两类，规范化与按小节查找正确、各用独立表",
                    TaskKind.All.Count == 2
                    && TaskKind.Normalize("备忘") == TaskKind.Memo && TaskKind.Normalize("memo") == TaskKind.Memo
                    && TaskKind.Normalize("task") == TaskKind.Task && TaskKind.Normalize("未知") == TaskKind.Task
                    && TaskKind.Normalize(null) == TaskKind.Task
                    && TaskKind.FindBySection("即时任务")?.Key == TaskKind.Task
                    && TaskKind.FindBySection("备忘记录")?.Key == TaskKind.Memo
                    && TaskKind.FindBySection("其它小节") == null
                    && TaskKind.TableOf(TaskKind.Task) == "tasks" && TaskKind.TableOf(TaskKind.Memo) == "memos"
                    && TaskKind.PrefixOf(TaskKind.Task) == "T" && TaskKind.PrefixOf(TaskKind.Memo) == "M"
                    && TaskKind.IsId("T12") && TaskKind.IsId("M3") && !TaskKind.IsId("T") && !TaskKind.IsId("12")
                    && TaskKind.IdNumber("M12") == 12 && TaskKind.IdNumber("T7") == 7
                    && TaskKind.IsTask(TaskKind.Task) && !TaskKind.IsTask(TaskKind.Memo)
                    && TaskKind.Get(TaskKind.Memo).Columns.Contains("截止")
                    && !TaskKind.Get(TaskKind.Memo).Columns.Contains("状态")
                    && !TaskKind.Get(TaskKind.Memo).Columns.Contains("责任人"));

                var kDir = Path.Combine(Path.GetTempPath(), "deskmemo_kind_selftest_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(kDir);
                var kBoard = Path.Combine(kDir, "任务看板.md");
                string due1 = DateTime.Now.AddHours(2).ToString("yyyy-MM-dd HH:mm");
                string due2 = DateTime.Now.AddHours(3).ToString("yyyy-MM-dd HH:mm");
                File.WriteAllText(kBoard,
                    "# 任务看板\n\n## 即时任务\n\n" +
                    "| ID | 事项 | 时间 | 地点 | 人物 | 任务 | 注意 | 其他 | 责任人 | 截止 | 提出日期 | 状态 |\n" +
                    "|----|------|------|------|------|------|------|------|--------|------|---------|------|\n" +
                    $"| T1 | 任务一 | | | | | | | 测试员 | {due1} | 12-30 | `进行中` |\n\n" +
                    "## 备忘记录\n\n" +
                    "| ID | 事项 | 时间 | 地点 | 人物 | 任务 | 注意 | 其他 | 截止 | 提出日期 |\n" +
                    "|----|------|------|------|------|------|------|------|------|---------|\n" +
                    $"| T2 | 备忘一 | | | | 记录内容 | | | {due2} | 12-30 |\n",
                    new UTF8Encoding(false));
                var ktb = new TaskBoard(kBoard, Path.Combine(kDir, "widget_state.json"));

                var kAll = ktb.ReadBoardTasks();
                var kt1 = kAll.Find(t => t.Id == "T1");
                var kt2 = kAll.Find(t => t.Id == "T2");
                check("分类：看板按小节识别类型并分别解析各自表格（任务 12 列 / 备忘 10 列）",
                    kAll.Count == 2
                    && kt1 != null && kt1.Kind == TaskKind.Task && kt1.Status == "进行中" && kt1.Owner == "测试员"
                    && kt2 != null && kt2.Kind == TaskKind.Memo && kt2.Status == "" && kt2.Owner == "" && kt2.Task == "记录内容");

                // 15.2 新增备忘：写入「备忘记录」独立表，ID 跨全部表取最大 + 1（T3）
                var mId = ktb.AddTask("新备忘事项", "周五", "家里", "家人", "记一下", "备注", "其他", "不应写入的责任人", due2, TaskKind.Memo);
                var mAdded = ktb.ReadBoardTasks().Find(t => t.Id == mId);
                string kText = File.ReadAllText(kBoard, Encoding.UTF8);
                int iTaskSec = kText.IndexOf("## 即时任务", StringComparison.Ordinal);
                int iMemoSec = kText.IndexOf("## 备忘记录", StringComparison.Ordinal);
                bool mInMemoOnly = mId != null && iTaskSec >= 0 && iMemoSec > iTaskSec
                    && kText.IndexOf("| " + mId + " |", StringComparison.Ordinal) > iMemoSec
                    && kText.Substring(iTaskSec, iMemoSec - iTaskSec).IndexOf(mId, StringComparison.Ordinal) < 0;
                check("分类：新增备忘写入「备忘记录」独立表并使用 M 编码（M1，不写责任人/状态）",
                    mId == "M1" && mAdded != null && mAdded.Kind == TaskKind.Memo
                    && mAdded.Desc == "新备忘事项" && mAdded.Owner == "" && mAdded.Status == "" && mInMemoOnly);

                // 15.2.1 看板缺少「## 备忘记录」小节时新增备忘自动补建独立表格
                var eBoard = Path.Combine(kDir, "只有任务表.md");
                File.WriteAllText(eBoard,
                    "# 任务看板\n\n## 即时任务\n\n" +
                    "| ID | 事项 | 时间 | 地点 | 人物 | 任务 | 注意 | 其他 | 责任人 | 截止 | 提出日期 | 状态 |\n" +
                    "|----|------|------|------|------|------|------|------|--------|------|---------|------|\n" +
                    $"| T1 | 原有任务 | | | | | | | 测试员 | {due1} | 12-30 | `未开始` |\n",
                    new UTF8Encoding(false));
                var etb = new TaskBoard(eBoard, Path.Combine(kDir, "estate.json"));
                var eId = etb.AddTask("自动补建", "", "", "", "", "", "", "测试员", due2, TaskKind.Memo);
                string eText = File.ReadAllText(eBoard, Encoding.UTF8);
                var eAdded = etb.ReadBoardTasks().Find(t => t.Id == eId);
                check("分类：看板缺「## 备忘记录」小节时新增备忘自动补建独立表格（M1）",
                    eId == "M1" && eText.Contains("## 备忘记录") && eText.Contains("| M1 |")
                    && eAdded != null && eAdded.Kind == TaskKind.Memo && eAdded.Desc == "自动补建");

                // 15.3 同类编辑备忘：只改备忘表，不产生状态/责任人
                string memoSame = ktb.UpdateTask("T2", "备忘一改", "", "", "", "改后记录", "", "", due2, TaskKind.Memo);
                var kt2b = ktb.ReadBoardTasks().Find(t => t.Id == "T2");
                check("分类：备忘同类编辑只改原备忘表行（无状态/责任人，条目数不变）",
                    memoSame == "T2" && kt2b != null && kt2b.Kind == TaskKind.Memo && kt2b.Desc == "备忘一改" && kt2b.Task == "改后记录"
                    && kt2b.Status == "" && kt2b.Owner == "" && ktb.ReadBoardTasks().Count == 3);

                // 15.4 任务 → 备忘：触发转表（原任务表删除行，写入备忘表，编码改用 M 前缀；M1 已占用 → M2）
                string toMemo = ktb.UpdateTask("T1", "转成备忘", "", "", "", "", "", "", due1, TaskKind.Memo);
                var kt1b = ktb.ReadBoardTasks().Find(t => t.Id == "M2");
                string kText2 = File.ReadAllText(kBoard, Encoding.UTF8);
                int iTaskSec2 = kText2.IndexOf("## 即时任务", StringComparison.Ordinal);
                int iMemoSec2 = kText2.IndexOf("## 备忘记录", StringComparison.Ordinal);
                bool t1Moved = iMemoSec2 > iTaskSec2 && iTaskSec2 >= 0
                    && kText2.IndexOf("| M2 |", StringComparison.Ordinal) > iMemoSec2
                    && kText2.Substring(iTaskSec2, iMemoSec2 - iTaskSec2).IndexOf("T1", StringComparison.Ordinal) < 0;
                check("分类：任务改类型为备忘触发转表（原任务表删除、写入备忘表并改用 M 编码 M2，丢弃状态/责任人，保留提出日期）",
                    toMemo == "M2" && kt1b != null && kt1b.Kind == TaskKind.Memo && kt1b.Desc == "转成备忘"
                    && kt1b.Status == "" && kt1b.Owner == "" && kt1b.Proposed == "12-30" && t1Moved
                    && ktb.ReadBoardTasks().Count == 3);

                // 15.5 备忘 → 任务：触发转表（写入任务表，改用 T 前缀；旧备忘行仍占 T2 → T3；补「未开始」状态与责任人）
                string toTask = ktb.UpdateTask("M2", "转成任务", "", "", "", "", "", "", due2, TaskKind.Task, "默认责任人");
                var kt3b = ktb.ReadBoardTasks().Find(t => t.Id == "T3");
                check("分类：备忘改类型为任务触发转表（改用 T 编码 T3，写入任务表，补「未开始」状态与责任人）",
                    toTask == "T3" && kt3b != null && kt3b.Kind == TaskKind.Task && kt3b.Status == "未开始"
                    && kt3b.Owner == "默认责任人" && kt3b.Desc == "转成任务"
                    && ktb.ReadBoardTasks().Count == 3);

                // 15.5.1 编码前缀独立计数：同看板里任务表与备忘表各自取自己前缀的最大编号 + 1
                string tNext = ktb.AddTask("再来任务", "", "", "", "", "", "", "测试员", due1, TaskKind.Task);
                string mNext = ktb.AddTask("再来备忘", "", "", "", "", "", "", "", due1, TaskKind.Memo);
                check("分类：编码按类型前缀独立递增（任务 T4、备忘 M2），互不干扰",
                    tNext == "T4" && mNext == "M2" && ktb.ReadBoardTasks().Count == 5);

                // 15.5.2 旧数据编码迁移：备忘表里遗留的 T 编码改为 M 编码（优先沿用原数字，冲突取下一个可用编号），任务表不动
                var lBoard = Path.Combine(kDir, "旧编码.md");
                File.WriteAllText(lBoard,
                    "# 任务看板\n\n## 即时任务\n\n" +
                    "| ID | 事项 | 时间 | 地点 | 人物 | 任务 | 注意 | 其他 | 责任人 | 截止 | 提出日期 | 状态 |\n" +
                    "|----|------|------|------|------|------|------|------|--------|------|---------|------|\n" +
                    $"| T1 | 旧任务 | | | | | | | 测试员 | {due1} | 12-30 | `未开始` |\n\n" +
                    "## 备忘记录\n\n" +
                    "| ID | 事项 | 时间 | 地点 | 人物 | 任务 | 注意 | 其他 | 截止 | 提出日期 |\n" +
                    "|----|------|------|------|------|------|------|------|------|---------|\n" +
                    $"| M1 | 已有备忘 | | | | | | | {due1} | 12-30 |\n" +
                    $"| T6 | 遗留备忘 | | | | | | | {due1} | 12-30 |\n" +
                    $"| T1 | 冲突备忘 | | | | | | | {due1} | 12-30 |\n",
                    new UTF8Encoding(false));
                var ltb = new TaskBoard(lBoard, Path.Combine(kDir, "lstate.json"));
                int lMoved = ltb.NormalizeLegacyIds();
                var lRows = ltb.ReadBoardTasks();
                check("分类：旧数据编码迁移（备忘表 T6→M6、冲突 T1→M7，任务 T1 不变，二次调用不再改写）",
                    lMoved == 2 && lRows.Exists(t => t.Id == "T1" && t.Kind == TaskKind.Task)
                    && lRows.Exists(t => t.Id == "M1" && t.Kind == TaskKind.Memo && t.Desc == "已有备忘")
                    && lRows.Exists(t => t.Id == "M6" && t.Kind == TaskKind.Memo && t.Desc == "遗留备忘")
                    && lRows.Exists(t => t.Id == "M7" && t.Kind == TaskKind.Memo && t.Desc == "冲突备忘")
                    && ltb.NormalizeLegacyIds() == 0);

                // 15.6 类型转换兼容性分析
                var aTask = new TaskItem { Id = "T1", Kind = TaskKind.Task, Status = "进行中", Owner = "测试员", Due = DateTime.Now.AddHours(1), DueText = due1 };
                var aItems = TaskKindConversion.Analyze(aTask, TaskKind.Memo, true);
                string aText = TaskKindConversion.Describe(aItems);
                check("转换分析：任务→备忘列出状态/责任人/番茄计时三项不兼容，无需补填",
                    aItems.Count == 3 && !TaskKindConversion.NeedsEdit(aItems)
                    && aItems.Exists(x => x.Field == "状态") && aItems.Exists(x => x.Field == "责任人") && aItems.Exists(x => x.Field == "番茄计时")
                    && aText.Contains("任务状态") && aText.Contains("测试员") && aText.Contains("番茄计时"));

                var aPlain = new TaskItem { Id = "T5", Kind = TaskKind.Task, Status = "未开始", Owner = "", Due = DateTime.Now.AddHours(1), DueText = due1 };
                check("转换分析：任务→备忘无状态/责任人/计时时不兼容项为空",
                    TaskKindConversion.Analyze(aPlain, TaskKind.Memo, false).Count == 0);

                var aMemoNoDue = new TaskItem { Id = "T6", Kind = TaskKind.Memo, DueText = "" };
                var aMemoItems = TaskKindConversion.Analyze(aMemoNoDue, TaskKind.Task, false);
                check("转换分析：备忘→任务缺少有效截止时间时要求弹出编辑框补填（NeedsEdit）",
                    aMemoItems.Count == 1 && aMemoItems[0].Field == "截止" && aMemoItems[0].NeedsEdit
                    && TaskKindConversion.NeedsEdit(aMemoItems));

                var aMemoOk = new TaskItem { Id = "T7", Kind = TaskKind.Memo, Due = DateTime.Now.AddHours(1), DueText = due2 };
                check("转换分析：备忘→任务有有效截止时间时无需修改",
                    TaskKindConversion.Analyze(aMemoOk, TaskKind.Task, false).Count == 0);

                check("编辑/转换：截止文本带后缀（如「2026-12-31 22:00 前」）也能解析，保存时归一为 yyyy-MM-dd HH:mm",
                    TaskBoard.ParseDeadline("2026-12-31 22:00 前") == new DateTime(2026, 12, 31, 22, 0, 0)
                    && TaskBoard.ParseDeadline("2026-12-31") == new DateTime(2026, 12, 31, 23, 59, 0)
                    && TaskBoard.ParseDeadline("尽快") == null);

                // 15.7 卡片视图：备忘卡片不是任务，圆圈点按分类着色（融合查看）
                var memoColor = TaskStylePalette.ParseColor(TaskKind.MemoDef.DotColor).Value;
                var taskKindColor = TaskStylePalette.ParseColor(TaskKind.TaskDef.DotColor).Value;
                var memoItem = new TaskItem { Id = "T2", Kind = TaskKind.Memo, Desc = "备忘卡片", Due = DateTime.Now.AddHours(2), DueText = due2, Status = "" };
                var memoVm = TaskVm.From(memoItem, true, true, null, 0, false, null, false, "T2", 2.0);
                check("视图：备忘卡片非任务（无番茄/无红章/无状态提示，标题不划线）且使用备忘类型色",
                    !memoVm.IsTask && memoVm.Meta == "备忘" && memoVm.StatusHint == "" && memoVm.Status == ""
                    && memoVm.TomatoVis == System.Windows.Visibility.Collapsed
                    && memoVm.StampVis == System.Windows.Visibility.Collapsed
                    && memoVm.TitleDecorations == null
                    && ((System.Windows.Media.SolidColorBrush)memoVm.DotFill).Color == memoColor
                    && ((System.Windows.Media.SolidColorBrush)memoVm.DotStroke).Color == memoColor
                    && ((System.Windows.Media.SolidColorBrush)memoVm.Accent).Color == memoColor);

                var fusionTask = new TaskItem { Id = "T1", Kind = TaskKind.Task, Desc = "融合任务", Due = DateTime.Now.AddHours(5), DueText = due1, Status = "未开始" };
                var singleVm = TaskVm.From(fusionTask, true, true);
                var fusionVm = TaskVm.From(fusionTask, true, true, null, 0, false, null, false, null, 0, false, true);
                check("视图：融合查看时任务圆圈点用任务类型色，单轴视图任务圆圈点沿用强调色",
                    ((System.Windows.Media.SolidColorBrush)fusionVm.DotFill).Color == taskKindColor
                    && ((System.Windows.Media.SolidColorBrush)fusionVm.DotStroke).Color == taskKindColor
                    && ((System.Windows.Media.SolidColorBrush)singleVm.DotFill).Color == ((System.Windows.Media.SolidColorBrush)singleVm.Accent).Color
                    && ((System.Windows.Media.SolidColorBrush)singleVm.DotStroke).Color == ((System.Windows.Media.SolidColorBrush)singleVm.Accent).Color);

                // 15.8 当前标签页 / 融合查看状态持久化
                var kStateBoard = new TaskBoard(Path.Combine(kDir, "no_board.md"), Path.Combine(kDir, "kstate.json"));
                kStateBoard.UpdateState(s => { s.TimelineKind = TaskKind.Memo; s.FusionView = true; });
                var kSt = kStateBoard.LoadState();
                check("分类：当前标签页 / 融合查看随 widget_state.json 持久化（缺省融合查看关闭）",
                    new WidgetState().FusionView == null && new WidgetState().TimelineKind == null
                    && kSt.TimelineKind == TaskKind.Memo && kSt.FusionView == true);

                // 15.9 可见性：任务类取消不展示，备忘类始终展示
                var vBoard = Path.Combine(kDir, "可见性.md");
                File.WriteAllText(vBoard,
                    "# 任务看板\n\n## 即时任务\n\n" +
                    "| ID | 事项 | 时间 | 地点 | 人物 | 任务 | 注意 | 其他 | 责任人 | 截止 | 提出日期 | 状态 |\n" +
                    "|----|------|------|------|------|------|------|------|--------|------|---------|------|\n" +
                    $"| T1 | 取消的任务 | | | | | | | 测试员 | {due1} | 12-30 | `取消` |\n" +
                    $"| T2 | 正常任务 | | | | | | | 测试员 | {due1} | 12-30 | `未开始` |\n\n" +
                    "## 备忘记录\n\n" +
                    "| ID | 事项 | 时间 | 地点 | 人物 | 任务 | 注意 | 其他 | 截止 | 提出日期 |\n" +
                    "|----|------|------|------|------|------|------|------|------|---------|\n" +
                    $"| T3 | 备忘始终可见 | | | | | | | {due1} | 12-30 |\n",
                    new UTF8Encoding(false));
                var vtb = new TaskBoard(vBoard, Path.Combine(kDir, "vstate.json"));
                var vNow = DateTime.Now;
                var vList = vtb.VisibleTasks(vNow, 3);
                check("分类：可见性筛选（任务类「取消」不展示，备忘类始终展示）",
                    vList.Count == 2 && vList.Exists(t => t.Id == "T2" && t.Kind == TaskKind.Task)
                    && vList.Exists(t => t.Id == "T3" && t.Kind == TaskKind.Memo) && !vList.Exists(t => t.Id == "T1"));

                // 15.10 SQLite 每类独立表（tasks / memos）：同步、转表后跨表迁移、导出保留双表
                var kDb = new SqliteStore(Path.Combine(kDir, "k.db"));
                long KCount(string table)
                {
                    using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(kDir, "k.db"), Pooling = false }.ToString());
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "SELECT COUNT(*) FROM " + table;
                    return Convert.ToInt64(cmd.ExecuteScalar());
                }
                bool kSynced = kDb.SyncFromMarkdown(kBoard, "任务看板.md", out var kMerged, out var kNeedsExport);
                var kDbRows = kDb.ReadBoardTasks(DateTime.Now);
                var kDbT3 = kDbRows.Find(t => t.Id == "T3");
                var kDbM2 = kDbRows.Find(t => t.Id == "M2");
                check("SQLite：按分类独立入表（tasks=2 条任务 T3/T4、memos=3 条备忘 T2/M1/M2），Kind 与字段正确",
                    kSynced && KCount("tasks") == 2 && KCount("memos") == 3
                    && kDbRows.Count == 5
                    && kDbT3 != null && kDbT3.Kind == TaskKind.Task && kDbT3.Status == "未开始" && kDbT3.Owner == "默认责任人"
                    && kDbM2 != null && kDbM2.Kind == TaskKind.Memo && kDbM2.Status == "" && kDbM2.Owner == ""
                    && kDb.HasTask("M2") && kDb.HasTask("T3") && !kDb.HasTask("T99999"));

                var kDbVisible = kDb.VisibleTasks(DateTime.Now, 3);
                check("SQLite：可见任务含任务与备忘两类（5 条）",
                    kDbVisible.Count == 5 && kDbVisible.Exists(t => t.Id == "M2" && t.Kind == TaskKind.Memo)
                    && kDbVisible.Exists(t => t.Id == "T3" && t.Kind == TaskKind.Task));

                // 把 T3（任务）改类型为备忘 → 再同步：原 tasks 表删除、memos 表插入（跨表迁移，编码改为 M3）
                string conv3 = ktb.UpdateTask("T3", "转回备忘", "", "", "", "", "", "", due2, TaskKind.Memo);
                bool kSynced2 = kDb.SyncFromMarkdown(kBoard, "任务看板.md", out var kMerged2, out var kNeedsExport2);
                var kDbM3 = kDb.ReadBoardTasks(DateTime.Now).Find(t => t.Id == "M3");
                check("SQLite：看板中转表后再同步，原表删除 + 目标表插入（tasks=1、memos=4，T3 → M3）",
                    conv3 == "M3" && kSynced2 && KCount("tasks") == 1 && KCount("memos") == 4
                    && kDbM3 != null && kDbM3.Kind == TaskKind.Memo && kDbM3.Desc == "转回备忘" && kDbM3.Status == ""
                    && !kDb.HasTask("T3"));

                bool exported = kDb.ExportToBoard(kBoard);
                var kAfterExport = new TaskBoard(kBoard).ReadBoardTasks();
                check("SQLite：导出回看板保留双表（任务表 T4 与备忘记录 4 条均不丢失）",
                    exported && kAfterExport.Count == 5
                    && kAfterExport.Find(t => t.Id == "T4")?.Kind == TaskKind.Task
                    && kAfterExport.Find(t => t.Id == "M3")?.Kind == TaskKind.Memo
                    && File.ReadAllText(kBoard, Encoding.UTF8).Contains("## 备忘记录"));

                // 15.11 大纲：备忘类单独归入「备忘」分组，详情注明仅记录
                var oNow = DateTime.Now;
                var oTasks = new List<TaskItem>
                {
                    new TaskItem { Id = "T1", Kind = TaskKind.Task, Desc = "大纲任务", Status = "未开始", Due = oNow.AddHours(2), DueText = due1 },
                    new TaskItem { Id = "T2", Kind = TaskKind.Memo, Desc = "大纲备忘", Status = "", Due = oNow.AddHours(2), DueText = due1 },
                };
                var oCollapsed = new HashSet<string>();
                var oList = OutlineBuilder.Build(oTasks, "", oCollapsed, oNow);
                var oMemoGroup = oList.Find(x => x.IsGroup && x.GroupKey == OutlineBuilder.MemoGroupKey);
                var oMemoItem = oList.Find(x => !x.IsGroup && x.Id == "T2");
                var oTaskItem = oList.Find(x => !x.IsGroup && x.Id == "T1");
                check("大纲：备忘类单独归入「备忘」分组（不按任务状态分组），详情注明仅记录",
                    oMemoGroup != null && oMemoGroup.GroupName == "备忘" && oMemoGroup.GroupCount == "1"
                    && oMemoItem != null && oMemoItem.Kind == TaskKind.Memo && oMemoItem.Status == ""
                    && oMemoItem.Meta.EndsWith("· 备忘") && oMemoItem.TitleDecorations == null
                    && oMemoItem.Detail.Contains("备忘（仅记录，非任务）")
                    && oTaskItem != null && oTaskItem.Kind == TaskKind.Task
                    && oList.Find(x => x.IsGroup && x.GroupKey == "未开始") != null
                    && OutlineBuilder.Matches(oTasks[1], "备忘") && !OutlineBuilder.Matches(oTasks[1], "未开始"));

                try { Directory.Delete(kDir, true); } catch { }
            }

            say(fail == 0 ? "ALL PASS" : $"{fail} FAILED");
            try { File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false)); } catch { }
            return fail == 0 ? 0 : 1;
        }
    }
}
