using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskMe;

public sealed record Collectible(string Id, string Name, string Icon, string Description);
public sealed record PetReaction(string Action, string Text, string Effect = "none");

/// <summary>Only preferences and pet memories are saved. No keyboard text, window
/// title, media title, screenshot or system input event is stored here.</summary>
public sealed class PetState
{
    public int Version { get; set; } = 1;
    public string Outfit { get; set; } = "qipao";
    public string Prop { get; set; } = "book";
    public string? LastOutfit { get; set; }
    public List<Collectible> Collection { get; set; } = [];
    public List<string> Diary { get; set; } = [];
    public string? StoryId { get; set; }
    public int StoryStep { get; set; }
    public string? StoryPath { get; set; }
    public string? StoryChoice { get; set; }
    public string? ReturnProp { get; set; }
    public string? LastStory { get; set; }
    public string? LastTravel { get; set; }
    public int InteractionCount { get; set; }
    public bool MouseEnabled { get; set; } = true;
    public bool PlayEnabled { get; set; } = true;
    public bool KeyboardEnabled { get; set; } = true;
    public bool MediaEnabled { get; set; } = true;
    public bool WindowFollowEnabled { get; set; }
    public bool AutoQuietFullscreen { get; set; } = true;
    public bool ManualFocus { get; set; }
    public bool ClickThrough { get; set; }
    public double Size { get; set; } = 220;
    public double? X { get; set; }
    public double? Y { get; set; }
    [JsonIgnore] public bool Music { get; set; }
    [JsonIgnore] public bool SystemQuiet { get; set; }
    [JsonIgnore] public bool IsPouting { get; set; }
    [JsonIgnore] public bool IsQuiet => ManualFocus || SystemQuiet;
}

