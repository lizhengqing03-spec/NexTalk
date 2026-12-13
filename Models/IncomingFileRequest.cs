namespace P2PChat.Models;

/// <summary>
/// 收到的文件传输请求（对方发来文件）。
/// 由界面层拿到后询问用户是否接收，用户同意后调用文件传输服务的接收方法。
/// </summary>
public class IncomingFileRequest
{
    /// <summary>传输会话 ID（唯一标识）</summary>
    public string TransferId { get; set; } = string.Empty;

    /// <summary>对应的文件消息在数据库中的主键 ID（用于撤回/删除定位）</summary>
    public long MessageId { get; set; }

    /// <summary>发送方用户 ID</summary>
    public int SenderId { get; set; }

    /// <summary>发送方用户名</summary>
    public string SenderName { get; set; } = string.Empty;

    /// <summary>发送方昵称</summary>
    public string? SenderNickname { get; set; }

    /// <summary>文件名</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>文件大小（字节）</summary>
    public long FileSize { get; set; }

    /// <summary>文件 MD5（用于完整性校验）</summary>
    public string? FileHash { get; set; }

    /// <summary>发送方 IP（接收方用于建立接收连接）</summary>
    public string SenderIp { get; set; } = string.Empty;

    /// <summary>发送方显示名（昵称优先）</summary>
    public string SenderDisplayName => string.IsNullOrWhiteSpace(SenderNickname) ? SenderName : SenderNickname;
}
