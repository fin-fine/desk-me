using System;
using System.Collections.Generic;

namespace DeskMe;

/// <summary>A scheduled, cancellable continuation. DueAt uses the same monotonic
/// millisecond clock supplied to Handle/Tick. Only Tick consumes this step.</summary>
public sealed record TeaseFollowup(
    long DueAt, string Action, string Text, string Effect, string Movement, int DurationMs);

/// <summary>A short reaction for the native animation/movement scheduler. Null
/// from Handle means keep the current clip; do not restart it.</summary>
public sealed record TeaseResponse(
    string Action, string Text, string Effect, string Movement, int DurationMs,
    TeaseFollowup? Followup = null);

/// <summary>
/// One touch-based play loop with short-term, non-persistent memory.
/// Timing and the preceding gesture decide the response. Phrase variants and
/// movement choices rotate deterministically; there are no scores or rewards.
/// The caller owns hit testing, movement bounds and animation playback.
/// </summary>
public sealed class TeaseBrain
{
    public const int RapidPokeWindowMs = 1700;
    public const int PatMergeMs = 250;
    public const int NaturalResetMs = 18000;

    public string Mood { get; private set; } = "calm";
    public bool IsPouting => Mood == "pouting";
    public TeaseFollowup? PendingFollowup => pending?.Step;

    private sealed record Pending(TeaseFollowup Step, string NextMood);
    private readonly int seed;
    private readonly Dictionary<string, int> phraseTurns = new();
    private readonly Queue<long> rapidPokes = new();
    private Pending? pending;
    private long clock, lastInput, busyUntil;
    private long? lastRawPoke, lastAcceptedPoke, lastAcceptedPat, lastFastHover, lastStillHover;
    private bool hasInput;
    private string lastGesture = "none", lastMovement = "none", lastPatAction = "none";
    private int pokeTurn, movementTurn, gentlePats;

    public TeaseBrain(int seed = 0) { this.seed = seed; Reset(); }

    /// <summary>Call when entering focus, hiding, switching context, or stopping
    /// the play system. Pending continuations and all short-term feelings end.</summary>
    public void Reset(long now = 0) => ResetSession(now, clearPhrases: true);

    private void ResetSession(long now, bool clearPhrases)
    {
        clock = Math.Max(0, now); lastInput = clock; busyUntil = clock;
        hasInput = false; pending = null; Mood = "calm";
        rapidPokes.Clear();
        if (clearPhrases) phraseTurns.Clear();
        lastRawPoke = lastAcceptedPoke = lastAcceptedPat = lastFastHover = lastStillHover = null;
        lastGesture = lastMovement = lastPatAction = "none";
        pokeTurn = movementTurn = gentlePats = 0;
    }

    private long Advance(long now)
    {
        now = Math.Max(0, now);
        if (now < clock) Reset(now);
        else if (hasInput && now - lastInput >= NaturalResetMs) ResetSession(now, clearPhrases: false);
        clock = now;
        return now;
    }

    private void Touch(long now) { hasInput = true; lastInput = now; }

    private string Say(string key, params string[] lines)
    {
        if (lines.Length == 0) return "";
        phraseTurns.TryGetValue(key, out int turn);
        phraseTurns[key] = turn == int.MaxValue ? 0 : turn + 1;
        int offset = (int)(((long)seed % lines.Length + lines.Length) % lines.Length);
        return lines[(offset + turn % lines.Length) % lines.Length];
    }

    private TeaseResponse Respond(long now, string action, string text, string movement,
        int duration, string effect = "none", string? followupText = null,
        int quietDelay = 1600, string nextMood = "calm")
    {
        busyUntil = now + duration;
        pending = followupText is null ? null : new Pending(
            new TeaseFollowup(now + Math.Max(quietDelay, duration + 200),
                "peek", followupText, "none", "none", 850), nextMood);
        return new(action, text, effect, movement, duration, pending?.Step);
    }

    // Contact can postpone the quiet continuation while the current clip keeps
    // playing. This is deliberately not another animation response.
    private void WaitForStillness(long now, int quietDelay)
    {
        if (pending is not null)
            pending = pending with { Step = pending.Step with { DueAt = Math.Max(pending.Step.DueAt, now + quietDelay) } };
    }

    /// <summary>poke/headpat are explicit touches; hover_* are optional passive
    /// cues. release is an optional short landing response after an actual drag.
    /// The caller may disable hover cues without disabling manual touches.</summary>
    public TeaseResponse? Handle(string gesture, long now)
    {
        now = Advance(now);
        gesture = (gesture ?? "").Trim().ToLowerInvariant();
        return gesture switch
        {
            "poke" => Poke(now),
            "headpat" => Headpat(now),
            "hover_fast" => HoverFast(now),
            "hover_still" => HoverStill(now),
            "release" => Release(now),
            _ => null
        };
    }

