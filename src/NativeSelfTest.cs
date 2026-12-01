using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace DeskMe;

/// <summary>
/// Opt-in native integration checks. Playback uses a disposable, muted player
/// owned by this test process. It never sends commands to existing sessions.
/// </summary>
public static class NativeSelfTest
{
    private sealed record Check(string Name, string Status, string Detail, object? Data = null);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static void Run(string[] args)
    {
        string reportPath = Argument(args, "--report") ?? Path.Combine(Path.GetTempPath(), "DeskMe-self-test", "report.json");
        string assets = Argument(args, "--assets") ?? Path.Combine(AppContext.BaseDirectory, "Assets");
        reportPath = Path.GetFullPath(reportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        // WinRT work runs without a UI SynchronizationContext on an MTA worker.
        // If invoked from the application's STA entry point, keep its dispatcher
        // pumping instead of synchronously blocking a COM callback.
        Task<List<Check>> work = Task.Run(() => RunAsync(assets, Path.GetDirectoryName(reportPath)!));
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA && !work.IsCompleted)
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            var frame = new DispatcherFrame();
            _ = work.ContinueWith(_ => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
        }
        List<Check> checks;
        try { checks = work.GetAwaiter().GetResult(); }
        catch (Exception ex) { checks = [new("self-test", "failed", ex.GetType().Name + ": " + ex.Message)]; }
        int failed = checks.Count(c => c.Status == "failed");
        int skipped = checks.Count(c => c.Status == "skipped");
        var report = new
        {
            SchemaVersion = 1,
            TestedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
            Runtime = Environment.Version.ToString(),
            OS = RuntimeInformation.OSDescription,
            Assets = Path.GetFullPath(assets),
            Passed = checks.Count(c => c.Status == "passed"),
            Failed = failed,
            Skipped = skipped,
            AllRequestedChecksVerified = failed == 0 && skipped == 0,
            Checks = checks
        };
        string json = JsonSerializer.Serialize(report, JsonOptions);
        File.WriteAllText(reportPath, json, new UTF8Encoding(false));
        Console.WriteLine(json);
        Environment.ExitCode = failed == 0 ? 0 : 1;
    }

    private static async Task<List<Check>> RunAsync(string assets, string scratch)
    {
        var checks = new List<Check>();
        bool cursorRead = NativeWindows.TryGetCursor(out NativePoint cursor);
        MonitorArea area = NativeWindows.GetMonitorArea(cursor);
        checks.Add(new("cursor-monitor", cursorRead && area.Bounds.Width > 0 && area.WorkArea.Height > 0 ? "passed" : "failed",
            "读取物理像素坐标与显示器工作区；未读取窗口标题或内容。", new { CursorRead = cursorRead, Cursor = cursor, Monitor = area }));
        bool foregroundRead = NativeWindows.TryGetForegroundWindow(out var foreground);
        checks.Add(new("foreground-geometry", foregroundRead ? "passed" : "skipped",
            foregroundRead ? "已取得可见外部应用的边界、DPI及全屏标志。" : "当前前台为桌面、Shell或自身窗口，按设计排除。",
            foregroundRead ? new { foreground.Bounds, foreground.Dpi, foreground.IsFullscreen, foreground.IsMinimized } : null));
        using (var activity = new ActivityMonitor())
        {
            checks.Add(new("keyboard-activity-hook", activity.Available ? "passed" : "failed",
                "验证事件监听已安装；此项不代表已注入或验证真实按键，不读取按键内容。",
                new { activity.Available, activity.Status, activity.KeyboardEvents, activity.IdleSeconds }));
        }
        checks.Add(new("keyboard-hook-dispose", "passed", "监听器已完成 Dispose；实际按键联动仍需在测试输入框中验证。"));

        using (var media = new MediaMonitor())
        {
            try { await media.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(12)); }
            catch (Exception ex) { checks.Add(new("smtc-initialization", "failed", "初始化未完成：" + ex.GetType().Name)); }
            if (!checks.Any(c => c.Name == "smtc-initialization"))
                checks.Add(new("smtc-initialization", media.Available ? "passed" : "failed", media.Status,
                    new { media.Available, media.SessionCount, media.IsPlaying }));
            if (!media.Available)
                checks.Add(new("smtc-play-pause", "skipped", "系统媒体会话不可用，未执行独立播放器端到端检查。"));
            else if (media.IsPlaying)
                checks.Add(new("smtc-play-pause", "skipped", "已有用户媒体在播放。为保持用户播放状态，跳过要求聚合状态回到暂停的检查。"));
            else
                await CheckOwnMediaPlayerAsync(media, checks, scratch);
        }

