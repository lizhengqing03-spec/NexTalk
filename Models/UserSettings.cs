namespace P2PChat.Models;

/// <summary>
/// 用户配置实体：对应数据库 settings 表，保存「基本配置」。
/// </summary>
public class UserSettings
{
    /// <summary>所属用户 ID</summary>
    public int UserId { get; set; }

    /// <summary>主题（默认 dark）</summary>
    public string Theme { get; set; } = "dark";

    /// <summary>是否自动登录</summary>
    public bool AutoLogin { get; set; }

    /// <summary>是否开启新消息提醒</summary>
    public bool ReceiveNotify { get; set; } = true;
}
