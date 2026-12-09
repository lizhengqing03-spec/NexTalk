using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using P2PChat.Models;
using P2PChat.Views;
using WinForms = System.Windows.Forms;

// 启用 UseWindowsForms 后，MessageBox 等类型存在歧义，明确指向 WPF。
using MessageBox = System.Windows.MessageBox;

namespace P2PChat;

/// <summary>
/// 应用入口。
/// 启动流程：先显示登录窗口，登录成功后进入主聊天窗口。
/// 支持系统托盘：主窗口点叉号时可选择「最小化到托盘」或「直接退出」。
/// </summary>
public partial class App : System.Windows.Application
{
    /// <summary>当前主窗口引用（用于托盘恢复窗口）。</summary>
    private MainWindow? _mainWindow;

    /// <summary>系统托盘图标。</summary>
    private WinForms.NotifyIcon? _notifyIcon;

    /// <summary>是否正在执行「真正退出程序」（用于区分点叉号与退出登录）。</summary>
    public bool IsExiting { get; private set; }

    /// <summary>
    /// 应用启动事件：以登录窗口作为入口。
    /// 实现「登录 ↔ 主窗口」循环：登录成功进入主窗口；退出登录回到登录窗口；
    /// 只有用户在登录窗口点击叉号（直接关闭）时才结束整个程序。
    /// 全程包裹异常处理并写入日志，便于排查闪退问题。
    /// </summary>
    private void Application_Startup(object sender, StartupEventArgs e)
    {
        // 关键：采用「手动控制退出」模式。
        // 任何窗口关闭都不会自动退出程序，只有显式调用 Shutdown() 才结束。
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // 注册全局异常处理
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            Log("启动登录循环");
            // 以事件驱动方式展示登录窗口（不阻塞 UI 线程）
            ShowLoginWindow();
        }
        catch (Exception ex)
        {
            // 启动阶段任何异常都记录日志并弹窗
            Log("启动异常：" + ex);
            MessageBox.Show("启动失败：" + ex.Message + "\r\n\r\n详见 error.log", "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// 显示登录窗口（事件驱动，不阻塞 UI 线程）。
    /// 登录成功后进入主窗口；主窗口关闭后重新回到登录窗口；
    /// 只有用户关闭登录窗口（点叉号）时才结束程序。
    /// </summary>
    private void ShowLoginWindow()
    {
        Log("显示登录窗口");
        var login = new LoginWindow();
        bool? loginResult = login.ShowDialog();
        Log("登录窗口已关闭，result=" + (loginResult == null ? "null" : loginResult.ToString()));

        // 登录窗口被关闭（点叉 or 未登录成功）→ 结束程序并清理托盘
        if (loginResult != true || login.LoggedInUser == null)
        {
            Log("登录窗口被关闭（点叉），退出应用");
            ExitApplication();
            return;
        }

        // 登录成功，进入主窗口
        User user = login.LoggedInUser;
        Log("开始创建主窗口，用户=" + user.Username);
        var main = new MainWindow(user);
        _mainWindow = main;
        MainWindow = main;

        // 主窗口关闭后（退出登录或直接退出）重新显示登录窗口
        main.Closed += (s, ev) =>
        {
            Log("主窗口 Closed，回到登录窗口");
            MainWindow = null;
            _mainWindow = null;
            ShowLoginWindow();
        };

        main.Show();
        Log("主窗口已显示");
    }

    // ======================= 系统托盘 =======================

    /// <summary>最小化主窗口到系统托盘（隐藏窗口，保留后台）。</summary>
    public void MinimizeToTray(MainWindow window)
    {
        EnsureTrayIcon();
        window.Hide();
        Log("主窗口已最小化到托盘");
    }

    /// <summary>从系统托盘恢复主窗口。</summary>
    public void RestoreFromTray()
    {
        if (_mainWindow == null) return;
        _mainWindow.Show();
        _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
        Log("从托盘恢复主窗口");
    }

    /// <summary>真正退出整个程序：清理托盘、停止服务并关闭。</summary>
    public void ExitApplication()
    {
        IsExiting = true;
        Log("执行退出应用：清理托盘");
        try
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _notifyIcon = null;
            }
        }
        catch
        {
            // 托盘清理失败忽略
        }
        try
        {
            _mainWindow?.Close();
        }
        catch
        {
            // 窗口关闭失败忽略
        }
        Shutdown();
    }

    /// <summary>创建并显示系统托盘图标（含双击恢复 + 右键退出菜单）。</summary>
    private void EnsureTrayIcon()
    {
        if (_notifyIcon != null) return;

        _notifyIcon = new WinForms.NotifyIcon
        {
            // 使用内置信息图标作为托盘图标（也可替换为自定义 .ico）
            Icon = System.Drawing.SystemIcons.Application,
            Text = "P2P 聊天",
            Visible = true
        };

        // 双击托盘图标 → 恢复窗口
        _notifyIcon.DoubleClick += (s, e) => RestoreFromTray();

        // 右键菜单：显示 / 退出
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("打开聊天窗口", null, (s, e) => RestoreFromTray());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("退出", null, (s, e) => ExitApplication());
        _notifyIcon.ContextMenuStrip = menu;
    }

    // ======================= 异常处理 =======================

    /// <summary>处理 UI 线程上的未捕获异常。</summary>
    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log("UI线程异常：" + e.Exception);
        MessageBox.Show("程序发生错误：" + e.Exception.Message, "错误",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    /// <summary>处理后台线程的未捕获异常。</summary>
    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Log("后台线程异常：" + (e.ExceptionObject as Exception)?.ToString());
    }

    /// <summary>
    /// 处理未被观察的 Task 异常（例如 Stop() 取消任务时抛出的
    /// TaskCanceledException / ObjectDisposedException）。
    /// 标记为已观察，避免进程因此崩溃退出。
    /// </summary>
    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Log("未观察任务异常：" + e.Exception);
        e.SetObserved(); // 标记已处理，阻止进程崩溃
    }

    /// <summary>写日志到固定路径（桌面 P2P 目录），便于排查。</summary>
    private static void Log(string msg)
    {
        try
        {
            string logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                "P2P", "error.log");
            File.AppendAllText(logPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {msg}\r\n");
        }
        catch { /* 日志写入失败忽略 */ }
    }
}
