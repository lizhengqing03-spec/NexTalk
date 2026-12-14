using System.Collections.Generic;
using System.IO;

namespace P2PChat.Helpers;

/// <summary>
/// 简单配置文件读取工具：从程序目录下读取「键=值」形式的配置文件。
/// 用于存放不宜硬编码在源码中的配置（如邮箱 SMTP 授权码等敏感信息）。
///
/// 文件格式（每行一条，支持 # 开头注释，允许空行）：
///   键名=值
/// </summary>
public static class AppSettings
{
    /// <summary>
    /// 加载指定配置文件，返回键值字典。文件不存在时返回 null。
    /// </summary>
    /// <param name="fileName">配置文件名（相对程序运行目录）。</param>
    public static Dictionary<string, string>? Load(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, fileName);
        if (!File.Exists(path)) return null;

        var result = new Dictionary<string, string>();

        foreach (string rawLine in File.ReadAllLines(path))
        {
            string line = rawLine.Trim();
            // 跳过空行与 # 注释行
            if (line.Length == 0 || line.StartsWith('#')) continue;

            int eq = line.IndexOf('=');
            if (eq <= 0) continue;  // 没有 = 或键为空，忽略该行

            string key = line[..eq].Trim();
            string value = line[(eq + 1)..].Trim();
            if (key.Length == 0) continue;

            result[key] = value;
        }

        return result;
    }
}
