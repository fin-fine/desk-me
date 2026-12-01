using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskMe;

// Opt-in isolated runtime checks. Calls the pet's gesture entry points and real
// dispatcher, without sending OS input or activating a user's application.
internal static class RuntimeAffectionCheck
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Read<T>(PetWindow pet,string name) => (T)pet.GetType().GetField(name,Fields)!.GetValue(pet)!;
    private static void Set(PetWindow pet,string name,object value) => pet.GetType().GetField(name,Fields)!.SetValue(pet,value);
    private static object? Call(PetWindow pet,string name,params object[] args) => pet.GetType().GetMethod(name,Fields)!.Invoke(pet,args);
    private static void Reset(PetWindow pet) { pet.Send("FOCUS_ON",persist:false); pet.Send("FOCUS_OFF",persist:false); }
    private static bool HeartsVisible(PetWindow pet) => Read<Canvas>(pet,"loveEffects").Visibility==Visibility.Visible;
    private static bool InteractionCleared(PetWindow pet) => Read<TeaseBrain>(pet,"tease").PendingFollowup is null &&
        Read<string>(pet,"playMode")=="none" && !Read<bool>(pet,"hasPlayHome") &&
        Read<long>(pet,"interactionUntil")<=Environment.TickCount64 && !Read<bool>(pet,"pointerDown") &&
        !Read<bool>(pet,"dragging") && Read<string>(pet,"landingPhase")=="none" && !HeartsVisible(pet);
    private static bool Settled(PetWindow pet) => InteractionCleared(pet) &&
        Read<long>(pet,"actionUntil")<=Environment.TickCount64;
    private static object Snapshot(PetWindow pet) => new {
        Action=Read<string>(pet,"action"), Frame=Read<int>(pet,"frame"),
        Mood=Read<TeaseBrain>(pet,"tease").Mood,
        Pending=Read<TeaseBrain>(pet,"tease").PendingFollowup?.Action,
        Hearts=HeartsVisible(pet), Movement=Read<string>(pet,"playMode"),
        Landing=Read<string>(pet,"landingPhase"), HasHome=Read<bool>(pet,"hasPlayHome"),
        ActionRemainingMs=Math.Max(0,Read<long>(pet,"actionUntil")-Environment.TickCount64),
        InteractionRemainingMs=Math.Max(0,Read<long>(pet,"interactionUntil")-Environment.TickCount64)
    };
    private static async Task<bool> WaitFor(Func<bool> predicate,int timeoutMs)
    {
        long until=Environment.TickCount64+timeoutMs;
        do { if(predicate())return true;await Task.Delay(40); } while(Environment.TickCount64<until);
        return predicate();
    }

    private static NativePoint StartDrag(PetWindow pet)
    {
        long now=Environment.TickCount64;
        var position=pet.PointToScreen(new Point());
        var cursor=new NativePoint((int)position.X,(int)position.Y);
        Call(pet,"BeginDirectDrag",cursor,now);
        Set(pet,"dragging",true);Set(pet,"pointerDown",true);Set(pet,"pressedHead",false);
        Set(pet,"pointerDownAt",now);pet.Send("DRAG_START",persist:false);
        return cursor;
    }
    private static async Task MakeDizzy(PetWindow pet)
    {
        var start=StartDrag(pet);double scale=Read<double>(pet,"deviceScale");
        foreach(int offset in new[]{90,-90,90,-90,90,-90})
        {
            await Task.Delay(120);
            Call(pet,"TrackDragGesture",new NativePoint(start.X+(int)Math.Round(offset*scale),start.Y),Environment.TickCount64);
        }
        Call(pet,"EndDrag");await Task.Delay(60);
    }

    private static async Task CheckHeldHugToDrag(PetWindow pet,Action<string,bool,object> check)
    {
        Reset(pet);
        var original=pet.PointToScreen(new Point());
        double scale=Read<double>(pet,"deviceScale");
        var area=NativeWindows.GetMonitorArea(Read<nint>(pet,"hwnd")).WorkArea;
        // Leave room on either side so work-area clamping cannot hide a jump.
        Call(pet,"MoveClamped",area.Left+(int)((area.Width-pet.ActualWidth*scale)/2),
            area.Top+(int)((area.Height-pet.ActualHeight*scale)/2),area);
        var holdOrigin=pet.PointToScreen(new Point());
        var cursor=new NativePoint((int)(holdOrigin.X+pet.ActualWidth*scale/2),
            (int)(holdOrigin.Y+(70+pet.State.Size*.65)*scale));
        long now=Environment.TickCount64;
        Set(pet,"dragStart",cursor);Set(pet,"dragOrigin",new NativePoint((int)holdOrigin.X,(int)holdOrigin.Y));
        Set(pet,"pointerDown",true);Set(pet,"dragging",false);Set(pet,"pressedHead",false);
        Set(pet,"heldPat",false);Set(pet,"pointerDownAt",now-700);
        bool triggered=(bool)Call(pet,"HandleHeldContact",now)!;
        bool cuddled=await WaitFor(()=>Read<string>(pet,"action")=="hug" &&
            Math.Abs(pet.PointToScreen(new Point()).X-holdOrigin.X)>=8*scale,2700);
        var before=pet.PointToScreen(new Point());
        var dragCursor=new NativePoint(cursor.X+(int)Math.Ceiling(12*scale),cursor.Y);
        Call(pet,"ProcessPointerMove",dragCursor,Environment.TickCount64);
        var after=pet.PointToScreen(new Point());
        check("held_cuddle_transitions_to_drag_without_jump",triggered && cuddled &&
            Read<bool>(pet,"dragging") && (after-before).Length<=1.5 && !HeartsVisible(pet) &&
            Read<TeaseBrain>(pet,"tease").PendingFollowup is null,
            new { Triggered=triggered,Cuddled=cuddled,HoldOrigin=holdOrigin,Before=before,After=after,State=Snapshot(pet) });
        int dx=(int)Math.Round(18*scale),dy=(int)Math.Round(4*scale);
        Call(pet,"ProcessPointerMove",new NativePoint(dragCursor.X+dx,dragCursor.Y+dy),Environment.TickCount64);
        var followed=pet.PointToScreen(new Point());
        check("drag_after_held_cuddle_follows_pointer_delta",cuddled &&
            Math.Abs(followed.X-after.X-dx)<=1.5 && Math.Abs(followed.Y-after.Y-dy)<=1.5,
            new { Before=after,After=followed,ExpectedDelta=new NativePoint(dx,dy) });
        Call(pet,"EndDrag");Reset(pet);
        Call(pet,"MoveClamped",(int)original.X,(int)original.Y,area);
    }

    internal static async Task RunAsync(PetWindow pet,string reportPath,Action<string,bool,object> check)
    {
        Reset(pet);pet.Send("OUTFIT","qipao",false);Reset(pet);
        var loaded=Read<Dictionary<string,BitmapSource[]>>(pet,"frames");
        check("affection_all_outfits_have_32_frames",loaded.Count==4 && loaded.Values.All(v=>v.Length==32),
            loaded.ToDictionary(pair=>pair.Key,pair=>pair.Value.Length));

        pet.Play("kiss");
        long firstStart=Read<long>(pet,"actionStarted"),firstEnd=Read<long>(pet,"actionUntil");
        long? firstFollowup=Read<TeaseBrain>(pet,"tease").PendingFollowup?.DueAt;
        await Task.Delay(60);pet.Play("kiss");await Task.Delay(70);pet.Play("kiss");
        check("rapid_kiss_contact_does_not_restart_or_extend",Read<string>(pet,"action")=="kiss" &&
            Read<long>(pet,"actionStarted")==firstStart && Read<long>(pet,"actionUntil")==firstEnd &&
            Read<TeaseBrain>(pet,"tease").PendingFollowup?.DueAt==firstFollowup,Snapshot(pet));
        bool kissDrawn=await WaitFor(()=>Read<int>(pet,"frame") is 24 or 25 && HeartsVisible(pet),700);
        check("kiss_uses_new_pose_and_live_hearts",kissDrawn,Snapshot(pet));
        bool shy=await WaitFor(()=>Read<string>(pet,"action")=="kiss_shy" && Read<int>(pet,"frame")==26,2000);
        check("kiss_continues_to_drawn_shy_reaction",shy,Snapshot(pet));
        bool ended=await WaitFor(()=>Settled(pet),3500);
        check("kiss_chain_returns_to_rest",ended,Snapshot(pet));

        Reset(pet);pet.Play("hug");
        bool arms=await WaitFor(()=>Read<string>(pet,"action")=="hug_open" && Read<int>(pet,"frame")==27,850);
        check("hug_starts_with_open_arms",arms,Snapshot(pet));
        bool hugged=await WaitFor(()=>Read<string>(pet,"action")=="hug" && Read<int>(pet,"frame")==28,2100);
        check("open_arms_continue_to_hug",hugged,Snapshot(pet));
        Reset(pet);pet.Play("cheek");
        bool cheek=await WaitFor(()=>Read<int>(pet,"frame")==29,1100);
        check("cheek_gesture_draws_leaning_pose",cheek && Read<string>(pet,"action")=="cheek",Snapshot(pet));

        Reset(pet);pet.Play("heart");
        bool firstHeart=await WaitFor(()=>Read<int>(pet,"frame") is 30 or 31,900);
        string heartAction=Read<string>(pet,"action");
        await WaitFor(()=>Settled(pet),3500);
        pet.Play("heart");
        bool secondHeart=await WaitFor(()=>Read<int>(pet,"frame") is 30 or 31,900);
        check("heart_gesture_rotates_drawn_variants",firstHeart && secondHeart && Read<string>(pet,"action")!=heartAction,
            new { First=heartAction, Second=Snapshot(pet) });

        pet.Send("FOCUS_ON",persist:false);await Task.Delay(80);
        long focusStarted=Read<long>(pet,"actionStarted");
        pet.Play("kiss");pet.Play("hug");
        // Entering focus legitimately starts the 200 ms idle clip. Check that
        // interaction state was cancelled and new contacts cannot replace it.
        check("focus_cancels_and_blocks_affection",pet.State.IsQuiet && pet.State.ManualFocus &&
            InteractionCleared(pet) && Read<string>(pet,"action")=="idle" &&
            Read<long>(pet,"actionStarted")==focusStarted,Snapshot(pet));
        pet.Send("FOCUS_OFF",persist:false);pet.Play("kiss");await Task.Delay(130);
        pet.ToggleHidden();await Task.Delay(80);
        check("hide_cancels_affection_and_hearts",pet.IsManuallyHidden && Settled(pet),Snapshot(pet));
        pet.ToggleHidden();Reset(pet);pet.Play("hug");await Task.Delay(140);
        pet.Send("OUTFIT","daily",false);await Task.Delay(80);
        check("outfit_change_cancels_affection_chain",Read<TeaseBrain>(pet,"tease").PendingFollowup is null && !HeartsVisible(pet),Snapshot(pet));
        Reset(pet);pet.Play("kiss");await Task.Delay(140);StartDrag(pet);await Task.Delay(80);
        check("drag_cancels_kiss_chain_and_hearts",Read<TeaseBrain>(pet,"tease").PendingFollowup is null && !HeartsVisible(pet),Snapshot(pet));
        Call(pet,"EndDrag");Reset(pet);

        foreach(string gesture in new[]{"kiss","hug"})
        {
            await MakeDizzy(pet);pet.Play(gesture);await Task.Delay(80);
            check("dizzy_"+gesture+"_steadies_before_affection",Read<string>(pet,"landingPhase")=="steady" && !HeartsVisible(pet),Snapshot(pet));
            Reset(pet);
        }

        long now=Environment.TickCount64;
        Set(pet,"pointerDown",true);Set(pet,"dragging",false);Set(pet,"pressedHead",false);
        Set(pet,"heldPat",false);Set(pet,"pointerDownAt",now-700);
        bool held=(bool)Call(pet,"HandleHeldContact",now)!;
        long heldStart=Read<long>(pet,"actionStarted");
        bool repeated=(bool)Call(pet,"HandleHeldContact",now+200)!;
        check("body_hold_begins_one_hug",held && !repeated && Read<string>(pet,"action")=="hug_open" && Read<long>(pet,"actionStarted")==heldStart,
            new { Triggered=held, Retriggered=repeated, State=Snapshot(pet) });
        bool holdContinuation=await WaitFor(()=>Read<string>(pet,"action")=="hug" && Read<int>(pet,"frame")==28,2400);
        check("body_hold_allows_hug_continuation",holdContinuation,Snapshot(pet));
        long holdMotion=Read<long>(pet,"motionStarted");Call(pet,"EndDrag");await Task.Delay(60);
        check("releasing_body_hold_does_not_rewind_cuddle",Read<long>(pet,"motionStarted")==holdMotion,
            new { Before=holdMotion,After=Read<long>(pet,"motionStarted"),State=Snapshot(pet) });
        await CheckHeldHugToDrag(pet,check);
        Reset(pet);StartDrag(pet);
        Set(pet,"pointerDownAt",Environment.TickCount64-1000);
        bool dragHeld=(bool)Call(pet,"HandleHeldContact",Environment.TickCount64)!;
        check("dragging_never_triggers_body_hold_hug",!dragHeld && Read<string>(pet,"action")=="drag",Snapshot(pet));
        Call(pet,"EndDrag");Reset(pet);

        pet.Play("hover_still");await Task.Delay(50);
        check("passive_hover_never_creates_affection",!HeartsVisible(pet) && Read<string>(pet,"action")=="peek",Snapshot(pet));
        Reset(pet);
        string preview=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath))!,"affection-preview");
        Directory.CreateDirectory(preview);
        foreach(string outfit in PetEngine.Outfits.Keys)
        {
            pet.Send("OUTFIT",outfit,false);Reset(pet);pet.Play("kiss");
            // Changing outfit and action does not synchronously update Image.Source
            // or effects. Wait for this outfit's rendered pose, not a stale index.
            bool shown=await WaitFor(()=>Read<string>(pet,"action")=="kiss" &&
                Read<int>(pet,"frame") is 24 or 25 && HeartsVisible(pet) &&
                ReferenceEquals(Read<Image>(pet,"sprite").Source,loaded[outfit][Read<int>(pet,"frame")]),900);
            check("kiss_pose_renders_"+outfit,shown,Snapshot(pet));
            Render(pet,Path.Combine(preview,outfit+"-kiss.png"),"亲亲 · "+PetEngine.Outfits[outfit]);Reset(pet);
        }
        pet.Send("OUTFIT","qipao",false);Reset(pet);
        for(int i=0;i<76;i++)
        {
            if(i==0)pet.Play("kiss");
            if(i==26)pet.Play("hug");
            if(i==58)pet.Play("cheek");
            string title=i<26?"亲亲，害羞一下":i<58?"张开手，抱一会儿":"贴贴，靠近一点";
            Render(pet,Path.Combine(preview,$"kiss-{i:00}.png"),title);
            await Task.Delay(100);
        }
        Reset(pet);
    }

    private static void Render(PetWindow pet,string path,string title)
    {
        const int width=360,height=390;
        var visual=new DrawingVisual();
        using(var context=visual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(249,244,240)),null,new Rect(0,0,width,height));
            var text=new FormattedText(title,System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"),17,new SolidColorBrush(Color.FromRgb(91,66,74)),1);
            context.DrawText(text,new Point((width-text.Width)/2,20));
            context.DrawRectangle(new VisualBrush((Visual)pet.Content){Stretch=Stretch.Fill},null,
                new Rect((width-pet.ActualWidth)/2,65,pet.ActualWidth,pet.ActualHeight));
        }
        var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);image.Render(visual);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream=File.Create(path);encoder.Save(stream);
    }
}
