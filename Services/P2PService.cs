using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using P2PChat.Helpers;
using P2PChat.Models;

namespace P2PChat.Services;

/// <summary>
/// P2P 网络通信服务：负责点对点的消息收发与好友在线状态维护。
///
/// 设计思路（严格遵循「消息不经过服务器转发」）：
///   1. UDP 广播发现：上线时向局域网广播自己的信息，同时监听他人广播，
///      从而感知哪些好友在线及其 IP/端口。
///   2. TCP 直连：与好友建立点对点 TCP 长连接，消息直接在两客户端之间传输。
///   3. 无中心服务器：整个过程中不存在任何转发服务器。
/// </summary>
public class P2PService : IDisposable
{
    // ---- 网络常量 ----
    /// <summary>UDP 广播端口（所有客户端共用，用于发现彼此）</summary>
    private const int BroadcastPort = 28080;

    /// <summary>
    /// 组播地址（用于上线发现）。
    /// 相比 255.255.255.255 定向广播，组播能让同一台机器上的多个客户端
    /// 都能可靠地收到彼此的上线通知（广播在单机多进程下会丢包）。
    /// </summary>
    private static readonly IPAddress MulticastAddress = IPAddress.Parse("239.255.0.1");

    /// <summary>TCP 监听起始端口（实际端口在此基础上加用户 ID 分散冲突）</summary>
    private const int TcpBasePort = 28100;

    /// <summary>上线广播的周期（毫秒）</summary>
    private const int BroadcastIntervalMs = 3000;

    // ---- 当前登录用户信息 ----
    private User _currentUser = null!;
    private string _localIp = string.Empty;

    // ---- UDP 广播 ----
    private UdpClient? _udpClient;   // 延迟到 Start() 时再创建并绑定
    private CancellationTokenSource? _broadcastCts;

    // ---- TCP 监听 ----
    private TcpListener? _tcpListener;
    private CancellationTokenSource? _tcpCts;
    private int _tcpPort;

    // ---- 到好友的 TCP 连接（点对点，key = 好友用户 ID）----
    private readonly ConcurrentDictionary<int, TcpClient> _connections = new();

    /// <summary>好友在线状态（key = 好友用户 ID，value = Friend 对象）</summary>
    private readonly ConcurrentDictionary<int, Friend> _onlineFriends = new();

    /// <summary>当前 TCP 监听端口（登录后可用）</summary>
    public int ListenPort => _tcpPort;

    /// <summary>文件传输监听端口（由 FileTransferService 设置，随广播携带）</summary>
    public int FileListenPort { get; set; }

    /// <summary>本机局域网 IP</summary>
    public string LocalIp => _localIp;

    // ======================= 事件 =======================

    /// <summary>收到一条来自好友的消息</summary>
    public event Action<ChatMessage>? MessageReceived;

    /// <summary>好友上线</summary>
    public event Action<Friend>? FriendOnline;

    /// <summary>好友下线</summary>
    public event Action<int>? FriendOffline;

    /// <summary>被好友请求建立 TCP 连接（用于加好友时）</summary>
    public event Action<Friend>? FriendConnected;

    /// <summary>收到一条好友申请（对方发来的申请）</summary>
    public event Action<FriendRequest>? FriendRequestReceived;

    /// <summary>收到「申请已同意」的通知（我发起的申请被对方同意了）</summary>
    public event Action<int>? FriendAccepted;

    /// <summary>收到「消息撤回」通知（参数为被撤回消息的 ID）</summary>
    public event Action<long>? RecallReceived;

    // ======================= 启动 / 停止 =======================

