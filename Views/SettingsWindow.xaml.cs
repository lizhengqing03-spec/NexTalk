using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using P2PChat.Data;
using P2PChat.Helpers;
using P2PChat.Models;

namespace P2PChat.Views;

/// <summary>
/// 设置窗口（微信式两列布局）：
///   左侧 = 菜单栏（账号与安全、网络连接、注销账号）；
///   右侧 = 对应内容页。
/// 网络连接页用于在 UDP 广播无法发现好友时，手动指定好友 IP + 端口直连。
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly User _user;
    private string? _newAvatarPath;   // 本次会话新选择的头像路径
    private bool _hasChanges;         // 是否有任何变更（用于关闭时通知主窗口刷新）

    /// <summary>账号是否已注销（注销成功后由主窗口据此退出到登录界面）。</summary>
    public bool WasAccountDeleted { get; private set; }

    public SettingsWindow(User user)
    {
        InitializeComponent();
        _user = user;

        // 回填账号信息
        AccountText.Text = user.Nickname ?? user.Username;   // 昵称行显示昵称
        UserCodeText.Text = user.UserCode ?? "";
        EmailText.Text = MaskEmail(user.Email);               // 绑定邮箱脱敏显示

        // 头像区右侧的大昵称
        NicknameText.Text = user.DisplayName;

        // 显示当前头像
        RefreshAvatar(user.AvatarPath, user.DisplayName);

        // 加载好友列表到网络连接页
        LoadNetworkPeers();

        // 默认显示「账号与安全」页
        ShowPage("account");
    }

    // ======================================================================
    // 网络连接页：手动配置对端地址
    // ======================================================================

    /// <summary>网络连接页中每行的数据（一个好友一条）。</summary>
    public sealed class PeerRowItem : INotifyPropertyChanged
    {
        public int UserId { get; set; }

        /// <summary>好友显示名（备注或昵称）。</summary>
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>用户 ID 提示文本。</summary>
        public string IdHint => UserId.ToString();

        private string _ipAddress = string.Empty;
        public string IpAddress
        {
            get => _ipAddress;
            set { if (_ipAddress != value) { _ipAddress = value; OnPropertyChanged(); } }
        }

        private string _listenPort = string.Empty;
        public string ListenPort
        {
            get => _listenPort;
            set { if (_listenPort != value) { _listenPort = value; OnPropertyChanged(); } }
        }

        private string _filePort = string.Empty;
        public string FilePort
        {
            get => _filePort;
            set { if (_filePort != value) { _filePort = value; OnPropertyChanged(); } }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>加载好友并回填各自的手动配置（端口未配置时按规则自动计算）。</summary>
    private void LoadNetworkPeers()
    {
        var friends = Database.GetFriends(_user.Id);
        var rows = new List<PeerRowItem>();

        foreach (var f in friends)
        {
            var row = new PeerRowItem
            {
                UserId = f.UserId,
                DisplayName = f.DisplayName
            };

            var manual = ManualPeerConfig.Get(f.UserId);
            if (manual != null)
            {
                row.IpAddress = manual.IpAddress;
                row.ListenPort = manual.ListenPort.ToString();
                row.FilePort = manual.FilePort.ToString();
            }
            else
            {
                // 未手动配置：IP 留空，端口按用户 ID 规则自动算好，方便用户直接保存
                row.ListenPort = ManualPeerConfig.CalculateListenPort(f.UserId).ToString();
                row.FilePort = ManualPeerConfig.CalculateFilePort(f.UserId).ToString();
            }

            rows.Add(row);
        }

        PeerList.ItemsSource = rows;
        NoFriendHint.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>把好友某行的输入保存为手动配置；清空 IP 则等同删除。</summary>
    private void SavePeerConfiguration(PeerRowItem row)
    {
        string ip = (row.IpAddress ?? "").Trim();

        // IP 为空：清除配置
        if (string.IsNullOrEmpty(ip))
        {
            ManualPeerConfig.Remove(row.UserId);
            System.Windows.MessageBox.Show($"已清除「{row.DisplayName}」的手动连接配置。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // 校验 IP 格式
        if (!System.Net.IPAddress.TryParse(ip, out _))
        {
            System.Windows.MessageBox.Show("IP 地址格式不正确，请填写如 192.168.1.100 的局域网地址。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // 校验端口
        if (!int.TryParse(row.ListenPort, out int listenPort) || listenPort <= 0 || listenPort > 65535)
        {
            System.Windows.MessageBox.Show("消息端口必须为 1~65535 之间的数字。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!int.TryParse(row.FilePort, out int filePort) || filePort <= 0 || filePort > 65535)
        {
            System.Windows.MessageBox.Show("文件端口必须为 1~65535 之间的数字。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ManualPeerConfig.Set(row.UserId, ip, listenPort, filePort);
        System.Windows.MessageBox.Show($"已保存「{row.DisplayName}」的手动连接配置：\nIP {ip}，消息端口 {listenPort}，文件端口 {filePort}。\n下次与该好友通信时将优先使用此地址。", "提示",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>点击菜单「账号与安全」：切换到账号页。</summary>
    private void MenuAccount_Click(object sender, RoutedEventArgs e)
    {
        ShowPage("account");
    }

    /// <summary>点击菜单「网络连接」：切换到网络连接页。</summary>
    private void MenuNetwork_Click(object sender, RoutedEventArgs e)
    {
        ShowPage("network");
    }

    /// <summary>点击保存某个好友的配置。</summary>
    private void SavePeer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is int userId)
        {
            var row = FindPeerRow(userId);
            if (row != null) SavePeerConfiguration(row);
        }
    }

    /// <summary>点击清除某个好友的配置。</summary>
    private void ClearPeer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is int userId)
        {
            ManualPeerConfig.Remove(userId);
            var row = FindPeerRow(userId);
            if (row != null)
            {
                // 清空输入的 IP，端口回归自动计算值
                row.IpAddress = string.Empty;
                row.ListenPort = ManualPeerConfig.CalculateListenPort(userId).ToString();
                row.FilePort = ManualPeerConfig.CalculateFilePort(userId).ToString();
            }
            System.Windows.MessageBox.Show("已清除该好友的手动连接配置。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    /// <summary>按用户 ID 在列表中查找对应行。</summary>
    private PeerRowItem? FindPeerRow(int userId)
    {
        if (PeerList.ItemsSource is System.Collections.IEnumerable items)
        {
            foreach (var obj in items)
            {
                if (obj is PeerRowItem row && row.UserId == userId) return row;
            }
        }
        return null;
    }

    /// <summary>切换右侧内容页。</summary>
    private void ShowPage(string page)
    {
        bool showAccount = page == "account";
        AccountPage.Visibility = showAccount ? Visibility.Visible : Visibility.Collapsed;
        NetworkPage.Visibility = showAccount ? Visibility.Collapsed : Visibility.Visible;

        // 高亮菜单项（通过 template 里的 Border 背景切换）
        SetMenuHighlight(MenuAccountBtn, showAccount);
        SetMenuHighlight(MenuNetworkBtn, !showAccount);
    }

    /// <summary>切换菜单项高亮：选中项用 BgSelected + Accent 前景，其余透明 + TextSecondary。</summary>
    private void SetMenuHighlight(System.Windows.Controls.Button btn, bool selected)
    {
        if (btn.Content is TextBlock tb)
        {
            tb.Foreground = (System.Windows.Media.Brush)FindResource(selected ? "Brush.Accent" : "Brush.TextSecondary");
            tb.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }


    /// <summary>
    /// 邮箱脱敏：保留前两位 + 中间等长星号 + 后缀 .com。
    /// 例：2022281400@qq.com → 20**********.com
    /// </summary>
    private static string MaskEmail(string? email)
    {
        if (string.IsNullOrEmpty(email)) return "未绑定";

        int dotIndex = email.LastIndexOf('.');
        if (email.Length <= 2 || dotIndex < 0)
            return email;

        // 前两位 + 中间等长星号 + 最后 ".com"
        string prefix = email[..2];
        string suffix = email[dotIndex..];   // 含点，如 ".com"
        int hiddenLen = email.Length - 2 - (email.Length - dotIndex);
        if (hiddenLen < 0) hiddenLen = 0;
        return prefix + new string('*', hiddenLen) + suffix;
    }

    /// <summary>拖动标题栏移动窗口（无边框窗口需手动实现拖拽）。</summary>
    private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch { /* 偶发异常忽略 */ }
        }
    }

    /// <summary>点击头像：打开文件选择框更换头像（即时保存）。</summary>
    private void AvatarButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择头像图片",
            Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件 (*.*)|*.*"
        };
        if (dialog.ShowDialog() != true) return;

        _newAvatarPath = dialog.FileName;
        RefreshAvatar(_newAvatarPath, _user.DisplayName);
    }

    /// <summary>点击「修改昵称」：弹出输入框，保存新昵称。</summary>
    private void EditNickname_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var dlg = new PromptDialog(
            "修改昵称",
            "请输入新的昵称",
            _user.Nickname ?? _user.Username,
            validator: value =>
            {
                if (string.IsNullOrWhiteSpace(value)) return "昵称不能为空";
                if (value.Length < 3) return "昵称至少 3 个字符";
                // 昵称即账号，需唯一（排除自己）
                if (value != _user.Username && Database.UsernameExists(value))
                    return "此昵称已经被注册";
                return null;
            });
        dlg.Owner = this;
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.Result))
        {
            string newNickname = dlg.Result!;
            Database.UpdateNickname(_user.Id, newNickname);
            _user.Nickname = newNickname;
            _hasChanges = true;

            // 刷新界面显示
            AccountText.Text = newNickname;
            NicknameText.Text = newNickname;
        }
    }

    /// <summary>点击「修改识别码」：弹出输入框（带 @ 前缀），保存新识别码。</summary>
    private void EditUserCode_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        string currentBody = (_user.UserCode ?? "").TrimStart('@');

        var dlg = new PromptDialog(
            "修改识别码",
            "请输入 8~12 位数字或大小写字母",
            currentBody,
            prefix: "@",
            validator: value =>
            {
                if (string.IsNullOrEmpty(value)) return "识别码不能为空";
                if (value.Length < 8 || value.Length > 12) return "识别码需为 8~12 位";
                if (!value.All(char.IsLetterOrDigit)) return "识别码只能包含数字和大小写字母";
                if (Database.UserCodeExistsForOther(_user.Id, "@" + value))
                    return "该识别码已被他人使用";
                return null;
            });
        dlg.Owner = this;
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.Result))
        {
            string newCode = "@" + dlg.Result!;
            Database.UpdateUserCode(_user.Id, newCode);
            _user.UserCode = newCode;
            _hasChanges = true;

            UserCodeText.Text = newCode;
        }
    }

    /// <summary>点击「修改密码」：需先用绑定邮箱验证码验证身份，验证通过后修改密码。</summary>
    private void EditPassword_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        string? email = _user.Email;
        if (string.IsNullOrEmpty(email))
        {
            // 未绑定邮箱：无法验证身份
            System.Windows.MessageBox.Show("尚未绑定邮箱，无法修改密码", "提示",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var dlg = new ChangePasswordDialog(email) { Owner = this };
        if (dlg.ShowDialog() == true && !string.IsNullOrEmpty(dlg.NewPassword))
        {
            string hash = PasswordHasher.Hash(dlg.NewPassword!);
            Database.UpdatePassword(_user.Id, hash);
            _hasChanges = true;   // 密码变更，关闭时通知主窗口（可不刷新，但标记变更）

            System.Windows.MessageBox.Show("密码修改成功", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    /// <summary>点击「修改邮箱」：输入新邮箱并验证码验证后绑定新邮箱。</summary>
    private void EditEmail_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var dlg = new ChangeEmailDialog { Owner = this };
        if (dlg.ShowDialog() == true && !string.IsNullOrEmpty(dlg.NewEmail))
        {
            // 唯一性校验：新邮箱不能被其他账号绑定（排除自己，允许保持原邮箱不变）
            if (Database.EmailExists(dlg.NewEmail, _user.Id))
            {
                System.Windows.MessageBox.Show("该邮箱已被其他账号绑定，请更换邮箱", "提示",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                return;
            }

            Database.UpdateEmail(_user.Id, dlg.NewEmail!);
            _user.Email = dlg.NewEmail;
            _hasChanges = true;

            // 刷新脱敏显示
            EmailText.Text = MaskEmail(dlg.NewEmail);
        }
    }

    /// <summary>刷新头像显示：有路径则显示图片，否则显示首字母。</summary>
    private void RefreshAvatar(string? avatarPath, string displayName)
    {
        var img = AvatarHelper.LoadAvatar(avatarPath);
        if (img != null)
        {
            AvatarImage.Source = img;
            AvatarImage.Visibility = Visibility.Visible;
            AvatarInitial.Visibility = Visibility.Collapsed;
        }
        else
        {
            AvatarImage.Source = null;
            AvatarImage.Visibility = Visibility.Collapsed;
            AvatarInitial.Text = string.IsNullOrEmpty(displayName) ? "?" : displayName[..1].ToUpperInvariant();
            AvatarInitial.Visibility = Visibility.Visible;
        }
    }

    /// <summary>关闭按钮 / 取消：若有头像变更则先保存，再返回是否变更。</summary>
    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        // 头像变更：点关闭时统一保存（昵称/识别码已在弹窗内即时保存）
        if (_newAvatarPath != null)
        {
            string savedPath = AvatarHelper.SaveAvatar(_user.Id, _newAvatarPath);
            Database.UpdateAvatar(_user.Id, savedPath);
            _user.AvatarPath = savedPath;
            _hasChanges = true;
        }

        DialogResult = _hasChanges;   // 有变更返回 true，主窗口据此刷新
        Close();
    }

    /// <summary>点击右下角「开发者选项」：打开开发者选项窗口（可跳转到各模块代码）。</summary>
    private void DeveloperOptions_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var dlg = new DeveloperOptionsDialog { Owner = this };
        dlg.ShowDialog();
    }

    /// <summary>点击「注销账号」：弹出确认框，确认后删除账号并关闭设置窗口。</summary>
    private void DeleteAccount_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new DeleteAccountDialog { Owner = this };
        if (dialog.ShowDialog() != true) return;   // 选「否」或关闭 → 不注销

        // 确认注销：删除账号全部数据（级联清理好友/消息/申请/配置）
        Database.DeleteUser(_user.Id);

        WasAccountDeleted = true;

        // 关闭设置窗口，返回结果让主窗口退出到登录界面
        DialogResult = true;
        Close();
    }
}