public sealed class PetEngine
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true, PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    public static readonly IReadOnlyDictionary<string, string> Outfits = new Dictionary<string, string>
    {
        ["daily"] = "日常", ["dog"] = "狗耳出游", ["ancient"] = "红黑古装", ["qipao"] = "墨绿旗袍"
    };
    public static readonly IReadOnlyDictionary<string, string> Props = new Dictionary<string, string>
    {
        ["book"] = "小本子", ["fan"] = "团扇", ["cup"] = "茶杯", ["dogears"] = "狗耳发箍", ["blocks"] = "积木", ["none"] = "空手"
    };
    public static readonly IReadOnlyDictionary<string, Collectible> Rewards = new Dictionary<string, Collectible>
    {
        ["paper-butterfly"] = new("paper-butterfly", "纸蝴蝶书签", "🦋", "一起接住的纸蝴蝶，住进了小本子。"),
        ["costume-sketch"] = new("costume-sketch", "狗耳换装小像", "🎀", "戴错配饰的那次，被她画成一张小像。"),
        ["tea-ticket"] = new("tea-ticket", "茶馆票根", "🍵", "桌角茶馆带回的纪念票根。"),
        ["bookplate"] = new("bookplate", "小书店藏书票", "📖", "书店主人送的一张小小藏书票。"),
        ["pressed-flower"] = new("pressed-flower", "花园压花", "🌼", "散步时捡到的落花，已经夹平收好。")
    };
    public PetState State { get; }
    public PetReaction LastReaction { get; private set; } = new("idle", "我在这里，今天也一起待一会儿。");
    public string? LastPersistenceError { get; private set; }

    public PetEngine(PetState? state = null)
    {
        State = Sanitize(state ?? new PetState());
        LastReaction = ResumeReaction();
    }

    public static PetEngine Load(string path)
    {
        string? error = null;
        foreach (string candidate in new[] { path, path + ".bak" })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                if (new FileInfo(candidate).Length > 128 * 1024) throw new InvalidDataException("存档超过允许大小。");
                var loaded = JsonSerializer.Deserialize<PetState>(File.ReadAllText(candidate), JsonOptions);
                if (loaded is null || loaded.Version != 1) throw new InvalidDataException("不支持的存档版本。");
                return new PetEngine(loaded) { LastPersistenceError = error };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            { error = "读取桌宠存档失败：" + ex.Message; }
        }
        return new PetEngine { LastPersistenceError = error };
    }

    public bool Save(string path)
    {
        string? temporary = null;
        try
        {
            string fullPath = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, State, JsonOptions);
                stream.Flush(true);
            }
            if (File.Exists(fullPath)) File.Replace(temporary, fullPath, fullPath + ".bak", true);
            else File.Move(temporary, fullPath);
            LastPersistenceError = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            LastPersistenceError = "保存桌宠记忆失败：" + ex.Message;
            return false;
        }
        finally
        {
            if (temporary is not null)
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static PetState Sanitize(PetState state)
    {
        if (!Outfits.ContainsKey(state.Outfit ?? "")) state.Outfit = "qipao";
        if (!Props.ContainsKey(state.Prop ?? "")) state.Prop = "none";
        if (!Outfits.ContainsKey(state.LastOutfit ?? "")) state.LastOutfit = null;
        // Legacy story/collection data is retained for save compatibility only.
        // No active story is resumed and no story events are accepted in v3.
        state.Collection = (state.Collection ?? []).Where(x => x is not null).Take(40).ToList();
        state.Diary = (state.Diary ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Take(12)
            .Select(x => x.Length <= 180 ? x : x[..180]).ToList();
        state.Size = double.IsFinite(state.Size) ? Math.Clamp(state.Size,150,330) : 220;
        if (state.X is double x && (!double.IsFinite(x) || Math.Abs(x)>100000)) state.X=null;
        if (state.Y is double y && (!double.IsFinite(y) || Math.Abs(y)>100000)) state.Y=null;
        state.InteractionCount=Math.Max(0,state.InteractionCount);
        state.Music=false;state.SystemQuiet=false;state.IsPouting=false;
        return state;
    }
    public void RememberInteraction(PetReaction reaction)
    {
        LastReaction=reaction;
        if(State.InteractionCount<int.MaxValue)State.InteractionCount++;
    }
    private PetReaction React(string action,string text,string effect="none")=>LastReaction=new(action,text,effect);
    private PetReaction ResumeReaction()=>State.IsQuiet?new("idle","我在旁边安静待着。"):
        State.Music?new("dance","跟着音乐轻轻晃一会儿。"):new("idle","在这里陪你。");

    public PetReaction Apply(string eventName,string? payload=null)
    {
        string type=(eventName??"").ToUpperInvariant();
        if(type=="OUTFIT")
        {
            if(!Outfits.ContainsKey(payload??"")||payload==State.Outfit)return LastReaction;
            State.LastOutfit=State.Outfit;State.Outfit=payload!;
            return React(State.IsQuiet?"idle":"celebrate","换好"+Outfits[State.Outfit]+"装啦。");
        }
        if(type is "FOCUS_TOGGLE" or "FOCUS_ON" or "FOCUS_OFF")
        {State.ManualFocus=type=="FOCUS_ON"||(type=="FOCUS_TOGGLE"&&!State.ManualFocus);return LastReaction=ResumeReaction();}
        if(type is "FULLSCREEN_ON" or "FULLSCREEN_OFF")
        {State.SystemQuiet=type=="FULLSCREEN_ON";return LastReaction=ResumeReaction();}
        if(type is "MUSIC_ON" or "MUSIC_OFF")
        {State.Music=type=="MUSIC_ON";return LastReaction=ResumeReaction();}
        if(State.IsQuiet)return LastReaction;
        return type switch
        {
            "DRAG_START"=>React("drag",State.Outfit=="ancient"?"袖子跟上，慢一点。":"脚离地啦，往哪儿搬呀？"),
            "DROP"=>React("fall",State.Outfit=="qipao"?"站稳啦，理一理裙摆。":"落地，站稳！"),
            "IDLE"=>React("sleep","在这儿眯一会儿。"),
            "WAKE"=>React("look","你回来啦。"),
            "RESUME"=>LastReaction=ResumeReaction(),
            "TYPING"=>React("write","你忙你的，我在旁边。"),
            "WINDOW_MOVE"=>React("hop","挪过来啦。"),
            "WINDOW_MINIMIZE"=>React("fall","回到桌角啦。"),
            "POINTER_NEAR"=>React("look","看见你啦。"),
            _=>LastReaction
        };
    }
}
