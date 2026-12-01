using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DeskMe;

public sealed partial class PetWindow : Window
{
    public readonly PetEngine Engine;
    public PetState State => Engine.State;
    private readonly Image sprite = new() { Stretch=Stretch.Uniform, VerticalAlignment=VerticalAlignment.Bottom };
    private readonly TextBlock speech = new() { TextWrapping=TextWrapping.Wrap, FontSize=12, Foreground=Brushes.DarkSlateGray, TextAlignment=TextAlignment.Center };
    private readonly Border balloon;
    private readonly TextBlock effect = new() { FontSize=24, HorizontalAlignment=HorizontalAlignment.Left, VerticalAlignment=VerticalAlignment.Center, IsHitTestVisible=false };
    private readonly Dictionary<string, BitmapSource[]> frames = new();
    private readonly Dictionary<string,HashSet<int>> seenFrames=new();
    private readonly DispatcherTimer animationTimer;
    private readonly DispatcherTimer systemTimer;
    private readonly ActivityMonitor activity = new();
    private readonly MediaMonitor media = new();
    private readonly Random random = new();
    private Forms.NotifyIcon? tray;
    private ControlPanel? panel;
    private nint hwnd, anchor, lastEligible;
    private NativeRect? lastAnchorRect;
    private int frame, blinkPhase=-1;
    private long actionUntil, actionStarted, nextBlink, bubbleUntil, lastKeyboardReaction, lastMouseReaction, lastMediaPoll, lastDiagnostics, lastIdleReaction, lastWindowReaction;
    private long lastKeyCount;
    private string action="idle";
    private bool dragging, disposed, manuallyHidden, wasIdle;
    private NativePoint dragStart, dragOrigin, lastCursor;
    private bool pointerDown;
    private bool pressedHead;
    private double deviceScale=1;
    public string LastSystemEvent {get; private set;}="启动";
    public long FrameChanges {get; private set;}
    public string MediaStatus=>media.Status;
    public string InputStatus=>activity.Status;
    public bool MediaAvailable=>media.Available;
    public bool InputAvailable=>activity.Available;
    public bool IsAttached=>anchor!=0;
    public bool IsManuallyHidden=>manuallyHidden;
    public event Action? Updated;

