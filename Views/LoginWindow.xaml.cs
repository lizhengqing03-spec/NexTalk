using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using P2PChat.Models;
using P2PChat.Services;

namespace P2PChat.Views;

/// <summary>
/// 登录 / 注册窗口。
/// 提供登录与注册两个面板的切换，以及表单校验与错误提示。
/// </summary>
public partial class LoginWindow : Window
{
    /// <summary>登录成功后的用户（供主窗口使用）。</summary>
    public User? LoggedInUser { get; private set; }

    // ======================= 邮箱验证码 =======================
    private string? _sentCode;             // 已发送的验证码（注册时校验）
    private DateTime _codeSentAt;          // 验证码发送时间（用于有效期判断）
    private DispatcherTimer? _countdownTimer; // 获取验证码倒计时计时器
    private int _countdownSeconds;         // 倒计时剩余秒数
    private DispatcherTimer? _toastTimer;  // Toast 自动隐藏计时器

    public LoginWindow()
    {
        InitializeComponent();
        LoadLogo();
    }

    /// <summary>
    /// 加载品牌 Logo 图标：从程序运行目录读取透明背景的 NexTalk 气泡图标。
    /// 使用绝对文件路径加载，避免 WPF 相对 URI 无法正确定位资源的问题。
    /// 加载失败时静默降级（不显示图标），不影响程序运行。
    /// </summary>
    private void LoadLogo()
    {
        try
        {
            string path = System.IO.Path.Combine(AppContext.BaseDirectory, "NexTalk_transparent.jpg");
            if (System.IO.File.Exists(path))
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.EndInit();
                LogoImage.Source = bmp;
            }
        }
        catch
        {
            // 图标加载失败不影响登录功能，静默忽略
        }
    }

    // ======================= 标题栏交互 =======================

    /// <summary>拖动自绘标题栏移动窗口（登录窗口固定大小，不支持最大化）。</summary>
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch
            {
                // DragMove 偶发异常（如鼠标在窗口外），忽略
            }
        }
    }

    /// <summary>关闭按钮：关闭登录窗口（相当于点系统关闭，结束程序）。</summary>
    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false; // 关闭模态窗口并返回 false，App 据此结束程序
    }

    // ======================= 登录 =======================

    /// <summary>登录按钮点击事件。</summary>
    private void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        string username = LoginUsername.Text.Trim();
        string password = LoginPassword.Password;

        // 调用认证服务
        (User? user, string? error) = AuthService.Login(username, password);
        if (user == null)
        {
            ShowLoginError(error ?? "登录失败");
            return;
        }

        // 登录成功，记录用户并关闭窗口
        // 注意：DialogResult = true 会自动关闭模态窗口，无需再手动 Close()
        LoggedInUser = user;
        DialogResult = true;
    }

    /// <summary>显示登录错误提示。</summary>
    private void ShowLoginError(string msg)
    {
        LoginErrorText.Text = msg;
        LoginErrorText.Visibility = Visibility.Visible;
    }

    // ======================= 注册 =======================

    /// <summary>注册按钮点击事件。</summary>
    private void RegisterButton_Click(object sender, RoutedEventArgs e)
    {
        string nickname = RegNickname.Text.Trim();
        string password = RegPassword.Password;
        string password2 = RegPassword2.Password;
        string email = RegEmail.Text.Trim();
        string code = RegCode.Text.Trim();

        // 每次点击先清掉密码框、昵称框的红色描边提示
        ClearPasswordError();
        ClearNicknameError();

        // 邮箱非空校验
        if (string.IsNullOrEmpty(email))
        {
            ShowRegisterError("请填写邮箱");
            return;
        }
        if (!email.EndsWith("@qq.com", System.StringComparison.OrdinalIgnoreCase))
        {
            ShowRegisterError("请填写正确的 QQ 邮箱");
            return;
        }

        // 验证码校验
        if (string.IsNullOrEmpty(code))
        {
            ShowRegisterError("请输入验证码");
            return;
        }
        if (_sentCode == null)
        {
            ShowRegisterError("请先获取验证码");
            return;
        }
        if (DateTime.Now - _codeSentAt > TimeSpan.FromMinutes(5))
        {
            ShowRegisterError("验证码已过期，请重新获取");
            return;
        }
        if (code != _sentCode)
        {
            ShowRegisterError("验证码不正确");
            return;
        }

        // 两次密码一致性校验
        if (password != password2)
        {
            ShowRegisterError("两次输入的密码不一致");
            return;
        }

        // 密码格式校验：格式错误时给密码框红色描边 + 下方红字，不弹窗不加遮罩
        string? pwdError = AuthService.ValidatePasswordFormat(password);
        if (pwdError != null)
        {
            ShowPasswordError();
            return;
        }

        // 调用注册服务（昵称即账号）
        string? error = AuthService.Register(nickname, password, email);
        if (error != null)
        {
            // 昵称重复：给昵称框红色描边 + 下方红字（和密码格式错误同款交互）
            if (error == "此昵称已经被注册")
            {
                ShowNicknameError();
                return;
            }
            ShowRegisterError(error);
            return;
        }

        // 注册成功后自动切回登录面板，并回填昵称
        ShowRegisterError("");
        ClearPasswordError();
        ClearNicknameError();
        RegNickname.Text = "";
        RegPassword.Password = "";
        RegPassword2.Password = "";
        LoginUsername.Text = nickname;
        LoginPassword.Password = "";
        SwitchToLogin();

        // 底部弹出「注册成功」提示
        ShowToast("注册成功");
    }

    /// <summary>显示昵称重复错误：昵称框红色描边 + 下方红色小字。</summary>
    private void ShowNicknameError()
    {
        RegNicknameBorder.BorderBrush = (System.Windows.Media.Brush)FindResource("Brush.Danger");
        RegNicknameErrorText.Visibility = Visibility.Visible;
    }

    /// <summary>清除昵称重复错误提示（红色描边 + 红字）。</summary>
    private void ClearNicknameError()
    {
        RegNicknameBorder.BorderBrush = System.Windows.Media.Brushes.Transparent;
        RegNicknameErrorText.Visibility = Visibility.Collapsed;
    }

    /// <summary>昵称输入变化：自动清除昵称重复的红色提示。</summary>
    private void RegNickname_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (RegNicknameErrorText.Visibility == Visibility.Visible)
            ClearNicknameError();
    }

    /// <summary>密码输入变化：控制占位提示显隐，并自动清除密码格式错误的红色提示。</summary>
    private void RegPassword_PasswordChanged(object sender, RoutedEventArgs e)
    {
        // 占位提示：密码为空时显示，开始输入（非空）后隐藏
        RegPasswordPlaceholder.Visibility = RegPassword.Password.Length == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (RegPasswordErrorText.Visibility == Visibility.Visible)
            ClearPasswordError();
    }

    /// <summary>
    /// 「获取验证码」：向注册邮箱发送验证码。
    /// 邮箱格式校验通过后生成 6 位验证码并发信，随后进入 60 秒倒计时。
    /// </summary>
    private void GetCodeText_Click(object sender, RoutedEventArgs e)
    {
        // 倒计时进行中：不允许再次点击
        if (_countdownTimer != null && _countdownTimer.IsEnabled)
            return;

        string email = RegEmail.Text.Trim();
        if (string.IsNullOrEmpty(email))
        {
            ShowRegisterError("请先填写邮箱");
            return;
        }

        // 简单校验必须是 QQ 邮箱（xxx@qq.com）
        if (!email.EndsWith("@qq.com", System.StringComparison.OrdinalIgnoreCase))
        {
            ShowRegisterError("请填写正确的 QQ 邮箱");
            return;
        }

        // 生成验证码并发送
        string code = MailService.GenerateCode();
        string? sendError = MailService.SendVerificationCode(email, code);
        if (sendError != null)
        {
            ShowRegisterError(sendError);
            return;
        }

        // 记录验证码与发送时间（5 分钟有效）
        _sentCode = code;
        _codeSentAt = DateTime.Now;
        ShowRegisterError("");   // 清掉错误提示

        // 开始 60 秒倒计时
        StartCountdown();
    }

    /// <summary>开启 60 秒倒计时，倒计时结束文字恢复为「重新获取验证码」。</summary>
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
                GetCodeText.Cursor = System.Windows.Input.Cursors.Hand;
            }
            else
            {
                GetCodeTextLabel.Text = $"{_countdownSeconds} 秒后重新获取";
            }
        };
        _countdownTimer.Start();
    }

    /// <summary>显示密码格式错误：密码框红色描边 + 下方红色小字。</summary>
    private void ShowPasswordError()
    {
        RegPasswordBorder.BorderBrush = (System.Windows.Media.Brush)FindResource("Brush.Danger");
        RegPasswordErrorText.Visibility = Visibility.Visible;
    }

    /// <summary>清除密码格式错误提示（红色描边 + 红字）。</summary>
    private void ClearPasswordError()
    {
        RegPasswordBorder.BorderBrush = System.Windows.Media.Brushes.Transparent;
        RegPasswordErrorText.Visibility = Visibility.Collapsed;
    }

    /// <summary>显示注册错误提示。</summary>
    private void ShowRegisterError(string msg)
    {
        if (string.IsNullOrEmpty(msg))
        {
            RegisterErrorText.Visibility = Visibility.Collapsed;
        }
        else
        {
            RegisterErrorText.Text = msg;
            RegisterErrorText.Visibility = Visibility.Visible;
        }
    }

    /// <summary>在窗口底部显示一条 Toast 提示，持续 2 秒后自动淡出隐藏。</summary>
    private void ShowToast(string text)
    {
        _toastTimer?.Stop();

        ToastText.Text = text;
        ToastBorder.Visibility = Visibility.Visible;

        // 淡入动画
        var fadeIn = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200));
        ToastBorder.BeginAnimation(OpacityProperty, fadeIn);

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _toastTimer.Tick += (s, ev) =>
        {
            _toastTimer.Stop();
            var fadeOut = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300));
            fadeOut.Completed += (s2, e2) => ToastBorder.Visibility = Visibility.Collapsed;
            ToastBorder.BeginAnimation(OpacityProperty, fadeOut);
        };
        _toastTimer.Start();
    }

    // ======================= 面板切换 =======================

    /// <summary>切换到登录面板。</summary>
    private void SwitchToLogin()
    {
        LoginPanel.Visibility = Visibility.Visible;
        RegisterPanel.Visibility = Visibility.Collapsed;
    }

    /// <summary>切换到注册面板。</summary>
    private void SwitchToRegister()
    {
        LoginPanel.Visibility = Visibility.Collapsed;
        RegisterPanel.Visibility = Visibility.Visible;
    }

    private void GoRegister_Click(object sender, MouseButtonEventArgs e) => SwitchToRegister();
    private void GoLogin_Click(object sender, MouseButtonEventArgs e) => SwitchToLogin();
}
