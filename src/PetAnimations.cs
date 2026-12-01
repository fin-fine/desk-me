using System;
using System.Collections.Generic;

namespace DeskMe;

/// <summary>Drawn pose sequences with supplemental in-between motion. Every clip
/// has a defined end or explicit loop; gesture and recovery timing live separately.</summary>
public static class PetAnimations
{
    public const int ExpectedFrameCount = 32;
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
        ["shake_warning"]=new([10,23,10,23],180,950),
        ["dizzy_air"]=new([18,18,19,19],150,600,true),
        ["dizzy"]=new([18,18,19,19,18,19],190,3000,true),
        ["dangling"]=new([11,23,23,12,23,11],250,1800,true),
        ["settle"]=new([13,20,20,0],120,480),
        ["stumble"]=new([13,20,18,20,20,0],170,1050),
        ["steady"]=new([19,20,20,20,0],180,1100),
        ["tidy"]=new([21,21,21,9,0],200,1000),
        ["stretch"]=new([13,14,15,20,20,0],210,1300),
        ["yawn"]=new([1,22,22,22,2,0],266,1600),
        ["doze"]=new([2,2,2,1,2],500,2400,true),
        ["startle"]=new([10,10,20,9,0],200,1000),
        ["kiss"]=new([0,24,24,24,25,26,26,0],165,1350),
        ["blow_kiss"]=new([24,24,25,25,25,26,9,0],185,1500),
        ["kiss_shy"]=new([26,26,26,26,17,9,0],185,1300),
        ["hug_open"]=new([0,27,27,27,27,28],180,1100),
        ["hug"]=new([27,28,28,28,28,29,28,28,0],200,1800),
        ["cheek"]=new([9,29,29,29,29,29,9,0],200,1600),
        ["finger_heart"]=new([0,30,30,30,30,9,0],175,1250),
        ["heart_big"]=new([0,31,31,31,31,31,9,0],175,1400),
        ["shy_peek"]=new([26,26,17,9,0],200,1000),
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
