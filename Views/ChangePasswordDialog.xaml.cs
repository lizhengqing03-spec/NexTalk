using System;
using System.Windows;
using System.Windows.Threading;
using P2PChat.Services;

namespace P2PChat.Views;

/// <summary>
/// 修改密码对话框：用户填写绑定邮箱 + 验证码验证身份，验证通过后才允许修改密码。
/// 验证码发送到用户填写的邮箱，且该邮箱必须与账号绑定的邮箱一致。
/// </summary>
public partial class ChangePasswordDialog : Window
{
    private readonly string _boundEmail;       // 账号绑定的邮箱（用于校验填写的邮箱是否一致）
    private string? _sentCode;                 // 已发送的验证码
    private DateTime _codeSentAt;              // 验证码发送时间
    private DispatcherTimer? _countdownTimer;  // 倒计时
    private int _countdownSeconds;

    /// <summary>验证并修改成功后的新密码（由调用方写入数据库）。</summary>
    public string? NewPassword { get; private set; }

    public ChangePasswordDialog(string boundEmail)
    {
        InitializeComponent();
        _boundEmail = boundEmail ?? "";

        // 支持拖动无边框窗口
        MouseLeftButtonDown += (s, e) =>
        {
            if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
        };
    }

    /// <summary>获取验证码：向「用户填写的邮箱」发送验证码，并进入 60 秒倒计时。</summary>
    private void GetCodeText_Click(object sender, RoutedEventArgs e)
    {
        if (_countdownTimer != null && _countdownTimer.IsEnabled) return;

        string email = EmailBox.Text.Trim();
        if (string.IsNullOrEmpty(email))
        {
            ShowError("请先填写邮箱");
            return;
        }
        if (!email.EndsWith("@qq.com", StringComparison.OrdinalIgnoreCase))
        {
            ShowError("请填写正确的 QQ 邮箱");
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

    /// <summary>确定：校验「填写邮箱 == 绑定邮箱」+ 验证码 + 新密码，通过则返回新密码。</summary>
    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        string email = EmailBox.Text.Trim();
        string code = CodeBox.Text.Trim();
        string pwd = NewPasswordBox.Password;
        string pwd2 = ConfirmPasswordBox.Password;

        // 填写的邮箱必须与绑定邮箱一致
        if (string.IsNullOrEmpty(email))
        {
            ShowError("请填写邮箱");
            return;
        }
        if (!string.Equals(email, _boundEmail, StringComparison.OrdinalIgnoreCase))
        {
            ShowError("邮箱与绑定邮箱不一致");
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

        if (string.IsNullOrEmpty(pwd))
        {
            ShowError("请输入新密码");
            return;
        }
        string? formatError = AuthService.ValidatePasswordFormat(pwd);
        if (formatError != null)
        {
            ShowError("请检查新密码格式");
            return;
        }
        if (pwd != pwd2)
        {
            ShowError("两次输入的密码不一致");
            return;
        }

        NewPassword = pwd;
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