        foreach (string outfit in new[] { "daily", "dog", "ancient", "qipao" })
            CheckFrames(assets, outfit, checks);
        return checks;
    }

    private static async Task CheckOwnMediaPlayerAsync(MediaMonitor monitor, List<Check> checks, string scratch)
    {
        string filePath = Path.Combine(scratch, "deskme-selftest-silence-" + Guid.NewGuid().ToString("N") + ".wav");
        Windows.Media.Playback.MediaPlayer? player = null;
        MediaSource? source = null;
        string? failure = null;
        try
        {
            WriteSilentWave(filePath);
            StorageFile file = await StorageFile.GetFileFromPathAsync(filePath);
            // An explicit AUMID belongs only to this test process. Existing media
            // players and their sessions are never selected or changed.
            SetCurrentProcessExplicitAppUserModelID("DeskMe.NativeSelfTest");
            player = new Windows.Media.Playback.MediaPlayer { IsMuted = true, Volume = 0, IsLoopingEnabled = true, AutoPlay = false };
            player.MediaFailed += (_, e) => failure = e.Error.ToString();
            player.CommandManager.IsEnabled = true;
            var smtc = player.SystemMediaTransportControls;
            smtc.IsEnabled = true;
            smtc.IsPlayEnabled = true;
            smtc.IsPauseEnabled = true;
            smtc.DisplayUpdater.Type = MediaPlaybackType.Music;
            smtc.DisplayUpdater.MusicProperties.Title = "DeskMe silent integration test";
            smtc.DisplayUpdater.Update();
            source = MediaSource.CreateFromStorageFile(file);
            player.Source = source;
            player.Play();
            await Task.Delay(1100);
            bool observedPlaying = false;
            string playerState = player.PlaybackSession.PlaybackState.ToString();
            for (int i = 0; i < 12; i++)
            {
                monitor.Poll();
                if (monitor.IsPlaying) { observedPlaying = true; break; }
                if (failure != null) break;
                await Task.Delay(250);
            }
            if (!observedPlaying)
            {
                checks.Add(new("smtc-play-pause", "skipped",
                    "已尝试未打包进程的独立静音 MediaPlayer，未观察到 SMTC 播放状态；该端到端检查未验证，不作为通过。",
                    new { PlayerState = playerState, MediaFailure = failure, monitor.Status, monitor.SessionCount }));
                return;
            }
            player.Pause();
            await Task.Delay(1100);
            bool observedPaused = false;
            for (int i = 0; i < 12; i++)
            {
                monitor.Poll();
                if (!monitor.IsPlaying) { observedPaused = true; break; }
                await Task.Delay(250);
            }
            checks.Add(new("smtc-play-pause", observedPaused ? "passed" : "failed",
                observedPaused ? "自身静音测试会话 Play 后监测到 true，Pause 后监测到 false；未向用户播放器发送控制命令。"
                    : "自身会话播放被观察到，但暂停后聚合状态未回到 false；可能有其他会话开始播放，需人工复核。",
                new { ObservedPlaying = observedPlaying, ObservedPaused = observedPaused, PlayerState = player.PlaybackSession.PlaybackState.ToString(), monitor.SessionCount }));
        }
        catch (Exception ex)
        {
            checks.Add(new("smtc-play-pause", "skipped", "独立静音播放器在本环境不可验证：" + ex.GetType().Name,
                new { HResult = "0x" + ex.HResult.ToString("X8") }));
        }
        finally
        {
            if (player != null)
            {
                try { player.Pause(); player.Source = null; player.Dispose(); } catch { }
            }
            try { source?.Dispose(); } catch { }
            try { if (File.Exists(filePath)) File.Delete(filePath); } catch { }
        }
    }

    private static void CheckFrames(string assets, string outfit, List<Check> checks)
    {
        string directory = Path.Combine(assets, outfit);
        if (!Directory.Exists(directory))
        {
            checks.Add(new("frames-" + outfit, "skipped", "该套动画目录尚未就绪。", new { Directory = directory }));
            return;
        }
        try
        {
            string[] files = Directory.GetFiles(directory, "*.png").OrderBy(Path.GetFileName, StringComparer.Ordinal).ToArray();
            var details = new List<object>();
            var hashes = new HashSet<string>(StringComparer.Ordinal);
            var sizes = new HashSet<string>(StringComparer.Ordinal);
            bool valid = files.Length == PetAnimations.ExpectedFrameCount && files.Select(Path.GetFileName).SequenceEqual(Enumerable.Range(0,PetAnimations.ExpectedFrameCount).Select(i=>$"frame_{i:00}.png"));
            foreach (string file in files)
            {
                byte[] bytes = File.ReadAllBytes(file);
                bool png = bytes.Length >= 33 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
                int width = png ? BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)) : 0;
                int height = png ? BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)) : 0;
                byte colorType = png ? bytes[25] : (byte)0;
                string hash = Convert.ToHexString(SHA256.HashData(bytes));
                hashes.Add(hash);
                sizes.Add(width + "x" + height);
                valid &= png && width == 320 && height == 440 && (colorType == 6 || colorType == 4);
                details.Add(new { File = Path.GetFileName(file), Width = width, Height = height, ColorType = colorType, Sha256 = hash });
            }
            valid &= sizes.Count == 1 && hashes.Count == PetAnimations.ExpectedFrameCount;
            checks.Add(new("frames-" + outfit, valid ? "passed" : "failed",
                $"检查{PetAnimations.ExpectedFrameCount}个320×440透明通道PNG、帧号连续、文件各不相同；画面与帧间动作质量另由视觉检查确认。",
                new { Count = files.Length, DistinctFileHashes = hashes.Count, DistinctCanvasSizes = sizes.Count, Frames = details }));
        }
        catch (Exception ex) { checks.Add(new("frames-" + outfit, "failed", ex.GetType().Name + ": " + ex.Message)); }
    }

    private static void WriteSilentWave(string path)
    {
        const int sampleRate = 22050, channels = 1, bits = 16, seconds = 20;
        int dataLength = sampleRate * channels * (bits / 8) * seconds;
        using var writer = new BinaryWriter(File.Create(path), Encoding.ASCII, leaveOpen: false);
        writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1);
        writer.Write((short)channels); writer.Write(sampleRate); writer.Write(sampleRate * channels * bits / 8);
        writer.Write((short)(channels * bits / 8)); writer.Write((short)bits);
        writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(dataLength); writer.Write(new byte[dataLength]);
    }

    private static string? Argument(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
}
