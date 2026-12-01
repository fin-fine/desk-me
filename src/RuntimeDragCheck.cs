using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskMe;

// Explicit isolated development check; never injects system input or activates a window.
internal static class RuntimeDragCheck
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Read<T>(PetWindow pet, string name) => (T)pet.GetType().GetField(name, Flags)!.GetValue(pet)!;
    private static void Set(PetWindow pet, string name, object value) => pet.GetType().GetField(name, Flags)!.SetValue(pet, value);
    private static void Call(PetWindow pet, string name, params object[] values) => pet.GetType().GetMethod(name, Flags)!.Invoke(pet, values);
    private static void Reset(PetWindow pet) { pet.Send("FOCUS_ON", persist:false); pet.Send("FOCUS_OFF", persist:false); }
    private static NativePoint Start(PetWindow pet)
    {
        long now = Environment.TickCount64;
        var position = pet.PointToScreen(new Point());
        var point = new NativePoint((int)position.X, (int)position.Y);
        Call(pet, "BeginDirectDrag", point, now);
        Set(pet, "dragging", true); Set(pet, "pointerDown", true); Set(pet, "pressedHead", false);
        Set(pet, "pointerDownAt", now); pet.Send("DRAG_START", persist:false);
        return point;
    }
    private static void Move(PetWindow pet, NativePoint origin, double x, double y)
    {
        double scale = Read<double>(pet, "deviceScale");
        var point = new NativePoint(origin.X + (int)Math.Round(x * scale), origin.Y + (int)Math.Round(y * scale));
        Call(pet, "TrackDragGesture", point, Environment.TickCount64);
    }
    private static async Task Shake(PetWindow pet)
    {
        var origin = Start(pet);
        foreach (int x in new[] { 90, -90, 90, -90, 90, -90 })
        { await Task.Delay(120); Move(pet, origin, x, 0); }
    }
    private static bool QuietVisuals(PetWindow pet) => Read<string>(pet,"landingPhase") == "none" &&
        !Read<DragGestureBrain>(pet,"dragGestures").Active && Read<System.Windows.Controls.Canvas>(pet,"dizzyOrbit").Visibility != Visibility.Visible;

    internal static async Task RunAsync(PetWindow pet, string reportPath, Action<string,bool,object> check)
    {
        Reset(pet);
        await Shake(pet);
        var brain = Read<DragGestureBrain>(pet,"dragGestures");
        await Task.Delay(70);
        check("drag_shake_draws_dizzy_frames_and_stars", brain.IsDizzy && Read<int>(pet,"frame") is 18 or 19 &&
            Read<System.Windows.Controls.Canvas>(pet,"dizzyOrbit").Visibility == Visibility.Visible,
            new { brain.ReversalCount, Frame=Read<int>(pet,"frame"), AirPose=Read<string>(pet,"airPose") });
        var beforeDrop = pet.PointToScreen(new Point());
        Call(pet,"EndDrag");
        await Task.Delay(80);
        check("release_keeps_dizzy_at_placed_location", Read<string>(pet,"landingPhase")=="dizzy" &&
            !Read<bool>(pet,"dragging") && !brain.Active && (pet.PointToScreen(new Point())-beforeDrop).Length<=2,
            new { Phase=Read<string>(pet,"landingPhase"), Position=pet.PointToScreen(new Point()) });

        string preview = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath))!, "motion-preview");
        Directory.CreateDirectory(preview);
        bool touched=false;
        for(int i=0;i<34;i++)
        {
            if(i==12){pet.Play("headpat");touched=true;}
            Render(pet,Path.Combine(preview,$"shake-{i:00}.png"),touched?"摸摸头，缓过来了":"晃几下，真的会晕");
            await Task.Delay(100);
        }
        check("headpat_shortens_dizzy_then_tidy_and_rest", QuietVisuals(pet) && Read<string>(pet,"action")=="tidy" &&
            Read<long>(pet,"actionUntil")<=Environment.TickCount64,
            new { Phase=Read<string>(pet,"landingPhase"), Action=Read<string>(pet,"action"), Stars=Read<System.Windows.Controls.Canvas>(pet,"dizzyOrbit").Visibility.ToString() });

        Reset(pet); await Shake(pet); Call(pet,"EndDrag");
        long end = Read<long>(pet,"landingUntil"); pet.Play("poke"); await Task.Delay(100); pet.Play("poke");
        check("poking_dizzy_does_not_restart_or_extend_it", Read<string>(pet,"landingPhase")=="dizzy" && Read<long>(pet,"landingUntil")==end,
            new { Phase=Read<string>(pet,"landingPhase"), Deadline=end });
        pet.Send("FOCUS_ON",persist:false); await Task.Delay(80);
        check("focus_cancels_drag_recovery_and_effects", QuietVisuals(pet) && !Read<bool>(pet,"pointerDown") && !Read<bool>(pet,"dragging"), new { Quiet=QuietVisuals(pet) });
        await Shake(pet); await Task.Delay(50);
        check("focus_still_allows_positioning_without_shake_play", !Read<DragGestureBrain>(pet,"dragGestures").IsDizzy && Read<int>(pet,"frame") is 0 or 2,
            new { Frame=Read<int>(pet,"frame"), Dizzy=Read<DragGestureBrain>(pet,"dragGestures").IsDizzy });
        Call(pet,"EndDrag");
        pet.Send("FOCUS_OFF",persist:false);
        await Shake(pet); pet.ToggleHidden(); await Task.Delay(70);
        check("hide_during_drag_releases_capture_and_cancels", QuietVisuals(pet) && !Read<bool>(pet,"pointerDown") && !Read<bool>(pet,"dragging"), new { Hidden=pet.IsManuallyHidden });
        pet.ToggleHidden(); Reset(pet);

        var origin = Start(pet); await Task.Delay(120); Move(pet,origin,3,1); await Task.Delay(200); Call(pet,"EndDrag");
        check("small_drag_lands_gently", Read<string>(pet,"landingPhase")=="settle", new { Phase=Read<string>(pet,"landingPhase") });
        await Task.Delay(600);
        check("gentle_landing_continues_to_tidy", Read<string>(pet,"landingPhase")=="tidy", new { Phase=Read<string>(pet,"landingPhase") });
        pet.Send("OUTFIT", "daily", false);
        check("outfit_change_cancels_landing", QuietVisuals(pet), new { pet.State.Outfit });
        Reset(pet);
        origin = Start(pet); await Task.Delay(90); Move(pet,origin,140,0); Call(pet,"EndDrag");
        check("brisk_release_stumbles_without_false_dizzy", Read<string>(pet,"landingPhase")=="stumble", new { Phase=Read<string>(pet,"landingPhase") });
        Reset(pet);
        pet.State.PlayEnabled=false;pet.ApplySettings();await Shake(pet);Call(pet,"EndDrag");await Task.Delay(50);
        check("passive_dodging_disabled_keeps_manual_shake",Read<string>(pet,"landingPhase")=="dizzy",new{Action=Read<string>(pet,"action")});
        pet.State.PlayEnabled=true;pet.ApplySettings();Reset(pet);
        origin=Start(pet);await Task.Delay(1950);
        check("long_air_hold_looks_down",Read<string>(pet,"airPose")=="dangling",new { AirPose=Read<string>(pet,"airPose") });
        await Task.Delay(1200);Call(pet,"EndDrag");
        check("long_hold_release_stretches",Read<string>(pet,"landingPhase")=="stretch",new { Phase=Read<string>(pet,"landingPhase") });
        Reset(pet);await Shake(pet);Call(pet,"EndDrag");await Task.Delay(5400);
        check("dizzy_recovers_without_further_input",QuietVisuals(pet) && Read<long>(pet,"actionUntil")<=Environment.TickCount64,
            new { Phase=Read<string>(pet,"landingPhase"), Stars=Read<System.Windows.Controls.Canvas>(pet,"dizzyOrbit").Visibility.ToString() });
        Reset(pet);

        for(int i=0;i<5;i++){pet.Play("headpat");if(i<4)await Task.Delay(650);}
        await Task.Delay(330);
        check("fifth_gentle_pat_uses_new_yawn_frame", Read<string>(pet,"action")=="yawn" && Read<int>(pet,"frame")==22,
            new { Action=Read<string>(pet,"action"), Frame=Read<int>(pet,"frame") });
        await Task.Delay(1850);
        check("quiet_after_pats_reaches_doze", Read<string>(pet,"action")=="doze", new { Action=Read<string>(pet,"action") });
        pet.Play("poke"); await Task.Delay(100);
        check("poke_wakes_doze_with_startle", Read<string>(pet,"action")=="startle" && Read<int>(pet,"frame")==10,
            new { Action=Read<string>(pet,"action"), Frame=Read<int>(pet,"frame") });
        Reset(pet);
        foreach(var outfit in PetEngine.Outfits.Keys)
        {
            pet.Send("OUTFIT",outfit,false); await Shake(pet); Call(pet,"EndDrag"); await Task.Delay(80);
            check("dizzy_assets_render_"+outfit,Read<int>(pet,"frame") is 18 or 19,new { Outfit=outfit, Frame=Read<int>(pet,"frame") });
            Render(pet,Path.Combine(preview,outfit+"-dizzy.png"),"晕乎乎 · "+PetEngine.Outfits[outfit]);
            Reset(pet);
        }
    }

    private static void Render(PetWindow pet,string path,string title)
    {
        const int width=360,height=390;
        var drawing=new DrawingVisual();
        using(var context=drawing.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(246,244,237)),null,new Rect(0,0,width,height));
            var text=new FormattedText(title,System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"),17,new SolidColorBrush(Color.FromRgb(58,78,61)),1);
            context.DrawText(text,new Point((width-text.Width)/2,20));
            context.DrawRectangle(new VisualBrush((Visual)pet.Content){Stretch=Stretch.Fill},null,
                new Rect((width-pet.ActualWidth)/2,65,pet.ActualWidth,pet.ActualHeight));
        }
        var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);image.Render(drawing);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using var file=File.Create(path);encoder.Save(file);
    }
}
