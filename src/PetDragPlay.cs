using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeskMe;

// Drag reactions share the same pet and input loop. No new mode or menu is needed.
public sealed partial class PetWindow
{
    private readonly DragGestureBrain dragGestures = new();
    private readonly RotateTransform bodyTilt = new();
    private readonly ScaleTransform bodyScale = new(1, 1);
    private readonly TranslateTransform bodyOffset = new();
    private readonly Canvas dizzyOrbit = new() { IsHitTestVisible = false, Visibility = Visibility.Hidden };
    private readonly TextBlock[] orbitStars = new TextBlock[3];
    private NativePoint lastDragPoint;
    private double dragXDip, dragYDip, dragVelocityX;
    private long lastDragSample, airPoseUntil, landingUntil, recoveryTouchAt;
    private string airPose = "drag", landingPhase = "none";
    private int dragLineTurn, landingLineTurn;

    private void InitializeBodyEffects(Grid layout)
    {
        var transforms = new TransformGroup();
        transforms.Children.Add(bodyScale); transforms.Children.Add(bodyTilt); transforms.Children.Add(bodyOffset);
        sprite.RenderTransformOrigin = new Point(.5, .97);
        sprite.RenderTransform = transforms;
        Grid.SetRow(dizzyOrbit, 1); Panel.SetZIndex(dizzyOrbit, 4); layout.Children.Add(dizzyOrbit);
        for (int i = 0; i < orbitStars.Length; i++)
        {
            orbitStars[i] = new TextBlock { Text = i == 1 ? "✧" : "✦", FontSize = 16,
                Foreground = new SolidColorBrush(Color.FromRgb(211, 165, 69)), IsHitTestVisible = false };
            dizzyOrbit.Children.Add(orbitStars[i]);
        }
    }

    private void StartDragGesture(NativePoint cursor, long now)
    {
        ResetDragPlay();
        lastDragPoint = cursor; lastDragSample = now;
        if(!State.IsQuiet) dragGestures.Begin(0, 0, now);
    }

    private void TrackDragGesture(NativePoint cursor, long now)
    {
        if(State.IsQuiet) return;
        double dx = (cursor.X - lastDragPoint.X) / deviceScale;
        double dy = (cursor.Y - lastDragPoint.Y) / deviceScale;
        double dt = Math.Max(8, now - lastDragSample) / 1000d;
        dragVelocityX = Math.Clamp(dx / dt, -1500, 1500);
        dragXDip += dx; dragYDip += dy; lastDragPoint = cursor; lastDragSample = now;
        string? cue = dragGestures.Move(dragXDip, dragYDip, now);
        if (cue == "shake_warning")
            AirReaction("shake_warning", "等、等一下……", 950, now);
        else if (cue == "dizzy")
            AirReaction("dizzy_air", dragLineTurn++ % 2 == 0 ? "转起来了……先停一下。" : "好晕，地板在哪边？", int.MaxValue, now);
    }

    private void AirReaction(string pose, string text, int duration, long now)
    {
        airPose = pose; airPoseUntil = now + duration;
        React(new(pose, text), true);
        actionUntil = now + duration; InteractionStatus = text; LastSystemEvent = "提起和晃动";
        Updated?.Invoke();
    }

    private void TickDirectDrag(long now)
    {
        if(State.IsQuiet) return;
        if (dragGestures.Tick(now) == "dangling" && !dragGestures.IsDizzy)
            AirReaction("dangling", "脚还悬着呢，准备把我放哪儿？", 1800, now);
        if (!dragGestures.IsDizzy && now >= airPoseUntil) airPose = "drag";
        if (now - lastDragSample > 100) dragVelocityX *= .82;
    }

    private void CompleteDirectDrag(long now)
    {
        var release = dragGestures.Release(now);
        airPose = "drag"; dragVelocityX = 0;
        tease.Reset(now); State.IsPouting = false;
        if (State.IsQuiet) { ResetDragPlay(); action="idle"; actionUntil=interactionUntil=0; return; }
        switch (release.Kind)
        {
            case "dizzy": BeginLanding("dizzy", "先让我站稳……还在转。", 3000, now); break;
            case "brisk": BeginLanding("stumble", "哎——站住了！", 1050, now); break;
            case "long_hold": BeginLanding("stretch", "终于落地啦，伸伸腿。", 1300, now); break;
            default: BeginLanding("settle", landingLineTurn++ % 2 == 0 ? "放这里呀，站好。" : "轻轻落地，刚刚好。", 480, now); break;
        }
    }

    private void BeginLanding(string phase, string text, int duration, long now)
    {
        landingPhase = phase; landingUntil = now + duration;
        recoveryTouchAt = 0;
        var reaction = new PetReaction(phase, text);
        Engine.RememberInteraction(reaction); React(reaction, true);
        actionUntil = interactionUntil = landingUntil;
        LastSystemEvent = phase == "dizzy" ? "晃晕后缓一缓" : "放下后的反应";
        Updated?.Invoke();
    }

