using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DeskMe;

internal static class Program
{
    internal static readonly string DataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskMe");
    private static string? stateOverride;
    internal static string StatePath => stateOverride ?? Path.Combine(DataDirectory, "state.json");
    internal static string? DiagnosticsPath;
    [STAThread]
    public static void Main(string[] args)
    {
        Directory.CreateDirectory(DataDirectory);
        int stateIndex=Array.IndexOf(args,"--state");
        if(stateIndex>=0&&stateIndex+1<args.Length)stateOverride=Path.GetFullPath(args[stateIndex+1]);
        if (args.Contains("--probe")) { RunProbe(args); return; }
        if (args.Contains("--self-test")) { NativeSelfTest.Run(args); return; }
        int runtimeCheck=Array.IndexOf(args,"--runtime-check");
        if(runtimeCheck>=0)
        {
            if(stateOverride==null||runtimeCheck+1>=args.Length)throw new ArgumentException("运行检查需要 --state 和报告路径。");
            var checkApp=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var checkPet=new PetWindow {Opacity=0};
            checkApp.MainWindow=checkPet;
            checkPet.Loaded+=async (_,_)=>await RuntimeInteractionCheck.RunAsync(checkPet,Path.GetFullPath(args[runtimeCheck+1]));
            checkApp.Exit+=(_,_)=>checkPet.Cleanup();checkPet.Show();checkApp.Run();return;
        }
        var diagnosticIndex = Array.IndexOf(args, "--diagnostics");
        if (diagnosticIndex >= 0 && diagnosticIndex + 1 < args.Length) DiagnosticsPath = args[diagnosticIndex + 1];
        using var mutex = new Mutex(true, "Local\\DeskMe.PersonalCompanion.v1", out bool first);
        using var reopen = new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\DeskMe.ShowPanel.v1");
        if (!first) { reopen.Set(); return; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            File.AppendAllText(Path.Combine(DataDirectory, "errors.log"), DateTime.Now.ToString("s") + " " + e.Exception + Environment.NewLine);
            e.Handled = true;
        };
        var window = new PetWindow();
        var registration=ThreadPool.RegisterWaitForSingleObject(reopen,(_,_)=>app.Dispatcher.BeginInvoke(window.OpenPanel),null,-1,false);
        app.MainWindow = window;
        app.Exit += (_, _) => {registration.Unregister(null);window.Cleanup();};
        window.Show();
        int exitIndex=Array.IndexOf(args,"--exit-after");
        if(exitIndex>=0&&exitIndex+1<args.Length&&int.TryParse(args[exitIndex+1],out int exitMs))
        {
            var exitTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(Math.Max(500,exitMs))};
            exitTimer.Tick+=(_,_)=>{exitTimer.Stop();app.Shutdown();};exitTimer.Start();
        }
        app.Run();
    }

    private static void RunProbe(string[] args)
    {
        var app = new Application();
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = "桌宠 Windows 联动验证窗口", FontSize = 24, Margin = new Thickness(0,0,0,16) });
        panel.Children.Add(new TextBox { Name="ActivityInput", Text="", Height=80, AcceptsReturn=true, FontSize=18 });
        var window = new Window { Title="DeskMe Integration Probe", Content=panel, Width=700, Height=400, Left=100, Top=120, Background=Brushes.White };
        var controls=new WrapPanel{Margin=new Thickness(0,15,0,0)};
        var move=new Button{Content="移动测试窗口",Padding=new Thickness(14),Margin=new Thickness(0,0,8,0)};
        move.Click+=(_,_)=>{window.Left+=70;window.Top+=40;};controls.Children.Add(move);
        var minimize=new Button{Content="最小化测试窗口",Padding=new Thickness(14),Margin=new Thickness(0,0,8,0)};
        minimize.Click+=(_,_)=>window.WindowState=WindowState.Minimized;controls.Children.Add(minimize);
        var fullscreen=new Button{Content="全屏测试（8秒后恢复）",Padding=new Thickness(14)};
        fullscreen.Click+=(_,_)=>{
            window.WindowStyle=WindowStyle.None;window.ResizeMode=ResizeMode.NoResize;window.WindowState=WindowState.Maximized;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(8)};timer.Tick+=(_,_)=>{timer.Stop();window.WindowState=WindowState.Normal;window.WindowStyle=WindowStyle.SingleBorderWindow;window.ResizeMode=ResizeMode.CanResize;};timer.Start();
        };controls.Children.Add(fullscreen);panel.Children.Add(controls);
        app.MainWindow=window;
        window.Show();
        app.Run();
    }
}
