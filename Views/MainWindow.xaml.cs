using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using P2PChat.Data;
using P2PChat.Helpers;
using P2PChat.Models;
using P2PChat.Services;
using P2PChat.ViewModels;

// 启用 UseWindowsForms 后，System.Windows.Forms 与 WPF 存在类型名冲突，
// 用别名明确指定这些 WPF 类型，避免歧义。
using MessageBox = System.Windows.MessageBox;
using Brush = System.Windows.Media.Brush;
using WpfButton = System.Windows.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace P2PChat.Views;

/// <summary>
/// 主窗口：聊天主界面（微信风格布局）。
/// 最左侧为窄导航栏（聊天/通讯录图标 + 底部头像），右侧为内容区。
/// 内容区根据导航切换「聊天界面」或「通讯录界面」。
/// </summary>
public partial class MainWindow : Window
{
    private readonly User _currentUser;                    // 当前登录用户
    private readonly P2PService _p2p;                      // P2P 通信服务
    private readonly FileTransferService _fileTransfer;    // 文件传输服务
    private readonly ObservableCollection<FriendItemViewModel> _friends = new();          // 好友列表数据
    private readonly ObservableCollection<FriendRequestItemViewModel> _requests = new();  // 申请列表数据
    private FriendItemViewModel? _activeFriend;             // 当前正在聊天的好友
    private DispatcherTimer? _menuCloseTimer;               // 菜单延迟收起计时器
    private DispatcherTimer? _toastTimer;                   // Toast 自动隐藏计时器
    private DispatcherTimer? _deleteMenuCloseTimer;         // 删除侧滑菜单延迟收起计时器
    private FriendItemViewModel? _deleteTarget;             // 待删除的好友
    private DispatcherTimer? _chatMenuCloseTimer;           // 聊天好友侧滑菜单延迟收起计时器
    private FriendItemViewModel? _chatTarget;               // 右键聊天好友时选中的好友
    private FriendItemViewModel? _cardTarget;               // 资料卡当前展示的好友
    private User? _searchResultUser;                        // 通讯录搜索命中的目标用户
    private FriendRequest? _activeRequestCard;              // 右侧当前展示的「好友申请」对象
    private bool _isLoggingOut;                             // 标记「退出登录」，此时点叉号不弹确认框
    private bool _isMaximized;                              // 伪最大化标志（手动撑满工作区）
    private Rect _restoreBounds;                            // 最大化前的窗口位置（用于还原）

    /// <summary>单条聊天消息的最大字符数限制（输入框 MaxLength 与此一致）。</summary>
    private const int MaxMessageLength = 3000;

    /// <summary>获取当前应用程序（用于访问托盘/退出方法）。</summary>
    private App AppInstance => (App)System.Windows.Application.Current;

