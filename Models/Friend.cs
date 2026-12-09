namespace P2PChat.Models;

/// <summary>
/// 好友实体：表示「我的」一个好友，以及好友的在线状态。
/// 在线状态由 P2P 服务通过 UDP 广播动态维护，不写入数据库。
/// </summary>
public class Friend
{
    /// <summary>好友的用户 ID</summary>
    public int UserId { get; set; }

    /// <summary>好友备注名</summary>
    public string? Remark { get; set; }

    /// <summary>好友用户名</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>好友昵称</summary>
    public string? Nickname { get; set; }

    /// <summary>好友识别码（@开头+数字）</summary>
    public string? UserCode { get; set; }

    /// <summary>好友头像图片本地路径（可空）</summary>
    public string? AvatarPath { get; set; }

    /// <summary>好友当前监听的 TCP 端口（在线时由广播获得）</summary>
    public int ListenPort { get; set; }

    /// <summary>好友文件传输监听的 TCP 端口（在线时由广播获得）</summary>
    public int FilePort { get; set; }

    /// <summary>好友的 IP 地址（在线时由广播获得）</summary>
    public string IpAddress { get; set; } = string.Empty;

    /// <summary>是否在线（实时状态，不落库）</summary>
    public bool IsOnline { get; set; }

    /// <summary>显示名称</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Nickname) ? Username : Nickname;
}
