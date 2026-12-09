using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using P2PChat.Models;

namespace P2PChat.Services;

/// <summary>
/// 点对点文件传输服务。
///
/// 设计思路（文件不经过服务器，点对点直传）：
///   1. 使用独立的 TCP 监听端口（区别于聊天消息通道），专门传输文件。
///   2. 单连接全流程：发起方连接接收方的文件端口 → 发 FileRequest →
///      接收方在本连接上决定接受/拒绝 → 接受则分块发送 → FileEnd → FileAck。
///   3. 接收方收到 FileRequest 后，通过事件通知界面层询问用户，并用
///      TaskCompletionSource 挂起本连接，等待用户决定后再继续。
///   4. 文件分块用 Base64 编码承载在 JSON 帧里（长度前缀帧，非换行帧）。
/// </summary>
public class FileTransferService : IDisposable
{
    /// <summary>文件监听端口相对消息端口的偏移（避开冲突）</summary>
    private const int PortOffset = 5000;

    /// <summary>每块数据大小（64 KB，Base64 后 85 KB，适合 JSON 帧）</summary>
    private const int ChunkSize = 64 * 1024;

    private const int TcpBasePort = 28100;

    private int _listenPort;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private User _currentUser = null!;

    /// <summary>待发文件队列（离线暂存，等好友上线后自动补发）</summary>
    private readonly List<PendingFile> _pendingFiles = new();
    private readonly object _pendingLock = new();

    /// <summary>正在补发的好友 ID 集合（防止并发/重复补发）</summary>
    private readonly HashSet<int> _flushingFriends = new();
    private readonly object _flushLock = new();

    /// <summary>待发文件暂存目录（程序目录下）</summary>
    private static string PendingDir =>
        Path.Combine(AppContext.BaseDirectory, "pending_files");

    /// <summary>当前监听端口（登录后可用）</summary>
    public int ListenPort => _listenPort;

    /// <summary>待发送的文件数量（供界面显示）</summary>
    public int PendingCount { get { lock (_pendingLock) return _pendingFiles.Count; } }

    // ======================= 事件 =======================

    /// <summary>接收进度（transferId、已接收字节、总字节）</summary>
    public event Action<string, long, long>? ReceiveProgress;

    /// <summary>接收完成（请求信息、保存路径）</summary>
    public event Action<IncomingFileRequest, string>? FileReceived;

    /// <summary>发送进度（transferId、已发送字节、总字节）</summary>
    public event Action<string, long, long>? SendProgress;

    /// <summary>发送完成（transferId）</summary>
    public event Action<string>? FileSent;

    /// <summary>发送被对方拒绝（transferId）</summary>
    public event Action<string>? FileDeclined;

    /// <summary>一个待发文件已暂存（离线发送时触发，参数：文件名）</summary>
    public event Action<string>? FileQueued;

    /// <summary>一个待发文件已完成补发（参数：文件名）</summary>
    public event Action<string>? PendingFileFlushed;

    // ======================= 启动 / 停止 =======================

    /// <summary>启动文件传输服务：分配监听端口并开启监听。</summary>
    public void Start(User user)
    {
        _currentUser = user;
        _listenPort = TcpBasePort + (user.Id % 1000) + PortOffset;

        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;

        try
        {
            _listener = new TcpListener(IPAddress.Any, _listenPort);
            _listener.Start();
        }
        catch (SocketException)
        {
            try
            {
                _listener = new TcpListener(IPAddress.Any, 0);
                _listener.Start();
                _listenPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            }
            catch { return; }
        }

        _ = Task.Run(() => AcceptLoop(token));

        // 加载上次会话遗留的待发文件队列（若程序上次异常退出，这里恢复）
        LoadPendingFiles(user.Id);
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
    }

    public int GetListenPort() => _listenPort;

    // ======================= 监听 =======================

    private async Task AcceptLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                TcpClient client = await _listener!.AcceptTcpClientAsync(token);
                _ = Task.Run(() => HandleIncoming(client), token);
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