    /// <summary>Call from the existing render timer. A continuation is emitted
    /// once, only if contact has stopped long enough. Never execute the stale
    /// Followup embedded in an earlier Handle result directly.</summary>
    public TeaseResponse? Tick(long now)
    {
        now = Advance(now);
        if (pending is null || now < pending.Step.DueAt) return null;
        var continuation = pending; pending = null;
        Mood = continuation.NextMood;
        busyUntil = now + continuation.Step.DurationMs;
        return new(continuation.Step.Action, continuation.Step.Text,
            continuation.Step.Effect, continuation.Step.Movement, continuation.Step.DurationMs);
    }

    private TeaseResponse? Poke(long now)
    {
        Touch(now);
        if (IsPouting)
        {
            lastRawPoke = now;
            WaitForStillness(now, 1700);
            return null;
        }
        if (lastRawPoke is long raw && now - raw < 60)
        { WaitForStillness(now, 1600); return null; }
        lastRawPoke = now;
        while (rapidPokes.Count > 0 && now - rapidPokes.Peek() > RapidPokeWindowMs) rapidPokes.Dequeue();
        rapidPokes.Enqueue(now);

        if (rapidPokes.Count >= 3)
        {
            Mood = "pouting"; lastGesture = "poke";
            gentlePats = 0; lastPatAction = "none";
            return Respond(now, "sulk", Say("pout", "慢一点嘛，脸都鼓起来了。", "哼，手指先停一停。", "我先抱会儿胳膊。"),
                "none", 1450, followupText: Say("pout-peek", "……我看看你还在不在。", "手停下啦？我探个头。", "先从这边看你一眼。"),
                quietDelay: 1700, nextMood: "softening");
        }

        long gap = lastAcceptedPoke is long previous ? now - previous : long.MaxValue;
        if (gap < 450) { WaitForStillness(now, 1600); return null; }
        bool afterPat = lastGesture == "headpat";
        bool newRound = pokeTurn == 0 || gap > 7000 || afterPat;
        lastAcceptedPoke = now; lastGesture = "poke";
        gentlePats = 0; lastPatAction = "none"; Mood = "playful";

        if (newRound)
        {
            pokeTurn = 1;
            string line = afterPat
                ? Say("poke-after-pat", "刚摸完头，又来戳我呀。", "手刚收回去，就被发现啦。", "咦，刚才还在摸头呢。")
                : Say("first-poke", "干什么？", "哎，碰到我啦。", "嗯？我看见你的手指了。");
            return Respond(now, "surprise", line, "none", 760,
                followupText: Say("first-peek", "我还在这里呢。", "从这里看看你。", "接下来呢？"), quietDelay: 1500, nextMood: "playful");
        }

        pokeTurn++;
        string[] moves = ["dodge", "feint", "counter"];
        string preferred = gap < 750 ? "counter" : gap >= 2500 ? "feint" : moves[movementTurn % moves.Length];
        if (preferred == lastMovement) preferred = moves[(Array.IndexOf(moves, preferred) + 1) % moves.Length];
        lastMovement = preferred; movementTurn++;
        return preferred switch
        {
            "dodge" => Respond(now, "dodge", Say("dodge", "怎么说？", "我从这边躲开啦。", "手指过来，我就挪过去。"),
                "dodge", 1100, followupText: Say("dodge-peek", "好啦，我探头看看。", "停下啦？我回来一点。", "从旁边偷偷看你。"), quietDelay: 1550, nextMood: "playful"),
            "feint" => Respond(now, "feint", Say("feint", "怎么说？", "刚才只是晃你一下。", "猜猜这次往哪边挪？"),
                "feint", 1150, followupText: Say("feint-peek", "其实还在你旁边。", "这回看清了吗？", "我再看你一眼。"), quietDelay: 1600, nextMood: "playful"),
            _ => Respond(now, "counter", Say("counter", "怎么说？", "手先别跑，轮到我啦。", "我也伸手试一下。"),
                "counter", 1200, followupText: Say("counter-peek", "好了，手收回来。", "现在轮到你啦。", "我在这儿等一下。"), quietDelay: 1650, nextMood: "playful")
        };
    }

