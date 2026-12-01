using System;
using System.Collections.Generic;

namespace DeskMe;

/// <summary>Drawn frames, not transforms of a single illustration. Every clip has
/// a defined end or an explicit loop; movement and scene timing live separately.</summary>
public static class PetAnimations
{
    public sealed record Clip(int[] Frames,int FrameMs,int DurationMs,bool Loop=false);
    public static readonly IReadOnlyDictionary<string,Clip> Clips=new Dictionary<string,Clip>
    {
        ["headpat"]=new([6,6,7,7,8,8,7,9,9,0],180,1800),
        ["pat_loop"]=new([7,7,8,8,7,9],140,840),
        ["soften"]=new([16,17,17,6,6,9],150,900),
        ["nuzzle"]=new([6,7,7,8,8,7,9,0],160,1280),
        ["shy"]=new([8,8,17,17,7,9,0],170,1190),
        ["feint"]=new([17,10,17,14,17,9,0],180,1260),
        ["counter"]=new([10,13,14,15,15,8,9,0],160,1280),
        ["proud"]=new([8,8,17,9,0],180,900),
        ["surprise"]=new([10,10,17,17,0],150,750),
        ["dodge"]=new([10,10,17,17,17],160,800),
        ["hide"]=new([10,10,17,17,0],180,900),
        ["peek"]=new([17,17,17,9,9,0],180,1080),
        ["drag"]=new([11,11,12,12],180,720,true),
        ["fall"]=new([13,13,9,9,0],160,800),
        ["sulk"]=new([16],250,2600,true),
        ["reconcile"]=new([17,6,7,7,8,9,0],200,1400),
        ["sleep"]=new([1,2],250,7000),
        ["dance"]=new([3,4,5,4,3,0],160,2300,true),
        ["wave"]=new([3,4,5,4,3,0],180,1080),
        ["fan"]=new([3,4,5,4,3,0],220,1320),
        ["celebrate"]=new([6,8,8,3,4,5,9,0],180,1440),
        ["look"]=new([17,17,9,0],240,960),
        ["hop"]=new([13,14,15,13,9,0],150,900),
        ["write"]=new([0,1,2,1,9,0],300,1800),
        ["idle"]=new([0],200,200)
    };
    public static int Duration(string action)=>Clips.TryGetValue(action,out var c)?c.DurationMs:1080;
    public static int Frame(string action,long elapsed)
    {
        if(!Clips.TryGetValue(action,out var c))c=Clips["wave"];
        long i=Math.Max(0,elapsed)/c.FrameMs;
        return c.Frames[c.Loop?(int)(i%c.Frames.Length):(int)Math.Min(c.Frames.Length-1,i)];
    }
}
