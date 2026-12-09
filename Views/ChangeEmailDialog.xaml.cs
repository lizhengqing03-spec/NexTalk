using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using P2PChat.Services;

namespace P2PChat.Views;

/// <summary>
/// 修改邮箱对话框：输入新邮箱并向其发送验证码，验证通过后返回新邮箱。
/// </summary>
public partial class ChangeEmailDialog : Window
{
    private string? _sentCode;
    private DateTime _codeSentAt;
    private DispatcherTimer? _countdownTimer;
    private int _countdownSeconds;

    /// <summary>验证成功后的新邮箱（由调用方写入数据库）。</summary>
    public string? NewEmail { get; private set; }

    public ChangeEmailDialog()
    {
        InitializeComponent();
        MouseLeftButtonDown += (s, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
    }

    /// <summary>获取验证码：向「新邮箱」发送验证码。</summary>
    private void GetCodeText_Click(object sender, RoutedEventArgs e)
    {
        if (_countdownTimer != null && _countdownTimer.IsEnabled) return;

        string email = NewEmailBox.Text.Trim();
        if (string.IsNullOrEmpty(email) || !email.EndsWith("@qq.com", StringComparison.OrdinalIgnoreCase))
        {
            ShowError("请先填写正确的 QQ 邮箱");
            return;
        }

        string code = MailService.GenerateCode();
        string? err = MailService.SendVerificationCode(email, code);
        if (err != null)
        {
            ShowError(err);
            return;
        }

        _sentCode = code;
        _codeSentAt = DateTime.Now;
        ShowError(null);
        StartCountdown();
    }

    private void StartCountdown()
    {
        _countdownSeconds = 60;
        GetCodeTextLabel.Text = $"{_countdownSeconds} 秒后重新获取";
        GetCodeTextLabel.Foreground = (System.Windows.Media.Brush)FindResource("Brush.TextMuted");

        _countdownTimer?.Stop();
        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += (s, ev) =>
        {
            _countdownSeconds--;
            if (_countdownSeconds <= 0)
            {
                _countdownTimer.Stop();
                GetCodeTextLabel.Text = "重新获取验证码";
                GetCodeTextLabel.Foreground = (System.Windows.Media.Brush)FindResource("Brush.Accent");
            }
            else
            {
                GetCodeTextLabel.Text = $"{_countdownSeconds} 秒后重新获取";
            }
        };
        _countdownTimer.Start();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        string email = NewEmailBox.Text.Trim();
        string code = CodeBox.Text.Trim();

        if (string.IsNullOrEmpty(email) || !email.EndsWith("@qq.com", StringComparison.OrdinalIgnoreCase))
        {
            ShowError("请填写正确的 QQ 邮箱");
            return;
        }
        if (string.IsNullOrEmpty(code))
        {
            ShowError("请输入验证码");
            return;
        }
        if (_sentCode == null)
        {
            ShowError("请先获取验证码");
            return;
        }
        if (DateTime.Now - _codeSentAt > TimeSpan.FromMinutes(5))
        {
            ShowError("验证码已过期，请重新获取");
            return;
        }
        if (code != _sentCode)
        {
            ShowError("验证码不正确");
            return;
        }

        NewEmail = email;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void CloseButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void ShowError(string? msg)
    {
        if (string.IsNullOrEmpty(msg))
        {
            ErrorText.Visibility = Visibility.Collapsed;
        }
        else
        {
            ErrorText.Text = msg;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
