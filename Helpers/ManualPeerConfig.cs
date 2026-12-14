using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace P2PChat.Helpers;

/// <summary>
/// 手动连接配置：当 UDP 广播/组播发现不到对方（如防火墙拦截、不同网段）时，
/// 允许手动为某个好友指定其 IP 与端口，点对点通信时优先使用该手动配置。
///
/// 存储方式：本地 JSON 文件（程序目录下 manual_peers.json），按「好友用户 ID」组织。
/// 设计为静态类，全局共享同一份配置。
/// </summary>
public static class ManualPeerConfig
{
    /// <summary>TCP 消息监听起始端口（与 P2PService、FileTransferService 保持一致）。</summary>
    private const int TcpBasePort = 28100;

    /// <summary>文件传输端口相对消息端口的偏移。</summary>
    private const int FilePortOffset = 5000;

    /// <summary>
    /// 根据好友的用户 ID 自动计算其**消息监听端口**：
    /// 端口 = 28100 + (用户ID % 1000)，与 P2PService 分配规则一致。
    /// </summary>
    public static int CalculateListenPort(int userId) => TcpBasePort + (userId % 1000);

    /// <summary>
    /// 根据好友的用户 ID 自动计算其**文件传输端口**：
    /// 端口 = 消息端口 + 5000，与 FileTransferService 分配规则一致。
    /// </summary>
    public static int CalculateFilePort(int userId) => CalculateListenPort(userId) + FilePortOffset;

    /// <summary>一条手动连接配置：某个好友的 IP + 端口。</summary>
    public sealed class PeerEntry
    {
        /// <summary>好友用户 ID</summary>
        public int UserId { get; set; }

        /// <summary>对方 IP 地址（局域网 IP）</summary>
        public string IpAddress { get; set; } = string.Empty;

        /// <summary>对方消息监听端口</summary>
        public int ListenPort { get; set; }

        /// <summary>对方文件传输监听端口</summary>
        public int FilePort { get; set; }
    }

    /// <summary>配置文件路径（程序运行目录下）</summary>
    private static string ConfigPath => Path.Combine(AppContext.BaseDirectory, "manual_peers.json");

    /// <summary>线程安全访问锁。</summary>
    private static readonly object Lock = new();

    /// <summary>内存中的配置缓存（key = 好友用户 ID）。</summary>
    private static Dictionary<int, PeerEntry>? _cache;

    /// <summary>加载全部手动配置（首次访问时从磁盘读取并缓存）。</summary>
    private static Dictionary<int, PeerEntry> Load()
    {
        lock (Lock)
        {
            if (_cache != null) return _cache;

            _cache = new Dictionary<int, PeerEntry>();
            try
            {
                if (!File.Exists(ConfigPath)) return _cache;

                string json = File.ReadAllText(ConfigPath);
                var list = JsonSerializer.Deserialize<List<PeerEntry>>(json);
                if (list != null)
                {
                    foreach (var e in list)
                    {
                        if (e != null && e.UserId > 0)
                            _cache[e.UserId] = e;
                    }
                }
            }
            catch
            {
                // 配置损坏或无法读取时忽略，视为无手动配置
            }
            return _cache;
        }
    }

    /// <summary>保存全部配置到磁盘。</summary>
    private static void Save(Dictionary<int, PeerEntry> dict)
    {
        try
        {
            var list = new List<PeerEntry>(dict.Values);
            string json = JsonSerializer.Serialize(list);
            File.WriteAllText(ConfigPath, json);
        }
        catch
        {
            // 写盘失败不影响内存中的配置（本次会话仍可用）
        }
    }

    /// <summary>获取某个好友的手动配置（没有则返回 null）。</summary>
    public static PeerEntry? Get(int userId)
    {
        var dict = Load();
        return dict.TryGetValue(userId, out var e) ? e : null;
    }

    /// <summary>设置某个好友的手动配置（覆盖写）。</summary>
    public static void Set(int userId, string ipAddress, int listenPort, int filePort)
    {
        var dict = Load();
        dict[userId] = new PeerEntry
        {
            UserId = userId,
            IpAddress = ipAddress,
            ListenPort = listenPort,
            FilePort = filePort
        };
        Save(dict);
    }

    /// <summary>删除某个好友的手动配置。</summary>
    public static void Remove(int userId)
    {
        var dict = Load();
        if (dict.Remove(userId))
        {
            Save(dict);
        }
    }
}
