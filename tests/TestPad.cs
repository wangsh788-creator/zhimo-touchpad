#if INTERACTIVE_TARGET
using System;
using System.Drawing;
using System.Windows.Forms;

// A standalone, unsaved text surface for end-to-end input testing.
// It does not automate another window, read the clipboard, or write any files.
internal static class TestPad
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        using (var form = new Form { Text = "指墨回填测试 · 临时文本框",
            ClientSize = new Size(486, 224), Font = new Font("Microsoft YaHei UI", 11),
            BackColor = Color.FromArgb(245,248,246), StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false })
        {
            var title = new Label { Text = "点击下方空白处，按 Ctrl + Alt + H 试写",
                Left = 18, Top = 15, AutoSize = true };
            var edit = new TextBox { Left = 20, Top = 49, Width = 446, Height = 107, Multiline = true,
                AcceptsReturn = true, Font = new Font("Microsoft YaHei UI", 23),
                AccessibleName = "指墨回填测试输入框", TabIndex = 0, ShortcutsEnabled = true };
            var result = new Label { Left = 18, Top = 177, AutoSize = true, ForeColor = Color.FromArgb(29,81,69) };
            int enters = 0;
            Action update = () => result.Text = "收到 " + new System.Globalization.StringInfo(edit.Text).LengthInTextElements
                + " 个字符      回车键 " + enters + " 次      关闭后自动清空";
            edit.TextChanged += (s,e) => update();
            edit.KeyDown += (s,e) => { if (e.KeyCode == Keys.Enter) { enters++; update(); } };
            update();
            form.Controls.AddRange(new Control[] {title, edit, result});
            Application.Run(form);
        }
    }
}
#endif
