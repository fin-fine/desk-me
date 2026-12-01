using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskMe;

/// <summary>Runs only in an explicitly isolated --runtime-check process. It uses
/// real dispatcher animation ticks, without injecting input or activating UI.</summary>
public static class RuntimeInteractionCheck
{
    private sealed record Result(string Id, string Status, object Evidence);
    private sealed record Snapshot(string Action, string Movement, bool HasHome,
        bool Pouting, bool ActionExpired, bool InteractionExpired, int Frame,
        string Mood, bool PendingFollowup, double X, double Y);
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

    public static async Task RunAsync(PetWindow pet, string reportPath)
    {
        var results = new List<Result>();
        var elapsed = Stopwatch.StartNew();
        string imagePath = "";
        void Check(string id, bool pass, object evidence) => results.Add(new(id, pass ? "pass" : "fail", evidence));
        try
        {
            if (!pet.Dispatcher.CheckAccess()) throw new InvalidOperationException("RunAsync must start on the WPF dispatcher.");
            string realState = Path.GetFullPath(Path.Combine(Program.DataDirectory, "state.json"));
            bool isolated = !string.Equals(Path.GetFullPath(Program.StatePath), realState, StringComparison.OrdinalIgnoreCase);
            Check("isolated_state", isolated, new { StatePath = Program.StatePath });
            if (!isolated) throw new InvalidOperationException("Refusing to run against the normal pet save.");

            pet.Opacity = 0;
            pet.State.MouseEnabled = pet.State.KeyboardEnabled = pet.State.MediaEnabled = false;
            pet.State.AutoQuietFullscreen = pet.State.WindowFollowEnabled = false;
            pet.State.PlayEnabled = true; pet.State.ClickThrough = true;
            pet.State.Music = pet.State.SystemQuiet = false;
            pet.ApplySettings();
            if (pet.IsManuallyHidden) pet.ToggleHidden();
            await Task.Delay(250);
            Reset(pet);

            var frameEvidence = CheckFrames(pet, out bool validFrames);
            Check("four_outfits_valid_frames", validFrames, frameEvidence);
            imagePath = Path.Combine(FindOutputs(reportPath), "桌宠_v3.3_简洁面板.png");
            CheckPanel(pet, imagePath, Check);

            long firstTick = Environment.TickCount64;
            long beforeFrames = pet.FrameChanges;
            pet.Play("poke");
            Check("first_poke_surprise", Read<string>(pet, "action") == "surprise", Capture(pet));
            await Task.Delay(220);
            pet.Play("poke");
            await Task.Delay(220);
            pet.Play("poke");
            long burstMs = Environment.TickCount64 - firstTick;
            Check("three_rapid_pokes_sulk", burstMs <= TeaseBrain.RapidPokeWindowMs && pet.State.IsPouting && Read<string>(pet, "action") == "sulk",
                new { BurstMs = burstMs, State = Capture(pet) });
            await Task.Delay(180);
            pet.Play("headpat");
            var softened = Capture(pet);
            await Task.Delay(320);
            pet.Play("headpat");
            var nuzzled = Capture(pet);
            Check("pats_soften_then_nuzzle", softened.Action == "soften" && !softened.Pouting && nuzzled.Action == "nuzzle" && !nuzzled.Pouting,
                new { First = softened, Second = nuzzled });
            bool ended = await WaitFor(() => IsSettled(pet), 4000);
            Check("interaction_ends_naturally", ended && pet.FrameChanges > beforeFrames + 3,
                new { State = Capture(pet), FrameChanges = pet.FrameChanges - beforeFrames });

            Reset(pet);
            pet.Play("headpat");
            await Task.Delay(160);
            pet.Send("FOCUS_ON", persist: false);
            var focused = Capture(pet);
            pet.Play("poke");
            pet.Play("headpat");
            await Task.Delay(180);
            var stillFocused = Capture(pet);
            Check("focus_cancels_and_blocks_play", pet.State.ManualFocus && focused.Action == "idle" && focused.Movement == "none" && !focused.HasHome &&
                stillFocused.Action == "idle" && stillFocused.Movement == "none" && !stillFocused.PendingFollowup && !stillFocused.Pouting,
                new { AfterFocus = focused, AfterMoreTouches = stillFocused });
            pet.Send("FOCUS_OFF", persist: false);

            pet.Play("headpat");
            await Task.Delay(100);
            pet.ToggleHidden();
            await Task.Delay(120);
            var hidden = Capture(pet);
            Check("hide_ends_interaction", pet.IsManuallyHidden && !pet.IsVisible && hidden.Action == "idle" && hidden.Movement == "none" && !hidden.HasHome && !hidden.PendingFollowup, hidden);
            pet.ToggleHidden();
            Reset(pet);

            pet.Play("poke");
            await Task.Delay(800);
            pet.Play("poke");
            await Task.Delay(200);
            var moving = Capture(pet);
            NativePoint homeBefore = Read<NativePoint>(pet, "playHome");
            pet.Play("headpat");
            long finalTouch = Environment.TickCount64;
            var continued = Capture(pet);
            NativePoint homeAfter = Read<NativePoint>(pet, "playHome");
            double jump = Math.Abs(moving.X - continued.X) + Math.Abs(moving.Y - continued.Y);
            double traveled = Math.Abs(moving.X - homeBefore.X) + Math.Abs(moving.Y - homeBefore.Y);
            Check("new_touch_preserves_movement_origin", moving.Movement != "none" && moving.HasHome && traveled > 1 && jump <= 2 && homeBefore == homeAfter,
                new { Before = moving, After = continued, ImmediateJumpPx = jump, TraveledPx = traveled, HomeBefore = homeBefore, HomeAfter = homeAfter });
            bool motionEnded = await WaitFor(() => IsSettled(pet), 4000);
            var returned = Capture(pet);
            Check("movement_returns_and_stops", motionEnded && Math.Abs(returned.X - homeBefore.X) + Math.Abs(returned.Y - homeBefore.Y) <= 2, returned);

            // No further input: this checks the real 18-second short-term reset,
            // while dispatcher timers continue to drive the normal animation loop.
            int quietRemaining = (int)Math.Max(0, TeaseBrain.NaturalResetMs + 180 - (Environment.TickCount64 - finalTouch));
            if (quietRemaining > 0) await Task.Delay(quietRemaining);
            var calm = Capture(pet);
            Check("short_term_memory_expires", calm.Mood == "calm" && !calm.Pouting && !calm.PendingFollowup && calm.Movement == "none" && !calm.HasHome, calm);

            var previous = pet.Engine.LastReaction;
            int previousCollectionCount = pet.State.Collection.Count;
            string? legacyStory = pet.State.StoryId;
            int legacyStep = pet.State.StoryStep;
            pet.Send("START_STORY", "butterfly", false);
            var legacyResume = new PetEngine(new PetState { StoryId="butterfly",StoryStep=1,StoryPath="catch" }).LastReaction;
            Check("legacy_story_entry_is_inert", pet.State.StoryId == legacyStory && pet.State.StoryStep == legacyStep && pet.State.Collection.Count == previousCollectionCount && pet.Engine.LastReaction == previous && legacyResume.Action=="idle" && !legacyResume.Text.Contains("故事"),
                new { pet.State.StoryId, CollectionCount = pet.State.Collection.Count, Reaction = pet.Engine.LastReaction.Action });
            await RuntimeDragCheck.RunAsync(pet,reportPath,Check);
            await RuntimeAffectionCheck.RunAsync(pet,reportPath,Check);
        }
        catch (Exception ex)
        {
            results.Add(new("runtime_exception", "fail", new { Type = ex.GetType().Name, ex.Message, Stack = ex.StackTrace }));
        }
        finally
        {
            elapsed.Stop();
            try
            {
                string fullPath = Path.GetFullPath(reportPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                var report = new
                {
                    CheckedAt = DateTimeOffset.Now, ElapsedMs = elapsed.ElapsedMilliseconds,
                    Passed = results.Count(x => x.Status == "pass"), Failed = results.Count(x => x.Status == "fail"),
                    StatePath = Program.StatePath, PanelImage = imagePath,
                    Scope = "Isolated WPF runtime; real dispatcher ticks; no input simulation; no user window activation.",
                    Checks = results
                };
                File.WriteAllText(fullPath, JsonSerializer.Serialize(report, new JsonSerializerOptions
                {
                    WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }));
            }
            finally { Application.Current.Shutdown(results.Any(x => x.Status == "fail") ? 1 : 0); }
        }
    }

    private static void Reset(PetWindow pet)
    {
        pet.Send("FOCUS_ON", persist: false);
        pet.Send("FOCUS_OFF", persist: false);
    }

    private static T Read<T>(object target, string name)
    {
        var field = target.GetType().GetField(name, Fields) ?? throw new MissingFieldException(target.GetType().Name, name);
        return (T)field.GetValue(target)!;
    }

    private static Snapshot Capture(PetWindow pet)
    {
        long now = Environment.TickCount64;
        Point position = pet.PointToScreen(new Point());
        var brain = Read<TeaseBrain>(pet, "tease");
        return new(Read<string>(pet, "action"), Read<string>(pet, "playMode"), Read<bool>(pet, "hasPlayHome"),
            pet.State.IsPouting, Read<long>(pet, "actionUntil") <= now, Read<long>(pet, "interactionUntil") <= now,
            Read<int>(pet, "frame"), brain.Mood, brain.PendingFollowup is not null, position.X, position.Y);
    }

    private static bool IsSettled(PetWindow pet)
    {
        var state = Capture(pet);
        return state.Movement == "none" && !state.HasHome && !state.PendingFollowup && state.ActionExpired && state.InteractionExpired && state.Frame is 0 or 1 or 2;
    }

    private static async Task<bool> WaitFor(Func<bool> condition, int timeoutMs)
    {
        long end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end)
        {
            if (condition()) return true;
            await Task.Delay(75);
        }
        return condition();
    }

