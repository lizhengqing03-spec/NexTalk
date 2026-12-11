using System.Security.Cryptography;
using System.Text;

namespace P2PChat.Helpers;

/// <summary>
/// 邮箱加解密工具：对绑定邮箱做「可逆」的 AES 加密，避免明文落库。
///
/// 与密码哈希（SHA-256 加盐，不可逆）的区别：
///   - 密码只需「校验对错」，永远无需还原，故用不可逆哈希；
///   - 邮箱却要「还原明文」来发验证码、比对、脱敏显示，故必须用可逆加密（AES）。
///
/// 做法：数据库 users.email 字段只存「Base64 密文」，程序读写时通过本类自动加解密，
/// 上层业务代码全程仍使用明文邮箱，功能不受影响。
///
/// 说明：课程作业演示用，密钥硬编码在代码中（与密码哈希的教学定位一致）。
///       生产环境应从安全配置/密钥管理服务读取密钥。
/// </summary>
public static class EmailCrypto
{
    // 固定口令：通过 SHA-256 派生出「确定长度」的 AES-256 密钥（32 字节）与 IV（16 字节），
    // 避免直接写密钥字符串时长度与 AES 要求不匹配（AES-256 密钥必须 32 字节）。
    private const string Passphrase = "NexTalk.Email.AES.2026";
    private static readonly byte[] Key = SHA256.HashData(Encoding.UTF8.GetBytes(Passphrase + ":key")); // 32 字节
    private static readonly byte[] Iv  = SHA256.HashData(Encoding.UTF8.GetBytes(Passphrase + ":iv"))[..16]; // 16 字节

    /// <summary>加密明文邮箱，返回 Base64 密文（供写入数据库）。</summary>
    public static string Encrypt(string plainText)
    {
        if (string.IsNullOrEmpty(plainText)) return plainText;

        using var aes = Aes.Create();
        aes.Key = Key;
        aes.IV = Iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;

        using var encryptor = aes.CreateEncryptor();
        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        byte[] cipherBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
        return Convert.ToBase64String(cipherBytes);
    }

    /// <summary>解密数据库中的 Base64 密文，还原明文邮箱。</summary>
    public static string? Decrypt(string? cipherText)
    {
        if (string.IsNullOrEmpty(cipherText)) return cipherText;

        try
        {
            using var aes = Aes.Create();
            aes.Key = Key;
            aes.IV = Iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            using var decryptor = aes.CreateDecryptor();
            byte[] cipherBytes = Convert.FromBase64String(cipherText);
            byte[] plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch
        {
            // 解密失败（历史明文数据、格式错误等）时原样返回，兼容旧数据不抛异常
            return cipherText;
        }
    }
}
