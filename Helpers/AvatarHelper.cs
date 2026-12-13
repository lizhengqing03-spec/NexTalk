using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace P2PChat.Helpers;

/// <summary>
/// 头像处理工具：负责头像图片的本地存储与加载。
///
/// 设计说明：
///   头像图片统一存放在程序目录下的 Avatars 文件夹，文件名用「用户 ID + 扩展名」。
///   数据库 users.avatar_path 只存这个文件的完整路径（可为 null 表示无头像）。
///   由于本系统所有客户端共享同一份数据库与同一台机器（课程作业场景），
///   头像路径对每个客户端都有效，好友之间可以直接看到对方的头像。
/// </summary>
public static class AvatarHelper
{
    /// <summary>头像文件存放目录（程序运行目录下的 Avatars 文件夹）。</summary>
    public static string AvatarDirectory =>
        Path.Combine(AppContext.BaseDirectory, "Avatars");

    /// <summary>
    /// 把用户选中的图片复制为头像，并返回新头像的完整路径。
    /// </summary>
    /// <param name="userId">用户 ID（用于生成文件名）。</param>
    /// <param name="sourceImagePath">用户选择的原图片路径。</param>
    /// <returns>新头像的完整路径。</returns>
    public static string SaveAvatar(int userId, string sourceImagePath)
    {
        // 确保目录存在
        Directory.CreateDirectory(AvatarDirectory);

        string ext = Path.GetExtension(sourceImagePath);
        if (string.IsNullOrEmpty(ext)) ext = ".png"; // 无扩展名时默认 png

        // 先删除该用户可能已存在的旧头像文件（避免残留多个不同扩展名）
        foreach (string old in Directory.GetFiles(AvatarDirectory, $"{userId}.*"))
        {
            try { File.Delete(old); } catch { /* 忽略删除失败 */ }
        }

        string dest = Path.Combine(AvatarDirectory, $"{userId}{ext}");
        File.Copy(sourceImagePath, dest, true);
        return dest;
    }

    /// <summary>
    /// 从显示名中提取头像首字：跳过开头的特殊字符（标点、符号、emoji、空格等），
    /// 返回第一个字母、数字或汉字字符；若都没有则回退 "?"。
    /// 用 Rune 遍历，正确处理 emoji 等需要在 UTF-16 中用代理对表示的字符。
    /// </summary>
    public static string GetInitial(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            return "?";

        foreach (Rune rune in displayName.EnumerateRunes())
        {
            // 字母（含中文字符）或数字，取第一个
            if (Rune.IsLetter(rune) || Rune.IsDigit(rune))
            {
                string s = rune.ToString();
                // 字母转大写（对英文）便于显示；中文/数字不受影响
                return s.Length == 1 ? char.ToUpperInvariant(s[0]).ToString() : s;
            }
        }

        return "?"; // 名字里没有任何字母或数字
    }

    /// <summary>
    /// 根据头像路径加载图片源；路径为空或文件不存在/损坏时返回 null（调用方显示首字母头像）。
    /// </summary>
    public static ImageSource? LoadAvatar(string? avatarPath)
    {
        if (string.IsNullOrEmpty(avatarPath) || !File.Exists(avatarPath))
            return null;

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;   // 立即加载，避免文件被占用
            bmp.UriSource = new Uri(avatarPath, UriKind.Absolute);
            bmp.DecodePixelWidth = 128;                    // 头像只需小尺寸，降低内存
            bmp.EndInit();
            bmp.Freeze();                                  // 冻结以支持跨线程访问
            return bmp;
        }
        catch
        {
            return null; // 图片损坏，回退到首字母头像
        }
    }
}
