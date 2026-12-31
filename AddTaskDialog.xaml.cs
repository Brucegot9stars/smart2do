using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DesktopMemo
{
    public partial class AddTaskDialog : Window
    {
        /// <summary>提交的六段内容 + 截止时间 + 时间轴类型；确认后由调用方写入任务看板。</summary>
        public sealed class Result
        {
            public string Matter, Time, Place, People, Task, Note, Other, Due;
            /// <summary>时间轴分类（task 任务类 / memo 备忘类）。</summary>
            public string Kind;
        }

        /// <summary>类型下拉项（公开类型 + ToString 回退，保证 WPF 绑定不到属性时也能显示中文名）。</summary>
        public sealed class KindOption
        {
            public string Key { get; set; }
            public string Label { get; set; }
            public string Description { get; set; }
            public override string ToString() => Label ?? "";
        }

        public Result Value { get; private set; }

        private readonly TaskItem _initial;
        private readonly string _forcedKind;
        private readonly string _titleOverride;
        private readonly List<KindOption> _kindOptions = new List<KindOption>();
        private bool _ready;

        /// <summary>
        /// initial 为 null 时是「添加{类型}」；传入已有任务则为「编辑{类型} {ID}」，字段预填并保留原 ID / 状态。
        /// defaultKind：添加模式默认选中的时间轴类型（通常为当前标签页）；
        /// notice：类型转换弹出编辑框时列出的不兼容条目说明；
        /// forcedKind：转换目标类型（非空时下拉锁定在该类型，不允许再切换）；
        /// titleOverride / okLabel：转换模式的标题与确认按钮文字。
        /// </summary>
        public AddTaskDialog(TaskItem initial = null, string notice = null, string forcedKind = null,
                             string titleOverride = null, string okLabel = null, string defaultKind = null)
        {
            InitializeComponent();
            _initial = initial;
            _forcedKind = forcedKind == null ? null : TaskKind.Normalize(forcedKind);
            _titleOverride = titleOverride;

            _kindOptions.AddRange(TaskKind.All.Select(d => new KindOption
            {
                Key = d.Key, Label = d.Label, Description = d.Description,
            }));
            CbKind.ItemsSource = _kindOptions;
            string initialKind = _forcedKind ?? (initial != null ? TaskKind.Normalize(initial.Kind) : TaskKind.Normalize(defaultKind));
            CbKind.SelectedValue = initialKind;
            if (CbKind.SelectedIndex < 0 && _kindOptions.Count > 0) CbKind.SelectedIndex = 0;
            if (_forcedKind != null) CbKind.IsEnabled = false;
            UpdateKindHint();

            if (!string.IsNullOrEmpty(notice))
            {
                NoticeBox.Visibility = Visibility.Visible;
                NoticeText.Text = notice;
            }
            if (initial != null)
            {
                BtnOk.Content = okLabel ?? "保存";
                if (!string.IsNullOrEmpty(titleOverride))
                {
                    Title = titleOverride;
                    DlgTitle.Text = titleOverride;
                }
                else UpdateDialogTitle();
            }
            else if (!string.IsNullOrEmpty(titleOverride))
            {
                Title = titleOverride;
                DlgTitle.Text = titleOverride;
                BtnOk.Content = okLabel ?? "添加";
            }
            else
            {
                UpdateDialogTitle();
            }
            // 底部「空项不展示」开关控制时间轴卡片上是否展示空项，编辑界面本身始终展示全部字段
            ChkHideEmpty.IsChecked = AppSettings.CurrentHideEmptyTaskFields;
            _ready = true;
        }

        /// <summary>
        /// 刷新窗口标题 / 对话框内标题：添加模式随所选类型变化（添加任务 / 添加备忘）；
        /// 编辑模式沿用条目当前类型与编码（编辑任务 T4 / 编辑备忘 M6），改类型后的目标类型与编码以转换弹框为准。
        /// </summary>
        private void UpdateDialogTitle()
        {
            if (!string.IsNullOrEmpty(_titleOverride)) return;
            string text;
            if (_initial != null)
            {
                text = "编辑" + TaskKind.Label(_initial.Kind) + " " + _initial.Id;
            }
            else
            {
                string kind = (CbKind?.SelectedValue as string) ?? _forcedKind ?? TaskKind.Task;
                text = "添加" + TaskKind.Label(kind);
            }
            Title = text;
            DlgTitle.Text = text;
        }

        private void CbKind_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready) return;
            UpdateKindHint();
            UpdateDialogTitle();
        }

        private void UpdateKindHint()
        {
            if (KindHint == null) return;
            var key = (CbKind?.SelectedValue as string) ?? _forcedKind ?? TaskKind.Task;
            if (_forcedKind != null)
            {
                KindHint.Text = "目标类型：" + TaskKind.Label(_forcedKind) + "。" + TaskKind.Get(_forcedKind).Description;
                return;
            }
            KindHint.Text = TaskKind.Get(key).Description;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (_initial != null)
            {
                TbMatter.Text = _initial.Desc ?? "";
                TbTime.Text = _initial.Time ?? "";
                TbPlace.Text = _initial.Place ?? "";
                TbPeople.Text = _initial.People ?? "";
                TbTask.Text = _initial.Task ?? "";
                TbNote.Text = _initial.Note ?? "";
                TbOther.Text = _initial.Other ?? "";
                TbDue.Text = _initial.DueText ?? "";
                // 转表编辑框：转任务时若原截止为空或无效，先给出建议时间，用户可在下拉/输入框里继续修改
                if (_forcedKind == TaskKind.Task && !DateTime.TryParse((TbDue.Text ?? "").Trim(), out _)
                    && TaskBoard.ParseDeadline(TbDue.Text) == null)
                    TbDue.Text = DateTime.Now.AddDays(1).ToString("yyyy-MM-dd HH:mm");
                TbMatter.Focus();
                TbMatter.SelectAll();
                return;
            }
            TbDue.Text = DateTime.Now.AddDays(1).ToString("yyyy-MM-dd HH:mm");
            TbMatter.Focus();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            var matter = (TbMatter.Text ?? "").Trim();
            if (matter.Length == 0)
            {
                ErrText.Text = "请填写「事项」。";
                ErrText.Visibility = Visibility.Visible;
                TbMatter.Focus();
                return;
            }
            var due = (TbDue.Text ?? "").Trim();
            // 宽松解析：除标准日期时间外，也接受看板里带后缀说明的写法（如 "2026-12-31 22:00 前"），保存时归一为 yyyy-MM-dd HH:mm
            if (!DateTime.TryParse(due, out var dt))
            {
                var parsed = TaskBoard.ParseDeadline(due);
                if (parsed == null)
                {
                    ErrText.Text = "截止时间格式不对，示例：2026-12-31 18:00";
                    ErrText.Visibility = Visibility.Visible;
                    TbDue.Focus();
                    return;
                }
                dt = parsed.Value;
            }

            Value = new Result
            {
                Matter = matter,
                Time = (TbTime.Text ?? "").Trim(),
                Place = (TbPlace.Text ?? "").Trim(),
                People = (TbPeople.Text ?? "").Trim(),
                Task = (TbTask.Text ?? "").Trim(),
                Note = (TbNote.Text ?? "").Trim(),
                Other = (TbOther.Text ?? "").Trim(),
                Due = dt.ToString("yyyy-MM-dd HH:mm"),
                Kind = _forcedKind ?? (CbKind.SelectedValue as string) ?? TaskKind.Task,
            };
            // 点击「保存 / 添加」时才记住「空项不展示」开关；取消或 Esc 不改变设置
            bool hideEmpty = ChkHideEmpty.IsChecked == true;
            if (hideEmpty != AppSettings.CurrentHideEmptyTaskFields)
                AppSettings.SaveHideEmptyTaskFields(hideEmpty);
            DialogResult = true;
            Close();
        }
    }
}
