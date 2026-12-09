using System.Windows;
using System.Windows.Input;

namespace P2PChat.Views;

/// <summary>
/// 退出确认对话框（黑色系自定义窗口）。
/// 提供两个可点选的圆钮选项：「最小化到托盘」或「直接退出」，
/// 用户点击圆钮切换高亮，点「确认」返回所选结果。
/// </summary>
public partial class ExitConfirmDialog : Window
{
    /// <summary>用户的选择结果。</summary>
    public enum ExitChoice
    {
        /// <summary>取消（点关闭或取消）。</summary>
        Cancel,
        /// <summary>最小化到托盘。</summary>
        MinimizeToTray,
        /// <summary>直接退出程序。</summary>
        Quit
    }

    /// <summary>对话框最终选择结果。</summary>
    public ExitChoice Choice { get; private set; } = ExitChoice.Cancel;

    public ExitConfirmDialog()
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

    /// <summary>「确认」：返回当前勾选的选项。</summary>
    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        Choice = QuitOption.IsChecked == true ? ExitChoice.Quit : ExitChoice.MinimizeToTray;
        DialogResult = true; // 关闭对话框，返回 true
    }

    /// <summary>「取消」：返回取消。</summary>
    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Choice = ExitChoice.Cancel;
        DialogResult = false;
    }

    /// <summary>「关闭」（叉号）：返回取消。</summary>
    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Choice = ExitChoice.Cancel;
        DialogResult = false;
    }
}
