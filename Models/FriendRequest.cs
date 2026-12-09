namespace P2PChat.Models;

/// <summary>
/// 好友申请实体：对应数据库 friend_requests 表。
/// </summary>
public class FriendRequest
{
    /// <summary>申请 ID</summary>
    public int Id { get; set; }

    /// <summary>申请人用户 ID</summary>
    public int FromUserId { get; set; }

    /// <summary>申请人用户名</summary>
    public string FromUsername { get; set; } = string.Empty;

    /// <summary>申请人昵称</summary>
    public string? FromNickname { get; set; }

    /// <summary>申请人识别码（@开头）</summary>
    public string? FromUserCode { get; set; }

    /// <summary>申请人头像图片本地路径（可空）</summary>
    public string? FromAvatarPath { get; set; }

    /// <summary>被申请人用户 ID</summary>
    public int ToUserId { get; set; }

    /// <summary>状态：pending / accepted / rejected</summary>
    public string Status { get; set; } = "pending";

    /// <summary>申请时间</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>申请人显示名称</summary>
    public string FromDisplayName => string.IsNullOrWhiteSpace(FromNickname) ? FromUsername : FromNickname;

    /// <summary>是否为待处理状态</summary>
    public bool IsPending => Status == "pending";
}

/// <summary>好友申请状态常量。</summary>
public static class RequestStatus
{
    public const string Pending = "pending";
    public const string Accepted = "accepted";
    public const string Rejected = "rejected";
}
