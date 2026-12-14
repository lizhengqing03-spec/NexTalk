using MySql.Data.MySqlClient;
using System.Text.Json;
using P2PChat.Helpers;
using P2PChat.Models;

namespace P2PChat.Data;

/// <summary>
/// 数据访问层：封装所有 MySQL 数据库操作。
/// 集中管理连接字符串与 SQL，供上层服务调用。
///
/// 连接信息说明：
///   - 服务器：localhost（本机 MySQL）
///   - 账号：root / 123456（用户本机已配置）
///   - 数据库：p2p_chat（由建库脚本创建）
/// </summary>
public class Database
{
    /// <summary>数据库连接字符串</summary>
    private const string ConnectionString =
        "server=localhost;port=3306;database=p2p_chat;user=root;password=123456;" +
        "charset=utf8mb4;SslMode=None;AllowPublicKeyRetrieval=True;";

    /// <summary>创建一个新的数据库连接（调用方负责释放）。</summary>
    private static MySqlConnection CreateConnection() => new(ConnectionString);

    // ======================= 用户相关 =======================

    /// <summary>
    /// 注册新用户：用户名 + 密码哈希 + 邮箱 + 自动生成唯一识别码。
    /// </summary>
    /// <returns>成功返回新用户 ID，用户名已存在返回 -1，其他错误抛出异常。</returns>
    public static int RegisterUser(string username, string passwordHash, string? nickname, string? email)
    {
        const string sql = @"
            INSERT INTO users (username, password_hash, nickname, email, user_code, listen_port)
            VALUES (@username, @hash, @nickname, @email, @code, 0);
            SELECT LAST_INSERT_ID();";

        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@username", username);
        cmd.Parameters.AddWithValue("@hash", passwordHash);
        cmd.Parameters.AddWithValue("@nickname", (object?)nickname ?? DBNull.Value);
        // 邮箱落库前加密，数据库只存密文
        cmd.Parameters.AddWithValue("@email",
            string.IsNullOrEmpty(email) ? DBNull.Value : EmailCrypto.Encrypt(email));
        cmd.Parameters.AddWithValue("@code", GenerateUserCode());

        // Convert 确保拿到自增主键
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>
    /// 生成一个以 @ 开头的唯一识别码（数字 + 大小写字母混合，随机 8~12 位）。
    /// 字符集剔除易混淆的 0/O/o/1/I/l，其余大小写字母 + 数字。
    /// 若碰撞则重新生成（循环保护）。
    /// </summary>
    private static string GenerateUserCode()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";
        var rnd = new Random();
        string code;
        int guard = 0;
        do
        {
            int length = rnd.Next(8, 13); // 8~12 位
            var sb = new System.Text.StringBuilder("@");
            for (int i = 0; i < length; i++)
                sb.Append(chars[rnd.Next(chars.Length)]);
            code = sb.ToString();
            guard++;
        } while (UserCodeExists(code) && guard < 20);

        return code;
    }

