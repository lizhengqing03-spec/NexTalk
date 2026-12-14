using P2PChat.Data;
using P2PChat.Helpers;
using P2PChat.Models;

namespace P2PChat.Services;

/// <summary>
/// 认证服务：负责用户注册与登录的业务逻辑。
/// </summary>
public static class AuthService
{
    /// <summary>
    /// 注册新用户（昵称即账号）。
    /// </summary>
    /// <returns>返回注册结果：成功为 null，失败为错误提示信息。</returns>
    public static string? Register(string nickname, string password, string email)
    {
        // 参数校验（昵称作为账号，非空且至少 3 字符）
        if (string.IsNullOrWhiteSpace(nickname))
            return "昵称不能为空";
        if (nickname.Length < 3)
            return "昵称至少 3 个字符";

        // 邮箱校验
        if (string.IsNullOrWhiteSpace(email))
            return "请填写邮箱";

        // 密码格式校验（服务层统一校验，结果供界面做红色描边提示）
        string? pwdError = ValidatePasswordFormat(password);
        if (pwdError != null)
            return pwdError;

        // 查重（昵称即账号，判断是否已被占用）
        if (Database.UsernameExists(nickname))
            return "此昵称已经被注册";

        // 查重：一个邮箱只能绑定一个账号，不允许重复注册
        if (Database.EmailExists(email))
            return "该邮箱已被绑定，请更换邮箱";

        // 哈希后入库：username 和 nickname 都存为昵称（昵称即账号标识）
        string hash = PasswordHasher.Hash(password);
        Database.RegisterUser(nickname, hash, nickname, email);
        return null;
    }

    /// <summary>
    /// 密码格式校验规则（注册用）：
    ///   - 长度 8~12 位
    ///   - 不能包含空格
    ///   - 至少包含「数字、字母、特殊符号」三种中的两种
    /// </summary>
    /// <returns>不合规返回固定文案"请检查密码格式"，合规返回 null。</returns>
    public static string? ValidatePasswordFormat(string password)
    {
        if (string.IsNullOrEmpty(password)
            || password.Length < 8
            || password.Length > 12)
            return "请检查密码格式";

        // 不能包含空格
        if (password.Any(char.IsWhiteSpace))
            return "请检查密码格式";

        // 统计字符类别
        bool hasDigit = password.Any(char.IsDigit);
        bool hasLetter = password.Any(char.IsLetter);
        bool hasSpecial = password.Any(c => !char.IsLetterOrDigit(c));

        int kinds = (hasDigit ? 1 : 0) + (hasLetter ? 1 : 0) + (hasSpecial ? 1 : 0);
        if (kinds < 2)
            return "请检查密码格式";

        return null;
    }

    /// <summary>
    /// 登录：校验昵称（账号）密码。
    /// </summary>
    /// <returns>成功返回用户对象，失败返回 null（并给出错误提示）。</returns>
    public static (User? user, string? error) Login(string username, string password)
    {
        User? user = Database.GetUserByUsername(username);
        if (user == null)
            return (null, "昵称不存在");

        if (!PasswordHasher.Verify(password, user.PasswordHash))
            return (null, "密码错误");

        return (user, null);
    }
}
