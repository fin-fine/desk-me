using System;
using System.Collections.Generic;
using System.Windows;

namespace DeskMe;

public sealed partial class PetWindow
{
    private readonly TeaseBrain tease=new();
    private long blinkStarted,interactionUntil,motionStarted,pointerDownAt,lastHeldPat,lastCursorTick;
    private bool heldPat,hasPlayHome;
    private string playMode="none";
    private NativePoint playHome;
    private double motionFromX,motionFromY,motionTargetX,motionDuration;
    private readonly Queue<object> playEvents=new();
    public string InteractionStatus {get;private set;}="在这里陪你。";
    private bool IsPlayingInteraction=>dragging||pointerDown||landingPhase!="none"||playMode!="none"||tease.PendingFollowup is not null||Environment.TickCount64<interactionUntil;

    private void RecordPlayEvent(string name)
    {
        if(Program.DiagnosticsPath==null)return;
        playEvents.Enqueue(new {Action=name,Tick=Environment.TickCount64});
        while(playEvents.Count>40)playEvents.Dequeue();
    }

    public void Play(string gesture)
    {
        if(disposed||State.IsQuiet)return;
        if(dragging&&gesture is "kiss" or "hug" or "cheek" or "heart")return;
        if(manuallyHidden){manuallyHidden=false;Show();NativeWindows.SetTopmostNoActivate(hwnd,true);}
        long now=Environment.TickCount64;
        if(TryLandingTouch(gesture,now)){Save();return;}
        var response=tease.Handle(gesture,now);
        State.IsPouting=tease.IsPouting;
        lastMouseReaction=now;
        if(response is null)return;
        ApplyPlayResponse(response,now);
        Save();
    }

    private void ApplyPlayResponse(TeaseResponse response,long now)
    {
        var location=PointToScreen(new Point());
        if(!hasPlayHome){playHome=new((int)location.X,(int)location.Y);hasPlayHome=true;}
        motionFromX=location.X;motionFromY=location.Y;
        motionStarted=now;motionDuration=Math.Max(450,response.DurationMs);
        playMode=response.Movement;
        if(playMode=="none"&&Math.Abs(motionFromX-playHome.X)+Math.Abs(motionFromY-playHome.Y)>1)playMode="return";
        if(playMode=="none")hasPlayHome=false;
        int toward=NativeWindows.TryGetCursor(out var cursor)&&cursor.X<location.X+ActualWidth*deviceScale/2?-1:1;
        affectionDirection=toward;
        double distance=response.Movement switch {"dodge"=>58,"feint"=>38,"counter"=>42,"nuzzle"=>12,"cuddle"=>20,_=>0};
        int direction=response.Movement is "dodge" or "feint"?-toward:toward;
        var work=NativeWindows.GetMonitorArea(hwnd).WorkArea;
        double maxX=Math.Max(work.Left,work.Right-ActualWidth*deviceScale);
        motionTargetX=Math.Clamp(playHome.X+direction*distance*deviceScale,work.Left,maxX);
        if(response.Movement is "dodge" or "feint"&&Math.Abs(motionTargetX-playHome.X)<distance*deviceScale*.35)
            motionTargetX=Math.Clamp(playHome.X-direction*distance*deviceScale,work.Left,maxX);
        var reaction=new PetReaction(response.Action,response.Text,response.Effect);
        Engine.RememberInteraction(reaction);React(reaction,true);
        actionUntil=interactionUntil=now+response.DurationMs;
        State.IsPouting=tease.IsPouting;
        InteractionStatus=response.Text;LastSystemEvent="逗她玩";Updated?.Invoke();
    }

    private void TickPlay(long now)
    {
        if(State.IsQuiet)return;
        if(dragging){TickDirectDrag(now);return;}
        if(pointerDown)
        {
            HandleHeldContact(now);
            if(pressedHead||!heldPat)return;
        }
        if(TickLanding(now))return;
        var followup=tease.Tick(now);
        State.IsPouting=tease.IsPouting;
        if(followup is not null)ApplyPlayResponse(followup,now);
        if(playMode=="none")return;
        double t=Math.Clamp((now-motionStarted)/motionDuration,0,1);
        double x;
        if(playMode=="return")x=Lerp(motionFromX,playHome.X,Ease(Math.Min(1,t*motionDuration/500)));
        else if(playMode=="feint")
        {
            double fake=motionFromX-(motionTargetX-motionFromX)*.38;
            x=t<.22?Lerp(motionFromX,fake,Ease(t/.22)):
                t<.50?Lerp(fake,motionTargetX,Ease((t-.22)/.28)):
                t<.67?motionTargetX:Lerp(motionTargetX,playHome.X,Ease((t-.67)/.33));
        }
        else if(playMode=="counter")
        {
            double prepare=motionFromX-(motionTargetX-motionFromX)*.15;
            x=t<.18?Lerp(motionFromX,prepare,Ease(t/.18)):
                t<.40?Lerp(prepare,motionTargetX,Ease((t-.18)/.22)):
                t<.64?motionTargetX:Lerp(motionTargetX,playHome.X,Ease((t-.64)/.36));
        }
        else x=t<.30?Lerp(motionFromX,motionTargetX,Ease(t/.30)):
            t<.62?motionTargetX:Lerp(motionTargetX,playHome.X,Ease((t-.62)/.38));
        double y=Lerp(motionFromY,playHome.Y,Ease(t));
        MoveClamped((int)Math.Round(x),(int)Math.Round(y),NativeWindows.GetMonitorArea(hwnd).WorkArea);
        if(t>=1){playMode="none";hasPlayHome=false;}
    }
    private static double Ease(double t){t=Math.Clamp(t,0,1);return t*t*(3-2*t);}
    private static double Lerp(double a,double b,double t)=>a+(b-a)*t;

    private void BeginDirectDrag(NativePoint cursor,long now)
    {
        tease.Reset(Environment.TickCount64);State.IsPouting=false;
        playMode="none";hasPlayHome=false;interactionUntil=0;
        StartDragGesture(cursor,now);
    }
    private void CancelPlay(bool returnToOrigin)
    {
        pointerDown=false;dragging=false;heldPat=false;
        if(sprite.IsMouseCaptured)sprite.ReleaseMouseCapture();
        ResetDragPlay();
        if(hasPlayHome&&returnToOrigin&&hwnd!=0&&PresentationSource.FromVisual(this)!=null)
            MoveClamped(playHome.X,playHome.Y,NativeWindows.GetMonitorArea(hwnd).WorkArea);
        tease.Reset(Environment.TickCount64);State.IsPouting=false;
        hasPlayHome=false;playMode="none";interactionUntil=0;action="idle";actionUntil=0;
        effect.Text="";balloon.Visibility=Visibility.Hidden;InteractionStatus="在这里陪你。";
    }
}