    public PetWindow()
    {
        bool firstRun=!File.Exists(Program.StatePath);
        Engine=PetEngine.Load(firstRun?Path.Combine(AppContext.BaseDirectory,"Assets","initial-state.json"):Program.StatePath);
        activity.Enabled=State.KeyboardEnabled;
        Title="桌角的我 · 桌宠"; WindowStyle=WindowStyle.None; AllowsTransparency=true;
        Background=Brushes.Transparent; ShowInTaskbar=false; ShowActivated=false; Topmost=true;
        ResizeMode=ResizeMode.NoResize; Focusable=false; WindowStartupLocation=WindowStartupLocation.Manual;
        var layout=new Grid();
        layout.RowDefinitions.Add(new RowDefinition {Height=new GridLength(70)});
        layout.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});
        balloon=new Border {Child=speech,Background=new SolidColorBrush(Color.FromRgb(255,252,245)), BorderBrush=new SolidColorBrush(Color.FromRgb(208,218,202)),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(10,7,10,7),Margin=new Thickness(3,0,3,7),VerticalAlignment=VerticalAlignment.Bottom,Visibility=Visibility.Hidden};
        layout.Children.Add(balloon); Grid.SetRow(sprite,1); layout.Children.Add(sprite);Grid.SetRow(effect,1);layout.Children.Add(effect);
        InitializeBodyEffects(layout);InitializeAffectionEffects(layout);Content=layout;
        Closing+=(_,_)=>Cleanup();
        foreach(string outfit in PetEngine.Outfits.Keys)
        {
            string directory=Path.Combine(AppContext.BaseDirectory,"Assets",outfit);
            var paths=Directory.Exists(directory)?Directory.GetFiles(directory,"frame_*.png").OrderBy(p=>p).ToArray():Array.Empty<string>();
            if(paths.Length<PetAnimations.ExpectedFrameCount)throw new InvalidDataException("动画素材不完整："+outfit);
            frames[outfit]=paths.Select(LoadImage).ToArray();
            seenFrames[outfit]=new();
        }
        ResizePet();sprite.Source=frames[State.Outfit][0];
        sprite.MouseLeftButtonDown+=OnPointerDown;sprite.MouseMove+=OnPointerMove;sprite.MouseLeftButtonUp+=OnPointerUp;
        sprite.LostMouseCapture+=(_,_)=>{if(pointerDown)EndDrag();};
        sprite.MouseRightButtonUp+=(_,_)=>OpenPanel();
        balloon.MouseLeftButtonUp+=(_,_)=>OpenPanel();
        SourceInitialized+=(_,_)=>
        {
            hwnd=new WindowInteropHelper(this).Handle;HwndSource.FromHwnd(hwnd)?.AddHook(NativeWindows.NoActivateWndProc);
            NativeWindows.ConfigurePetWindow(hwnd,State.ClickThrough);deviceScale=NativeWindows.GetDpi(hwnd)/96d;
        };
        Loaded+=async (_,_)=>
        {
            MoveToSavedOrCorner();BuildTray();
            await media.InitializeAsync();
            if(State.WindowFollowEnabled)AttachToRecentWindow();
            React(Engine.LastReaction,false);Save();
            if(firstRun)OpenPanel();
        };
        DpiChanged+=(_,_)=>{deviceScale=NativeWindows.GetDpi(hwnd)/96d;Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(ClampCurrentPosition));};
        animationTimer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(33)};
        animationTimer.Tick+=(_,_)=>Animate();animationTimer.Start();
        systemTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
        systemTimer.Tick+=(_,_)=>PollSystem();systemTimer.Start();
        nextBlink=Environment.TickCount64+2500;
    }

    private static BitmapSource LoadImage(string path)
    {
        var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.UriSource=new Uri(path);bitmap.EndInit();bitmap.Freeze();return bitmap;
    }
    public BitmapSource Preview(string outfit)=>frames[outfit][0];
    public void Send(string type,string? payload=null,bool persist=true)
    {
        if(type is "FOCUS_ON" or "FOCUS_TOGGLE" or "OUTFIT")CancelPlay(true);
        React(Engine.Apply(type,payload),true);if(persist)Save();Updated?.Invoke();
    }
    private void React(PetReaction reaction,bool showText)
    {
        action=reaction.Action;actionStarted=Environment.TickCount64;
        actionUntil=actionStarted+PetAnimations.Duration(action);
        InteractionStatus=reaction.Text;
        RecordPlayEvent(action);
        if(showText&&!State.IsQuiet){speech.Text=reaction.Text;balloon.Visibility=Visibility.Visible;bubbleUntil=Environment.TickCount64+4500;}
        effect.Text=State.IsQuiet?"":reaction.Effect switch {"heart"=>"♡","star"=>"✧",_=>""};
    }
    private void Animate()
    {
        long now=Environment.TickCount64;
        if(!IsVisible)return;
        TickPlay(now);
        if(now>bubbleUntil||State.IsQuiet){balloon.Visibility=Visibility.Hidden;effect.Text="";}
        int next=0;
        if(State.ManualFocus)next=(now/3000%2==0)?0:2;
        else if(dragging)next=PetAnimations.Frame(dragGestures.IsDizzy?"dizzy_air":airPose,now-actionStarted);
        else if(now<actionUntil&&action!="idle")next=PetAnimations.Frame(action,now-actionStarted);
        else if(State.IsPouting)next=16;
        else if(State.Music&&State.MediaEnabled&&!State.SystemQuiet)next=PetAnimations.Frame("dance",now);
        else
        {
            if(now>=nextBlink&&blinkPhase<0){blinkPhase=0;blinkStarted=now;}
            if(blinkPhase>=0){blinkPhase=(int)((now-blinkStarted)/110);next=new[]{1,2,1,0}[Math.Min(3,blinkPhase)];if(blinkPhase>=4){blinkPhase=-1;nextBlink=now+random.Next(3000,6500);}}
        }
        if(frame!=next||!ReferenceEquals(sprite.Source,frames[State.Outfit][next])){frame=next;sprite.Source=frames[State.Outfit][next];FrameChanges++;seenFrames[State.Outfit].Add(next);}
        UpdateBodyEffects(now);
    }

    private void PollSystem()
    {
        if(disposed||hwnd==0)return;
        long now=Environment.TickCount64;
        bool fullscreen=false;
        if(NativeWindows.TryGetForegroundWindow(out var fg))
        {
            fullscreen=fg.IsFullscreen;
            if(fg.CanAttach)lastEligible=fg.Handle;
        }
        bool quiet=State.AutoQuietFullscreen&&fullscreen;
        if(quiet!=State.SystemQuiet)
        {
            var quietReaction=Engine.Apply(quiet?"FULLSCREEN_ON":"FULLSCREEN_OFF");
            LastSystemEvent=quiet?"检测到全屏，暂时收起":"退出全屏，回来陪伴";
            if(quiet){CancelPlay(true);Hide();}else if(!manuallyHidden){Show();NativeWindows.SetTopmostNoActivate(hwnd,true);React(quietReaction,false);}
            Updated?.Invoke();
        }
        if(now-lastMediaPoll>1000)
        {
            lastMediaPoll=now;if(State.MediaEnabled)media.Poll();
            bool playing=State.MediaEnabled&&media.IsPlaying;
            if(playing!=State.Music){LastSystemEvent=playing?"系统播放器开始播放":"系统播放器已暂停";var r=Engine.Apply(playing?"MUSIC_ON":"MUSIC_OFF");if(!IsPlayingInteraction)React(r,true);}
        }
        if(State.WindowFollowEnabled&&anchor!=0&&!dragging&&!State.SystemQuiet&&!IsPlayingInteraction)FollowAnchor(now);
        if(State.KeyboardEnabled&&activity.KeyboardEvents!=lastKeyCount)
        {
            lastKeyCount=activity.KeyboardEvents;
            if(playMode is "counter" or "feint"&&!NativeWindows.IsOwnWindow(NativeWindows.GetForegroundHandle()))CancelPlay(true);
            if(now-lastKeyboardReaction>4500&&!State.IsQuiet&&!IsPlayingInteraction&&!NativeWindows.IsOwnWindow(NativeWindows.GetForegroundHandle()))
            {lastKeyboardReaction=now;LastSystemEvent="检测到键盘活动";Send("TYPING",null,false);}
        }
        if(NativeWindows.TryGetCursor(out var cursor))
        {
            if(State.MouseEnabled&&!State.IsQuiet&&!pointerDown&&!IsPlayingInteraction&&now-lastMouseReaction>8000&&IsVisible)
            {
                Point p=PointFromScreen(new Point(cursor.X,cursor.Y));
                double d=Math.Sqrt(Math.Pow(p.X-ActualWidth/2,2)+Math.Pow(p.Y-(70+State.Size*.35),2));
                if(d<100){double distance=Math.Sqrt(Math.Pow(cursor.X-lastCursor.X,2)+Math.Pow(cursor.Y-lastCursor.Y,2));double speed=lastCursorTick==0?0:distance/deviceScale/Math.Max(.05,(now-lastCursorTick)/1000d);lastMouseReaction=now;LastSystemEvent="鼠标靠近";if(State.PlayEnabled)Play(speed>500?"hover_fast":"hover_still");else Send("POINTER_NEAR",null,false);}
            }
            lastCursor=cursor;lastCursorTick=now;
        }
        if(activity.IdleSeconds>60&&!wasIdle&&!State.IsQuiet&&!IsPlayingInteraction&&now-lastIdleReaction>60000)
        {wasIdle=true;lastIdleReaction=now;LastSystemEvent="离开片刻";Send("IDLE",null,false);}
        if(wasIdle&&activity.IdleSeconds<2){wasIdle=false;if(!IsPlayingInteraction){LastSystemEvent="你回来啦";Send("WAKE",null,false);}}
        if(now-lastDiagnostics>1000){lastDiagnostics=now;WriteDiagnostics();Updated?.Invoke();}
    }

    public void SetFollow(bool enabled)
    {
        CancelPlay(true);
        State.WindowFollowEnabled=enabled;
        if(enabled)AttachToRecentWindow();else{anchor=0;lastAnchorRect=null;}
        Save();Updated?.Invoke();
    }
    private void AttachToRecentWindow()
    {
        if(NativeWindows.TryGetForegroundWindow(out var fg)&&fg.CanAttach)lastEligible=fg.Handle;
        if(lastEligible!=0&&NativeWindows.TryGetWindowSnapshot(lastEligible,out var target)&&target.CanAttach)
        {anchor=lastEligible;lastAnchorRect=null;FollowAnchor(Environment.TickCount64);LastSystemEvent="已贴靠选中的窗口";}
        else{State.WindowFollowEnabled=false;React(new("look","先点一下想贴靠的窗口，再从托盘打开设置。"),true);}
    }
    private void FollowAnchor(long now)
    {
        if(!NativeWindows.TryGetWindowSnapshot(anchor,out var target)||!target.IsVisible||target.IsMinimized)
        {
            anchor=0;State.WindowFollowEnabled=false;lastAnchorRect=null;MoveToCorner();Send("WINDOW_MINIMIZE");LastSystemEvent="目标窗口已收起，回到桌角";return;
        }
        if(target.IsFullscreen||target.IsCloaked)return;
        int width=(int)Math.Round(ActualWidth*deviceScale),height=(int)Math.Round(ActualHeight*deviceScale);
        int x=target.Bounds.Right-width-24;
        int y=target.Bounds.Top-height+10;
        if(y<target.WorkArea.Top)y=target.Bounds.Bottom-height-16;
        MoveClamped(x,y,target.WorkArea);
        if(lastAnchorRect.HasValue&&lastAnchorRect.Value!=target.Bounds&&now-lastWindowReaction>3000)
        {lastWindowReaction=now;LastSystemEvent="窗口移动，跟着挪一挪";Send("WINDOW_MOVE",null,false);}
        lastAnchorRect=target.Bounds;
    }

    private void OnPointerDown(object sender,MouseButtonEventArgs e)
    {
        if(!NativeWindows.TryGetCursor(out dragStart))return;
        var contact=e.GetPosition(sprite);
        pressedHead=contact.Y<sprite.ActualHeight*.52;
        kissOnRelease=IsFaceDoubleTap(contact,new Size(sprite.ActualWidth,sprite.ActualHeight),e.ClickCount);
        pointerDownAt=Environment.TickCount64;lastHeldPat=0;heldPat=false;
        var origin=PointToScreen(new Point(0,0));dragOrigin=new((int)origin.X,(int)origin.Y);pointerDown=true;dragging=false;sprite.CaptureMouse();e.Handled=true;
    }
    private void OnPointerMove(object sender,MouseEventArgs e)
    {
        if(!pointerDown||!NativeWindows.TryGetCursor(out var point))return;
        ProcessPointerMove(point,Environment.TickCount64);
    }
    private void ProcessPointerMove(NativePoint point,long now)
    {
        if(!pointerDown)return;
        int dx=point.X-dragStart.X,dy=point.Y-dragStart.Y;
        if(!dragging&&Math.Sqrt(dx*(double)dx+dy*(double)dy)>8*deviceScale)
        {
            // A held hug can move the window before the pointer starts dragging.
            // Continue from that position instead of jumping to the old origin.
            if(heldPat&&!pressedHead)
            {var current=PointToScreen(new Point());dragOrigin=new((int)current.X-dx,(int)current.Y-dy);}
            BeginDirectDrag(point,now);dragging=true;State.WindowFollowEnabled=false;anchor=0;Send("DRAG_START",null,false);
        }
        if(dragging){TrackDragGesture(point,now);MoveClamped(dragOrigin.X+dx,dragOrigin.Y+dy,NativeWindows.GetMonitorArea(point).WorkArea);}
    }
    private void OnPointerUp(object sender,MouseButtonEventArgs e)
    {
        if(!pointerDown)return;bool moved=dragging;bool stroked=heldPat;bool kiss=kissOnRelease;EndDrag();
        if(!moved&&!stroked)
        {
            Play(kiss?"kiss":pressedHead?"headpat":"poke");
        }
        e.Handled=true;
    }
    private void EndDrag()
    {
        bool moved=dragging;
        if(!moved&&playMode!="none"&&!(heldPat&&!pressedHead))motionStarted+=Environment.TickCount64-Math.Max(pointerDownAt,motionStarted);
        pointerDown=false;dragging=false;kissOnRelease=false;sprite.ReleaseMouseCapture();
        if(moved){ClampCurrentPosition();SavePosition();CompleteDirectDrag(Environment.TickCount64);Save();}
    }
    public void ResizePet()
    {
        CancelPlay(true);
        State.Size=Math.Clamp(State.Size,150,330);Width=Math.Max(180,State.Size*.82);Height=State.Size+70;
        sprite.Height=State.Size;
        if(hwnd!=0)Dispatcher.BeginInvoke(()=>{if(State.WindowFollowEnabled)FollowAnchor(Environment.TickCount64);else MoveToSavedOrCorner();});
    }
    private void MoveToSavedOrCorner()
    {
        if(hwnd==0)return;
        if(State.X.HasValue&&State.Y.HasValue)
        {var p=new NativePoint((int)State.X.Value,(int)State.Y.Value);MoveClamped(p.X,p.Y,NativeWindows.GetMonitorArea(p).WorkArea);}
        else MoveToCorner();
    }
    public void MoveToCorner()
    {
        CancelPlay(true);
        var monitor=NativeWindows.GetMonitorArea(hwnd);MoveClamped(monitor.WorkArea.Right-(int)(ActualWidth*deviceScale)-45,monitor.WorkArea.Bottom-(int)(ActualHeight*deviceScale)-6,monitor.WorkArea);SavePosition();
    }
    private void MoveClamped(int x,int y,NativeRect work)
    {
        int width=(int)Math.Ceiling(ActualWidth*deviceScale),height=(int)Math.Ceiling(ActualHeight*deviceScale);
        x=Math.Clamp(x,work.Left,Math.Max(work.Left,work.Right-width));y=Math.Clamp(y,work.Top,Math.Max(work.Top,work.Bottom-height));NativeWindows.MoveNoActivate(hwnd,x,y);
    }
    private void SavePosition(){if(hwnd==0||PresentationSource.FromVisual(this)==null)return;var p=PointToScreen(new Point());State.X=p.X;State.Y=p.Y;}
    private void ClampCurrentPosition(){if(hwnd==0)return;deviceScale=NativeWindows.GetDpi(hwnd)/96d;var p=PointToScreen(new Point());MoveClamped((int)p.X,(int)p.Y,NativeWindows.GetMonitorArea(hwnd).WorkArea);}
    public void Save(){Engine.Save(Program.StatePath);}
    public void ApplySettings(){NativeWindows.ConfigurePetWindow(hwnd,State.ClickThrough);activity.Enabled=State.KeyboardEnabled;if(!State.PlayEnabled)CancelPlay(true);if(!State.MediaEnabled&&State.Music)Send("MUSIC_OFF");Save();Updated?.Invoke();}
    public void ToggleHidden(){manuallyHidden=!manuallyHidden;if(manuallyHidden||State.SystemQuiet){CancelPlay(true);Hide();}else{Show();NativeWindows.SetTopmostNoActivate(hwnd,true);}Updated?.Invoke();}
    public void OpenPanel(){if(panel==null){panel=new ControlPanel(this);panel.Closed+=(_,_)=>panel=null;}panel.Show();panel.Activate();}
    private void BuildTray()
    {
        string iconPath=Path.Combine(AppContext.BaseDirectory,"Assets","deskme.ico");
        tray=new Forms.NotifyIcon{Icon=File.Exists(iconPath)?new System.Drawing.Icon(iconPath):System.Drawing.SystemIcons.Information,Text="桌角的我 · 双击打开衣橱",Visible=true};
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("打开桌宠面板",null,(_,_)=>Dispatcher.Invoke(OpenPanel));
        menu.Items.Add("显示 / 暂时收起",null,(_,_)=>Dispatcher.Invoke(ToggleHidden));
        menu.Items.Add("专注 / 恢复陪伴",null,(_,_)=>Dispatcher.Invoke(()=>Send("FOCUS_TOGGLE")));
        menu.Items.Add("回到桌角",null,(_,_)=>Dispatcher.Invoke(()=>{SetFollow(false);MoveToCorner();Save();}));
        menu.Items.Add("退出桌宠",null,(_,_)=>Dispatcher.Invoke(()=>Application.Current.Shutdown()));
        tray.ContextMenuStrip=menu;tray.DoubleClick+=(_,_)=>Dispatcher.Invoke(OpenPanel);
    }
    private void WriteDiagnostics()
    {
        if(Program.DiagnosticsPath==null)return;
        try{
            File.WriteAllText(Program.DiagnosticsPath,JsonSerializer.Serialize(new{Pid=Environment.ProcessId,State.Outfit,State.Music,State.ManualFocus,State.SystemQuiet,State.PlayEnabled,State.IsPouting,State.WindowFollowEnabled,Attached=anchor!=0,Anchor=anchor.ToInt64(),LastSystemEvent,InteractionStatus,Mood=tease.Mood,KeyboardEvents=activity.KeyboardEvents,InputAvailable=activity.Available,MediaAvailable=media.Available,media.IsPlaying,Frame=frame,FrameChanges,SeenFrames=seenFrames.ToDictionary(k=>k.Key,v=>v.Value.Order().ToArray()),Visible=IsVisible,Action=action,PlayMode=playMode,PlayEvents=playEvents,Location=PointToScreen(new Point()),AssetCounts=frames.ToDictionary(k=>k.Key,v=>v.Value.Length)},new JsonSerializerOptions{WriteIndented=true}));
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public void Cleanup()
    {
        if(disposed)return;disposed=true;CancelPlay(true);SavePosition();Save();animationTimer.Stop();systemTimer.Stop();activity.Dispose();media.Dispose();tray?.Dispose();
    }
}
