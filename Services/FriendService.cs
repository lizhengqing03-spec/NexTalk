using P2PChat.Data;
using P2PChat.Models;

namespace P2PChat.Services;

/// <summary>
/// 好友服务：负责好友申请、同意、拒绝、好友查询等业务逻辑。
/// 好友关系通过「申请 → 同意」的流程建立。
/// </summary>
public static class FriendService
{
    /// <summary>
    /// 按用户名向目标用户发送好友申请。
    /// </summary>
    /// <returns>
    /// 返回结果：Success 表示是否成功，Message 为提示信息，
    /// Request 为成功时创建的申请（供实时推送使用），TargetUser 为目标用户。
    /// </returns>
    public static (bool Success, string Message, FriendRequest? Request, User? TargetUser)
        SendFriendRequest(int myId, string targetUsername)
    {
        if (string.IsNullOrWhiteSpace(targetUsername))
            return (false, "请输入对方用户名", null, null);

        // 查找目标用户
        User? target = Database.GetUserByUsername(targetUsername);
        if (target == null)
            return (false, "未找到该用户", null, null);

        if (target.Id == myId)
            return (false, "不能添加自己为好友", null, null);

        // 已经是好友
        if (Database.IsFriend(myId, target.Id))
            return (false, "对方已经是你的好友", null, null);

        // 创建好友申请
        int requestId = Database.CreateFriendRequest(myId, target.Id);
        if (requestId == -1)
            return (false, "已发送过申请，请等待对方处理", null, null);

        var request = new FriendRequest
        {
            Id = requestId,
            FromUserId = myId,
            ToUserId = target.Id,
            Status = RequestStatus.Pending
        };
        return (true, $"好友申请已发送给 {target.DisplayName}", request, target);
    }

    /// <summary>
    /// 同意好友申请：双方建立好友关系，并更新申请状态。
    /// </summary>
    public static void AcceptRequest(FriendRequest request)
    {
        // 双向建立好友关系
        Database.AddFriend(request.FromUserId, request.ToUserId, null);
        Database.AddFriend(request.ToUserId, request.FromUserId, null);

        // 更新申请状态为已同意
        Database.UpdateRequestStatus(request.Id, RequestStatus.Accepted);
    }

    /// <summary>拒绝好友申请：更新申请状态为已拒绝。</summary>
    public static void RejectRequest(int requestId)
    {
        Database.UpdateRequestStatus(requestId, RequestStatus.Rejected);
    }

    /// <summary>获取用户收到的所有待处理申请。</summary>
    public static List<FriendRequest> GetPendingRequests(int userId)
        => Database.GetPendingRequests(userId);

    /// <summary>获取用户的好友列表。</summary>
    public static List<Friend> GetFriends(int userId) => Database.GetFriends(userId);

    /// <summary>
    /// 按昵称或识别码搜索用户（通讯录用）。
    /// </summary>
    public static User? SearchUser(string keyword) => Database.SearchUser(keyword);

    /// <summary>删除好友（双向解除好友关系，并清理待处理申请）。</summary>
    public static void DeleteFriend(int userId, int friendId) => Database.DeleteFriend(userId, friendId);
}
