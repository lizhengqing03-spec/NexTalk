using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using P2PChat.Helpers;
using P2PChat.Models;

namespace P2PChat.ViewModels;

/// <summary>
/// 好友列表项视图模型：用于左侧好友列表的界面绑定。
/// 把好友的在线状态等动态信息包装成可直接绑定到 UI 的属性。
/// </summary>
public class FriendItemViewModel : INotifyPropertyChanged
{
    private readonly Friend _friend;
    private bool _isOnline;
    private int _unreadCount;
    private ImageSource? _avatarSource;

    /// <summary>底层好友数据。</summary>
    public Friend Friend => _friend;

    /// <summary>好友用户 ID。</summary>
    public int UserId => _friend.UserId;

    public FriendItemViewModel(Friend friend, bool isOnline = false)
    {
        _friend = friend;
        _isOnline = isOnline;
        _avatarSource = AvatarHelper.LoadAvatar(friend.AvatarPath);
    }

    /// <summary>头像图片源（无头像时为 null，界面显示首字母）。</summary>
    public ImageSource? AvatarSource => _avatarSource;

    /// <summary>是否有头像图片。</summary>
    public bool HasAvatar => _avatarSource != null;

    /// <summary>未读消息数量（角标数字）。</summary>
    public int UnreadCount
    {
        get => _unreadCount;
        set
        {
            if (_unreadCount != value)
            {
                _unreadCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasUnread));
            }
        }
    }

    /// <summary>是否有未读消息（用于控制角标显隐）。</summary>
    public bool HasUnread => _unreadCount > 0;

    /// <summary>是否在线（可通知 UI 更新）。</summary>
    public bool IsOnline
    {
        get => _isOnline;
        set
        {
            if (_isOnline != value)
            {
                _isOnline = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    /// <summary>头像首字（跳过开头特殊字符，取第一个字母/数字/汉字）。</summary>
    public string Initial => AvatarHelper.GetInitial(DisplayName);

    /// <summary>显示名称（备注优先，否则好友原始昵称）。</summary>
    public string DisplayName => _friend.DisplayName;

    /// <summary>好友原始昵称（不含备注）。</summary>
    public string OriginalName => _friend.OriginalName;

    /// <summary>状态文字（在线/离线）。</summary>
    public string StatusText => _isOnline ? "在线" : "离线";

    /// <summary>通知 UI 显示名称已变化（设置/清除备注后调用）。</summary>
    public void NotifyDisplayNameChanged()
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(Initial));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
