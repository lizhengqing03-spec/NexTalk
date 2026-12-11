using System.Text.Json;

namespace P2PChat.Services;

/// <summary>
/// P2P 通信协议中传输的数据包。
/// 通过 UDP 广播或 TCP 直连传输，统一用 JSON 序列化。
/// </summary>
public class P2PPacket
{
    /// <summary>包类型，见 <see cref="PacketType"/></summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>发送者用户 ID</summary>
    public int SenderId { get; set; }

    /// <summary>发送者用户名</summary>
    public string SenderName { get; set; } = string.Empty;

    /// <summary>发送者昵称</summary>
    public string? SenderNickname { get; set; }

    /// <summary>接收者用户 ID（聊天消息用）</summary>
    public int ReceiverId { get; set; }

    /// <summary>消息正文（聊天消息用）</summary>
    public string? Content { get; set; }

    /// <summary>聊天消息的唯一 ID（消息/撤回包用，用于精确定位某条消息）</summary>
    public long MessageId { get; set; }

    /// <summary>好友申请 ID（好友申请相关包用）</summary>
    public int RequestId { get; set; }

    /// <summary>发送者监听端口（上线广播用）</summary>
    public int ListenPort { get; set; }

    /// <summary>发送者文件传输监听端口（上线广播用）</summary>
    public int FilePort { get; set; }

    /// <summary>文件传输唯一标识（一次传输会话的 ID，用 Guid 字符串）</summary>
    public string? TransferId { get; set; }

    /// <summary>文件名（文件传输用）</summary>
    public string? FileName { get; set; }

    /// <summary>文件总大小（字节，文件传输用）</summary>
    public long FileSize { get; set; }

    /// <summary>文件数据块（Base64 编码，文件分块传输用）</summary>
    public string? ChunkData { get; set; }

    /// <summary>文件内容哈希（MD5，用于完整性校验）</summary>
    public string? FileHash { get; set; }

    /// <summary>时间戳（Unix 毫秒）</summary>
    public long Timestamp { get; set; }

    /// <summary>序列化为 JSON 字符串。</summary>
    public string ToJson() => JsonSerializer.Serialize(this);

    /// <summary>从 JSON 字符串反序列化。</summary>
    public static P2PPacket? FromJson(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<P2PPacket>(json);
        }
        catch
        {
            // 收到无法解析的包直接忽略
            return null;
        }
    }
}

/// <summary>数据包类型常量。</summary>
public static class PacketType
{
    /// <summary>上线广播（UDP 广播，声明自己在线）</summary>
    public const string Online = "online";

    /// <summary>下线广播（UDP 广播，声明自己离线）</summary>
    public const string Offline = "offline";

    /// <summary>聊天消息（TCP 直连传输）</summary>
    public const string Message = "message";

    /// <summary>好友申请（TCP 直连传输，推送给被申请人）</summary>
    public const string FriendRequest = "friend_request";

    /// <summary>好友申请已同意（TCP 直连传输，通知申请人）</summary>
    public const string FriendAccepted = "friend_accepted";

    /// <summary>消息撤回（TCP 直连传输，通知对方某条消息已撤回）</summary>
    public const string Recall = "recall";

    /// <summary>文件传输请求（发起方发送，告知对方文件名/大小/ID）</summary>
    public const string FileRequest = "file_request";

    /// <summary>文件传输拒绝（接收方拒绝接收）</summary>
    public const string FileDecline = "file_decline";

    /// <summary>文件传输接受（接收方同意接收，随后发送方开始分块发送）</summary>
    public const string FileAccept = "file_accept";

    /// <summary>文件数据块（发送方分块传输文件二进制数据）</summary>
    public const string FileChunk = "file_chunk";

    /// <summary>文件传输结束（发送方通知接收方文件发送完毕）</summary>
    public const string FileEnd = "file_end";

    /// <summary>文件接收确认（接收方通知发送方文件已成功接收）</summary>
    public const string FileAck = "file_ack";
}
