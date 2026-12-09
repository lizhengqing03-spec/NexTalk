using System.Windows;
using System.Windows.Input;

namespace P2PChat.Views;

/// <summary>
/// 注销账号确认对话框（黑色系自定义窗口，样式与退出确认框一致）。
/// 内容为「是否要注销账号」，两个按钮：「否」在左、「是」在右。
/// </summary>
public partial class DeleteAccountDialog : Window
{
    public DeleteAccountDialog()
    {
        InitializeComponent();

        // 支持鼠标拖动无边框窗口
        MouseLeftButtonDown += (s, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
    }

    /// <summary>「是」：确认注销。</summary>
    private void YesButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    /// <summary>「否」：取消注销。</summary>
    private void NoButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    /// <summary>「关闭」（叉号）：等同取消。</summary>
    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