    /// <summary>判断识别码是否已被占用。</summary>
    private static bool UserCodeExists(string userCode)
    {
        const string sql = "SELECT COUNT(*) FROM users WHERE user_code = @code;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@code", userCode);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>
    /// 判断识别码是否已被「其他用户」占用（排除指定用户自身，供修改识别码时校验）。
    /// </summary>
    public static bool UserCodeExistsForOther(int userId, string userCode)
    {
        const string sql = "SELECT COUNT(*) FROM users WHERE user_code = @code AND id <> @id;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@code", userCode);
        cmd.Parameters.AddWithValue("@id", userId);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>更新用户识别码（登录后可自行修改）。</summary>
    public static void UpdateUserCode(int userId, string userCode)
    {
        const string sql = "UPDATE users SET user_code = @code WHERE id = @id;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@code", userCode);
        cmd.Parameters.AddWithValue("@id", userId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>判断用户名是否已被注册。</summary>
    public static bool UsernameExists(string username)
    {
        const string sql = "SELECT COUNT(*) FROM users WHERE username = @username;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@username", username);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>
    /// 判断邮箱是否已被某个账号绑定。
    /// 邮箱在库里是 AES 密文存储（固定 IV，同一邮箱密文固定），
    /// 因此先加密再按密文精确匹配即可查重。
    /// </summary>
    public static bool EmailExists(string email)
    {
        if (string.IsNullOrEmpty(email)) return false;

        // 先加密成与库中一致的密文，再做精确匹配
        string cipher = EmailCrypto.Encrypt(email);
        const string sql = "SELECT COUNT(*) FROM users WHERE email = @email;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@email", cipher);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>
    /// 判断邮箱是否已被「除 excludeUserId 之外」的其他账号绑定。
    /// 用于修改邮箱时排除当前用户自己（避免「改成自己的原邮箱」被误判为占用）。
    /// </summary>
    public static bool EmailExists(string email, int excludeUserId)
    {
        if (string.IsNullOrEmpty(email)) return false;

        string cipher = EmailCrypto.Encrypt(email);
        const string sql = "SELECT COUNT(*) FROM users WHERE email = @email AND id <> @excludeId;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@email", cipher);
        cmd.Parameters.AddWithValue("@excludeId", excludeUserId);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>
    /// 根据用户名查询用户，用于登录校验。
    /// </summary>
    /// <returns>找到返回用户对象，否则 null。</returns>
    public static User? GetUserByUsername(string username)
    {
        const string sql = @"
            SELECT id, username, password_hash, nickname, email, user_code, avatar_path, listen_port, created_at
            FROM users WHERE username = @username;";

        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@username", username);

        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;

        return new User
        {
            Id = reader.GetInt32("id"),
            Username = reader.GetString("username"),
            PasswordHash = reader.GetString("password_hash"),
            Nickname = reader.IsDBNull(reader.GetOrdinal("nickname")) ? null : reader.GetString("nickname"),
            Email = EmailCrypto.Decrypt(reader.IsDBNull(reader.GetOrdinal("email")) ? null : reader.GetString("email")),
            UserCode = reader.IsDBNull(reader.GetOrdinal("user_code")) ? null : reader.GetString("user_code"),
            AvatarPath = reader.IsDBNull(reader.GetOrdinal("avatar_path")) ? null : reader.GetString("avatar_path"),
            ListenPort = reader.GetInt32("listen_port"),
            CreatedAt = reader.GetDateTime("created_at")
        };
    }

    /// <summary>
    /// 按昵称（username）或识别码（user_code）搜索用户，用于通讯录搜索。
    /// 优先精确匹配昵称；输入以 @ 开头则按识别码匹配。
    /// </summary>
    /// <returns>找到返回用户对象（不含敏感信息用途即可），否则 null。</returns>
    public static User? SearchUser(string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return null;
        keyword = keyword.Trim();

        // 以 @ 开头 → 按识别码精确匹配
        if (keyword.StartsWith("@"))
        {
            const string codeSql = @"
                SELECT id, username, password_hash, nickname, email, user_code, avatar_path, listen_port, created_at
                FROM users WHERE user_code = @kw;";
            using var conn = CreateConnection();
            conn.Open();
            using var cmd = new MySqlCommand(codeSql, conn);
            cmd.Parameters.AddWithValue("@kw", keyword);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            return MapUser(reader);
        }

        // 否则按昵称（username）精确匹配
        const string nameSql = @"
            SELECT id, username, password_hash, nickname, email, user_code, avatar_path, listen_port, created_at
            FROM users WHERE username = @kw;";
        using (var conn = CreateConnection())
        {
            conn.Open();
            using var cmd = new MySqlCommand(nameSql, conn);
            cmd.Parameters.AddWithValue("@kw", keyword);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            return MapUser(reader);
        }
    }

    /// <summary>从当前 reader 行读取一个 User 对象（供搜索复用）。</summary>
    private static User MapUser(MySqlDataReader reader)
    {
        return new User
        {
            Id = reader.GetInt32("id"),
            Username = reader.GetString("username"),
            PasswordHash = reader.GetString("password_hash"),
            Nickname = reader.IsDBNull(reader.GetOrdinal("nickname")) ? null : reader.GetString("nickname"),
            Email = EmailCrypto.Decrypt(reader.IsDBNull(reader.GetOrdinal("email")) ? null : reader.GetString("email")),
            UserCode = reader.IsDBNull(reader.GetOrdinal("user_code")) ? null : reader.GetString("user_code"),
            AvatarPath = reader.IsDBNull(reader.GetOrdinal("avatar_path")) ? null : reader.GetString("avatar_path"),
            ListenPort = reader.GetInt32("listen_port"),
            CreatedAt = reader.GetDateTime("created_at")
        };
    }

    /// <summary>更新用户绑定邮箱（落库前加密）。</summary>
    public static void UpdateEmail(int userId, string email)
    {
        const string sql = "UPDATE users SET email = @email WHERE id = @id;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@email", EmailCrypto.Encrypt(email));
        cmd.Parameters.AddWithValue("@id", userId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>更新用户密码哈希（修改密码用）。</summary>
    public static void UpdatePassword(int userId, string passwordHash)
    {
        const string sql = "UPDATE users SET password_hash = @hash WHERE id = @id;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@hash", passwordHash);
        cmd.Parameters.AddWithValue("@id", userId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>更新用户昵称。</summary>
    public static void UpdateNickname(int userId, string nickname)
    {
        const string sql = "UPDATE users SET nickname = @nickname WHERE id = @id;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@nickname", nickname);
        cmd.Parameters.AddWithValue("@id", userId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>更新用户头像路径（本地图片路径，可为 null 表示移除头像）。</summary>
    public static void UpdateAvatar(int userId, string? avatarPath)
    {
        const string sql = "UPDATE users SET avatar_path = @avatar WHERE id = @id;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@avatar", (object?)avatarPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@id", userId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>更新用户当前监听的 TCP 端口（登录/下线时调用）。</summary>
    public static void UpdateListenPort(int userId, int port)
    {
        const string sql = "UPDATE users SET listen_port = @port WHERE id = @id;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@port", port);
        cmd.Parameters.AddWithValue("@id", userId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 注销账号：删除该用户及其所有关联数据（好友关系、消息、好友申请、配置）。
    /// 各关联表均定义了 ON DELETE CASCADE，删除 users 行即可级联清理；
    /// 此处仍显式逐表删除 + 事务包裹，确保无级联时也能彻底清除。
    /// </summary>
    public static void DeleteUser(int userId)
    {
        using var conn = CreateConnection();
        conn.Open();
        using var tx = conn.BeginTransaction();

        // 先清理关联数据（顺序：申请、好友、消息、配置），再删用户本体
        using (var cmd = new MySqlCommand(
            "DELETE FROM friend_requests WHERE from_user_id = @id OR to_user_id = @id;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@id", userId);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = new MySqlCommand(
            "DELETE FROM friends WHERE user_id = @id OR friend_id = @id;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@id", userId);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = new MySqlCommand(
            "DELETE FROM messages WHERE sender_id = @id OR receiver_id = @id;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@id", userId);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = new MySqlCommand(
            "DELETE FROM settings WHERE user_id = @id;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@id", userId);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = new MySqlCommand(
            "DELETE FROM users WHERE id = @id;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@id", userId);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    // ======================= 好友相关 =======================

    /// <summary>添加好友（双向关系）。若已存在则忽略。</summary>
    public static void AddFriend(int userId, int friendId, string? remark = null)
    {
        const string sql = @"
            INSERT IGNORE INTO friends (user_id, friend_id, friend_remark)
            VALUES (@uid, @fid, @remark);";

        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@uid", userId);
        cmd.Parameters.AddWithValue("@fid", friendId);
        cmd.Parameters.AddWithValue("@remark", (object?)remark ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>获取某用户的好友列表（含好友的账号信息）。</summary>
    public static List<Friend> GetFriends(int userId)
    {
        const string sql = @"
            SELECT f.friend_id, u.username, u.nickname, u.user_code, u.avatar_path, f.friend_remark
            FROM friends f
            JOIN users u ON u.id = f.friend_id
            WHERE f.user_id = @uid
            ORDER BY u.username;";

        var result = new List<Friend>();
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@uid", userId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new Friend
            {
                UserId = reader.GetInt32("friend_id"),
                Username = reader.GetString("username"),
                Nickname = reader.IsDBNull(reader.GetOrdinal("nickname")) ? null : reader.GetString("nickname"),
                UserCode = reader.IsDBNull(reader.GetOrdinal("user_code")) ? null : reader.GetString("user_code"),
                AvatarPath = reader.IsDBNull(reader.GetOrdinal("avatar_path")) ? null : reader.GetString("avatar_path"),
                Remark = reader.IsDBNull(reader.GetOrdinal("friend_remark")) ? null : reader.GetString("friend_remark")
            });
        }
        return result;
    }

    /// <summary>更新我对某好友设置的备注（空字符串表示清除备注）。</summary>
    public static void UpdateFriendRemark(int userId, int friendId, string? remark)
    {
        const string sql = @"
            UPDATE friends
            SET friend_remark = @remark
            WHERE user_id = @uid AND friend_id = @fid;";

        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@uid", userId);
        cmd.Parameters.AddWithValue("@fid", friendId);
        cmd.Parameters.AddWithValue("@remark", (object?)remark ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>判断两个用户是否已经是好友关系。</summary>
    public static bool IsFriend(int userId, int friendId)
    {
        const string sql = "SELECT COUNT(*) FROM friends WHERE user_id = @uid AND friend_id = @fid;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@uid", userId);
        cmd.Parameters.AddWithValue("@fid", friendId);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>
    /// 删除好友（双向解除好友关系）。
    /// 同时删除两人之间「待处理」的好友申请，避免删除后还能看到遗留申请。
    /// </summary>
    public static void DeleteFriend(int userId, int friendId)
    {
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand();
        cmd.Connection = conn;

        // 双向删除好友关系
        cmd.CommandText = @"
            DELETE FROM friends
            WHERE (user_id = @a AND friend_id = @b)
               OR (user_id = @b AND friend_id = @a);";
        cmd.Parameters.AddWithValue("@a", userId);
        cmd.Parameters.AddWithValue("@b", friendId);
        cmd.ExecuteNonQuery();

        // 清理两人之间待处理的申请
        cmd.CommandText = @"
            DELETE FROM friend_requests
            WHERE status = 'pending'
              AND ((from_user_id = @a AND to_user_id = @b)
                OR (from_user_id = @b AND to_user_id = @a));";
        cmd.ExecuteNonQuery();
    }

    // ======================= 好友申请相关 =======================

    /// <summary>
    /// 创建一条好友申请（状态为 pending）。
    /// 若两人之间已存在待处理的申请则返回 null 表示重复。
    /// </summary>
    /// <returns>新申请的 ID；若已有待处理申请返回 -1。</returns>
    public static int CreateFriendRequest(int fromUserId, int toUserId)
    {
        // 检查是否已有 pending 状态的申请（双向都要查，避免重复）
        const string checkSql = @"
            SELECT COUNT(*) FROM friend_requests
            WHERE status = 'pending'
              AND ((from_user_id = @a AND to_user_id = @b)
                OR (from_user_id = @b AND to_user_id = @a));";

        using (var conn = CreateConnection())
        {
            conn.Open();
            using (var checkCmd = new MySqlCommand(checkSql, conn))
            {
                checkCmd.Parameters.AddWithValue("@a", fromUserId);
                checkCmd.Parameters.AddWithValue("@b", toUserId);
                if (Convert.ToInt32(checkCmd.ExecuteScalar()) > 0)
                    return -1;
            }
        }

        // 插入新申请
        const string insertSql = @"
            INSERT INTO friend_requests (from_user_id, to_user_id, status)
            VALUES (@from, @to, 'pending');
            SELECT LAST_INSERT_ID();";

        using (var conn = CreateConnection())
        {
            conn.Open();
            using var cmd = new MySqlCommand(insertSql, conn);
            cmd.Parameters.AddWithValue("@from", fromUserId);
            cmd.Parameters.AddWithValue("@to", toUserId);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    }

    /// <summary>
    /// 判断两个用户之间是否已存在「待处理」的好友申请（双向，即我发的或对方发的未处理申请都算）。
    /// </summary>
    public static bool HasPendingRequest(int userIdA, int userIdB)
    {
        const string sql = @"
            SELECT COUNT(*) FROM friend_requests
            WHERE status = 'pending'
              AND ((from_user_id = @a AND to_user_id = @b)
                OR (from_user_id = @b AND to_user_id = @a));";

        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@a", userIdA);
        cmd.Parameters.AddWithValue("@b", userIdB);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>获取某个用户收到的所有待处理好友申请。</summary>
    public static List<FriendRequest> GetPendingRequests(int userId)
    {
        const string sql = @"
            SELECT r.id, r.from_user_id, r.to_user_id, r.status, r.created_at,
                   u.username, u.nickname, u.user_code, u.avatar_path
            FROM friend_requests r
            JOIN users u ON u.id = r.from_user_id
            WHERE r.to_user_id = @uid AND r.status = 'pending'
            ORDER BY r.created_at DESC;";

        var result = new List<FriendRequest>();
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@uid", userId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new FriendRequest
            {
                Id = reader.GetInt32("id"),
                FromUserId = reader.GetInt32("from_user_id"),
                ToUserId = reader.GetInt32("to_user_id"),
                Status = reader.GetString("status"),
                CreatedAt = reader.GetDateTime("created_at"),
                FromUsername = reader.GetString("username"),
                FromNickname = reader.IsDBNull(reader.GetOrdinal("nickname")) ? null : reader.GetString("nickname"),
                FromUserCode = reader.IsDBNull(reader.GetOrdinal("user_code")) ? null : reader.GetString("user_code"),
                FromAvatarPath = reader.IsDBNull(reader.GetOrdinal("avatar_path")) ? null : reader.GetString("avatar_path")
            });
        }
        return result;
    }

    /// <summary>更新好友申请的状态（同意/拒绝）。</summary>
    public static void UpdateRequestStatus(int requestId, string status)
    {
        const string sql = "UPDATE friend_requests SET status = @status WHERE id = @id;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@id", requestId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>根据申请 ID 查询申请记录（含申请人信息）。</summary>
    public static FriendRequest? GetRequestById(int requestId)
    {
        const string sql = @"
            SELECT r.id, r.from_user_id, r.to_user_id, r.status, r.created_at,
                   u.username, u.nickname, u.user_code, u.avatar_path
            FROM friend_requests r
            JOIN users u ON u.id = r.from_user_id
            WHERE r.id = @id;";

        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@id", requestId);

        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;

        return new FriendRequest
        {
            Id = reader.GetInt32("id"),
            FromUserId = reader.GetInt32("from_user_id"),
            ToUserId = reader.GetInt32("to_user_id"),
            Status = reader.GetString("status"),
            CreatedAt = reader.GetDateTime("created_at"),
            FromUsername = reader.GetString("username"),
            FromNickname = reader.IsDBNull(reader.GetOrdinal("nickname")) ? null : reader.GetString("nickname"),
            FromUserCode = reader.IsDBNull(reader.GetOrdinal("user_code")) ? null : reader.GetString("user_code"),
            FromAvatarPath = reader.IsDBNull(reader.GetOrdinal("avatar_path")) ? null : reader.GetString("avatar_path")
        };
    }

    // ======================= 消息相关 =======================

    /// <summary>
    /// 持久化一条聊天消息（发送时调用）。
    /// </summary>
    /// <returns>新消息的自增主键 ID（用于后续撤回/删除定位）。</returns>
    public static long SaveMessage(int senderId, int receiverId, string content)
    {
        const string sql = @"
            INSERT INTO messages (sender_id, receiver_id, content, is_read)
            VALUES (@sid, @rid, @content, 0);
            SELECT LAST_INSERT_ID();";

        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@sid", senderId);
        cmd.Parameters.AddWithValue("@rid", receiverId);
        cmd.Parameters.AddWithValue("@content", content);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    /// <summary>
    /// 持久化一条文件消息（发送文件时调用）。
    /// 文件消息的 content 存一段 JSON，记录文件名/大小/本地路径，供聊天窗口渲染文件卡片。
    /// </summary>
    /// <returns>新消息的自增主键 ID（用于后续撤回/删除定位）。</returns>
    public static long SaveFileMessage(int senderId, int receiverId, string fileName, long fileSize, string filePath)
    {
        // 用 JSON 封装文件元信息，作为 content 存储，避免改动表结构
        var payload = new
        {
            __type = "file",
            fileName,
            fileSize,
            filePath
        };
        string content = JsonSerializer.Serialize(payload);
        return SaveMessage(senderId, receiverId, content);
    }

    /// <summary>
    /// 获取两个用户之间的历史聊天记录（按时间升序），并标记「对方发来的」消息为已读。
    /// userA 视为「当前用户」，据此过滤掉「已撤回」消息与「被 userA 删除」的消息。
    /// </summary>
    public static List<ChatMessage> GetMessages(int userA, int userB)
    {
        const string sql = @"
            SELECT id, sender_id, receiver_id, content, is_read, sent_at, is_recalled
            FROM messages
            WHERE ((sender_id = @a AND receiver_id = @b)
               OR (sender_id = @b AND receiver_id = @a))
              -- 已撤回的消息双方都不显示（但保留记录用于统计/兜底）
              AND is_recalled = 0
              -- 被「当前用户 userA」删除的消息隐藏
              AND NOT (
                    (sender_id = @a AND deleted_by_sender = 1)
                 OR (receiver_id = @a AND deleted_by_receiver = 1)
              )
            ORDER BY sent_at ASC, id ASC;";

        var result = new List<ChatMessage>();
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@a", userA);
        cmd.Parameters.AddWithValue("@b", userB);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            int senderId = reader.GetInt32("sender_id");
            string content = reader.GetString("content");

            var msg = new ChatMessage
            {
                Id = reader.GetInt64("id"),
                SenderId = senderId,
                ReceiverId = reader.GetInt32("receiver_id"),
                Content = content,
                IsRead = reader.GetBoolean("is_read"),
                SentAt = reader.GetDateTime("sent_at"),
                IsFromMe = senderId == userA,
                IsRecalled = reader.GetBoolean("is_recalled")
            };

            // 解析文件消息标记
            ParseFileMessage(msg);
            result.Add(msg);
        }
        return result;
    }

    /// <summary>
    /// 若消息 content 是文件消息的 JSON 封装，则解析出文件名/大小/路径，并把消息类型设为 File。
    /// </summary>
    private static void ParseFileMessage(ChatMessage msg)
    {
        string content = msg.Content;
        if (string.IsNullOrEmpty(content) || !content.StartsWith("{"))
            return; // 普通文本消息

        try
        {
            using var doc = JsonDocument.Parse(content);
            if (doc.RootElement.TryGetProperty("__type", out var typeEl) && typeEl.GetString() == "file")
            {
                msg.Type = MessageType.File;
                msg.FileName = doc.RootElement.TryGetProperty("fileName", out var fn) ? fn.GetString() : null;
                msg.FileSize = doc.RootElement.TryGetProperty("fileSize", out var fs) ? fs.GetInt64() : 0;
                msg.FilePath = doc.RootElement.TryGetProperty("filePath", out var fp) ? fp.GetString() : null;
                msg.Content = string.Empty; // 文件消息不显示原始 JSON
            }
        }
        catch
        {
            // 解析失败按普通文本处理
        }
    }

    /// <summary>
    /// 统计「某个好友发给我」的未读消息条数。
    /// 用于上线/加载好友列表时，还原好友列表上的红色未读角标
    /// （即使用户在离线时收到了消息，重新上线也能看到未读提醒）。
    /// </summary>
    public static int CountUnreadFrom(int senderId, int receiverId)
    {
        const string sql = @"
            SELECT COUNT(*) FROM messages
            WHERE sender_id = @sid AND receiver_id = @rid
              AND is_read = 0
              AND is_recalled = 0;";

        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@sid", senderId);
        cmd.Parameters.AddWithValue("@rid", receiverId);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>把「好友发给我的」未读消息标记为已读。</summary>
    public static void MarkMessagesRead(int senderId, int receiverId)
    {
        const string sql = @"
            UPDATE messages SET is_read = 1
            WHERE sender_id = @sid AND receiver_id = @rid AND is_read = 0;";

        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@sid", senderId);
        cmd.Parameters.AddWithValue("@rid", receiverId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 删除 userA 与 userB 之间的全部聊天记录（仅对 userA 本人隐藏，对方 userB 仍可见）。
    /// 通过软删除标记实现：userA 是发送者的消息标记 deleted_by_sender，
    /// userA 是接收者的消息标记 deleted_by_receiver，数据库记录保留不物理删除。
    /// </summary>
    public static void DeleteMessagesBetween(int userA, int userB)
    {
        const string sql = @"
            UPDATE messages
            SET deleted_by_sender = CASE WHEN sender_id = @a THEN 1 ELSE deleted_by_sender END,
                deleted_by_receiver = CASE WHEN receiver_id = @a THEN 1 ELSE deleted_by_receiver END
            WHERE (sender_id = @a AND receiver_id = @b)
               OR (sender_id = @b AND receiver_id = @a);";

        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@a", userA);
        cmd.Parameters.AddWithValue("@b", userB);
        cmd.ExecuteNonQuery();
    }

    // ======================= 消息撤回 / 删除 =======================

    /// <summary>撤回一条消息（双方都不可见）。</summary>
    public static void RecallMessage(long messageId)
    {
        const string sql = "UPDATE messages SET is_recalled = 1 WHERE id = @id;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@id", messageId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 删除一条消息（仅对操作者本人隐藏，对方仍可见）。
    /// 若操作者是发送者则标记 deleted_by_sender，是接收者则标记 deleted_by_receiver。
    /// </summary>
    public static void DeleteMessageForUser(long messageId, int userId)
    {
        const string sql = @"
            UPDATE messages
            SET deleted_by_sender = CASE WHEN sender_id = @uid THEN 1 ELSE deleted_by_sender END,
                deleted_by_receiver = CASE WHEN receiver_id = @uid THEN 1 ELSE deleted_by_receiver END
            WHERE id = @id;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@id", messageId);
        cmd.Parameters.AddWithValue("@uid", userId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>查询一条消息（用于撤回前校验「是否超过 2 分钟」「是否本人发送」）。</summary>
    public static ChatMessage? GetMessageById(long messageId)
    {
        const string sql = @"
            SELECT id, sender_id, receiver_id, content, is_read, sent_at, is_recalled
            FROM messages WHERE id = @id;";
        using var conn = CreateConnection();
        conn.Open();
        using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@id", messageId);

        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;

        var msg = new ChatMessage
        {
            Id = reader.GetInt64("id"),
            SenderId = reader.GetInt32("sender_id"),
            ReceiverId = reader.GetInt32("receiver_id"),
            Content = reader.GetString("content"),
            IsRead = reader.GetBoolean("is_read"),
            SentAt = reader.GetDateTime("sent_at"),
            IsRecalled = reader.GetBoolean("is_recalled")
        };
        ParseFileMessage(msg);
        return msg;
    }
}