    private static object CheckFrames(PetWindow pet, out bool valid)
    {
        var loaded = Read<Dictionary<string, BitmapSource[]>>(pet, "frames");
        var evidence = new List<object>();
        valid = loaded.Count == 4;
        foreach (string outfit in PetEngine.Outfits.Keys)
        {
            if (!loaded.TryGetValue(outfit, out var frames)) { valid = false; evidence.Add(new { Outfit = outfit, Missing = true }); continue; }
            bool allValid = frames.Length == PetAnimations.ExpectedFrameCount;
            var hashes = new HashSet<string>();
            foreach (BitmapSource source in frames)
            {
                var pixels = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                int stride = pixels.PixelWidth * 4;
                byte[] bytes = new byte[stride * pixels.PixelHeight];
                pixels.CopyPixels(bytes, stride, 0);
                bool visible = false, transparent = false;
                for (int i = 3; i < bytes.Length; i += 4) { visible |= bytes[i] > 0; transparent |= bytes[i] == 0; }
                allValid &= source.PixelWidth == 320 && source.PixelHeight == 440 && visible && transparent;
                hashes.Add(Convert.ToHexString(SHA256.HashData(bytes)));
            }
            allValid &= hashes.Count == frames.Length;
            valid &= allValid;
            evidence.Add(new { Outfit = outfit, Frames = frames.Length, DistinctFrames = hashes.Count, Valid = allValid });
        }
        return evidence;
    }

