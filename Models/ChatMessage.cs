namespace P2PChat.Models;

/// <summary>消息类型：普通文本 / 文件。</summary>
public enum MessageType
{
    /// <summary>普通文本消息</summary>
    Text = 0,

    /// <summary>文件消息（聊天窗口显示文件卡片，点击打开）</summary>
    File = 1
}

/// <summary>
/// 聊天消息实体：对应数据库 messages 表。
/// 每条消息同时写入数据库（持久化）并点对点发送给好友。
/// 支持两种类型：普通文本消息，以及文件消息（文件名 + 本地保存路径 + 大小）。
/// </summary>
public class ChatMessage
{
    /// <summary>消息主键 ID</summary>
    public long Id { get; set; }

    /// <summary>发送者用户 ID</summary>
    public int SenderId { get; set; }

    /// <summary>接收者用户 ID</summary>
    public int ReceiverId { get; set; }

    /// <summary>消息正文（文本消息用；文件消息时为空）</summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>消息类型（文本 / 文件）</summary>
    public MessageType Type { get; set; } = MessageType.Text;

    /// <summary>文件名（文件消息用）</summary>
    public string? FileName { get; set; }

    /// <summary>文件大小（字节，文件消息用）</summary>
    public long FileSize { get; set; }

    /// <summary>文件本地保存路径（文件消息用，点击卡片时打开）</summary>
    public string? FilePath { get; set; }

    /// <summary>是否已读</summary>
    public bool IsRead { get; set; }

    /// <summary>是否已撤回（双方都不可见，界面显示灰字提示）</summary>
    public bool IsRecalled { get; set; }

    /// <summary>发送时间</summary>
    public DateTime SentAt { get; set; }

    /// <summary>是否由「我」发出（用于界面左/右气泡布局）</summary>
    public bool IsFromMe { get; set; }
}