    /// <summary>处理一个主动连入的文件传输连接（发送方连进来发文件）。</summary>
    private async Task HandleIncoming(TcpClient client)
    {
        using (client)
        {
            NetworkStream stream = client.GetStream();
            try
            {
                // 读取第一个包，必定是 FileRequest
                P2PPacket? packet = await ReadFrameAsync(stream);
                if (packet == null || packet.Type != PacketType.FileRequest)
                    return;

                var request = new IncomingFileRequest
                {
                    TransferId = packet.TransferId ?? Guid.NewGuid().ToString("N"),
                    SenderId = packet.SenderId,
                    SenderName = packet.SenderName,
                    SenderNickname = packet.SenderNickname,
                    FileName = packet.FileName ?? "未命名文件",
                    FileSize = packet.FileSize,
                    FileHash = packet.FileHash,
                };
                if (stream.Socket?.RemoteEndPoint is IPEndPoint ep)
                    request.SenderIp = ep.Address.ToString();

                // 自动接收：不弹询问框，直接回 FileAccept 并接收保存到固定下载目录
                await WriteFrameAsync(stream, new P2PPacket
                {
                    Type = PacketType.FileAccept,
                    SenderId = _currentUser.Id,
                    TransferId = request.TransferId,
                });

                string savePath = BuildReceivePath(request.FileName);
                await ReceiveDataAsync(stream, request, savePath);
            }
            catch
            {
                // 传输中断
            }
        }
    }

    /// <summary>构造接收文件的保存路径：下载目录下 P2PChatFiles 文件夹，带时间戳避免重名。</summary>
    private static string BuildReceivePath(string fileName)
    {
        string dir;
        try
        {
            // 优先使用系统「下载」目录
            string? downloads = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string dl = Path.Combine(downloads, "Downloads", "P2PChatFiles");
            dir = dl;
        }
        catch
        {
            dir = Path.Combine(AppContext.BaseDirectory, "P2PChatFiles");
        }

        Directory.CreateDirectory(dir);

        string name = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        return Path.Combine(dir, $"{name}_{stamp}{ext}");
    }

    /// <summary>接收数据到保存路径。</summary>
    private async Task ReceiveDataAsync(NetworkStream stream, IncomingFileRequest request, string savePath)
    {
        long received = 0;
        bool hashOk = false;

        using (var fs = new FileStream(savePath, FileMode.Create, FileAccess.Write))
        using (var md5 = MD5.Create())
        {
            while (true)
            {
                P2PPacket? packet = await ReadFrameAsync(stream);
                if (packet == null) break;

                if (packet.Type == PacketType.FileChunk)
                {
                    byte[] data = Convert.FromBase64String(packet.ChunkData ?? string.Empty);
                    await fs.WriteAsync(data, 0, data.Length);
                    received += data.Length;
                    md5.TransformBlock(data, 0, data.Length, null, 0);
                    ReceiveProgress?.Invoke(request.TransferId, received, request.FileSize);
                }
                else if (packet.Type == PacketType.FileEnd)
                {
                    break;
                }
            }

            md5.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            string receivedHash = Convert.ToHexString(md5.Hash!).ToLowerInvariant();
            hashOk = string.Equals(receivedHash, request.FileHash, StringComparison.OrdinalIgnoreCase);
        }

        if (!hashOk)
        {
            try { File.Delete(savePath); } catch { }
            FileReceived?.Invoke(request, string.Empty); // 空路径表示校验失败
        }
        else
        {
            FileReceived?.Invoke(request, savePath);
        }
    }

    // ======================= 发送文件 =======================

