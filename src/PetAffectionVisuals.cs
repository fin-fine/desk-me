using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeskMe;

public sealed partial class PetWindow
{
    private readonly Canvas loveEffects = new() { IsHitTestVisible=false, Visibility=Visibility.Hidden };
    private readonly TextBlock[] loveHearts = new TextBlock[4];
    private int affectionDirection = 1;
    private bool kissOnRelease;

    private void InitializeAffectionEffects(Grid layout)
    {
        Grid.SetRow(loveEffects,1);Panel.SetZIndex(loveEffects,5);layout.Children.Add(loveEffects);
        for(int i=0;i<loveHearts.Length;i++)
        {
            loveHearts[i]=new TextBlock {Text=i%2==0?"♥":"♡",FontFamily=new FontFamily("Segoe UI Symbol"),
                FontSize=i%2==0?15:18,Foreground=new SolidColorBrush(Color.FromRgb(216,117,145)),IsHitTestVisible=false};
            loveEffects.Children.Add(loveHearts[i]);
        }
    }

    private static bool IsFaceDoubleTap(Point local,Size imageSize,int clickCount) => clickCount==2 &&
        imageSize.Width>0 && imageSize.Height>0 && local.Y>=imageSize.Height*.20 && local.Y<=imageSize.Height*.44 &&
        local.X>=imageSize.Width*.25 && local.X<=imageSize.Width*.75;

    // A held body contact requests one hug; held head contact retains the existing
    // gentle-pat rhythm. Moving beyond the drag threshold cancels both gestures.
    private bool HandleHeldContact(long now)
    {
        if(!pointerDown||dragging||State.IsQuiet)return false;
        if(pressedHead&&now-pointerDownAt>=500&&now-lastHeldPat>=900)
        {heldPat=true;lastHeldPat=now;Play("headpat");return true;}
        if(!pressedHead&&!heldPat&&now-pointerDownAt>=650)
        {heldPat=true;Play("hug");return true;}
        return false;
    }

    private void ResetAffectionEffects()
    {
        loveEffects.Visibility=Visibility.Hidden;
        kissOnRelease=false;
    }

    private void UpdateAffectionEffects(string pose,long now,double progress,double seconds)
    {
        bool active=pose is "kiss" or "blow_kiss" or "kiss_shy" or "hug_open" or "hug" or "cheek" or "finger_heart" or "heart_big" or "shy_peek";
        loveEffects.Visibility=active?Visibility.Visible:Visibility.Hidden;
        if(!active)return;
        bool flying=pose is "kiss" or "blow_kiss";
        bool heartPose=pose is "finger_heart" or "heart_big";
        for(int i=0;i<loveHearts.Length;i++)
        {
            double travel=Math.Clamp((progress-.12-i*.14)/.66,0,1);
            double phase=seconds*2.8+i*Math.PI*.65;
            double x,y,opacity;
            if(flying)
            {
                x=ActualWidth*.5+affectionDirection*(State.Size*.02+travel*State.Size*.28)-7;
                y=State.Size*.34-travel*State.Size*.26+(i%2==0?-2:5);
                opacity=travel<=0||travel>=1?0:Math.Sin(travel*Math.PI)*.9;
            }
            else
            {
                x=ActualWidth*.5+(i<2?-1:1)*State.Size*(.22+.025*Math.Sin(phase))-8;
                y=State.Size*(heartPose?.45:.23)+(i%2)*18-Math.Sin(phase)*5;
                opacity=(.55+.25*Math.Sin(phase))*Math.Min(1,progress*6)*Math.Min(1,(1-progress)*7);
            }
            Canvas.SetLeft(loveHearts[i],x);Canvas.SetTop(loveHearts[i],y);
            loveHearts[i].Opacity=Math.Clamp(opacity,0,1);
        }
    }
}
