using System;
using System.Drawing;
using System.Windows.Forms;

/// <summary>
/// 紧急盲打口令设置对话框：干净的系统原生控件，非法输入在窗口内提示，不弹二次模态框。
/// 口令只写入便携 INI / LocalAppData，绝不写注册表。
/// </summary>
internal sealed class PassphraseDialog : Form
{
    private readonly TextBox input;
    private readonly Label error;
    private readonly Button saveButton;
    private Font dialogFont;
    private bool fontReleased;

    /// <summary>确认后的合法口令（小写）。</summary>
    public string Passphrase { get; private set; }

    public PassphraseDialog(string current)
    {
        AutoScaleMode = AutoScaleMode.None;
        Text = "设置紧急盲打口令";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(392, 178);
        dialogFont = new Font("Microsoft YaHei UI", 9F);
        Font = dialogFont;
        BackColor = Color.FromArgb(0xF4, 0xF6, 0xF9);

        Label caption = new Label();
        caption.AutoSize = false;
        caption.SetBounds(20, 14, 352, 20);
        caption.Text = "锁定状态下，依次键入该口令即可解锁。";

        Label hint = new Label();
        hint.AutoSize = false;
        hint.ForeColor = Color.FromArgb(0x5A, 0x63, 0x70);
        hint.SetBounds(20, 38, 352, 20);
        hint.Text = "仅允许 4~16 位英文字母或数字，保存后自动转为小写。";

        input = new TextBox();
        input.SetBounds(20, 66, 352, 26);
        input.MaxLength = 16;
        input.Text = current == null ? string.Empty : current;
        input.SelectAll();

        error = new Label();
        error.AutoSize = false;
        error.ForeColor = Color.FromArgb(0xC0, 0x39, 0x2B);
        error.SetBounds(20, 98, 352, 20);
        error.Text = string.Empty;

        saveButton = new Button();
        saveButton.SetBounds(212, 132, 76, 28);
        saveButton.Text = "保存";
        saveButton.Click += OnSave;

        Button cancelButton = new Button();
        cancelButton.SetBounds(296, 132, 76, 28);
        cancelButton.Text = "取消";
        cancelButton.DialogResult = DialogResult.Cancel;

        Controls.Add(caption);
        Controls.Add(hint);
        Controls.Add(input);
        Controls.Add(error);
        Controls.Add(saveButton);
        Controls.Add(cancelButton);

        AcceptButton = saveButton;
        CancelButton = cancelButton;
        ActiveControl = input;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing && !fontReleased && dialogFont != null)
        {
            fontReleased = true;
            dialogFont.Dispose();
            dialogFont = null;
        }
    }

    private void OnSave(object sender, EventArgs e)
    {
        string normalized;
        if (!AppSettings.TryNormalizePassphrase(input.Text, out normalized))
        {
            error.Text = "口令需为 4~16 位英文字母或数字。";
            input.Focus();
            input.SelectAll();
            return;
        }

        Passphrase = normalized;
        DialogResult = DialogResult.OK;
        Close();
    }
}