    private TeaseResponse? Headpat(long now)
    {
        Touch(now);
        long gap = lastAcceptedPat is long previous ? now - previous : long.MaxValue;
        if (lastGesture == "headpat" && gap < PatMergeMs)
        { WaitForStillness(now, 1700); return null; }
        bool wasPouting = IsPouting;
        bool wasSoftening = Mood == "softening";
        bool continuing = lastGesture == "headpat" && gap <= 4500;
        lastAcceptedPat = now; lastGesture = "headpat";
        rapidPokes.Clear(); lastRawPoke = null; pokeTurn = 0;

        if (wasPouting)
        {
            Mood = "softening"; gentlePats = 0; lastPatAction = "soften";
            // User-provided sample: keep the correction in the same bubble, so
            // interruption cannot leave only the initial sharp word on screen.
            return Respond(now, "soften", Say("soften", "滚……不是，我不是这个意思", "手放轻一点，我就过来。", "我先把胳膊松开一点。"),
                "none", 850, followupText: Say("soften-peek", "还在呀，那我挪回来一点。", "我从这里看你。", "刚才的小脾气松开一点了。"), quietDelay: 1750, nextMood: "softening");
        }
        if (wasSoftening)
        {
            Mood = "affectionate"; gentlePats = 1; lastPatAction = "nuzzle";
            return Respond(now, "nuzzle", Say("nuzzle", "好啦，头给你摸。", "再摸一下，就和好。", "我往你这边靠一点。"),
                "nuzzle", 1550, "heart", Say("nuzzle-peek", "和好啦。", "我在这里陪你。", "好了，抬头看看你。"), 1800, "affectionate");
        }

        if (!continuing) gentlePats = 1;
        else if (gap >= 500) gentlePats++;
        if (gentlePats >= 3)
        {
            Mood = "shy"; gentlePats = 0; lastPatAction = "shy";
            return Respond(now, "shy", Say("shy", "哎，脸先藏一下。", "摸这么久，先不看你啦。", "我把脸藏一小会儿。"),
                "none", 1250, "heart", Say("shy-peek", "……还是看看你吧。", "从这里露一点点脸。", "藏好了，再偷偷看一眼。"), 1700, "affectionate");
        }

        Mood = "affectionate";
        bool loop = continuing && lastPatAction is "headpat" or "pat_loop" or "nuzzle";
        lastPatAction = loop ? "pat_loop" : "headpat";
        return Respond(now, lastPatAction,
            loop ? Say("pat-loop", "嗯，这边也摸一下。", "再一小下。", "头再往手边靠靠。") : Say("pat-first", "嗯……这样刚刚好。", "头往这边，给你摸。", "摸到头顶啦。"),
            "nuzzle", loop ? 950 : 1600, "heart",
            Say("pat-peek", "摸好了，我抬头看看你。", "我在这里等一下。", "还要一起待一会儿吗？"), loop ? 1700 : 1850, "affectionate");
    }

    private TeaseResponse? HoverFast(long now)
    {
        if (IsPouting || Mood is "softening" or "shy" || now < busyUntil ||
            lastFastHover is long previous && now - previous < 3000) return null;
        Touch(now); lastFastHover = now;
        Mood = "playful";
        string movement = lastMovement == "dodge" ? "feint" : "dodge";
        lastMovement = movement;
        return Respond(now, movement, movement == "feint" ? Say("hover-feint", "这次我先晃一下。", "手过来，我又站回去。", "猜到你要从这边过来啦。") :
            Say("hover-dodge", "咦，跑这么快。", "我往旁边让一点。", "刚才从这边过去啦。"),
            movement, 1050, followupText: Say("hover-peek", "停下来了吗？", "我再探头看看。", "这会儿可以靠近啦。"), quietDelay: 1550, nextMood: "playful");
    }

    private TeaseResponse? HoverStill(long now)
    {
        if (IsPouting || now < busyUntil || pending is not null ||
            lastStillHover is long previous && now - previous < 5000) return null;
        Touch(now); lastStillHover = now;
        return Respond(now, "peek", Say("hover-still", "你在这里等我呀。", "手停在这里了。", "我也看看你。"), "none", 850);
    }

    private TeaseResponse Release(long now)
    {
        Touch(now); rapidPokes.Clear(); lastRawPoke = null;
        lastGesture = "release"; gentlePats = 0;
        return Respond(now, "fall", Say("release", "脚落地啦，站稳。", "放在这里呀，我站好了。", "好，先把脚放稳。"), "none", 800,
            followupText: Say("release-peek", "站好了，再看看你。", "我就在这儿。", "好了，抬头啦。"), quietDelay: 1550,
            nextMood: IsPouting ? "softening" : "calm");
    }
}
