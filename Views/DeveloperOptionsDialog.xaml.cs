using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using MessageBox = System.Windows.MessageBox;

namespace P2PChat.Views;

/// <summary>
/// 「开发者选项」窗口：列出项目各模块，点击后跳转到 Visual Studio 中对应代码位置。
/// 跳转原理：VS 已打开的前提下，用 devenv.exe /Edit 打开源文件，再通过 Edit.Goto 定位到类声明行。
/// </summary>
public partial class DeveloperOptionsDialog : Window
{
    private const string ProjectRoot = @"C:\Users\GlaciaEcho\Desktop\P2P\P2PChat";
    private const string DevenvPath = @"D:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\devenv.exe";

    /// <summary>模块条目：名称、源码相对路径、类声明行号、分类、所属端。</summary>
    public sealed class ModuleItem
    {
        public required string Name { get; init; }
        public required string File { get; init; }
        public required int Line { get; init; }
        public required string Category { get; init; }

        /// <summary>所属端：后端 / 前端（列表按此排序，后端在前）</summary>
        public required string Side { get; init; }

        public string Detail => $"{Side} · {Category} · {File}";
    }

    public ObservableCollection<ModuleItem> Modules { get; } = new();

    public DeveloperOptionsDialog()
    {
        InitializeComponent();
        LoadModules();
        ModuleList.ItemsSource = Modules;
    }

    /// <summary>
    /// 定义各模块 → 源文件 → 第一行代码（类声明行）。
    /// 排列顺序：先「功能模块」（Services），再其余后端（Models / Data / Helpers），
    /// 最后「前端」（ViewModels / Views）。
    /// </summary>
    private void LoadModules()
    {
        // ===================== 后端 =====================
        // 数据模型层
        var models = new[]
        {
            new ModuleItem { Name = "用户模型 User",        File = @"Models\User.cs",                 Line = 6,  Category = "Models", Side = "后端" },
            new ModuleItem { Name = "好友模型 Friend",      File = @"Models\Friend.cs",               Line = 7,  Category = "Models", Side = "后端" },
            new ModuleItem { Name = "消息模型 ChatMessage", File = @"Models\ChatMessage.cs",          Line = 18, Category = "Models", Side = "后端" },
            new ModuleItem { Name = "好友申请 FriendRequest", File = @"Models\FriendRequest.cs",     Line = 6,  Category = "Models", Side = "后端" },
            new ModuleItem { Name = "文件请求 IncomingFileRequest", File = @"Models\IncomingFileRequest.cs", Line = 7, Category = "Models", Side = "后端" },
        };

        // 数据访问层
        var data = new[]
        {
            new ModuleItem { Name = "数据访问层 Database",  File = @"Data\Database.cs",               Line = 17, Category = "Data", Side = "后端" },
        };

        // 业务 / 通信服务层
        var services = new[]
        {
            new ModuleItem { Name = "点对点通信 P2PService", File = @"Services\P2PService.cs",       Line = 20, Category = "Services", Side = "后端" },
            new ModuleItem { Name = "通信协议 P2PPacket",   File = @"Services\P2PPacket.cs",         Line = 9,  Category = "Services", Side = "后端" },
            new ModuleItem { Name = "文件传输 FileTransferService", File = @"Services\FileTransferService.cs", Line = 22, Category = "Services", Side = "后端" },
            new ModuleItem { Name = "认证服务 AuthService", File = @"Services\AuthService.cs",       Line = 10, Category = "Services", Side = "后端" },
            new ModuleItem { Name = "好友服务 FriendService", File = @"Services\FriendService.cs",   Line = 10, Category = "Services", Side = "后端" },
            new ModuleItem { Name = "邮件服务 MailService", File = @"Services\MailService.cs",       Line = 12, Category = "Services", Side = "后端" },
        };

        // 工具 / 辅助层
        var helpers = new[]
        {
            new ModuleItem { Name = "邮箱加密 EmailCrypto", File = @"Helpers\EmailCrypto.cs",         Line = 19, Category = "Helpers", Side = "后端" },
            new ModuleItem { Name = "密码哈希 PasswordHasher", File = @"Helpers\PasswordHasher.cs",   Line = 12, Category = "Helpers", Side = "后端" },
            new ModuleItem { Name = "头像处理 AvatarHelper", File = @"Helpers\AvatarHelper.cs",       Line = 17, Category = "Helpers", Side = "后端" },
            new ModuleItem { Name = "网络辅助 NetworkHelper", File = @"Helpers\NetworkHelper.cs",     Line = 10, Category = "Helpers", Side = "后端" },
        };

        // ===================== 前端 =====================
        // 视图模型层
        var viewModels = new[]
        {
            new ModuleItem { Name = "好友列表项 ViewModel", File = @"ViewModels\FriendItemViewModel.cs",           Line = 13, Category = "ViewModels", Side = "前端" },
            new ModuleItem { Name = "好友申请项 ViewModel", File = @"ViewModels\FriendRequestItemViewModel.cs",     Line = 9,  Category = "ViewModels", Side = "前端" },
        };

        // 界面层
        var views = new[]
        {
            new ModuleItem { Name = "主窗口 MainWindow",     File = @"Views\MainWindow.xaml.cs",      Line = 33, Category = "Views", Side = "前端" },
            new ModuleItem { Name = "登录窗口 LoginWindow",  File = @"Views\LoginWindow.xaml.cs",     Line = 13, Category = "Views", Side = "前端" },
            new ModuleItem { Name = "设置窗口 SettingsWindow", File = @"Views\SettingsWindow.xaml.cs", Line = 14, Category = "Views", Side = "前端" },
        };

        // 后端在前、前端在后；其中 Services（功能模块）排在最前面
        foreach (var group in new[] { services, models, data, helpers, viewModels, views })
        {
            foreach (var m in group) Modules.Add(m);
        }
    }

    /// <summary>拖动标题栏移动窗口。</summary>
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch { /* 忽略 */ }
        }
    }

    /// <summary>点击某个模块条目：跳转到 VS 对应代码。</summary>
    private void ModuleItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ModuleItem item)
        {
            OpenInVisualStudio(item);
        }
        // 阻止事件冒泡到容器，避免「点击模块卡片」同时触发窗口拖拽
        e.Handled = true;
    }

    /// <summary>
    /// 调用 Visual Studio 打开源文件并定位到类声明行。
    /// 前提：VS 已打开本项目；否则会启动新 VS 实例打开该文件（仍有效）。
    /// </summary>
    private void OpenInVisualStudio(ModuleItem item)
    {
        string fullPath = Path.Combine(ProjectRoot, item.File);
        if (!File.Exists(fullPath))
        {
            MessageBox.Show($"未找到源文件：\n{fullPath}", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            if (File.Exists(DevenvPath))
            {
                // /Edit 打开文件（复用已运行的 VS 实例），/Command 定位到指定行
                string args = $"/Edit \"{fullPath}\" /Command \"Edit.Goto {item.Line}\"";
                Process.Start(new ProcessStartInfo
                {
                    FileName = DevenvPath,
                    Arguments = args,
                    UseShellExecute = false,
                });
            }
            else
            {
                // 找不到 devenv：退回用系统默认程序打开文件（如记事本）
                Process.Start(new ProcessStartInfo
                {
                    FileName = fullPath,
                    UseShellExecute = true,
                });
                MessageBox.Show("未找到 Visual Studio，已用系统默认程序打开该文件。", "提示",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"跳转失败：{ex.Message}", "提示", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>关闭按钮。</summary>
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
