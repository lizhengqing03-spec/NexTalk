namespace P2PChat.Models;

/// <summary>
/// 用户实体：对应数据库 users 表，表示一个注册账号。
/// </summary>
public class User
{
    /// <summary>用户主键 ID</summary>
    public int Id { get; set; }

    /// <summary>登录用户名（唯一）</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>密码哈希值（SHA-256 十六进制，不存明文）</summary>
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>昵称（显示用）</summary>
    public string? Nickname { get; set; }

    /// <summary>识别码（@ 开头 + 一串数字，唯一，用于被搜索）</summary>
    public string? UserCode { get; set; }

    /// <summary>头像图片本地路径（可空，为空时显示首字母头像）</summary>
    public string? AvatarPath { get; set; }

    /// <summary>绑定邮箱（用于注册验证码 / 修改密码时身份验证）</summary>
    public string? Email { get; set; }

    /// <summary>本机 TCP 监听端口（用于点对点直连）</summary>
    public int ListenPort { get; set; }

    /// <summary>注册时间</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>对外显示名称：优先昵称，否则用户名</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Nickname) ? Username : Nickname;
}