    /// <summary>
    /// 向指定好友发送文件。连接接收方的文件端口，完成请求→分块→结束→确认全流程。
    /// </summary>
    /// <param name="quiet">为 true 时抑制发送完成/拒绝等事件（离线补发时由上层统一提示）</param>
    /// <returns>是否成功完成发送（收到 FileAck）。</returns>
    public async Task<bool> SendFileAsync(string targetIp, int targetPort, string filePath, string? fileName = null, bool quiet = false)
    {
        string transferId = Guid.NewGuid().ToString("N");
        FileInfo info = new FileInfo(filePath);
        string name = string.IsNullOrEmpty(fileName) ? info.Name : fileName;
        long size = info.Length;

        string hash;
        using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read))
        {
            hash = Convert.ToHexString(MD5.HashData(fs)).ToLowerInvariant();
        }

        using var client = new TcpClient();
        await client.ConnectAsync(targetIp, targetPort);
        NetworkStream stream = client.GetStream();

        // 1. 发 FileRequest
        await WriteFrameAsync(stream, new P2PPacket
        {
            Type = PacketType.FileRequest,
            SenderId = _currentUser.Id,
            SenderName = _currentUser.Username,
            SenderNickname = _currentUser.Nickname,
            TransferId = transferId,
            FileName = name,
            FileSize = size,
            FileHash = hash,
        });

        // 2. 等对方回复：FileAccept 表示同意（开始分块发送），FileDecline 表示拒绝
        P2PPacket? reply = await ReadFrameAsync(stream);
        if (reply == null)
            return false; // 连接断开

        if (reply.Type == PacketType.FileDecline)
        {
            if (!quiet) FileDeclined?.Invoke(transferId);
            return false;
        }
        if (reply.Type != PacketType.FileAccept)
            return false; // 收到异常回复，放弃

        // 3. 分块发送
        long sent = 0;
        byte[] buffer = new byte[ChunkSize];
        using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read))
        {
            int read;
            while ((read = await fs.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                await WriteFrameAsync(stream, new P2PPacket
                {
                    Type = PacketType.FileChunk,
                    SenderId = _currentUser.Id,
                    TransferId = transferId,
                    ChunkData = Convert.ToBase64String(buffer, 0, read),
                });

                sent += read;
                SendProgress?.Invoke(transferId, sent, size);
            }
        }

        // 4. 发 FileEnd
        await WriteFrameAsync(stream, new P2PPacket
        {
            Type = PacketType.FileEnd,
            SenderId = _currentUser.Id,
            TransferId = transferId,
        });

        // 5. 等 FileAck
        P2PPacket? ack = await ReadFrameAsync(stream);
        bool ok = ack?.Type == PacketType.FileAck;
        if (ok)
        {
            if (!quiet) FileSent?.Invoke(transferId);
        }
        return ok;
    }

    // ======================= 离线待发文件队列 =======================

    /// <summary>
    /// 将文件加入离线待发队列（对方离线时调用）。
    /// 文件被复制到暂存目录，并记录目标好友 ID 与文件名；好友上线后自动补发。
    /// </summary>
    /// <returns>是否成功加入队列。</returns>
    public bool QueueOfflineFile(int friendId, string filePath)
    {
        try
        {
            string fileName = Path.GetFileName(filePath);
            Directory.CreateDirectory(PendingDir);

            // 复制到暂存目录，用「好友ID_时间戳_原文件名」避免重名冲突
            string stamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
            string safeName = $"{friendId}_{stamp}_{fileName}";
            string stagedPath = Path.Combine(PendingDir, safeName);
            File.Copy(filePath, stagedPath, overwrite: true);

            var pending = new PendingFile
            {
                FriendId = friendId,
                FileName = fileName,
                StagedPath = stagedPath,
                QueuedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };

            lock (_pendingLock)
            {
                _pendingFiles.Add(pending);
            }

            SavePendingFiles(_currentUser.Id);
            FileQueued?.Invoke(fileName);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 好友上线后自动补发其所有待发文件。
    /// 遍历队列中属于该好友的文件，逐个点对点发送，成功后删除暂存与队列项。
    /// 同一好友的补发不会并发执行（加锁去重，避免重复发送）。
    /// </summary>
    public async Task FlushPendingForFriendAsync(string friendIp, int friendFilePort, int friendId)
    {
        // 若该好友正在补发中，直接返回，避免并发导致重复发送
        lock (_flushLock)
        {
            if (!_flushingFriends.Add(friendId))
                return;
        }

        try
        {
            List<PendingFile> toSend;
            lock (_pendingLock)
            {
                toSend = _pendingFiles.Where(p => p.FriendId == friendId).ToList();
            }

            foreach (var pending in toSend)
            {
                // 文件可能已被删除或不存在，跳过
                if (!File.Exists(pending.StagedPath))
                {
                    RemovePending(pending);
                    continue;
                }

                try
                {
                    bool ok = await SendFileAsync(friendIp, friendFilePort, pending.StagedPath, pending.FileName, quiet: true);

                    if (ok)
                    {
                        // 发送成功后清理本地暂存文件与队列项
                        try { File.Delete(pending.StagedPath); } catch { }
                        RemovePending(pending);
                        PendingFileFlushed?.Invoke(pending.FileName);
                    }
                    // 发送失败（被拒绝或对方又下线）：保留在队列，下次再补发
                }
                catch
                {
                    // 异常同样保留在队列
                }
            }

            SavePendingFiles(_currentUser.Id);
        }
        finally
        {
            lock (_flushLock)
            {
                _flushingFriends.Remove(friendId);
            }
        }
    }

    /// <summary>从待发队列移除一项。</summary>
    private void RemovePending(PendingFile pending)
    {
        lock (_pendingLock)
        {
            _pendingFiles.RemoveAll(p =>
                p.FriendId == pending.FriendId && p.StagedPath == pending.StagedPath);
        }
    }

    /// <summary>持久化待发队列索引到 JSON 文件。</summary>
    private void SavePendingFiles(int userId)
    {
        try
        {
            Directory.CreateDirectory(PendingDir);
            List<PendingFile> snapshot;
            lock (_pendingLock)
            {
                snapshot = _pendingFiles.ToList();
            }
            string json = JsonSerializer.Serialize(snapshot);
            File.WriteAllText(Path.Combine(PendingDir, $"index_{userId}.json"), json);
        }
        catch
        {
            // 持久化失败不影响运行（内存队列仍在）
        }
    }

    /// <summary>启动时加载上次会话遗留的待发队列。</summary>
    private void LoadPendingFiles(int userId)
    {
        try
        {
            string indexPath = Path.Combine(PendingDir, $"index_{userId}.json");
            if (!File.Exists(indexPath)) return;

            string json = File.ReadAllText(indexPath);
            List<PendingFile>? loaded = JsonSerializer.Deserialize<List<PendingFile>>(json);
            if (loaded == null) return;

            lock (_pendingLock)
            {
                _pendingFiles.Clear();
                // 只保留暂存文件仍然存在的项
                _pendingFiles.AddRange(loaded.Where(p => File.Exists(p.StagedPath)));
            }
        }
        catch
        {
            // 加载失败忽略
        }
    }

    // ======================= 帧读写（长度前缀） =======================

    private static async Task<P2PPacket?> ReadFrameAsync(NetworkStream stream)
    {
        byte[] lenBuf = new byte[4];
        int read = await stream.ReadAsync(lenBuf, 0, 4);
        if (read < 4) return null;

        int length = (lenBuf[0] << 24) | (lenBuf[1] << 16) | (lenBuf[2] << 8) | lenBuf[3];
        if (length <= 0 || length > 100 * 1024 * 1024) return null;

        byte[] data = new byte[length];
        int offset = 0;
        while (offset < length)
        {
            int n = await stream.ReadAsync(data, offset, length - offset);
            if (n <= 0) return null;
            offset += n;
        }

        return P2PPacket.FromJson(Encoding.UTF8.GetString(data));
    }

    private static async Task WriteFrameAsync(NetworkStream stream, P2PPacket packet)
    {
        byte[] data = Encoding.UTF8.GetBytes(packet.ToJson());
        byte[] lenBuf = new byte[4];
        lenBuf[0] = (byte)(data.Length >> 24);
        lenBuf[1] = (byte)(data.Length >> 16);
        lenBuf[2] = (byte)(data.Length >> 8);
        lenBuf[3] = (byte)data.Length;

        await stream.WriteAsync(lenBuf, 0, 4);
        await stream.WriteAsync(data, 0, data.Length);
        await stream.FlushAsync();
    }

    public void Dispose() => Stop();

    /// <summary>待发文件（离线暂存，好友上线后补发）。</summary>
    private sealed class PendingFile
    {
        /// <summary>目标好友用户 ID</summary>
        public int FriendId { get; set; }

        /// <summary>原始文件名</summary>
        public string FileName { get; set; } = string.Empty;

        /// <summary>本地暂存文件路径</summary>
        public string StagedPath { get; set; } = string.Empty;

        /// <summary>入队时间（Unix 毫秒）</summary>
        public long QueuedAt { get; set; }
    }
}
