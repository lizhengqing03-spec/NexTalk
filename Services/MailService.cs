using System;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using P2PChat.Helpers;

namespace P2PChat.Services;

/// <summary>
/// 邮件服务：负责生成随机的邮箱验证码，并通过 QQ 邮箱 SMTP 发送注册验证码邮件。
///
/// 发信账号与授权码不再硬编码在源码中（避免密钥泄露），改为从程序目录下的
/// 「mail.config」文件读取（该文件已加入 .gitignore，不会提交到版本库）。
/// 文件格式（每行一条，键=值）：
///   SenderEmail=你的发信邮箱@qq.com
///   SenderAuthCode=你的SMTP授权码
/// </summary>
public static class MailService
{
    // ==================== SMTP 发信配置（QQ 邮箱） ====================
    private const string SmtpHost = "smtp.qq.com";
    private const int SmtpPort = 587;
    private const bool EnableSsl = true;

    /// <summary>验证码有效期（分钟）。</summary>
    private const int CodeValidMinutes = 5;

    /// <summary>
    /// 读取发信配置（发信邮箱 + SMTP 授权码）。
    /// 配置文件缺失或格式错误时返回 null，调用方据此给出明确提示。
    /// </summary>
    private static (string SenderEmail, string SenderAuthCode)? LoadSenderConfig()
    {
        try
        {
            var cfg = AppSettings.Load("mail.config");
            string? email = cfg?.GetValueOrDefault("SenderEmail");
            string? authCode = cfg?.GetValueOrDefault("SenderAuthCode");

            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(authCode))
                return null;

            return (email.Trim(), authCode.Trim());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 生成 6 位数字验证码。
    /// </summary>
    public static string GenerateCode()
    {
        // 用密码学安全的随机数生成 6 位验证码
        using var rng = RandomNumberGenerator.Create();
        var bytes = new byte[4];
        rng.GetBytes(bytes);
        int value = (int)(BitConverter.ToUInt32(bytes, 0) % 1000000);
        return value.ToString("D6");
    }

    /// <summary>
    /// 向指定邮箱发送一条包含验证码的邮件。
    /// </summary>
    /// <param name="toEmail">收件人邮箱。</param>
    /// <param name="code">6 位验证码。</param>
    /// <returns>发送成功返回 null，失败返回错误信息。</returns>
    public static string? SendVerificationCode(string toEmail, string code)
    {
        // 读取发信配置；缺失或格式错误时给出明确提示，不再使用写死的凭据
        var senderCfg = LoadSenderConfig();
        if (senderCfg == null)
        {
            return "发信邮箱未配置：请在程序目录下新建 mail.config 文件，"
                 + "内容为两行「SenderEmail=发信邮箱」「SenderAuthCode=SMTP授权码」。";
        }

        try
        {
            using var mail = new MailMessage();
            mail.From = new MailAddress(senderCfg.Value.SenderEmail, "P2P 即时通信");
            mail.To.Add(toEmail);
            mail.Subject = "【P2P 即时通信】注册验证码";
            mail.Body =
                $"您好！\n\n" +
                $"您正在注册 P2P 即时通信账号，本次验证码为：\n\n" +
                $"    {code}\n\n" +
                $"验证码 {CodeValidMinutes} 分钟内有效，请勿泄露给他人。\n" +
                $"如非本人操作，请忽略本邮件。";
            mail.BodyEncoding = System.Text.Encoding.UTF8;
            mail.IsBodyHtml = false;

            using var client = new SmtpClient(SmtpHost, SmtpPort)
            {
                Credentials = new NetworkCredential(senderCfg.Value.SenderEmail, senderCfg.Value.SenderAuthCode),
                EnableSsl = EnableSsl,
                Timeout = 15000
            };

            client.Send(mail);
            return null;
        }
        catch (Exception ex)
        {
            return "验证码发送失败：" + ex.Message;
        }
    }
}
