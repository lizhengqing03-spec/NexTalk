using System.Windows;

namespace P2PChat.Views;

/// <summary>
/// 通用输入弹窗（黑色系、圆角），用于「修改昵称」「修改识别码」等单字段编辑。
/// 支持可选的 @ 前缀显示（识别码场景），校验逻辑由调用方传入。
/// </summary>
public partial class PromptDialog : Window
{
    /// <summary>用户最终输入的内容（不含前缀，已 Trim）。</summary>
    public string? Result { get; private set; }

    private readonly Func<string, string?>? _validator;   // 校验函数：返回 null 表示通过，否则返回错误文案
    private readonly string _prefix;                       // 前缀（识别码为 "@"，昵称为空）

    public PromptDialog(string title, string hint, string initialValue = "", string prefix = "", Func<string, string?>? validator = null)
    {
        InitializeComponent();

        TitleText.Text = title;
        HintText.Text = hint;
        // hint 为空时不显示说明小字（例如「设置备注」场景不需要提示文字）
        if (string.IsNullOrWhiteSpace(hint))
        {
            HintText.Visibility = Visibility.Collapsed;
        }
        InputBox.Text = initialValue;
        _prefix = prefix;
        _validator = validator;

        if (!string.IsNullOrEmpty(prefix))
        {
            PrefixText.Text = prefix;
            PrefixText.Visibility = Visibility.Visible;
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch { /* 偶发异常忽略 */ }
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        string value = InputBox.Text.Trim();

        // 校验
        if (_validator != null)
        {
            string? error = _validator(value);
            if (error != null)
            {
                ErrorText.Text = error;
                ErrorText.Visibility = Visibility.Visible;
                return;
            }
        }

        Result = value;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