    /// <summary>
    /// 启动 P2P 服务：分配 TCP 端口、开启 TCP 监听、开启 UDP 广播。
    /// 整个启动过程做异常保护，任何一步失败都不会导致程序崩溃。
    /// </summary>
    public void Start(User user)
    {
        _currentUser = user;
        _localIp = NetworkHelper.GetLocalIpAddress();

        // 为每个用户分配一个相对稳定的 TCP 端口：基准 + (用户ID % 1000)
        _tcpPort = TcpBasePort + (user.Id % 1000);
        user.ListenPort = _tcpPort;

        // 1. 启动 TCP 监听线程（失败不致命，仅记录）
        _tcpCts = new CancellationTokenSource();
        CancellationToken tcpToken = _tcpCts.Token;
        try
        {
            _tcpListener = new TcpListener(IPAddress.Any, _tcpPort);
            _tcpListener.Start();
            _ = Task.Run(() => AcceptLoop(tcpToken));
        }
        catch (SocketException)
        {
            // 端口被占用（例如上一个实例未完全释放），尝试随机端口兜底
            try
            {
                _tcpListener = new TcpListener(IPAddress.Any, 0);
                _tcpListener.Start();
                _tcpPort = ((IPEndPoint)_tcpListener.LocalEndpoint).Port;
                _ = Task.Run(() => AcceptLoop(tcpToken));
            }
            catch { /* 仍失败则放弃监听，不影响程序运行 */ }
        }

        // 2. 启动 UDP 组播发现（组播能保证同机多客户端也能互相发现）
        try
        {
            _udpClient = new UdpClient();
            _udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            // 允许本机多个 socket 绑定同一端口（同机多客户端测试必需）
            _udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, BroadcastPort));
            // 开启组播回环：让同一台机器上的其他客户端也能收到本机发出的组播包
            _udpClient.MulticastLoopback = true;
            // 加入组播组
            _udpClient.JoinMulticastGroup(MulticastAddress);
            _ = Task.Run(UdpReceiveLoop);
        }
        catch (SocketException)
        {
            // 端口被占用时兜底：仅发送不接收
            try
            {
                _udpClient = new UdpClient();
                _udpClient.EnableBroadcast = true;
            }
            catch { _udpClient = null; }
        }

        // 3. 周期性广播上线信息
        _broadcastCts = new CancellationTokenSource();
        _ = Task.Run(() => BroadcastLoop(_broadcastCts.Token));

        // 4. 立即广播一次，通知好友自己上线
        SendOnlineBroadcast();
    }

    /// <summary>停止服务并释放所有资源（退出登录时调用）。</summary>
    public void Stop()
    {
        // 广播下线
        SendOfflineBroadcast();

        _broadcastCts?.Cancel();
        _tcpCts?.Cancel();

        try { _tcpListener?.Stop(); } catch { /* 忽略关闭异常 */ }
        try { _udpClient?.Close(); } catch { /* 忽略关闭异常 */ }

        // 关闭所有到好友的连接
        foreach (var conn in _connections.Values)
        {
            try { conn.Close(); } catch { /* 忽略 */ }
        }
        _connections.Clear();
        _onlineFriends.Clear();
    }

    // ======================= UDP 广播 =======================

    /// <summary>周期性发送上线广播。</summary>
    private async Task BroadcastLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            SendOnlineBroadcast();
            try { await Task.Delay(BroadcastIntervalMs, token); }
            catch (TaskCanceledException) { break; }
        }
    }

    /// <summary>发送一次「上线」广播包。</summary>
    private void SendOnlineBroadcast()
    {
        var packet = BuildOnlinePacket(PacketType.Online);
        SendUdpBroadcast(packet);
    }

    /// <summary>发送一次「下线」广播包。</summary>
    private void SendOfflineBroadcast()
    {
        var packet = BuildOnlinePacket(PacketType.Offline);
        SendUdpBroadcast(packet);
    }

    /// <summary>构造上线/下线广播包。</summary>
    private P2PPacket BuildOnlinePacket(string type) => new()
    {
        Type = type,
        SenderId = _currentUser.Id,
        SenderName = _currentUser.Username,
        SenderNickname = _currentUser.Nickname,
        ListenPort = _tcpPort,
        FilePort = FileListenPort,
        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
    };

    /// <summary>向局域网广播一个包（组播 + 定向广播双发，保证同机/跨机都能到达）。</summary>
    private void SendUdpBroadcast(P2PPacket packet)
    {
        if (_udpClient == null) return; // UDP 未就绪，跳过广播
        try
        {
            byte[] data = Encoding.UTF8.GetBytes(packet.ToJson());

            // 1. 发送到组播地址（同机多客户端、以及加入同一组播组的局域网机器都能收到）
            _udpClient.Send(data, data.Length, new IPEndPoint(MulticastAddress, BroadcastPort));

            // 2. 同时发送定向广播（255.255.255.255），覆盖未加入组播的机器
            _udpClient.Send(data, data.Length, new IPEndPoint(IPAddress.Broadcast, BroadcastPort));
        }
        catch
        {
            // 广播失败不致命，忽略并等待下一轮
        }
    }

    /// <summary>UDP 接收循环：处理他人广播，维护好友在线状态。</summary>
    private async Task UdpReceiveLoop()
    {
        if (_udpClient == null) return; // 未成功绑定广播端口，不接收
        while (true)
        {
            try
            {
                UdpReceiveResult result = await _udpClient.ReceiveAsync();
                P2PPacket? packet = P2PPacket.FromJson(Encoding.UTF8.GetString(result.Buffer));
                if (packet == null || packet.SenderId == _currentUser.Id)
                    continue; // 忽略无效包或自己发的包

                HandlePresencePacket(packet, result.RemoteEndPoint.Address.ToString());
            }
            catch (ObjectDisposedException)
            {
                break; // UDP 已关闭，退出循环
            }
            catch
            {
                // 单次接收异常不退出循环
            }
        }
    }

    /// <summary>处理上线/下线广播，更新好友状态。</summary>
    private void HandlePresencePacket(P2PPacket packet, string ip)
    {
        if (packet.Type == PacketType.Online)
        {
            // 判断该好友是否已在线：只有在「离线 → 在线」的转换时才触发一次上线事件，
            // 避免周期性广播（每 3 秒一次）导致 FriendOnline 事件被反复触发。
            bool wasOnline = _onlineFriends.ContainsKey(packet.SenderId);

            var friend = new Friend
            {
                UserId = packet.SenderId,
                Username = packet.SenderName,
                Nickname = packet.SenderNickname,
                ListenPort = packet.ListenPort,
                FilePort = packet.FilePort,
                IpAddress = ip,
                IsOnline = true
            };
            _onlineFriends[packet.SenderId] = friend;

            // 首次上线才触发事件；后续广播仅刷新网络信息，不重复触发
            if (!wasOnline)
            {
                FriendOnline?.Invoke(friend);
            }
        }
        else if (packet.Type == PacketType.Offline)
        {
            _onlineFriends.TryRemove(packet.SenderId, out _);
            FriendOffline?.Invoke(packet.SenderId);
        }
    }

    // ======================= TCP 点对点连接 =======================

    /// <summary>TCP 监听循环：接受好友的连入请求。</summary>
    private async Task AcceptLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                TcpClient client = await _tcpListener!.AcceptTcpClientAsync(token);
                // 每个连入连接单独处理（从连接里读取发来的消息）
                _ = Task.Run(() => HandleIncomingConnection(client), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // 监听异常不退出循环
            }
        }
    }

    /// <summary>处理一个主动连入的 TCP 连接（对方发消息给我）。</summary>
    private async Task HandleIncomingConnection(TcpClient client)
    {
        try
        {
            using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
            // 逐行读取 JSON 消息（每个消息一行）
            while (true)
            {
                string? line = await reader.ReadLineAsync();
                if (line == null) break; // 连接关闭

                P2PPacket? packet = P2PPacket.FromJson(line);
                if (packet == null) continue;

                switch (packet.Type)
                {
                    case PacketType.Message:
                        OnMessagePacket(packet);
                        break;
                    case PacketType.FriendRequest:
                        OnFriendRequestPacket(packet);
                        break;
                    case PacketType.FriendAccepted:
                        OnFriendAcceptedPacket(packet);
                        break;
                    case PacketType.Recall:
                        OnRecallPacket(packet);
                        break;
                }
            }
        }
        catch
        {
            // 读取异常视为连接断开
        }
        finally
        {
            client.Close();
        }
    }

    /// <summary>
    /// 主动连接一个好友（建立点对点 TCP 连接）。
    /// 连接建立后缓存，后续消息复用该连接。
    /// 若该好友存在「手动连接配置」，优先使用手动配置的 IP/端口（覆盖广播发现的值）。
    /// </summary>
    private TcpClient? GetOrCreateConnection(Friend friend)
    {
        if (_connections.TryGetValue(friend.UserId, out var existing) && existing.Connected)
            return existing;

        // 手动配置优先：广播发现不到对方时，用用户手动填写的 IP/端口连接
        var manual = ManualPeerConfig.Get(friend.UserId);
        string targetIp = manual?.IpAddress ?? friend.IpAddress;
        int targetPort = manual?.ListenPort ?? 0;
        if (targetPort <= 0) targetPort = friend.ListenPort;

        var client = new TcpClient();
        try
        {
            client.Connect(targetIp, targetPort);
            _connections[friend.UserId] = client;
            FriendConnected?.Invoke(friend);
            return client;
        }
        catch
        {
            client.Dispose();
            return null; // 连接失败（对方可能已下线）
        }
    }

    /// <summary>向指定好友发送一条聊天消息（点对点直连）。</summary>
    public bool SendMessage(Friend friend, ChatMessage message)
    {
        TcpClient? client = GetOrCreateConnection(friend);
        if (client == null) return false;

        var packet = new P2PPacket
        {
            Type = PacketType.Message,
            SenderId = _currentUser.Id,
            SenderName = _currentUser.Username,
            SenderNickname = _currentUser.Nickname,
            ReceiverId = friend.UserId,
            Content = message.Content,
            MessageId = message.Id,   // 携带消息唯一 ID，供对方撤回/删除定位
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };

        try
        {
            // 消息 + 换行作为帧分隔符
            byte[] data = Encoding.UTF8.GetBytes(packet.ToJson() + "\n");
            client.GetStream().Write(data, 0, data.Length);
            return true;
        }
        catch
        {
            // 发送失败：清除失效连接，下次重连
            _connections.TryRemove(friend.UserId, out _);
            return false;
        }
    }

    /// <summary>处理收到的一条消息包，转换为 ChatMessage 并抛出事件。</summary>
    private void OnMessagePacket(P2PPacket packet)
    {
        var message = new ChatMessage
        {
            Id = packet.MessageId,
            SenderId = packet.SenderId,
            ReceiverId = _currentUser.Id,
            Content = packet.Content ?? string.Empty,
            SentAt = DateTimeOffset.FromUnixTimeMilliseconds(packet.Timestamp).LocalDateTime,
            IsFromMe = false
        };
        MessageReceived?.Invoke(message);
    }

    /// <summary>向指定好友发送「消息撤回」通知（点对点直连）。</summary>
    public bool SendRecall(Friend friend, long messageId)
    {
        TcpClient? client = GetOrCreateConnection(friend);
        if (client == null) return false;

        var packet = new P2PPacket
        {
            Type = PacketType.Recall,
            SenderId = _currentUser.Id,
            ReceiverId = friend.UserId,
            MessageId = messageId,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };

        try
        {
            byte[] data = Encoding.UTF8.GetBytes(packet.ToJson() + "\n");
            client.GetStream().Write(data, 0, data.Length);
            return true;
        }
        catch
        {
            _connections.TryRemove(friend.UserId, out _);
            return false;
        }
    }

    /// <summary>处理收到的「消息撤回」包，抛出事件。</summary>
    private void OnRecallPacket(P2PPacket packet)
    {
        RecallReceived?.Invoke(packet.MessageId);
    }

    // ======================= 好友申请（点对点推送） =======================

    /// <summary>
    /// 向指定用户（通过其 IP 和端口）发送一条好友申请。
    /// 不依赖好友关系，直接点对点连接发送。
    /// </summary>
    /// <returns>是否发送成功。</returns>
    public bool SendFriendRequest(string targetIp, int targetPort, int requestId, string fromUsername, string? fromNickname)
    {
        try
        {
            var packet = new P2PPacket
            {
                Type = PacketType.FriendRequest,
                SenderId = _currentUser.Id,
                SenderName = fromUsername,
                SenderNickname = fromNickname,
                RequestId = requestId,
                Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };

            // 短连接：连接 → 发送 → 关闭
            using var client = new TcpClient();
            client.Connect(targetIp, targetPort);
            byte[] data = Encoding.UTF8.GetBytes(packet.ToJson() + "\n");
            client.GetStream().Write(data, 0, data.Length);
            return true;
        }
        catch
        {
            return false; // 对方离线或不可达，申请已保存到数据库，对方下次登录可见
        }
    }

    /// <summary>
    /// 向指定用户（通过其 IP 和端口）发送「申请已同意」通知。
    /// </summary>
    public bool SendFriendAccepted(string targetIp, int targetPort, int requestId)
    {
        try
        {
            var packet = new P2PPacket
            {
                Type = PacketType.FriendAccepted,
                SenderId = _currentUser.Id,
                SenderName = _currentUser.Username,
                SenderNickname = _currentUser.Nickname,
                RequestId = requestId,
                Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };

            using var client = new TcpClient();
            client.Connect(targetIp, targetPort);
            byte[] data = Encoding.UTF8.GetBytes(packet.ToJson() + "\n");
            client.GetStream().Write(data, 0, data.Length);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>处理收到的好友申请包，抛出事件。</summary>
    private void OnFriendRequestPacket(P2PPacket packet)
    {
        var request = new FriendRequest
        {
            Id = packet.RequestId,
            FromUserId = packet.SenderId,
            FromUsername = packet.SenderName,
            FromNickname = packet.SenderNickname,
            ToUserId = _currentUser.Id,
            Status = RequestStatus.Pending,
            CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(packet.Timestamp).LocalDateTime
        };
        FriendRequestReceived?.Invoke(request);
    }

    /// <summary>处理收到的「申请已同意」包，抛出事件（参数为申请 ID）。</summary>
    private void OnFriendAcceptedPacket(P2PPacket packet)
    {
        FriendAccepted?.Invoke(packet.RequestId);
    }

    /// <summary>判断某个好友当前是否在线。</summary>
    public bool IsFriendOnline(int friendId) => _onlineFriends.ContainsKey(friendId);

    /// <summary>获取在线好友的网络信息（IP + 端口），用于点对点推送。</summary>
    public Friend? GetOnlineFriend(int userId)
        => _onlineFriends.TryGetValue(userId, out var f) ? f : null;

    /// <summary>释放资源。</summary>
    public void Dispose() => Stop();
}