    private bool TickLanding(long now)
    {
        if (landingPhase == "none") return false;
        if (now < landingUntil) return true;
        if (now - landingUntil > 8000) { ResetDragPlay(); return false; }
        switch (landingPhase)
        {
            case "dizzy": BeginLanding("steady", "好了，慢慢站稳。", 1100, now); break;
            case "settle":
            case "stumble":
            case "steady":
                BeginLanding("tidy", State.Outfit is "qipao" or "ancient" ? "裙摆理一理，好啦。" : "衣服理平，站好啦。", 1000, now); break;
            default: ResetDragPlay(); actionUntil = interactionUntil = 0; break;
        }
        return landingPhase != "none";
    }

    private bool TryLandingTouch(string gesture, long now)
    {
        if (landingPhase == "none") return false;
        if (gesture.StartsWith("hover_", StringComparison.Ordinal)) return true;
        if (landingPhase == "dizzy")
        {
            if (gesture is "headpat" or "hug" or "kiss" or "cheek")
                BeginLanding("steady", gesture=="hug"?"抱稳了……这下不转了。":"嗯……扶住了，缓过来啦。", 750, now);
            else if (gesture == "poke" && (recoveryTouchAt == 0 || now - recoveryTouchAt > 1200))
            {
                recoveryTouchAt = now;
                speech.Text = InteractionStatus = "等一下，地板还在转。";
                balloon.Visibility = Visibility.Visible; bubbleUntil = now + 2000; Updated?.Invoke();
            }
            return true;
        }
        ResetDragPlay(); actionUntil = interactionUntil = 0;
        return false;
    }

    private void ResetDragPlay()
    {
        ResetAffectionEffects();
        dragGestures.Reset(); airPose = "drag"; landingPhase = "none";
        dragXDip = dragYDip = dragVelocityX = 0;
        airPoseUntil = landingUntil = recoveryTouchAt = 0;
        bodyTilt.Angle = 0; bodyScale.ScaleX = bodyScale.ScaleY = 1;
        bodyOffset.X = bodyOffset.Y = 0; dizzyOrbit.Visibility = Visibility.Hidden;
    }

    private void UpdateBodyEffects(long now)
    {
        string pose = State.IsQuiet ? "idle" : dragging ? (dragGestures.IsDizzy ? "dizzy_air" : airPose) : now < actionUntil ? action : "idle";
        double seconds = Math.Max(0, now - actionStarted) / 1000d;
        double progress = Math.Clamp((now - actionStarted) / (double)Math.Max(1, actionUntil - actionStarted), 0, 1);
        double angle = pose switch
        {
            "dizzy" or "dizzy_air" => Math.Sin(seconds * 6) * 5 + Math.Sin(seconds * 3.1) * 1.5,
            "drag" or "shake_warning" => Math.Clamp(-dragVelocityX * .008, -9, 9),
            "dangling" => Math.Sin(seconds * 4) * 3,
            "stumble" => Math.Sin(seconds * 15) * 7 * (1 - progress),
            "steady" => Math.Sin(seconds * 7) * 3 * (1 - progress),
            "tidy" => Math.Sin(progress * Math.PI * 2) * 2,
            "yawn" => -3 * Math.Sin(progress * Math.PI),
            "doze" => 3 + Math.Sin(seconds * 2) * .6,
            "kiss" or "blow_kiss" => affectionDirection*Math.Sin(progress*Math.PI)*3,
            "kiss_shy" or "shy_peek" => -affectionDirection*Math.Sin(progress*Math.PI)*4,
            "hug_open" => Math.Sin(progress*Math.PI)*1.5,
            "hug" => Math.Sin(seconds*3.6)*2,
            "cheek" => affectionDirection*(3+Math.Sin(seconds*3)*1.2),
            "finger_heart" or "heart_big" => Math.Sin(progress*Math.PI*2)*1.5,
            _ => 0
        };
        bodyTilt.Angle += (angle - bodyTilt.Angle) * .35;
        double squash = pose is "settle" or "stumble" ? Math.Sin(progress * Math.PI) * .045 : 0;
        double stretch = pose is "stretch" or "yawn" ? Math.Sin(progress * Math.PI) * .025 : 0;
        bodyScale.ScaleX = 1 + squash * .45; bodyScale.ScaleY = 1 - squash + stretch;
        if(pose is "kiss" or "hug" or "cheek")
        {double lean=Math.Sin(progress*Math.PI)*.025;bodyScale.ScaleX+=lean;bodyScale.ScaleY+=lean;}
        bodyOffset.X=pose=="cheek"?affectionDirection*Math.Sin(progress*Math.PI)*4:0;
        bodyOffset.Y = pose == "startle" ? -Math.Sin(progress * Math.PI) * 9 :
            pose == "stretch" ? -Math.Sin(progress * Math.PI) * 3 : 0;
        bool spinning = pose is "dizzy" or "dizzy_air";
        dizzyOrbit.Visibility = spinning ? Visibility.Visible : Visibility.Hidden;
        if (spinning)
        {
            for (int i = 0; i < orbitStars.Length; i++)
            {
                double phase = now / 290d + i * Math.PI * 2 / orbitStars.Length;
                Canvas.SetLeft(orbitStars[i], ActualWidth / 2 + Math.Cos(phase) * State.Size * .26 - 8);
                Canvas.SetTop(orbitStars[i], State.Size * .12 + Math.Sin(phase) * State.Size * .05);
                orbitStars[i].Opacity = .55 + .45 * (Math.Sin(phase) + 1) / 2;
            }
        }
        UpdateAffectionEffects(pose,now,progress,seconds);
    }
}
