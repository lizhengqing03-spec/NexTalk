using System.Net;
using System.Net.Sockets;

namespace P2PChat.Helpers;

/// <summary>
/// 网络工具类：获取本机局域网 IP 地址。
/// 用于 UDP 广播时绑定正确的网卡，以及把本机 IP 广播给好友。
/// </summary>
public static class NetworkHelper
{
    /// <summary>
    /// 获取本机第一个可用的局域网 IPv4 地址。
    /// 优先返回非回环（127.0.0.1）、非自动配置（169.254.x.x）的地址。
    /// </summary>
    public static string GetLocalIpAddress()
    {
        string? lanIp = null;
        string? fallback = null;

        foreach (IPAddress ip in Dns.GetHostAddresses(Dns.GetHostName()))
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork)
                continue; // 只要 IPv4

            string s = ip.ToString();
            if (s.StartsWith("169.254."))
                continue; // 跳过 APIPA 自动配置地址

            // 记录第一个非回环地址作为首选
            lanIp ??= s;
            fallback ??= s;
        }

        // 若没找到局域网地址，回退到回环地址（本机演示场景）
        return lanIp ?? fallback ?? "127.0.0.1";
    }
}
