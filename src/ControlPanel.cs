using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace DeskMe;

public sealed class ControlPanel : Window
{
    private readonly PetWindow pet;
    private readonly Dictionary<string, Button> outfits = new();
    private readonly List<(CheckBox Control, Func<bool> Read)> settings = new();
    private readonly TextBlock liveStatus = new()
    {
        FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0)
    };
    private readonly Slider size = new()
    {
        Minimum = 150, Maximum = 330, TickFrequency = 10,
        IsSnapToTickEnabled = true, Margin = new Thickness(0, 5, 0, 8)
    };
    private readonly Button poke;
    private readonly Button headpat;
    private readonly Button kiss;
    private readonly Button focus;
    private readonly Button hide;
    private bool updating;
    private bool closed;

    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(47, 61, 49));
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(103, 112, 101));
    private static readonly Brush Green = new SolidColorBrush(Color.FromRgb(226, 237, 216));
    private static readonly Brush Line = new SolidColorBrush(Color.FromRgb(213, 220, 206));
    private static readonly Brush SelectedLine = new SolidColorBrush(Color.FromRgb(127, 153, 113));

    public ControlPanel(PetWindow pet)
    {
        this.pet = pet;
        Title = "桌角的我";
        Width = 500; Height = 540; MinWidth = 410; MinHeight = 430;
        Background = new SolidColorBrush(Color.FromRgb(250, 248, 242));
        Foreground = Ink; FontFamily = new FontFamily("Microsoft YaHei UI"); FontSize = 13;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;

        var shell = new Grid { Margin = new Thickness(20, 18, 20, 14) };
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var body = new StackPanel();
        body.Children.Add(MakeWardrobe());
        body.Children.Add(new TextBlock
        {
            Text = "双击脸颊亲亲，按住身体抱抱；移动可拖动。\n右键「亲亲」可选抱抱、贴贴、比心。",
            FontSize = 12.5, Foreground = Muted, TextWrapping = TextWrapping.Wrap,
            LineHeight = 20, Margin = new Thickness(0, 3, 0, 13)
        });

        var interactions = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 14) };
        poke = MakeButton("逗逗她", () => pet.Play("poke"));
        headpat = MakeButton("摸摸头", () => pet.Play("headpat"));
        kiss = MakeButton("亲亲", () => pet.Play("kiss"));
        kiss.ToolTip="单击亲亲；右键还可选抱抱、贴贴、比心。";
        var affectionMenu=new ContextMenu();
        foreach(var choice in new[]{("亲亲","kiss"),("抱抱","hug"),("贴贴","cheek"),("比心","heart")})
        {var item=new MenuItem{Header=choice.Item1};string gesture=choice.Item2;item.Click+=(_,_)=>pet.Play(gesture);affectionMenu.Items.Add(item);}
        kiss.ContextMenu=affectionMenu;
        poke.Height = headpat.Height = kiss.Height = 42;
        poke.Margin = new Thickness(0, 0, 4, 0); headpat.Margin = new Thickness(4, 0, 4, 0);kiss.Margin=new Thickness(4,0,0,0);
        interactions.Children.Add(poke); interactions.Children.Add(headpat);interactions.Children.Add(kiss);
        body.Children.Add(interactions);

        var statusRow = new Grid();
        statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        statusRow.Children.Add(liveStatus);
        focus = MakeButton("专注陪伴", () => pet.Send("FOCUS_TOGGLE"), true);
        focus.MinWidth = 80; focus.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(focus, 1); statusRow.Children.Add(focus);
        body.Children.Add(new Border
        {
            Child = statusRow, CornerRadius = new CornerRadius(9), Padding = new Thickness(12, 8, 8, 8),
            MinHeight = 48, Background = new SolidColorBrush(Color.FromRgb(239, 242, 232)),
            Margin = new Thickness(0, 0, 0, 12)
        });
        body.Children.Add(new Expander
        {
            Header = "设置", IsExpanded = false, Content = MakeSettings(),
            Padding = new Thickness(0, 6, 0, 0)
        });
        shell.Children.Add(new ScrollViewer
        {
            Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 4, 0), CanContentScroll = false
        });

        var footer = new UniformGrid { Columns = 3, Margin = new Thickness(0, 11, 0, 0) };
        footer.Children.Add(MakeButton("回桌角", () =>
        {
            pet.SetFollow(false); pet.MoveToCorner(); pet.Save();
        }, true));
        hide = MakeButton("收起", pet.ToggleHidden, true);
        footer.Children.Add(hide);
        footer.Children.Add(MakeButton("退出", () => Application.Current.Shutdown(), true));
        Grid.SetRow(footer, 1); shell.Children.Add(footer);
        Content = shell;

        pet.Updated += Refresh;
        Closed += (_, _) => { closed = true; pet.Updated -= Refresh; };
        Refresh();
    }

    private static Button MakeButton(string text, Action click, bool quiet = false)
    {
        var button = new Button
        {
            Content = text, Padding = new Thickness(10, 7, 10, 7),
            Foreground = quiet ? Muted : Ink, FontSize = quiet ? 12 : 13,
            Background = quiet ? Brushes.Transparent : Green,
            BorderBrush = quiet ? Brushes.Transparent : Line,
            BorderThickness = new Thickness(1), Cursor = System.Windows.Input.Cursors.Hand,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "Surface";
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetBinding(ContentPresenter.MarginProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(232, 237, 225)), "Surface"));
        template.Triggers.Add(hover);
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(OpacityProperty, .45)); template.Triggers.Add(disabled);
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(OpacityProperty, .72)); template.Triggers.Add(pressed);
        button.Template = template;
        button.Click += (_, _) => click();
        return button;
    }

    private UIElement MakeWardrobe()
    {
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(-3, 0, -3, 9) };
        foreach (var outfit in PetEngine.Outfits)
        {
            string id = outfit.Key;
            var card = new StackPanel();
            card.Children.Add(new Image { Source = pet.Preview(id), Height = 100, Stretch = Stretch.Uniform });
            card.Children.Add(new TextBlock
            {
                Text = outfit.Value, FontSize = 11.5, TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0)
            });
            var button = MakeButton("", () => pet.Send("OUTFIT", id));
            button.Content = card; button.Padding = new Thickness(5, 7, 5, 7);
            button.Margin = new Thickness(3, 0, 3, 0);
            System.Windows.Automation.AutomationProperties.SetName(button, outfit.Value);
            outfits[id] = button; grid.Children.Add(button);
        }
        return grid;
    }

    private UIElement MakeSettings()
    {
        var root = new StackPanel { Margin = new Thickness(2, 7, 2, 2) };
        root.Children.Add(Setting("鼠标靠近时回应", () => pet.State.MouseEnabled, v => pet.State.MouseEnabled = v));
        root.Children.Add(Setting("鼠标快速靠近时主动躲避", () => pet.State.PlayEnabled, v => pet.State.PlayEnabled = v));
        root.Children.Add(Setting("跟随键盘活动", () => pet.State.KeyboardEnabled, v => pet.State.KeyboardEnabled = v));
        root.Children.Add(Setting("跟随播放器的播放与暂停", () => pet.State.MediaEnabled, v => pet.State.MediaEnabled = v));
        root.Children.Add(Setting("全屏时自动收起", () => pet.State.AutoQuietFullscreen, v => pet.State.AutoQuietFullscreen = v));
        var through = Setting("点击穿透", () => pet.State.ClickThrough, v => pet.State.ClickThrough = v);
        through.ToolTip = "开启后，可从通知区域的桌宠图标打开这里。";
        root.Children.Add(through);
        var follow = Setting("跟随当前窗口", () => pet.State.WindowFollowEnabled, pet.SetFollow, false);
        follow.ToolTip = "先点一下想跟随的窗口，再从通知区域打开这里。";
        root.Children.Add(follow);
        root.Children.Add(new TextBlock { Text = "桌宠大小", FontSize = 12, Margin = new Thickness(0, 13, 0, 4), Foreground = Muted });
        size.Value = pet.State.Size;
        size.ValueChanged += (_, _) =>
        {
            if (updating || closed) return;
            pet.State.Size = size.Value; pet.ResizePet(); pet.Save();
        };
        root.Children.Add(size);
        return root;
    }

    private CheckBox Setting(string text, Func<bool> read, Action<bool> write, bool apply = true)
    {
        var check = new CheckBox
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            IsChecked = read(), Margin = new Thickness(0, 7, 0, 7), VerticalContentAlignment = VerticalAlignment.Center
        };
        void Change(bool enabled)
        {
            if (updating || closed) return;
            write(enabled);
            if (apply) pet.ApplySettings();
        }
        check.Checked += (_, _) => Change(true);
        check.Unchecked += (_, _) => Change(false);
        settings.Add((check, read));
        return check;
    }

    private void Refresh()
    {
        if (closed || Dispatcher.HasShutdownStarted) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(Refresh)); return; }
        if (updating) return;
        updating = true;
        try
        {
            foreach (var outfit in outfits)
            {
                bool selected = outfit.Key == pet.State.Outfit;
                outfit.Value.Background = selected ? Green : Brushes.White;
                outfit.Value.BorderBrush = selected ? SelectedLine : Line;
            }
            bool canPlay = !pet.State.IsQuiet && !pet.IsManuallyHidden;
            poke.IsEnabled = headpat.IsEnabled = kiss.IsEnabled = canPlay;
            headpat.Content = pet.State.IsPouting ? "哄哄她" : "摸摸头";
            focus.Content = pet.State.ManualFocus ? "恢复互动" : "专注陪伴";
            hide.Content = pet.IsManuallyHidden ? "显示" : "收起";
            liveStatus.Text = pet.IsManuallyHidden ? "先收起来，等你叫她。" :
                pet.State.SystemQuiet ? "等全屏结束，再回来陪你。" :
                pet.State.ManualFocus ? "安静待在旁边，陪你专注。" : pet.InteractionStatus;
            foreach (var setting in settings) setting.Control.IsChecked = setting.Read();
            if (Math.Abs(size.Value - pet.State.Size) > .01) size.Value = pet.State.Size;
        }
        finally { updating = false; }
    }
}
