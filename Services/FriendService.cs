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
