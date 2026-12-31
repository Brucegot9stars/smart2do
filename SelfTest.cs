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
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            check("状态：运行时数据目录位于 LocalAppData\\Smart2To",
                rdd.EndsWith(Path.Combine("Smart2To"), StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(localApp) || rdd.StartsWith(localApp, StringComparison.OrdinalIgnoreCase)));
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

            say(fail == 0 ? "ALL PASS" : $"{fail} FAILED");
            try { File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false)); } catch { }
            return fail == 0 ? 0 : 1;
        }
    }
}