    private static void CheckPanel(PetWindow pet, string imagePath, Action<string, bool, object> check)
    {
        var panel = new ControlPanel(pet);
        try
        {
            // Render the actual content without creating/showing an HWND. The
            // viewport is deliberately smaller than the 500x540 outer window.
            var content = (FrameworkElement)panel.Content;
            panel.Content = null;
            var root = new Border { Child = content, Background = panel.Background, UseLayoutRounding = true };
            TextElement.SetFontFamily(root, panel.FontFamily);
            TextElement.SetFontSize(root, panel.FontSize);
            TextElement.SetForeground(root, panel.Foreground);
            var viewport = new Size(480, 500);
            Layout(root, viewport);
            var tree = Descendants(root).ToArray();
            var buttons = tree.OfType<Button>().ToArray();
            var labels = buttons.Select(b => b.Content as string).Where(s => s is not null).Cast<string>().ToArray();
            var allText = tree.OfType<TextBlock>().Select(t => t.Text).Concat(labels).ToArray();
            string[] removed = ["小故事", "收藏", "道具", "随身小物", "蝴蝶", "物品"];
            var expanders = tree.OfType<Expander>().ToArray();
            var outfitLabels = buttons.Select(System.Windows.Automation.AutomationProperties.GetName).Where(PetEngine.Outfits.Values.Contains).ToArray();
            check("panel_has_only_primary_interactions", labels.Count(s => s is "逗逗她" or "摸摸头" or "哄哄她" or "亲亲") == 3 && outfitLabels.Length == 4 &&
                !allText.Any(t => removed.Any(t.Contains)) && !tree.OfType<TabControl>().Any() && expanders.Length == 1 && !expanders[0].IsExpanded && Equals(expanders[0].Header, "设置"),
                new { Buttons = labels, OutfitCards = outfitLabels, Expanders = expanders.Length, SettingsCollapsed = expanders.Length == 1 && !expanders[0].IsExpanded });
            var footer = buttons.Where(b => b.Content is string s && s is "回桌角" or "收起" or "退出").ToArray();
            var main = buttons.Where(b => b.Content is string s && s is "逗逗她" or "摸摸头" or "哄哄她" or "亲亲").ToArray();
            bool footerFits = footer.Length == 3 && footer.All(b => Fits(b, root, viewport));
            bool actionsFit = main.Length == 3 && main.All(b => Fits(b, root, viewport));
            check("panel_default_controls_fit", footerFits && actionsFit, new { Viewport = new { viewport.Width, viewport.Height }, Footer = footer.Select(b => Bounds(b, root)), Primary = main.Select(b => Bounds(b, root)) });
            var affection=main.SingleOrDefault(b=>Equals(b.Content,"亲亲"));
            var affectionLabels=affection?.ContextMenu?.Items.OfType<MenuItem>().Select(item=>item.Header as string).ToArray();
            check("affection_choices_share_one_context_menu",affectionLabels is not null && affectionLabels.SequenceEqual(new[]{"亲亲","抱抱","贴贴","比心"}),new{Choices=affectionLabels});

            Directory.CreateDirectory(Path.GetDirectoryName(imagePath)!);
            var bitmap = new RenderTargetBitmap(960, 1000, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(imagePath)) encoder.Save(stream);

            if (expanders.Length == 1)
            {
                expanders[0].IsExpanded = true;
                Layout(root, viewport);
                var scroll = tree.OfType<ScrollViewer>().First();
                check("expanded_settings_scroll_without_clipping_footer", scroll.ScrollableHeight > 0 && footer.All(b => Fits(b, root, viewport)),
                    new { scroll.ScrollableHeight, scroll.ViewportHeight, Footer = footer.Select(b => Bounds(b, root)) });
            }
        }
        finally { panel.Close(); }
    }

