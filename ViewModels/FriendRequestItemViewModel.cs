using P2PChat.Models;

namespace P2PChat.ViewModels;

/// <summary>
/// 好友申请项视图模型：用于「新申请」列表的界面绑定。
/// </summary>
public class FriendRequestItemViewModel
{
    /// <summary>底层申请数据。</summary>
    public FriendRequest Request { get; }

    public FriendRequestItemViewModel(FriendRequest request)
    {
        Request = request;
    }

    /// <summary>申请 ID。</summary>
    public int RequestId => Request.Id;

    /// <summary>申请人用户 ID。</summary>
    public int FromUserId => Request.FromUserId;

    /// <summary>申请人显示名称。</summary>
    public string FromDisplayName => Request.FromDisplayName;

    /// <summary>头像首字母。</summary>
    public string Initial => string.IsNullOrEmpty(FromDisplayName) ? "?" : FromDisplayName[..1].ToUpperInvariant();
}