    public MainWindow(User user)
    {
        InitializeComponent();
        _currentUser = user;
        _p2p = new P2PService();
        _fileTransfer = new FileTransferService();

        // 设置头像文字（显示名首字，跳过特殊字符）
        AvatarText.Text = string.IsNullOrEmpty(user.DisplayName) ? "我" : AvatarHelper.GetInitial(user.DisplayName);

        // 设置头像菜单内容
        MenuAvatarText.Text = AvatarText.Text;
        MenuNameText.Text = user.DisplayName;
        MenuUsernameText.Text = user.UserCode ?? "";

        // 加载当前用户头像（有图片则显示图片）
        ApplyCurrentUserAvatar();

        // 绑定列表数据（聊天视图和通讯录视图共用好友数据）
        FriendListBox.ItemsSource = _friends;
        ContactFriendListBox.ItemsSource = _friends;

        // 订阅 P2P 事件
        _p2p.MessageReceived += OnMessageReceived;
        _p2p.FriendOnline += OnFriendOnline;
        _p2p.FriendOffline += OnFriendOffline;
        _p2p.FriendRequestReceived += OnFriendRequestReceived;
        _p2p.FriendAccepted += OnFriendAccepted;
        _p2p.RecallReceived += OnRecallReceived;

        // 订阅文件传输事件
        _fileTransfer.FileReceived += OnFileReceived;
        _fileTransfer.FileSent += OnFileSent;
        _fileTransfer.FileDeclined += OnFileDeclined;
        _fileTransfer.PendingFileFlushed += OnPendingFileFlushed;

        // 加载数据（数据库异常不影响窗口显示）
        try
        {
            LoadFriends();
            LoadRequests();
        }
        catch (Exception ex)
        {
            MessageBox.Show("数据加载失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        // 启动 P2P 服务（TCP 监听 + UDP 广播），异常不崩溃
        try
        {
            _p2p.Start(user);
            // 端口分配完成后，把实际监听端口写回数据库，便于查询与排查
            Database.UpdateListenPort(user.Id, _p2p.ListenPort);
        }
        catch (Exception ex)
        {
            MessageBox.Show("P2P 服务启动失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        // 启动文件传输服务
        try
        {
            _fileTransfer.Start(user);
            _p2p.FileListenPort = _fileTransfer.ListenPort;
        }
        catch (Exception ex)
        {
            MessageBox.Show("文件传输服务启动失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        // 订阅窗口状态变化：同步右上角按钮图标，并处理最大化时的边框。
        // 注意：这里不依赖 WindowState.Maximized，而是用 _isMaximized 标志做「伪最大化」，
        // 通过手动把窗口尺寸设为系统工作区来彻底避免底部被任务栏遮挡。
        StateChanged += (s, ev) =>
        {
            // 仅处理真实的最小化状态（用户点最小化按钮时）
            if (WindowState == WindowState.Minimized)
            {
                return;
            }
            UpdateMaximizeButton();
        };
    }

    // ======================= 标题栏交互 =======================

    /// <summary>拖动自绘标题栏移动窗口（支持最大化状态下的拖动还原）。</summary>
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 双击标题栏切换最大化/还原
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        // 普通拖动：若当前是伪最大化，先还原再拖动
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            if (_isMaximized)
            {
                RestoreFromMaximize();
            }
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

    /// <summary>最小化窗口。</summary>
    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    /// <summary>最大化 / 还原窗口按钮。</summary>
    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleMaximize();
    }

    /// <summary>切换「伪最大化」/还原。</summary>
    private void ToggleMaximize()
    {
        if (_isMaximized)
        {
            RestoreFromMaximize();
        }
        else
        {
            MaximizeToWorkArea();
        }
    }

    /// <summary>
    /// 伪最大化：手动把窗口尺寸设为系统工作区（自动排除任务栏）。
    /// 不用 WindowState.Maximized，彻底避免底部内容被任务栏遮挡的问题。
    /// </summary>
    private void MaximizeToWorkArea()
    {
        // 记录还原前的位置和大小
        _restoreBounds = new Rect(Left, Top, Width, Height);

        _isMaximized = true;
        Left = SystemParameters.WorkArea.Left;
        Top = SystemParameters.WorkArea.Top;
        Width = SystemParameters.WorkArea.Width;
        Height = SystemParameters.WorkArea.Height;
        WindowOuterBorder.BorderThickness = new Thickness(0); // 去掉边框，边缘干净贴合
        UpdateMaximizeButton();
    }

    /// <summary>从伪最大化还原为之前的窗口大小和位置。</summary>
    private void RestoreFromMaximize()
    {
        _isMaximized = false;
        if (_restoreBounds != Rect.Empty)
        {
            Left = _restoreBounds.Left;
            Top = _restoreBounds.Top;
            Width = _restoreBounds.Width;
            Height = _restoreBounds.Height;
        }
        WindowOuterBorder.BorderThickness = new Thickness(1); // 恢复边框
        UpdateMaximizeButton();
    }

    /// <summary>同步右上角最大化按钮的图标和提示。</summary>
    private void UpdateMaximizeButton()
    {
        MaxBtnGlyph.Text = _isMaximized ? "❐" : "□";
        MaxBtn.ToolTip = _isMaximized ? "还原" : "最大化";
    }

    /// <summary>自绘标题栏的关闭按钮：与点系统关闭一致，触发 Closing 确认框。</summary>
    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close(); // 会进入 MainWindow_Closing，弹退出确认框
    }

    // ======================= 导航切换 =======================

    /// <summary>切换到「聊天」界面。</summary>
    private void NavChat_Click(object sender, RoutedEventArgs e)
    {
        ChatView.Visibility = Visibility.Visible;
        ContactView.Visibility = Visibility.Collapsed;
    }

    /// <summary>切换到「通讯录」界面。</summary>
    private void NavContact_Click(object sender, RoutedEventArgs e)
    {
        ChatView.Visibility = Visibility.Collapsed;
        ContactView.Visibility = Visibility.Visible;
    }

    /// <summary>点击头像：展开上拉菜单（带 200ms 上移动画）。</summary>
    private void AvatarButton_Click(object sender, RoutedEventArgs e)
    {
        // 取消待执行的收起计时器
        _menuCloseTimer?.Stop();

        // 显示菜单
        AvatarMenuPopup.IsOpen = true;

        // 播放上移动画（从下方 12px 移到 0，时长 200ms）
        var anim = new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        MenuTranslate.BeginAnimation(TranslateTransform.YProperty, anim);

        // 订阅鼠标离开事件，延迟收起
        AvatarButton.MouseLeave += OnAvatarMenuMouseLeave;
        MenuPanel.MouseLeave += OnAvatarMenuMouseLeave;
        MenuPanel.MouseEnter += OnAvatarMenuMouseEnter;
    }

    /// <summary>鼠标进入菜单区域：取消收起计时器。</summary>
    private void OnAvatarMenuMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _menuCloseTimer?.Stop();
    }

    /// <summary>鼠标离开头像或菜单：延迟 300ms 收起。</summary>
    private void OnAvatarMenuMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _menuCloseTimer?.Stop();
        _menuCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _menuCloseTimer.Tick += (s, ev) =>
        {
            _menuCloseTimer.Stop();
            CloseAvatarMenu();
        };
        _menuCloseTimer.Start();
    }

    /// <summary>收起头像菜单。</summary>
    private void CloseAvatarMenu()
    {
        AvatarMenuPopup.IsOpen = false;
        AvatarButton.MouseLeave -= OnAvatarMenuMouseLeave;
        MenuPanel.MouseLeave -= OnAvatarMenuMouseLeave;
        MenuPanel.MouseEnter -= OnAvatarMenuMouseEnter;
    }

    /// <summary>菜单「设置」点击。</summary>
    private void MenuSettings_Click(object sender, RoutedEventArgs e)
    {
        CloseAvatarMenu();
        OpenSettings();
    }

    /// <summary>菜单「退出登录」点击。</summary>
    private void MenuLogout_Click(object sender, RoutedEventArgs e)
    {
        CloseAvatarMenu();
        Logout();
    }

    /// <summary>打开账号信息窗口（含头像更换）。</summary>
    private void OpenSettings()
    {
        var dialog = new SettingsWindow(_currentUser);
        dialog.Owner = this;
        bool? result = dialog.ShowDialog();

        // 已注销账号：退出到登录界面
        if (dialog.WasAccountDeleted)
        {
            Logout();
            return;
        }

        // 保存后刷新主界面的头像、昵称、识别码显示
        if (result == true)
        {
            AvatarText.Text = string.IsNullOrEmpty(_currentUser.DisplayName)
                ? "我" : AvatarHelper.GetInitial(_currentUser.DisplayName);
            MenuAvatarText.Text = AvatarText.Text;
            MenuNameText.Text = _currentUser.DisplayName;
            MenuUsernameText.Text = _currentUser.UserCode ?? "";
            ApplyCurrentUserAvatar();
        }
    }

    /// <summary>
    /// 加载当前用户头像到导航栏头像与头像菜单：
    /// 有头像图片则显示图片，否则显示首字母。
    /// </summary>
    private void ApplyCurrentUserAvatar()
    {
        var img = AvatarHelper.LoadAvatar(_currentUser.AvatarPath);

        // 导航栏头像
        if (img != null)
        {
            AvatarImage.Source = img;
            AvatarImage.Visibility = Visibility.Visible;
            AvatarText.Visibility = Visibility.Collapsed;
        }
        else
        {
            AvatarImage.Source = null;
            AvatarImage.Visibility = Visibility.Collapsed;
            AvatarText.Visibility = Visibility.Visible;
        }

        // 头像菜单头像
        if (img != null)
        {
            MenuAvatarImage.Source = img;
            MenuAvatarImage.Visibility = Visibility.Visible;
            MenuAvatarText.Visibility = Visibility.Collapsed;
        }
        else
        {
            MenuAvatarImage.Source = null;
            MenuAvatarImage.Visibility = Visibility.Collapsed;
            MenuAvatarText.Visibility = Visibility.Visible;
        }
    }

    /// <summary>退出登录：关闭主窗口，回到登录窗口（不弹确认框）。</summary>
    private void Logout()
    {
        // 标记为「退出登录」，避免拦截 Closing 时误弹确认框
        _isLoggingOut = true;
        // 停止 P2P 服务，并把端口清零（下线后不再监听）
        _p2p.Stop();
        _fileTransfer.Stop();
        try { Database.UpdateListenPort(_currentUser.Id, 0); } catch { /* 忽略清零失败 */ }
        Close();
    }

    // ======================= 好友列表 =======================

    /// <summary>从数据库加载好友列表。</summary>
    private void LoadFriends()
    {
        _friends.Clear();
        foreach (Friend friend in FriendService.GetFriends(_currentUser.Id))
        {
            bool online = _p2p.IsFriendOnline(friend.UserId);
            var vm = new FriendItemViewModel(friend, online);

            // 还原未读角标：统计该好友发来但尚未读的消息条数。
            // 这样即使用户在离线时收到了消息，重新上线后好友列表依然有红色角标提醒。
            vm.UnreadCount = Database.CountUnreadFrom(friend.UserId, _currentUser.Id);

            _friends.Add(vm);
        }
    }

    /// <summary>好友上线事件：更新列表状态，并自动补发其待发文件。</summary>
    private void OnFriendOnline(Friend friend)
    {
        Dispatcher.Invoke(() =>
        {
            var item = _friends.FirstOrDefault(f => f.UserId == friend.UserId);
            if (item != null)
            {
                item.Friend.IpAddress = friend.IpAddress;
                item.Friend.ListenPort = friend.ListenPort;
                item.Friend.FilePort = friend.FilePort;
                item.IsOnline = true;
            }
        });

        // 好友上线：异步补发其离线暂存的待发文件
        FlushPendingFiles(friend);
    }

    /// <summary>
    /// 好友上线时自动补发其待发文件（点对点）。
    /// 在后台线程执行，避免阻塞 UI。若对方文件端口暂未就绪，延迟后取最新网络信息重试。
    /// </summary>
    private async void FlushPendingFiles(Friend friend)
    {
        try
        {
            // 文件端口未就绪（对方刚上线，广播尚未带文件端口），稍后取最新信息
            if (friend.FilePort <= 0 || string.IsNullOrEmpty(friend.IpAddress))
            {
                await Task.Delay(3000);
                var latest = _p2p.GetOnlineFriend(friend.UserId);
                if (latest != null)
                {
                    friend = latest;
                }
            }
            if (friend.FilePort <= 0 || string.IsNullOrEmpty(friend.IpAddress))
            {
                return; // 仍无就绪信息，放弃本次，等下一次上线广播
            }
            await _fileTransfer.FlushPendingForFriendAsync(
                friend.IpAddress, friend.FilePort, friend.UserId);
        }
        catch
        {
            // 补发失败忽略（下次上线再试）
        }
    }

    /// <summary>好友下线事件：更新列表状态。</summary>
    private void OnFriendOffline(int friendId)
    {
        Dispatcher.Invoke(() =>
        {
            var item = _friends.FirstOrDefault(f => f.UserId == friendId);
            if (item != null) item.IsOnline = false;
        });
    }

    /// <summary>好友列表选中变化：切换当前聊天对象。</summary>
    private void FriendListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FriendListBox.SelectedItem is FriendItemViewModel item)
        {
            SwitchToFriend(item);
        }
    }

    /// <summary>
    /// 点击好友列表条目（鼠标按下时触发，早于 SelectionChanged）。
    /// 若点击的是「当前正在聊天的同一好友」，则回到初始状态（清空聊天区、取消选中），
    /// 实现「第 1 次点好友进入聊天 → 第 2 次点同一好友回到初始」的切换。
    /// </summary>
    private void FriendListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 找到鼠标按下位置下的 ListBoxItem
        var item = GetClickedFriend(e.OriginalSource);
        if (item == null) return;