    private static void Layout(FrameworkElement root, Size size)
    {
        root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
    }

    private static Rect Bounds(FrameworkElement element, Visual root) => element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
    private static bool Fits(FrameworkElement element, Visual root, Size viewport)
    {
        var bounds = Bounds(element, root);
        return bounds.Width > 0 && bounds.Height > 0 && bounds.Left >= -.5 && bounds.Top >= -.5 && bounds.Right <= viewport.Width + .5 && bounds.Bottom <= viewport.Height + .5;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var seen = new HashSet<DependencyObject>();
        var pending = new Stack<DependencyObject>(); pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop(); if (!seen.Add(node)) continue;
            yield return node;
            foreach (object child in LogicalTreeHelper.GetChildren(node)) if (child is DependencyObject dependency) pending.Push(dependency);
            if (node is Visual) for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) pending.Push(VisualTreeHelper.GetChild(node, i));
        }
    }

    private static string FindOutputs(string reportPath)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(reportPath))!);
        for (var current = directory; current is not null; current = current.Parent)
        {
            if (current.Name.Equals("outputs", StringComparison.OrdinalIgnoreCase)) return current.FullName;
            string candidate = Path.Combine(current.FullName, "outputs");
            if (Directory.Exists(candidate)) return candidate;
        }
        return Path.Combine(directory.FullName, "outputs");
    }
}
