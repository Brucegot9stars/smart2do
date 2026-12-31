using System;
using System.Windows;
using System.Windows.Input;

namespace DesktopMemo
{
    public partial class AddTaskDialog : Window
    {
        /// <summary>提交的六段内容 + 截止时间；确认后由调用方写入任务看板。</summary>
        public sealed class Result
        {
            public string Matter, Time, Place, People, Task, Note, Other, Due;
        }

        public Result Value { get; private set; }

        public AddTaskDialog()
        {
            InitializeComponent();
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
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
            if (!DateTime.TryParse(due, out var dt))
            {
                ErrText.Text = "截止时间格式不对，示例：2026-12-31 18:00";
                ErrText.Visibility = Visibility.Visible;
                TbDue.Focus();
                return;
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
            };
            DialogResult = true;
            Close();
        }
    }
}