        // 点击前就已经是当前好友 = 第二次点击 → 回到初始状态
        if (_activeFriend != null && _activeFriend.UserId == item.UserId)
        {
            ResetChatView();
            e.Handled = true; // 阻止这次点击触发默认的 SelectionChanged
        }
        // 否则（第一次点，或点别的好友），放行，让默认的 SelectionChanged 正常切换到该好友
    }

    /// <summary>从点击源向上查找对应的 FriendItemViewModel。</summary>
    private FriendItemViewModel? GetClickedFriend(object source)
    {
        if (source is System.Windows.DependencyObject dep)
        {
            // 沿可视树向上找 ListBoxItem
            while (dep != null)
            {
                if (dep is ListBoxItem lbi && lbi.DataContext is FriendItemViewModel vm)
                {
                    return vm;
                }
                dep = System.Windows.Media.VisualTreeHelper.GetParent(dep);
            }
        }
        return null;
    }

    /// <summary>回到聊天区初始状态：清空聊天区、隐藏标题栏、取消好友选中。</summary>
    private void ResetChatView()
    {
        _activeFriend = null;
        FriendListBox.SelectedItem = null;      // 取消选中（视觉上恢复未选中）
        ChatHeaderPanel.Visibility = Visibility.Collapsed; // 隐藏顶部标题栏
        MessagePanel.Children.Clear();           // 清空消息区
        InputArea.Visibility = Visibility.Collapsed; // 未选中好友时隐藏输入框及其内容
    }

    /// <summary>切换到指定好友的聊天会话，加载历史记录。</summary>
    private void SwitchToFriend(FriendItemViewModel item)
    {
        _activeFriend = item;

        // 切换到这个好友：清零未读角标
        item.UnreadCount = 0;

        // 选中好友后显示顶部标题栏
        ChatHeaderPanel.Visibility = Visibility.Visible;
        ChatTitleText.Text = item.DisplayName;
        SetChatStatus(item.IsOnline);

        // 选中好友后显示输入框
        InputArea.Visibility = Visibility.Visible;

        LoadHistory(item);
        Database.MarkMessagesRead(item.UserId, _currentUser.Id);
    }

    /// <summary>设置聊天区顶部的状态显示：在线 = 绿点 + "在线"，离线 = 灰点 + "离线"。</summary>
    private void SetChatStatus(bool isOnline)
    {
        ChatSubText.Text = isOnline ? "在线" : "离线";
        ChatStatusDot.Fill = (Brush)FindResource(isOnline ? "Brush.Online" : "Brush.Offline");
    }

    /// <summary>加载当前好友的历史聊天记录并渲染。</summary>
    private void LoadHistory(FriendItemViewModel item)
    {
        MessagePanel.Children.Clear();
        List<ChatMessage> history = Database.GetMessages(_currentUser.Id, item.UserId);
        foreach (ChatMessage msg in history)
        {
            AddMessageBubble(msg);
        }
        ScrollToBottom();
    }

    // ======================= 通讯录 =======================

    /// <summary>更新导航栏通讯录图标的红色数字角标（显示待处理申请数量）。</summary>
    private void UpdateRequestBadge()
    {
        int count = _requests.Count;

        // 导航栏通讯录图标右上角的红色数字角标
        if (count > 0)
        {
            ContactNavBadgeText.Text = count > 99 ? "99+" : count.ToString();
            ContactNavBadge.Visibility = Visibility.Visible;
        }
        else
        {
            ContactNavBadge.Visibility = Visibility.Collapsed;
        }
    }

    // ======================= 好友申请 =======================

    /// <summary>从数据库加载待处理的好友申请。</summary>
    private void LoadRequests()
    {
        _requests.Clear();
        foreach (FriendRequest req in FriendService.GetPendingRequests(_currentUser.Id))
        {
            _requests.Add(new FriendRequestItemViewModel(req));
        }
        UpdateRequestBadge();

        // 若存在待处理申请，在右侧展示最新一条申请的名片（覆盖离线登录时收到申请的场景）
        if (_requests.Count > 0)
        {
            ShowFriendRequestCard(_requests[0].Request);
        }
    }

    /// <summary>收到好友申请（实时推送）：刷新申请列表、更新角标，并在右侧弹出申请人名片。</summary>
    private void OnFriendRequestReceived(FriendRequest request)
    {
        Dispatcher.Invoke(() =>
        {
            if (_requests.Any(r => r.RequestId == request.Id)) return;

            // 实时推送的 request 缺识别码/头像，从数据库重新拉完整信息（JOIN users）
            FriendRequest full = Database.GetRequestById(request.Id) ?? request;

            _requests.Insert(0, new FriendRequestItemViewModel(full));
            UpdateRequestBadge();

            // 在右侧区域弹出申请人名片（替代原 MessageBox）
            ShowFriendRequestCard(full);

            // 若当前不在通讯录视图，切换到通讯录以便看到名片
            if (ContactView.Visibility != Visibility.Visible)
            {
                NavContact_Click(this, new RoutedEventArgs());
            }
        });
    }

    /// <summary>
    /// 清空右侧显示区中所有可显示的内容（搜索结果名片、未找到提示、申请名片、好友资料卡），
    /// 保证右侧区域「每次只显示一样东西」——即用户最后一次行为想要显示的内容。
    /// </summary>
    private void ClearRightPanel()
    {
        SearchResultCard.Visibility = Visibility.Collapsed;
        SearchNotFoundText.Visibility = Visibility.Collapsed;
        FriendRequestCard.Visibility = Visibility.Collapsed;
        FriendCardOverlay.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// 在右侧区域展示好友申请名片（扁平圆角长方形，含头像/昵称/识别码 + 同意/拒绝）。
    /// </summary>
    private void ShowFriendRequestCard(FriendRequest request)
    {
        ClearRightPanel();
        _activeRequestCard = request;

        FriendRequestCardNameText.Text = request.FromDisplayName;
        FriendRequestCardCodeText.Text = request.FromUserCode ?? "";

        // 头像
        var img = AvatarHelper.LoadAvatar(request.FromAvatarPath);
        if (img != null)
        {
            FriendRequestCardAvatarImage.Source = img;
            FriendRequestCardAvatarImage.Visibility = Visibility.Visible;
            FriendRequestCardAvatarText.Visibility = Visibility.Collapsed;
        }
        else
        {
            FriendRequestCardAvatarImage.Source = null;
            FriendRequestCardAvatarImage.Visibility = Visibility.Collapsed;
            FriendRequestCardAvatarText.Text = AvatarHelper.GetInitial(request.FromDisplayName);
            FriendRequestCardAvatarText.Visibility = Visibility.Visible;
        }

        // 显示申请名片（已通过 ClearRightPanel 隐藏其它右侧内容）
        FriendRequestCard.Visibility = Visibility.Visible;
    }

    /// <summary>隐藏右侧好友申请名片。</summary>
    private void HideFriendRequestCard()
    {
        _activeRequestCard = null;
        FriendRequestCard.Visibility = Visibility.Collapsed;
    }

    /// <summary>申请名片「同意」按钮。</summary>
    private void FriendRequestCard_Accept_Click(object sender, RoutedEventArgs e)
    {
        if (_activeRequestCard == null) return;
        AcceptRequestInternal(_activeRequestCard);
    }

    /// <summary>申请名片「拒绝」按钮。</summary>
    private void FriendRequestCard_Reject_Click(object sender, RoutedEventArgs e)
    {
        if (_activeRequestCard == null) return;

        FriendService.RejectRequest(_activeRequestCard.Id);
        // 从申请列表移除
        var item = _requests.FirstOrDefault(r => r.RequestId == _activeRequestCard.Id);
        if (item != null) _requests.Remove(item);
        UpdateRequestBadge();
        HideFriendRequestCard();
    }

    /// <summary>收到「申请已同意」通知：刷新好友列表。</summary>
    private void OnFriendAccepted(int requestId)
    {
        Dispatcher.Invoke(() =>
        {
            LoadFriends();
            MessageBox.Show("对方已同意你的好友申请", "好友申请", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    /// <summary>搜索框回车：按昵称或识别码搜索，命中在右侧显示名片，否则显示「未找到相关内容」。</summary>
    private void AddFriendInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;

        string keyword = AddFriendInput.Text.Trim();

        // 空输入：清空右侧结果区
        if (string.IsNullOrEmpty(keyword))
        {
            HideSearchResult();
            return;
        }

        // 搜索（精确匹配昵称 / 识别码）
        User? found = FriendService.SearchUser(keyword);
        if (found == null)
        {
            ShowSearchNotFound();
            return;
        }

        ShowSearchResult(found);
    }

    /// <summary>搜索结果卡片的「添加好友」按钮：发起好友申请。</summary>
    private void SearchResultAdd_Click(object sender, RoutedEventArgs e)
    {
        SendRequestToSearchResult();
    }

    /// <summary>对当前搜索命中的用户发起好友申请。</summary>
    private void SendRequestToSearchResult()
    {
        if (_searchResultUser == null) return;
        SendFriendRequestToUser(_searchResultUser);
    }

    /// <summary>向指定目标用户发送好友申请（搜索命中后调用）。</summary>
    private void SendFriendRequestToUser(User target)
    {
        if (target.Id == _currentUser.Id)
        {
            ShowToast("不能添加自己为好友");
            return;
        }

        if (Database.IsFriend(_currentUser.Id, target.Id))
        {
            ShowToast("对方已经是你的好友");
            return;
        }

        int requestId = Database.CreateFriendRequest(_currentUser.Id, target.Id);
        if (requestId == -1)
        {
            ShowToast("已发送过申请，请等待对方处理");
            // 已发送过申请：同样把按钮置为「已申请」态
            SetSearchResultAddRequested();
            return;
        }

        ShowToast("已发送申请");

        // 发送成功后：按钮变为不可交互的灰色「已申请」
        SetSearchResultAddRequested();

        // 若对方在线，实时推送申请
        var onlineFriend = _p2p.GetOnlineFriend(target.Id);
        if (onlineFriend != null)
        {
            _p2p.SendFriendRequest(onlineFriend.IpAddress, onlineFriend.ListenPort,
                requestId, _currentUser.Username, _currentUser.Nickname);
        }
    }

    /// <summary>把搜索结果卡片的「添加好友」按钮置为不可交互的灰色「已申请」。</summary>
    private void SetSearchResultAddRequested()
    {
        SearchResultAddBtn.IsEnabled = false;
        SearchResultAddBtn.Content = "已申请";
    }

    /// <summary>展示搜索结果名片（右侧区域左上角）。</summary>
    private void ShowSearchResult(User user)
    {
        ClearRightPanel();
        _searchResultUser = user;

        // 若已是好友：隐藏「添加好友」按钮
        bool isFriend = Database.IsFriend(_currentUser.Id, user.Id);
        SearchResultAddBtn.Visibility = isFriend ? Visibility.Collapsed : Visibility.Visible;
        if (!isFriend)
        {
            // 非好友：判断是否已存在待处理申请（已申请过则显示「已申请」态）
            if (Database.HasPendingRequest(_currentUser.Id, user.Id))
            {
                SetSearchResultAddRequested();
            }
            else
            {
                // 无待处理申请：重置「添加好友」按钮为可交互初始态
                SearchResultAddBtn.IsEnabled = true;
                SearchResultAddBtn.Content = "添加好友";
            }
        }

        SearchResultNameText.Text = user.DisplayName;
        SearchResultCodeText.Text = user.UserCode ?? "";

        // 头像
        var img = AvatarHelper.LoadAvatar(user.AvatarPath);
        if (img != null)
        {
            SearchResultAvatarImage.Source = img;
            SearchResultAvatarImage.Visibility = Visibility.Visible;
            SearchResultAvatarText.Visibility = Visibility.Collapsed;
        }
        else
        {
            SearchResultAvatarImage.Source = null;
            SearchResultAvatarImage.Visibility = Visibility.Collapsed;
            SearchResultAvatarText.Text = AvatarHelper.GetInitial(user.DisplayName);
            SearchResultAvatarText.Visibility = Visibility.Visible;
        }

        SearchResultCard.Visibility = Visibility.Visible;
    }

    /// <summary>隐藏搜索结果区（名片与未找到提示都隐藏）。</summary>
    private void HideSearchResult()
    {
        _searchResultUser = null;
        SearchResultCard.Visibility = Visibility.Collapsed;
        SearchNotFoundText.Visibility = Visibility.Collapsed;
    }

    /// <summary>显示「未找到相关内容」提示（右侧区域居中）。</summary>
    private void ShowSearchNotFound()
    {
        ClearRightPanel();
        _searchResultUser = null;
        SearchNotFoundText.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// 在窗口底部显示一条 Toast 提示，持续 2 秒后自动淡出隐藏。
    /// 用于「已发送申请」「未找到该用户」等轻量反馈，代替弹窗。
    /// </summary>
    private void ShowToast(string text)
    {
        _toastTimer?.Stop();

        ToastText.Text = text;
        ToastBorder.Visibility = Visibility.Visible;

        // 淡入
        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
        ToastBorder.BeginAnimation(OpacityProperty, fadeIn);

        // 2 秒后淡出隐藏
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _toastTimer.Tick += (s, ev) =>
        {
            _toastTimer.Stop();
            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200));
            fadeOut.Completed += (s2, e2) => ToastBorder.Visibility = Visibility.Collapsed;
            ToastBorder.BeginAnimation(OpacityProperty, fadeOut);
        };
        _toastTimer.Start();
    }

    /// <summary>同意好友申请按钮点击。</summary>
    /// <summary>同意好友申请的通用逻辑（供左侧列表与右侧名片共用）。</summary>
    private void AcceptRequestInternal(FriendRequest request)
    {
        FriendService.AcceptRequest(request);

        var item = _requests.FirstOrDefault(r => r.RequestId == request.Id);
        if (item != null) _requests.Remove(item);
        UpdateRequestBadge();
        LoadFriends();
        HideFriendRequestCard();

        // 若对方在线，实时通知「申请已同意」
        var onlineFriend = _p2p.GetOnlineFriend(request.FromUserId);
        if (onlineFriend != null)
        {
            _p2p.SendFriendAccepted(onlineFriend.IpAddress, onlineFriend.ListenPort, request.Id);
        }

        ShowToast("已同意好友申请");
    }

    // ======================= 删除好友 =======================

    /// <summary>
    /// 右键通讯录好友头像：在该头像右侧弹出「删除好友」侧滑菜单。
    /// 菜单从头像边缘滑出（无缝隙），200ms 展开动画，鼠标离开后延迟 300ms 收起。
    /// </summary>
    private void ContactFriendAvatar_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement avatar) return;
        if (avatar.DataContext is not FriendItemViewModel vm) return;

        _deleteTarget = vm;
        _deleteMenuCloseTimer?.Stop();

        // 菜单定位到头像右侧，紧贴（无缝隙）
        DeleteMenuPopup.PlacementTarget = avatar;
        DeleteMenuPopup.IsOpen = true;

        // 200ms 右侧展开动画（从 -12px 移到 0）
        var anim = new DoubleAnimation(-12, 0, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        DeleteMenuTranslate.BeginAnimation(TranslateTransform.XProperty, anim);

        // 订阅鼠标离开：头像 + 菜单都离开后延迟 300ms 收起
        avatar.MouseLeave -= OnDeleteMenuMouseLeave;
        avatar.MouseLeave += OnDeleteMenuMouseLeave;
        DeleteMenuPanel.MouseLeave -= OnDeleteMenuMouseLeave;
        DeleteMenuPanel.MouseLeave += OnDeleteMenuMouseLeave;
        DeleteMenuPanel.MouseEnter -= OnDeleteMenuMouseEnter;
        DeleteMenuPanel.MouseEnter += OnDeleteMenuMouseEnter;
        e.Handled = true;
    }

    private void OnDeleteMenuMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _deleteMenuCloseTimer?.Stop();
    }

    private void OnDeleteMenuMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _deleteMenuCloseTimer?.Stop();
        _deleteMenuCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _deleteMenuCloseTimer.Tick += (s, ev) =>
        {
            _deleteMenuCloseTimer.Stop();
            CloseDeleteMenu();
        };
        _deleteMenuCloseTimer.Start();
    }

    /// <summary>收起删除侧滑菜单。</summary>
    private void CloseDeleteMenu()
    {
        DeleteMenuPopup.IsOpen = false;
    }

    /// <summary>
    /// 点击「删除聊天记录」菜单项：删除与该好友的全部聊天记录（数据库 + 当前聊天框）。
    /// </summary>
    private void ClearChatMenuItem_Click(object sender, RoutedEventArgs e)
    {
        CloseChatFriendMenu();
        if (_chatTarget == null) return;

        int friendId = _chatTarget.UserId;

        // 删除数据库中双方的全部消息
        Database.DeleteMessagesBetween(_currentUser.Id, friendId);

        // 若正在与该好友聊天，清空当前聊天框
        if (_activeFriend?.UserId == friendId)
        {
            MessagePanel.Children.Clear();
        }

        // 刷新该好友的未读角标（清空记录后未读归零）
        _chatTarget.UnreadCount = 0;

        ShowToast("已删除聊天记录");
    }

    /// <summary>
    /// 右键聊天界面好友名片：在该名片右侧弹出「删除聊天记录」侧滑菜单。
    /// 菜单从名片边缘滑出（无缝隙），200ms 展开动画，鼠标离开后延迟 300ms 收起。
    /// </summary>
    private void ChatFriendCard_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement card) return;
        if (card.DataContext is not FriendItemViewModel vm) return;

        _chatTarget = vm;
        _chatMenuCloseTimer?.Stop();

        // 菜单定位到名片右侧，紧贴（无缝隙）
        ChatFriendMenuPopup.PlacementTarget = card;
        ChatFriendMenuPopup.IsOpen = true;

        // 200ms 右侧展开动画（从 -12px 移到 0）
        var anim = new DoubleAnimation(-12, 0, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        ChatFriendMenuTranslate.BeginAnimation(TranslateTransform.XProperty, anim);

        // 订阅鼠标离开：名片 + 菜单都离开后延迟 300ms 收起
        card.MouseLeave -= OnChatMenuMouseLeave;
        card.MouseLeave += OnChatMenuMouseLeave;
        ChatFriendMenuPanel.MouseLeave -= OnChatMenuMouseLeave;
        ChatFriendMenuPanel.MouseLeave += OnChatMenuMouseLeave;
        ChatFriendMenuPanel.MouseEnter -= OnChatMenuMouseEnter;
        ChatFriendMenuPanel.MouseEnter += OnChatMenuMouseEnter;
        e.Handled = true;
    }

    private void OnChatMenuMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _chatMenuCloseTimer?.Stop();
    }

    private void OnChatMenuMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _chatMenuCloseTimer?.Stop();
        _chatMenuCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _chatMenuCloseTimer.Tick += (s, ev) =>
        {
            _chatMenuCloseTimer.Stop();
            CloseChatFriendMenu();
        };
        _chatMenuCloseTimer.Start();
    }

    /// <summary>收起「删除聊天记录」侧滑菜单。</summary>
    private void CloseChatFriendMenu()
    {
        ChatFriendMenuPopup.IsOpen = false;
    }

    /// <summary>点击「删除好友」菜单项：收起菜单，弹出带遮罩的确认对话框。</summary>
    private void DeleteFriendMenuItem_Click(object sender, RoutedEventArgs e)
    {
        CloseDeleteMenu();
        if (_deleteTarget == null) return;
        DeleteConfirmOverlay.Visibility = Visibility.Visible;
    }

    /// <summary>确认删除（点「是」）：解除好友关系并刷新列表。</summary>
    private void DeleteConfirm_Yes_Click(object sender, RoutedEventArgs e)
    {
        if (_deleteTarget != null)
        {
            FriendService.DeleteFriend(_currentUser.Id, _deleteTarget.UserId);

            // 若正在与该好友聊天，回到初始状态
            if (_activeFriend?.UserId == _deleteTarget.UserId)
            {
                ResetChatView();
            }

            LoadFriends();
        }
        DeleteConfirmOverlay.Visibility = Visibility.Collapsed;
        _deleteTarget = null;
        ShowToast("已删除好友");
    }

    /// <summary>取消删除（点「否」）：关闭确认框，不做任何操作。</summary>
    private void DeleteConfirm_No_Click(object sender, RoutedEventArgs e)
    {
        DeleteConfirmOverlay.Visibility = Visibility.Collapsed;
        _deleteTarget = null;
    }

    /// <summary>点击遮罩空白处：等同「否」，关闭确认框。</summary>
    private void DeleteOverlay_BackdropClick(object sender, MouseButtonEventArgs e)
    {
        DeleteConfirmOverlay.Visibility = Visibility.Collapsed;
        _deleteTarget = null;
    }

    // ======================= 好友资料卡 =======================

    /// <summary>
    /// 点击通讯录好友名片：在右侧弹出该好友的资料卡（头像/昵称/账号/状态 + 发消息）。
    /// 使用 ListBox 级的 PreviewMouseLeftButtonUp（冒泡前隧道优先），
    /// 再沿可视树定位被点击的好友，避免 ListBox 选中逻辑与命中测试导致"点两下都弹不出"。
    /// </summary>
    private void ContactFriendListBox_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var vm = GetClickedFriend(e.OriginalSource);
        if (vm == null) return;

        // 打开资料卡前，先清空右侧显示区其它内容（搜索结果名片/未找到提示/申请名片），
        // 保证右侧区域「每次只显示一样东西」。
        ClearRightPanel();

        _cardTarget = vm;

        // 保持该好友的选中框（高亮背景）持续显示，直到点击其他好友或空白处
        ContactFriendListBox.SelectedItem = vm;

        // 填充资料卡内容
        FriendCardNameText.Text = vm.DisplayName;
        FriendCardAccountText.Text = "识别码：" + (vm.Friend.UserCode ?? "");

        // 原始昵称：仅当设置了备注时才显示（否则顶层显示的就是原始昵称，无需重复）
        if (!string.IsNullOrWhiteSpace(vm.Friend.Remark))
        {
            FriendCardOriginalNameText.Text = "昵称：" + vm.OriginalName;
            FriendCardOriginalNameText.Visibility = Visibility.Visible;
        }
        else
        {
            FriendCardOriginalNameText.Visibility = Visibility.Collapsed;
        }

        FriendCardStatusDot.Fill = (Brush)FindResource(vm.IsOnline ? "Brush.Online" : "Brush.Offline");
        FriendCardStatusText.Text = vm.IsOnline ? "在线" : "离线";

        // 资料卡头像：有图片显示图片，否则显示首字母
        var img = AvatarHelper.LoadAvatar(vm.Friend.AvatarPath);
        if (img != null)
        {
            FriendCardAvatarImage.Source = img;
            FriendCardAvatarImage.Visibility = Visibility.Visible;
            FriendCardAvatarText.Visibility = Visibility.Collapsed;
        }
        else
        {
            FriendCardAvatarImage.Source = null;
            FriendCardAvatarImage.Visibility = Visibility.Collapsed;
            FriendCardAvatarText.Text = vm.Initial;
            FriendCardAvatarText.Visibility = Visibility.Visible;
        }

        FriendCardOverlay.Visibility = Visibility.Visible;
    }

    /// <summary>点击「发消息」：关闭资料卡，跳转到该好友的聊天窗口。</summary>
    private void FriendCard_Message_Click(object sender, RoutedEventArgs e)
    {
        if (_cardTarget == null) return;
        var friend = _cardTarget;

        // 关闭资料卡
        FriendCardOverlay.Visibility = Visibility.Collapsed;

        // 切换到聊天视图
        ChatView.Visibility = Visibility.Visible;
        ContactView.Visibility = Visibility.Collapsed;

        // 取消通讯录列表的选中态（已跳转到聊天，不再需要高亮）
        ContactFriendListBox.SelectedItem = null;

        // 选中该好友，触发聊天会话
        FriendListBox.SelectedItem = friend;
        if (FriendListBox.SelectedItem == friend)
        {
            SwitchToFriend(friend);
        }

        _cardTarget = null;
    }

    /// <summary>点击资料卡昵称旁的「三个点」：在按钮下方弹出菜单（设置备注 / 删除好友）。</summary>
    private void FriendCardMore_Click(object sender, RoutedEventArgs e)
    {
        if (_cardTarget == null) return;
        FriendCardMenuPopup.PlacementTarget = FriendCardMoreBtn;
        FriendCardMenuPopup.IsOpen = true;
    }

    /// <summary>点击「设置备注和标签」：弹出输入框让用户自定义备注，保存后刷新各处显示。</summary>
    private void FriendCardSetRemark_Click(object sender, RoutedEventArgs e)
    {
        FriendCardMenuPopup.IsOpen = false;
        if (_cardTarget == null) return;
        var vm = _cardTarget;

        var dlg = new PromptDialog(
            "设置备注",
            "",
            vm.Friend.Remark ?? "",
            validator: value =>
            {
                if (value.Length > 30) return "备注不能超过 30 个字符";
                return null;
            });
        dlg.Owner = this;

        if (dlg.ShowDialog() == true)
        {
            string? remark = string.IsNullOrWhiteSpace(dlg.Result) ? null : dlg.Result!.Trim();
            // 写入数据库（null 或空表示清除备注）
            Database.UpdateFriendRemark(_currentUser.Id, vm.UserId, string.IsNullOrEmpty(remark) ? null : remark);
            vm.Friend.Remark = string.IsNullOrEmpty(remark) ? null : remark;
            vm.NotifyDisplayNameChanged();

            // 刷新好友列表里显示的备注（重新触发绑定）
            RefreshFriendCardDisplay();
            ShowToast(string.IsNullOrEmpty(remark) ? "已清除备注" : "已设置备注");
        }
    }

    /// <summary>点击「取消备注」：直接清除备注，恢复显示原始昵称。</summary>
    private void FriendCardCancelRemark_Click(object sender, RoutedEventArgs e)
    {
        FriendCardMenuPopup.IsOpen = false;
        if (_cardTarget == null) return;
        var vm = _cardTarget;

        // 清除备注（写入数据库并更新内存）
        Database.UpdateFriendRemark(_currentUser.Id, vm.UserId, null);
        vm.Friend.Remark = null;
        vm.NotifyDisplayNameChanged();

        // 刷新资料卡显示（备注清除后，原始昵称小字也应隐藏）
        RefreshFriendCardDisplay();
        ShowToast("已取消备注");
    }

    /// <summary>
    /// 点击菜单「删除好友」：把当前资料卡好友设为删除目标，弹出删除确认框。
    /// 复用右键侧滑菜单的同一套确认流程（DeleteConfirmOverlay）。
    /// </summary>
    private void FriendCardDeleteItem_Click(object sender, RoutedEventArgs e)
    {
        FriendCardMenuPopup.IsOpen = false;
        if (_cardTarget == null) return;

        // 关闭资料卡，避免确认框叠在资料卡上方时两者同时可见
        FriendCardOverlay.Visibility = Visibility.Collapsed;

        // 借用删除目标字段，复用 DeleteConfirmOverlay 确认流程
        _deleteTarget = _cardTarget;
        _cardTarget = null;

        DeleteConfirmOverlay.Visibility = Visibility.Visible;
    }

    /// <summary>按当前资料卡好友的最新备注/昵称，刷新资料卡上的显示。</summary>
    private void RefreshFriendCardDisplay()
    {
        if (_cardTarget == null) return;
        var vm = _cardTarget;

        FriendCardNameText.Text = vm.DisplayName;
        FriendCardAccountText.Text = "识别码：" + (vm.Friend.UserCode ?? "");

        // 设置/清除备注后，同步原始昵称小字的显隐
        if (!string.IsNullOrWhiteSpace(vm.Friend.Remark))
        {
            FriendCardOriginalNameText.Text = "昵称：" + vm.OriginalName;
            FriendCardOriginalNameText.Visibility = Visibility.Visible;
        }
        else
        {
            FriendCardOriginalNameText.Visibility = Visibility.Collapsed;
        }

        // 若正在与该好友聊天，聊天标题同步刷新
        if (_activeFriend?.UserId == vm.UserId)
        {
            ChatTitleText.Text = vm.DisplayName;
        }
    }

    /// <summary>点击资料卡外区域：关闭资料卡，并取消好友选中。</summary>
    private void FriendCardOverlay_CloseClick(object sender, MouseButtonEventArgs e)
    {
        FriendCardOverlay.Visibility = Visibility.Collapsed;
        _cardTarget = null;
        ContactFriendListBox.SelectedItem = null;   // 点击空白处 -> 取消选中
    }

    // ======================= 消息展示 =======================

    /// <summary>在消息区添加一条消息气泡（文本或文件卡片）。</summary>
    private void AddMessageBubble(ChatMessage msg)
    {
        if (msg.Type == MessageType.File)
        {
            AddFileMessageBubble(msg);
            return;
        }

        bool fromMe = msg.IsFromMe;
        var outer = new Border
        {
            HorizontalAlignment = fromMe ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 4),
            MaxWidth = 520
        };

        var stack = new StackPanel();

        var timeText = new TextBlock
        {
            Text = msg.SentAt.ToString("HH:mm"),
            FontSize = 10,
            Foreground = (Brush)FindResource("Brush.TextMuted"),
            HorizontalAlignment = fromMe ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 3)
        };
        stack.Children.Add(timeText);

        // 用两列 Grid 布局：一列放尖角(7px)，一列放气泡主体。
        // 自己消息：气泡在左列，尖角在右列（尖角顶点朝右，贴气泡右侧）
        // 对方消息：尖角在左列，气泡在右列（尖角顶点朝左，贴气泡左侧）
        var bubbleGrid = new Grid();
        bubbleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bubbleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var bubble = new Border
        {
            Background = (Brush)FindResource(fromMe ? "Brush.BubbleMe" : "Brush.BubbleOther"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8, 12, 8),
            VerticalAlignment = VerticalAlignment.Top
        };
        var content = new TextBlock
        {
            Text = msg.Content,
            Foreground = (Brush)FindResource("Brush.TextPrimary"),
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            // 关键：给文字一个明确的最大宽度，超长文本才能自动换行，
            // 否则 TextBlock 会被内容无限撑宽，导致不换行、消息溢出不可见。
            MaxWidth = 440
        };
        bubble.Child = content;

        var tail = CreateBubbleTail(fromMe, (Brush)FindResource(fromMe ? "Brush.BubbleMe" : "Brush.BubbleOther"));
        // 自己消息：气泡在列0，尖角在列1（右侧）；对方消息：尖角在列0（左侧），气泡在列1
        Grid.SetColumn(bubble, fromMe ? 0 : 1);
        Grid.SetColumn(tail, fromMe ? 1 : 0);

        bubbleGrid.Children.Add(tail);
        bubbleGrid.Children.Add(bubble);

        stack.Children.Add(bubbleGrid);

        outer.Child = stack;

        // 记住消息 ID（用于撤回/删除时精确定位），并为文本消息挂右键菜单
        outer.Tag = msg.Id;
        outer.ContextMenu = BuildMessageContextMenu(msg);

        MessagePanel.Children.Add(outer);
    }

    /// <summary>
    /// 为一条文本消息构建右键菜单。
    /// 「复制」始终出现；「撤回」仅在「本人发送 + 发出未超过 2 分钟」时出现；「删除」始终出现。
    /// </summary>
    private ContextMenu BuildMessageContextMenu(ChatMessage msg)
    {
        var menu = new ContextMenu();

        // 复制项：复制消息文本内容到剪贴板
        var copy = new MenuItem { Header = "复制" };
        copy.Click += (s, e) =>
        {
            System.Windows.Clipboard.SetText(msg.Content);
            ShowToast("已复制");
        };
        menu.Items.Add(copy);

        // 撤回项：仅本人消息，且未超过 2 分钟
        if (msg.IsFromMe && (DateTime.Now - msg.SentAt).TotalMinutes < 2)
        {
            var recall = new MenuItem { Header = "撤回" };
            recall.Click += (s, e) => RecallMessage(msg);
            menu.Items.Add(recall);
        }

        // 删除项：始终可用（仅自己不可见）
        var delete = new MenuItem { Header = "删除" };
        delete.Click += (s, e) => DeleteMessage(msg);
        menu.Items.Add(delete);

        return menu;
    }

    /// <summary>
    /// 创建气泡的「小尖尖」（对话尾巴三角形）。
    /// 自己消息尖角朝右（贴气泡右侧），对方消息尖角朝左（贴气泡左侧），颜色与气泡一致。
    /// </summary>
    private static UIElement CreateBubbleTail(bool fromMe, Brush color)
    {
        // 等腰三角形，所有坐标非负：
        // 朝左（对方消息，贴左侧）：顶点 (0,4.5)，底边 (5,0)(5,9)
        // 朝右（自己消息，贴右侧）：顶点 (5,4.5)，底边 (0,0)(0,9)
        string data = fromMe
            ? "M 5,4.5 L 0,0 L 0,9 Z"   // 顶点朝右（自己消息）
            : "M 0,4.5 L 5,0 L 5,9 Z";  // 顶点朝左（对方消息）

        var tail = new Path
        {
            Fill = color,
            Data = Geometry.Parse(data),
            Width = 5,
            Height = 9,
            Stretch = Stretch.Fill,
            VerticalAlignment = VerticalAlignment.Top,
            // 正 Margin：尖角在气泡外侧，占独立一列，不会被裁剪
            Margin = new Thickness(0, 10, 0, 0)
        };
        return tail;
    }

    /// <summary>
    /// 在消息区添加一条文件消息卡片（类似微信文件气泡）。
    /// 显示文件名和大小，点击卡片打开本地文件。
    /// </summary>
    private void AddFileMessageBubble(ChatMessage msg)
    {
        bool fromMe = msg.IsFromMe;

        var outer = new Border
        {
            HorizontalAlignment = fromMe ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 4),
            MaxWidth = 420
        };

        var stack = new StackPanel();

        // 时间
        var timeText = new TextBlock
        {
            Text = msg.SentAt.ToString("HH:mm"),
            FontSize = 10,
            Foreground = (Brush)FindResource("Brush.TextMuted"),
            HorizontalAlignment = fromMe ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 3)
        };
        stack.Children.Add(timeText);

        // 文件卡片气泡
        var card = new Border
        {
            Background = (Brush)FindResource(fromMe ? "Brush.BubbleMe" : "Brush.BubbleOther"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10, 14, 10),
            Cursor = System.Windows.Input.Cursors.Hand
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 文件图标
        var icon = new TextBlock
        {
            Text = "📄",
            FontSize = 30,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(icon, 0);

        // 文件名 + 大小
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var nameText = new TextBlock
        {
            Text = msg.FileName ?? "文件",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Brush.TextPrimary"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 260
        };
        var sizeText = new TextBlock
        {
            Text = FormatFileSize(msg.FileSize),
            FontSize = 11,
            Foreground = (Brush)FindResource("Brush.TextMuted"),
            Margin = new Thickness(0, 3, 0, 0)
        };
        info.Children.Add(nameText);
        info.Children.Add(sizeText);
        Grid.SetColumn(info, 2);

        grid.Children.Add(icon);
        grid.Children.Add(info);
        card.Child = grid;

        // 点击打开文件
        card.MouseLeftButtonUp += (s, e) => OpenFileCard(msg.FilePath, msg.FileName);

        stack.Children.Add(card);
        outer.Child = stack;

        // 记住消息 ID（用于撤回/删除时精确定位），并挂右键菜单（与文本消息一致）
        outer.Tag = msg.Id;
        outer.ContextMenu = BuildFileMessageContextMenu(msg);

        MessagePanel.Children.Add(outer);
    }

    /// <summary>
    /// 为一条文件消息构建右键菜单。
    /// 「打开」始终出现；「撤回」仅在「本人发送 + 发出未超过 2 分钟」时出现；「删除」始终出现。
    /// </summary>
    private ContextMenu BuildFileMessageContextMenu(ChatMessage msg)
    {
        var menu = new ContextMenu();

        // 打开项：打开本地的文件
        var open = new MenuItem { Header = "打开" };
        open.Click += (s, e) => OpenFileCard(msg.FilePath, msg.FileName);
        menu.Items.Add(open);

        // 复制文件名
        var copyName = new MenuItem { Header = "复制文件名" };
        copyName.Click += (s, e) =>
        {
            if (!string.IsNullOrEmpty(msg.FileName))
            {
                System.Windows.Clipboard.SetText(msg.FileName);
                ShowToast("已复制");
            }
        };
        menu.Items.Add(copyName);

        // 撤回项：仅本人消息，且未超过 2 分钟
        if (msg.IsFromMe && (DateTime.Now - msg.SentAt).TotalMinutes < 2)
        {
            var recall = new MenuItem { Header = "撤回" };
            recall.Click += (s, e) => RecallMessage(msg);
            menu.Items.Add(recall);
        }

        // 删除项：始终可用（仅自己不可见）
        var delete = new MenuItem { Header = "删除" };
        delete.Click += (s, e) => DeleteMessage(msg);
        menu.Items.Add(delete);

        return menu;
    }

    /// <summary>点击文件卡片：打开本地文件（若存在）。</summary>
    private void OpenFileCard(string? filePath, string? fileName)
    {
        if (string.IsNullOrEmpty(filePath) || !System.IO.File.Exists(filePath))
        {
            MessageBox.Show("文件不存在或尚未接收完成", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = filePath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show("打开文件失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>滚动到底部（显示最新消息）。</summary>
    private void ScrollToBottom()
    {
        MessageScroll.ScrollToEnd();
    }

    // ======================= 消息收发 =======================

    /// <summary>收到消息事件：显示消息并持久化。</summary>
    private void OnMessageReceived(ChatMessage msg)
    {
        Dispatcher.Invoke(() =>
        {
            var item = _friends.FirstOrDefault(f => f.UserId == msg.SenderId);
            if (item == null) return;

            // 注意：不在这里存库。消息已由发送方存库（双方共享同一份数据库），
            // 接收方若再次存库会导致同一条消息出现两条记录、收发条数不一致。

            if (_activeFriend?.UserId == msg.SenderId)
            {
                AddMessageBubble(msg);
                ScrollToBottom();
                Database.MarkMessagesRead(msg.SenderId, _currentUser.Id);
            }
            else
            {
                // 不是当前正在聊天的好友：累加未读角标
                item.UnreadCount++;
            }
        });
    }

    /// <summary>发送按钮点击：发送当前输入的消息。</summary>
    private void SendButton_Click(object sender, RoutedEventArgs e) => SendCurrentMessage();

    // ======================= 消息撤回 / 删除 =======================

    /// <summary>
    /// 本人撤回一条消息：更新数据库标记，通知对方，并把当前气泡替换为灰字提示。
    /// </summary>
    private void RecallMessage(ChatMessage msg)
    {
        // 兜底校验：必须是本人发送，且未超过 2 分钟（右键菜单已过滤，此处双保险）
        if (!msg.IsFromMe) return;
        if ((DateTime.Now - msg.SentAt).TotalMinutes >= 2)
        {
            ShowToast("超过 2 分钟的消息无法撤回");
            return;
        }

        // 更新数据库：标记已撤回（双方共享库，对方读历史时也会看不到）
        Database.RecallMessage(msg.Id);

        // 点对点通知对方实时撤回（对方在线则立即消失）
        if (_activeFriend != null)
        {
            _p2p.SendRecall(_activeFriend.Friend, msg.Id);
        }

        // 自己这边：把气泡替换为灰字提示「你撤回了一条消息」
        ReplaceBubbleWithRecallHint(msg.Id, true);
        ShowToast("已撤回");
    }

    /// <summary>本人删除一条消息：仅在本地标记删除，对方仍可见。</summary>
    private void DeleteMessage(ChatMessage msg)
    {
        // 更新数据库：标记「当前用户删除」（仅自己不可见）
        Database.DeleteMessageForUser(msg.Id, _currentUser.Id);

        // 从聊天窗口移除该气泡
        RemoveBubbleById(msg.Id);
        ShowToast("已删除");
    }

    /// <summary>收到对方的撤回通知：把对应气泡替换为灰字提示「对方撤回了一条消息」。</summary>
    private void OnRecallReceived(long messageId)
    {
        Dispatcher.Invoke(() =>
        {
            ReplaceBubbleWithRecallHint(messageId, false);
        });
    }

    /// <summary>在 MessagePanel 中查找 Tag 等于指定消息 ID 的气泡容器。</summary>
    private Border? FindBubbleById(long messageId)
    {
        foreach (var child in MessagePanel.Children)
        {
            if (child is Border b && b.Tag is long id && id == messageId)
                return b;
        }
        return null;
    }

    /// <summary>把指定消息气泡替换为一条灰字撤回提示。</summary>
    /// <param name="fromMe">true=「你撤回了一条消息」，false=「对方撤回了一条消息」。</param>
    private void ReplaceBubbleWithRecallHint(long messageId, bool fromMe)
    {
        var bubble = FindBubbleById(messageId);
        if (bubble == null) return;

        // 用一条居中灰字提示替换原气泡
        var hint = new TextBlock
        {
            Text = fromMe ? "你撤回了一条消息" : "对方撤回了一条消息",
            FontSize = 12,
            Foreground = (Brush)FindResource("Brush.TextMuted"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 8)
        };

        int index = MessagePanel.Children.IndexOf(bubble);
        if (index >= 0)
        {
            MessagePanel.Children.RemoveAt(index);
            MessagePanel.Children.Insert(index, hint);
        }
    }

    /// <summary>从 MessagePanel 中移除指定消息 ID 的气泡（删除消息时用）。</summary>
    private void RemoveBubbleById(long messageId)
    {
        var bubble = FindBubbleById(messageId);
        if (bubble != null)
        {
            MessagePanel.Children.Remove(bubble);
        }
    }

    /// <summary>输入框文字变化：实时更新右下角字数提示（当前字数 / 上限）。</summary>
    private void MessageInput_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        CharCountText.Text = $"{MessageInput.Text.Length} / {MaxMessageLength}";
    }

    /// <summary>输入框按键：Enter 发送，Shift+Enter 换行。</summary>
    private void MessageInput_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // 仅拦截「无修饰键的 Enter」：发送消息；Shift+Enter 放行换行
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true; // 阻止 TextBox 默认的换行行为
            SendCurrentMessage();
        }
    }

    /// <summary>发送当前输入框中的消息。</summary>
    private void SendCurrentMessage()
    {
        string content = MessageInput.Text.Trim();
        if (string.IsNullOrEmpty(content)) return;

        // 字数上限兜底校验（正常情况下输入框 MaxLength 已限制，此处防止极端情况绕过）
        if (content.Length > MaxMessageLength)
        {
            ShowToast($"消息过长，最多 {MaxMessageLength} 字");
            return;
        }

        if (_activeFriend == null)
        {
            MessageBox.Show("请先在左侧选择一个好友", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var msg = new ChatMessage
        {
            SenderId = _currentUser.Id,
            ReceiverId = _activeFriend.UserId,
            Content = content,
            SentAt = DateTime.Now,
            IsFromMe = true
        };

        // 先落库拿到自增 ID（用于后续撤回/删除精确定位），再点对点发送
        msg.Id = Database.SaveMessage(msg.SenderId, msg.ReceiverId, msg.Content);
        bool sent = _p2p.SendMessage(_activeFriend.Friend, msg);

        AddMessageBubble(msg);
        ScrollToBottom();
        MessageInput.Clear();

        if (!_activeFriend.IsOnline)
        {
            SetChatStatus(false);
        }
    }

    // ======================= 窗口关闭 =======================

    /// <summary>
    /// 窗口正在关闭（点叉号或退出登录触发）。
    /// 点叉号时弹出确认框，让用户选择「最小化到托盘」或「直接退出」；
    /// 退出登录时直接放行（回登录窗口，不弹框）。
    /// </summary>
    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // 退出登录：不弹确认框，直接放行
        if (_isLoggingOut || AppInstance.IsExiting)
        {
            return;
        }

        // 点叉号：先取消默认关闭，弹出黑色系自定义确认框
        e.Cancel = true;

        var dialog = new ExitConfirmDialog { Owner = this };
        bool? confirmed = dialog.ShowDialog();

        // 取消（点取消/关闭叉号）→ 什么都不做，保持窗口打开
        if (confirmed != true)
        {
            return;
        }

        if (dialog.Choice == ExitConfirmDialog.ExitChoice.MinimizeToTray)
        {
            // 最小化到托盘：隐藏窗口，保留后台
            AppInstance.MinimizeToTray(this);
        }
        else if (dialog.Choice == ExitConfirmDialog.ExitChoice.Quit)
        {
            // 直接退出：结束整个程序
            AppInstance.ExitApplication();
        }
    }

    /// <summary>窗口关闭时停止 P2P 服务，释放网络资源。</summary>
    protected override void OnClosed(EventArgs e)
    {
        _p2p.Stop();
        _fileTransfer.Stop();
        base.OnClosed(e);
    }

    // ======================= 文件传输 =======================

    /// <summary>「发送文件」按钮点击：选择文件后像发消息一样发送给当前好友。</summary>
    private async void SendFileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_activeFriend == null)
        {
            MessageBox.Show("请先在左侧选择一个好友", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "选择要发送的文件",
            Filter = "所有文件 (*.*)|*.*"
        };
        if (dialog.ShowDialog() != true) return;

        string filePath = dialog.FileName;
        string fileName = System.IO.Path.GetFileName(filePath);
        long fileSize = new System.IO.FileInfo(filePath).Length;

        // 文件大小校验：超过 20MB 不允许发送（在落库前拦截，避免产生空记录）
        const long MaxFileSize = 20L * 1024 * 1024; // 20 MB
        if (fileSize > MaxFileSize)
        {
            MessageBox.Show("文件过大，无法发送", "提示",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // 先落库拿到自增 ID（用于右键撤回/删除精确定位），再显示卡片、再点对点发送。
        // 与文字消息一致：由发送方存库，接收方不重复存（双方共享同一份数据库）。
        long fileMessageId = 0;
        try
        {
            fileMessageId = Database.SaveFileMessage(
                _currentUser.Id, _activeFriend.UserId, fileName, fileSize, filePath);
        }
        catch
        {
            // 存库失败不阻断发送（仅影响撤回/删除能力）
        }

        // 立即像发消息一样，在聊天窗口显示「我发的文件」卡片
        AddFileMessageBubble(new ChatMessage
        {
            Id = fileMessageId,
            SenderId = _currentUser.Id,
            ReceiverId = _activeFriend.UserId,
            Type = MessageType.File,
            FileName = fileName,
            FileSize = fileSize,
            FilePath = filePath,
            SentAt = DateTime.Now,
            IsFromMe = true
        });
        ScrollToBottom();

        SendFileButton.IsEnabled = false;

        try
        {
            // 目标网络信息，按优先级取：
            //   1. 手动配置（用户在设置里填写的 IP/端口，广播发现不到时用）
            //   2. 广播发现的最新信息（GetOnlineFriend）
            //   3. 好友对象缓存的信息（_activeFriend.Friend）
            var manual = ManualPeerConfig.Get(_activeFriend.UserId);
            var latest = _p2p.GetOnlineFriend(_activeFriend.UserId);
            string targetIp = manual?.IpAddress ?? latest?.IpAddress ?? _activeFriend.Friend.IpAddress;
            int targetFilePort = manual?.FilePort ?? latest?.FilePort ?? 0;
            if (targetFilePort <= 0)
                targetFilePort = _activeFriend.Friend.FilePort;

            // 有可用地址就直连（无论对方是否被广播发现在线，手动配置时离线也要尝试）
            bool hasAddress = targetFilePort > 0 && !string.IsNullOrEmpty(targetIp);
            if (hasAddress)
            {
                bool ok = await _fileTransfer.SendFileAsync(
                    targetIp, targetFilePort, filePath, fileName, messageId: fileMessageId);
                if (!ok)
                {
                    MessageBox.Show("文件发送失败，请确认对方网络正常后重试", "发送失败",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                return;
            }

            // 无可用地址：对方离线，暂存到待发队列，对方上线后自动补发
            bool queued = _fileTransfer.QueueOfflineFile(_activeFriend.UserId, filePath, fileMessageId);
            if (!queued)
            {
                MessageBox.Show("文件暂存失败，请重试", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("文件发送失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SendFileButton.IsEnabled = true;
        }
    }

    /// <summary>文件接收完成（自动接收，不弹框）：保存文件消息到库，并在聊天窗口显示文件卡片。</summary>
    private void OnFileReceived(IncomingFileRequest request, string savePath)
    {
        Dispatcher.Invoke(() =>
        {
            if (string.IsNullOrEmpty(savePath))
            {
                // 校验失败，文件已丢弃
                return;
            }

            // 注意：不在这里重复存库。文件消息已由发送方存库（双方共享同一份数据库），
            // 接收方若再次存库会出现两条重复的文件卡片。这里直接沿用请求里的消息 ID。
            long fileMessageId = request.MessageId;
            if (fileMessageId <= 0)
            {
                // 兜底：发送方存库失败（未带 ID）时，接收方自己补一条，保证撤回/删除可用
                try
                {
                    fileMessageId = Database.SaveFileMessage(
                        request.SenderId, _currentUser.Id, request.FileName, request.FileSize, savePath);
                }
                catch
                {
                    // 存库失败不阻断显示
                }
            }

            // 若当前正与该发送者聊天，实时显示文件卡片
            if (_activeFriend?.UserId == request.SenderId)
            {
                AddFileMessageBubble(new ChatMessage
                {
                    Id = fileMessageId,
                    SenderId = request.SenderId,
                    ReceiverId = _currentUser.Id,
                    Type = MessageType.File,
                    FileName = request.FileName,
                    FileSize = request.FileSize,
                    FilePath = savePath,
                    SentAt = DateTime.Now,
                    IsFromMe = false
                });
                ScrollToBottom();
                Database.MarkMessagesRead(request.SenderId, _currentUser.Id);
            }
            else
            {
                // 不是当前聊天好友：累加未读角标
                var item = _friends.FirstOrDefault(f => f.UserId == request.SenderId);
                if (item != null) item.UnreadCount++;
            }
        });
    }

    /// <summary>文件发送完成：静默处理（卡片已在发送时显示，无需额外弹窗）。</summary>
    private void OnFileSent(string transferId)
    {
        // 发送成功，卡片已在聊天窗口显示，这里不额外弹窗，保持「像发消息一样」的体验
    }

    /// <summary>文件被对方拒绝（自动接收下极少触发）：静默处理。</summary>
    private void OnFileDeclined(string transferId)
    {
        // 接收方已改为自动接收，正常情况下不会拒绝；此处保留但不弹窗打扰
    }

    /// <summary>一个离线待发文件已完成补发。</summary>
    private void OnPendingFileFlushed(string fileName)
    {
        Dispatcher.Invoke(() =>
        {
            MessageBox.Show($"已自动发送离线文件「{fileName}」给对方", "文件传输",
                MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    /// <summary>格式化文件大小为可读文本。</summary>
    private static string FormatFileSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double size = bytes;
        int unitIndex = 0;
        while (size >= 1024 && unitIndex < units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }
        return unitIndex == 0 ? $"{bytes} B" : $"{size:0.##} {units[unitIndex]}";
    }
}
