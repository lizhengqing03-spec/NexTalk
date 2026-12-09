using System.Security.Cryptography;
using System.Text;

namespace P2PChat.Helpers;

/// <summary>
/// 密码哈希工具类。
/// 出于课程作业的可读性考虑，采用 SHA-256（加盐）方案：
/// 存储格式为 "盐值:哈希值"，校验时重新拼接计算比对。
/// 注意：生产环境应使用 BCrypt / PBKDF2 等慢哈希，此处为教学演示用。
/// </summary>
public static class PasswordHasher
{
    /// <summary>
    /// 对明文密码进行加盐哈希。
    /// </summary>
    /// <param name="password">明文密码</param>
    /// <returns>"盐:哈希" 形式的字符串（十六进制）</returns>
    public static string Hash(string password)
    {
        // 生成 16 字节随机盐
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        string saltHex = Convert.ToHexString(salt);
        string hashHex = ComputeHash(password, salt);
        return $"{saltHex}:{hashHex}";
    }

    /// <summary>
    /// 校验明文密码是否与已存储的哈希匹配。
    /// </summary>
    /// <param name="password">待校验的明文密码</param>
    /// <param name="stored">数据库中存储的 "盐:哈希" 字符串</param>
    public static bool Verify(string password, string stored)
    {
        // 解析存储的盐值和哈希
        string[] parts = stored.Split(':');
        if (parts.Length != 2) return false;

        byte[] salt = Convert.FromHexString(parts[0]);
        string computed = ComputeHash(password, salt);
        // 恒定时间比较，避免时序侧信道
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(computed),
            Encoding.UTF8.GetBytes(parts[1]));
    }

    /// <summary>计算「盐 + 密码」的 SHA-256 哈希（十六进制小写）。</summary>
    private static string ComputeHash(string password, byte[] salt)
    {
        byte[] pwdBytes = Encoding.UTF8.GetBytes(password);
        byte[] combined = new byte[salt.Length + pwdBytes.Length];
        salt.CopyTo(combined, 0);
        pwdBytes.CopyTo(combined, salt.Length);

        byte[] hash = SHA256.HashData(combined);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
